using System.Text.Json;
using Microsoft.Extensions.Logging;
using TacitMemory.Core.Localization;
using TacitMemory.Core.Logging;

namespace TacitMemory.Core.ClientRecords;

internal sealed class ClientRecordStore(string path, TimeProvider time, ServiceLog log)
{
    public const string FileName = "clients.json";

    private const int MaxLength = 200;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, TypeInfoResolver = CoreJson.Default };

    private readonly Lock _gate = new();
    private List<ClientStatus>? _clients;

    public static string PathFor(TacitOptions options) => Path.Combine(options.TacitHome, FileName);

    public void Observe(ClientObservation observation)
    {
        var name = Plain(observation.Name);
        if (name.Length == 0)
            return;
        var version = Plain(observation.Version);
        var protocol = Plain(observation.ProtocolVersion);

        lock (_gate)
        {
            var clients = _clients ??= ParseOrEmpty();
            var today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
            var index = clients.FindIndex(client => string.Equals(client.Name, name, StringComparison.OrdinalIgnoreCase));
            var previous = index >= 0 ? clients[index] : null;
            var capabilities = Union(previous?.Capabilities, Plain(observation.Capabilities));
            var extensions = Union(previous?.Extensions, Plain(observation.Extensions));
            var changed = previous is null
                || previous.ProtocolVersion != protocol
                || previous.Capabilities.Count != capabilities.Count
                || previous.Extensions.Count != extensions.Count;
            if (!changed && previous!.LastSeen == today)
                return;

            // The name stays as first recorded, so a sighting that differs only in case does not rewrite it.
            var current = new ClientStatus(previous?.Name ?? name, today, protocol, capabilities, extensions);
            if (index >= 0)
                clients[index] = current;
            else
                clients.Add(current);
            Save(clients);

            if (changed)
                log.Record(
                    LogLevel.Information, LogMessages.ClientRecorded,
                    current.Name, version, protocol, Joined(capabilities), Joined(extensions));
        }
    }

    public static (IReadOnlyList<ClientStatus> Clients, string? Unreadable) ReadFor(string path)
    {
        try
        {
            return (ParseFile(path), null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return ([], e.Message);
        }
    }

    private static List<ClientStatus> ParseFile(string path)
    {
        if (!File.Exists(path))
            return [];
        var file = JsonSerializer.Deserialize(File.ReadAllText(path), Json.For<ClientRecordFile>());
        // A file edited by hand can hold null where a record or a value belongs; those are left out, not failed on.
        return (file?.Clients ?? [])
            .Where(client => client is not null)
            .Select(client => client with
            {
                Name = Plain(client.Name ?? ""),
                ProtocolVersion = Plain(client.ProtocolVersion ?? ""),
                Capabilities = Union(null, Plain(client.Capabilities ?? [])),
                Extensions = Union(null, Plain(client.Extensions ?? [])),
            })
            .Where(client => client.Name.Length > 0)
            .ToList();
    }

    private static List<string> Union(IReadOnlyList<string>? recorded, IReadOnlyList<string> declared) =>
        (recorded ?? []).Concat(declared).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

    private List<ClientStatus> ParseOrEmpty()
    {
        try
        {
            return ParseFile(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            log.Record(LogLevel.Warning, LogMessages.ClientRecordUnreadable, path, e.Message);
            return [];
        }
    }

    private void Save(List<ClientStatus> clients)
    {
        var temporary = path + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(new ClientRecordFile(clients), Json.For<ClientRecordFile>()));
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.Record(LogLevel.Warning, LogMessages.ClientRecordWriteFailed, path, e.Message);
            try
            {
                File.Delete(temporary);
            }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
            {
                // The temporary file is only a leftover of a failed write; the record itself is unaffected.
            }
        }
    }

    // Strip control characters so untrusted client declarations cannot emit terminal escape sequences in status/logs.
    internal static string Plain(string text)
    {
        var kept = new string(text.Where(character => !char.IsControl(character)).ToArray()).Trim();
        return kept.Length <= MaxLength ? kept : kept[..MaxLength];
    }

    private static List<string> Plain(IEnumerable<string> values) =>
        values.Where(value => value is not null).Select(Plain).Where(value => value.Length > 0).Distinct(StringComparer.Ordinal).ToList();

    private static string Joined(IEnumerable<string> values)
    {
        var text = string.Join(", ", values);
        return text.Length == 0 ? "-" : text;
    }

    internal sealed record ClientRecordFile(IReadOnlyList<ClientStatus>? Clients);
}
