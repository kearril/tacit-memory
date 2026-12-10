using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using TacitMemory.Core.Configuration;
using TacitMemory.Core.Git;
using TacitMemory.Core.Injection;
using TacitMemory.Core.Transcripts.Formats;

namespace TacitMemory.Core.Transcripts;

/// <summary>A client whose sessions are captured: its configured name, its session format and where the sessions are.</summary>
internal sealed record TranscriptSource(string Client, string Format, string SessionsDir);

/// <summary>What one capture run did, or would do in a dry run.</summary>
internal sealed record TranscriptScan(int Added, int Updated, int Waiting, int Redactions);

/// <summary>Where a session was captured to, what it held, and which source file was read at what time.</summary>
internal sealed record TranscriptMark(string Output, string Sha256, string Source, DateTime Mtime);

/// <summary>
/// Captures client sessions into raw/&lt;machine&gt;/&lt;client&gt;/&lt;YYYY-MM&gt;/&lt;session&gt;.jsonl. Each source file is tracked by
/// key in state/transcripts.json so unchanged sessions are skipped on later runs and a session resumed in a later month
/// updates the same file. Sessions changed within the idle window wait for a later run unless forced.
/// </summary>
internal sealed class TranscriptCollector(
    string rawPath, string stateDirectory, string machine, TimeSpan idle, TimeProvider time, ILogger logger)
{
    private const int MinSingleTurnChars = 40;
    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonSerializerOptions StateOptions = new() { TypeInfoResolver = CoreJson.Default, WriteIndented = true };

    private static StringComparer PathComparer => OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    private static string NormalizeKey(string key) => Path.GetFullPath(key);

    private string StatePath => Path.Combine(stateDirectory, "transcripts.json");

    public async Task<TranscriptScan> ScanAsync(
        IReadOnlyList<TranscriptSource> sources, bool dryRun, CancellationToken cancellationToken, bool force = false)
    {
        var marks = LoadMarks();
        var now = time.GetUtcNow().UtcDateTime;
        int added = 0, updated = 0, waiting = 0, redactions = 0;

        foreach (var source in sources)
        {
            foreach (var session in SessionFormats.Discover(source.Format, source.SessionsDir))
            {
                var key = NormalizeKey(session.Key);
                var mtime = File.GetLastWriteTimeUtc(session.Path);
                if (!force && now - mtime < idle)
                {
                    waiting++;
                    continue;
                }

                // An unchanged source is not read again, even when its raw file was deleted on purpose.
                marks.TryGetValue(key, out var mark);
                if (mark is not null && PathComparer.Equals(NormalizeKey(mark.Source), NormalizeKey(session.Path)) && mark.Mtime == mtime)
                    continue;

                List<TranscriptEntry> entries;
                TranscriptMeta meta;
                var hits = 0;
                try
                {
                    var parsed = SessionFormats.Read(source.Format, Lines(session.Path), SessionFormats.Iso(mtime), logger, session.Path);
                    entries = parsed.Entries.Select(entry => Masked(entry, ref hits)).ToList();
                    meta = MaskedMeta(parsed.Meta, ref hits);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    logger.LogWarning(exception, "Skipped session {Source}: it could not be read.", session.Path);
                    continue;
                }

                if (!IsSubstantive(entries))
                {
                    marks[key] = new TranscriptMark("", "", session.Path, mtime);
                    continue;
                }

                var content = Serialize(entries, meta);
                var sha = ContentHash.Of(content);
                var output = mark is { Output.Length: > 0 } ? mark.Output : OutputFor(source, session, key, entries[0].Ts, marks);
                var full = Path.Combine(rawPath, output);
                var existing = File.Exists(full) ? ContentHash.Of(Encoding.UTF8.GetString(TextFile.ReadSharedBytes(full))) : null;
                marks[key] = new TranscriptMark(output, sha, session.Path, mtime);
                if (existing == sha)
                    continue;

                redactions += hits;
                if (existing is null)
                    added++;
                else
                    updated++;
                if (!dryRun)
                    TextFile.Write(full, content, hasBom: false);
            }
        }

        if (dryRun)
            return new TranscriptScan(added, updated, waiting, redactions);

        // Committing first means a failed commit leaves the marks behind, so the next run reads the sessions again.
        await CommitAsync(cancellationToken);
        SaveMarks(marks);
        return new TranscriptScan(added, updated, waiting, redactions);
    }

    // Requires at least one user turn and one assistant reply, and drops tiny no-tool single-turn probes ("ping?" -> "pong!").
    private static bool IsSubstantive(List<TranscriptEntry> entries)
    {
        TranscriptEntry? firstUser = null;
        TranscriptEntry? firstAssistant = null;
        int users = 0, assistants = 0, tools = 0;
        foreach (var entry in entries)
        {
            switch (entry.Role)
            {
                case "user":
                    firstUser ??= entry;
                    users++;
                    break;
                case "assistant":
                    firstAssistant ??= entry;
                    assistants++;
                    break;
                case "tool":
                    tools++;
                    break;
            }
        }

        if (users == 0 || assistants == 0)
            return false;
        return tools > 0 || users > 1 || assistants > 1 || firstUser!.Text.Length + firstAssistant!.Text.Length > MinSingleTurnChars;
    }

    private static TranscriptEntry Masked(TranscriptEntry entry, ref int hits)
    {
        var text = Redaction.Apply(entry.Text, ref hits);
        return entry with { Text = entry.Role == "tool" ? SessionFormats.Shorten(text) : text };
    }

    private static TranscriptMeta MaskedMeta(TranscriptMeta meta, ref int hits)
    {
        string? title = null;
        if (!string.IsNullOrWhiteSpace(meta.Title))
            title = TranscriptFiles.Cut(Redaction.Apply(meta.Title, ref hits));

        string? cwd = null;
        if (!string.IsNullOrWhiteSpace(meta.Cwd))
        {
            var shortened = TranscriptFiles.ShortenHome(meta.Cwd);
            cwd = TranscriptFiles.Cut(Redaction.Apply(shortened, ref hits));
        }

        return new TranscriptMeta(title, cwd);
    }

    // The same session name in two project folders is told apart by a short hash of its key. A name held by a session
    // whose source is gone (the sessions folder moved) is taken over rather than duplicated.
    private string OutputFor(TranscriptSource source, SessionFile session, string key, string firstTs, Dictionary<string, TranscriptMark> marks)
    {
        var folder = $"{machine}/{source.Client}/{firstTs[..7]}";
        var output = $"{folder}/{session.Session}.jsonl";
        var holder = marks.FirstOrDefault(other => !PathComparer.Equals(other.Key, key) && other.Value.Output == output).Key;
        if (holder is null || !(File.Exists(holder) || Directory.Exists(holder)))
        {
            if (holder is not null)
                marks.Remove(holder);
            return output;
        }

        var hashInput = OperatingSystem.IsLinux() ? key : key.ToLowerInvariant();
        return $"{folder}/{session.Session}-{ContentHash.Of(hashInput)[..8]}.jsonl";
    }

    // Stages the machine's whole folder, so files left uncommitted by a failed run are committed by the next one.
    private async Task CommitAsync(CancellationToken _)
    {
        var git = new GitCli(rawPath);
        if (!git.IsRepositoryRoot() || !Directory.Exists(Path.Combine(rawPath, machine)))
            return;
        await git.RunAsync(CancellationToken.None, "add", "-A", "--", machine);
        if ((await git.TryRunAsync(CancellationToken.None, "diff", "--cached", "--quiet", "--", machine)).ExitCode == 0)
            return;
        await git.RunAsync(CancellationToken.None, "commit", "--quiet", "-m", $"raw: capture sessions on {machine}", "--", machine);
    }

    // Shared read access, so a client still writing its session file is not blocked.
    private static string[] Lines(string path) => Encoding.UTF8.GetString(TextFile.ReadSharedBytes(path)).TrimStart('\uFEFF').Split('\n');

    private static string Serialize(IReadOnlyList<TranscriptEntry> entries, TranscriptMeta meta)
    {
        using var buffer = new MemoryStream();
        if (meta.Title is { Length: > 0 } || meta.Cwd is { Length: > 0 })
        {
            using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
            {
                writer.WriteStartObject();
                writer.WriteString("ts", entries[0].Ts);
                writer.WriteString("role", "meta");
                if (meta.Title is { Length: > 0 })
                    writer.WriteString("title", meta.Title);
                if (meta.Cwd is { Length: > 0 })
                    writer.WriteString("cwd", meta.Cwd);
                writer.WriteEndObject();
            }

            buffer.WriteByte((byte)'\n');
        }

        foreach (var entry in entries)
        {
            using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
            {
                writer.WriteStartObject();
                writer.WriteString("ts", entry.Ts);
                writer.WriteString("role", entry.Role);
                writer.WriteString(entry.Role == "tool" ? "summary" : "text", entry.Text);
                writer.WriteEndObject();
            }

            buffer.WriteByte((byte)'\n');
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private Dictionary<string, TranscriptMark> LoadMarks()
    {
        if (!File.Exists(StatePath))
            return new Dictionary<string, TranscriptMark>(PathComparer);
        try
        {
            var stored = JsonSerializer.Deserialize(File.ReadAllText(StatePath), StateOptions.For<Dictionary<string, TranscriptMark>>());
            var marks = new Dictionary<string, TranscriptMark>(PathComparer);
            foreach (var (key, value) in stored ?? [])
                marks[NormalizeKey(key)] = value;
            return marks;
        }
        catch (JsonException exception)
        {
            // Losing the marks costs one full re-read; content hashes keep unchanged sessions from being written again.
            logger.LogWarning(exception, "The capture state {Path} is unreadable; every session is read again.", StatePath);
            return new Dictionary<string, TranscriptMark>(PathComparer);
        }
    }

    private void SaveMarks(Dictionary<string, TranscriptMark> marks) =>
        TextFile.Write(StatePath, JsonSerializer.Serialize(marks, StateOptions.For<Dictionary<string, TranscriptMark>>()), hasBom: false);
}
