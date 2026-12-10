using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using TacitMemory.Core.Transcripts.Formats;

namespace TacitMemory.Core.Transcripts;

/// <summary>One normalized transcript record: a user or assistant text, or a one-line tool summary (role "tool").</summary>
internal sealed record TranscriptEntry(string Ts, string Role, string Text);

/// <summary>
/// A session file found under a client's sessions directory. <see cref="Key"/> stays the same for the session when the
/// file it is read from changes, as when Antigravity starts writing its full transcript next to the short one.
/// </summary>
internal sealed record SessionFile(string Key, string Path, string Session);

/// <summary>
/// Registry and shared reader for client transcript formats. Each client format lives in its own
/// <see cref="ITranscriptFormat"/> implementation; thinking, tool output and images are never read.
/// </summary>
internal static partial class SessionFormats
{
    public const string Claude = "claude";
    public const string Omp = "omp";
    public const string Antigravity = "antigravity";

    private const int SummaryLength = 160;
    private const int MaxShortPathSuffix = 60;
    private const int ZeroExtractWarningLines = 10;

    private static readonly ITranscriptFormat[] Registered =
    [
        new ClaudeFormat(),
        new OmpFormat(),
        new AntigravityFormat(),
    ];

    private static readonly Dictionary<string, ITranscriptFormat> ByName =
        Registered.ToDictionary(format => format.Name, StringComparer.Ordinal);

    public static IReadOnlyList<string> Names { get; } = Registered.Select(format => format.Name).ToList();

    public static bool IsKnown(string format) => ByName.ContainsKey(format);

    public static ITranscriptFormat Get(string format) =>
        ByName.TryGetValue(format, out var found)
            ? found
            : throw new ArgumentOutOfRangeException(nameof(format), format, $"Unknown transcript format \"{format}\".");

    public static IEnumerable<SessionFile> Discover(string format, string sessionsDir)
    {
        if (!Directory.Exists(sessionsDir))
            return [];
        return Get(format).Discover(sessionsDir);
    }

    public static ParsedTranscript Read(string format, IEnumerable<string> lines, string fallbackTs, ILogger logger, string source)
    {
        var reader = Get(format);
        var builder = new TranscriptBuilder();
        var warned = new HashSet<string>(StringComparer.Ordinal);
        var ignoredUnknowns = new HashSet<string>(StringComparer.Ordinal);
        var validJsonLines = 0;
        var lastTs = fallbackTs;
        var number = 0;

        foreach (var line in lines)
        {
            number++;
            if (line.Trim().Length == 0)
                continue;
            try
            {
                using var document = JsonDocument.Parse(line);
                var record = document.RootElement;
                if (record.ValueKind != JsonValueKind.Object)
                {
                    logger.LogWarning("Skipped line {Line} in {Source}: not a JSON object.", number, source);
                    continue;
                }

                validJsonLines++;
                var ts = reader.Timestamp(record) ?? lastTs;
                lastTs = ts;
                var outcome = reader.ReadRecord(record, ts, builder);
                if (outcome.Outcome == RecordOutcome.SuspiciousUnknown && outcome.UnknownType is { } suspicious && warned.Add(suspicious))
                    logger.LogWarning("Skipped records of unknown type {Type} in {Source}, first at line {Line}.", suspicious, source, number);
                else if (outcome.Outcome == RecordOutcome.Ignored && outcome.UnknownType is { Length: > 0 } ignored && ignoredUnknowns.Add(ignored))
                    logger.LogDebug("Ignored non-conversation record type {Type} in {Source}, first at line {Line}.", ignored, source, number);
            }
            catch (Exception exception) when (exception is JsonException or InvalidOperationException)
            {
                // InvalidOperationException: a string with a lone surrogate, as a client's truncation can leave behind.
                logger.LogWarning("Skipped unreadable line {Line} in {Source}.", number, source);
            }
        }

        // Guarded zero-extraction sentinel: catch wholesale upstream format renames without warning on empty client headers.
        if (validJsonLines >= ZeroExtractWarningLines
            && !builder.HitLegalFilter
            && ignoredUnknowns.Count > 0
            && warned.Count == 0
            && !builder.Entries.Any(entry => entry.Role is "user" or "assistant"))
        {
            logger.LogWarning("Extracted no conversation turns from {Source} ({Lines} JSON records; ignored types: {Types}).",
                source, validJsonLines, string.Join(", ", ignoredUnknowns.Order(StringComparer.Ordinal)));
        }

        return new ParsedTranscript(builder.Entries, builder.Meta);
    }

    public static string Iso(DateTimeOffset time) =>
        time.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    private static readonly string[] PathKeys =
    [
        "file_path", "filepath", "path", "absolutepath", "targetfile", "notebook_path",
    ];

    private static readonly string[] SummaryKeys =
    [
        "command", "commandline", "cmd", "file_path", "filepath", "path", "absolutepath", "targetfile", "notebook_path",
        "pattern", "query", "url", "toolname", "title", "description", "prompt",
    ];

    /// <summary>
    /// "name: summary" on one line, preferring a client-provided intent or description (with short file path when helpful)
    /// and falling back to the primary argument.
    /// </summary>
    public static string ToolSummary(string? name, JsonElement? input, string? intent = null)
    {
        var head = string.IsNullOrWhiteSpace(name) ? "tool" : name.Trim();
        var cleanIntent = string.IsNullOrWhiteSpace(intent) ? "" : Whitespace().Replace(intent, " ").Trim();
        if (cleanIntent.Length > 0)
        {
            var shortPath = ShortPath(PathArgument(input), cleanIntent);
            return shortPath is null ? $"{head}: {cleanIntent}" : $"{head}: {cleanIntent} ({shortPath})";
        }

        var line = Whitespace().Replace(Argument(input) ?? "", " ").Trim();
        return line.Length == 0 ? head : head + ": " + line;
    }

    /// <summary>
    /// Cuts a tool summary to its short form; run after redaction so a cut never leaves a key fragment unmasked, while
    /// preserving a trailing short-path suffix when present.
    /// </summary>
    public static string Shorten(string summary)
    {
        if (summary.Length <= SummaryLength)
            return summary;
        if (summary.EndsWith(')'))
        {
            var open = summary.LastIndexOf(" (", StringComparison.Ordinal);
            if (open > 0)
            {
                var suffix = summary[open..];
                if (suffix.Length <= MaxShortPathSuffix && SummaryLength - suffix.Length >= 16)
                {
                    var keep = SummaryLength - suffix.Length;
                    if (char.IsHighSurrogate(summary[keep - 1]))
                        keep--;
                    return summary[..keep].TrimEnd() + "…" + suffix;
                }
            }
        }

        var cut = SummaryLength;
        if (char.IsHighSurrogate(summary[cut - 1]))
            cut--;
        return summary[..cut] + "…";
    }

    private static string? PathArgument(JsonElement? input)
    {
        var fields = UnwrappedObject(input);
        if (fields is null)
            return null;
        var strings = StringFields(fields.Value);
        foreach (var key in PathKeys)
            foreach (var (fieldName, fieldValue) in strings)
                if (string.Equals(fieldName, key, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(fieldValue))
                    return fieldValue;
        return null;
    }

    private static string? ShortPath(string? path, string intent)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;
        var segments = path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries)
            .Select(segment => segment.Trim())
            .Where(segment => segment.Length > 0 && !segment.EndsWith(':'))
            .ToArray();
        if (segments.Length == 0)
            return null;
        var fileName = segments[^1];
        if (intent.Contains(fileName, StringComparison.OrdinalIgnoreCase))
            return null;
        return segments.Length >= 2 ? $"{segments[^2]}/{fileName}" : fileName;
    }

    private static string? Argument(JsonElement? input)
    {
        if (input is { ValueKind: JsonValueKind.String } text && text.GetString() is { } value)
            return TranscriptJson.ParsedObject(value) is { } parsed ? Argument(parsed) : value;
        if (input is not { ValueKind: JsonValueKind.Object } fields)
            return null;
        var strings = StringFields(fields);
        foreach (var key in SummaryKeys)
            foreach (var (fieldName, fieldValue) in strings)
                if (string.Equals(fieldName, key, StringComparison.OrdinalIgnoreCase))
                    return fieldValue;
        // Otherwise the first single-line argument: a multi-line one is file content, not what the call is about.
        return strings.Select(field => field.Value).FirstOrDefault(field => !field.Contains('\n'));
    }

    private static JsonElement? UnwrappedObject(JsonElement? input)
    {
        if (input is { ValueKind: JsonValueKind.Object } obj)
            return obj;
        if (input is { ValueKind: JsonValueKind.String } text && text.GetString() is { } value)
            return TranscriptJson.ParsedObject(value);
        return null;
    }

    private static List<(string Name, string Value)> StringFields(JsonElement fields) =>
        fields.EnumerateObject()
            .Where(field => field.Value.ValueKind == JsonValueKind.String)
            .Select(field => (field.Name, Value: field.Value.GetString()!))
            .ToList();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
