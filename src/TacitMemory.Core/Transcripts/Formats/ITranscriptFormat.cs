using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TacitMemory.Core.Transcripts.Formats;

internal sealed record TranscriptMeta(string? Title, string? Cwd);

internal sealed record ParsedTranscript(List<TranscriptEntry> Entries, TranscriptMeta Meta);

internal enum RecordOutcome
{
    Matched,
    Filtered,
    Ignored,
    SuspiciousUnknown,
}

internal readonly record struct RecordRead(RecordOutcome Outcome, string? UnknownType = null);

/// <summary>Accumulates entries and metadata while reading one session file.</summary>
internal sealed class TranscriptBuilder
{
    private bool _hasCustomTitle;

    public List<TranscriptEntry> Entries { get; } = [];

    public string? Title { get; private set; }

    public string? Cwd { get; private set; }

    public void SetTitle(string? title, bool priority = false)
    {
        if (string.IsNullOrWhiteSpace(title))
            return;
        if (!priority && _hasCustomTitle)
            return;
        Title = title.Trim();
        if (priority)
            _hasCustomTitle = true;
    }

    public void SetCwd(string? cwd)
    {
        if (!string.IsNullOrWhiteSpace(cwd))
            Cwd = cwd.Trim();
    }

    public void Add(string ts, string role, string? text)
    {
        if (!string.IsNullOrWhiteSpace(text))
            Entries.Add(new TranscriptEntry(ts, role, text.Trim()));
    }

    public void AddTool(string ts, string summary) =>
        Entries.Add(new TranscriptEntry(ts, "tool", summary));

    public TranscriptMeta Meta => new(Title, Cwd);
}

/// <summary>Client-specific discovery, timestamp extraction and record parsing for a transcript format.</summary>
internal interface ITranscriptFormat
{
    string Name { get; }

    IEnumerable<SessionFile> Discover(string sessionsDir);

    string? Timestamp(JsonElement record);

    RecordRead ReadRecord(JsonElement record, string ts, TranscriptBuilder builder);
}

/// <summary>Shared JSONL field helpers and structural sentinels used across format implementations.</summary>
internal static class TranscriptJson
{
    public static JsonElement? Property(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : null;

    public static string? String(JsonElement element, string name) =>
        Property(element, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    public static bool Bool(JsonElement element, string name) =>
        Property(element, name) is { ValueKind: JsonValueKind.True };

    public static IEnumerable<JsonElement> Array(JsonElement? element) =>
        element is { ValueKind: JsonValueKind.Array } array ? array.EnumerateArray() : [];

    public static string? IsoTimestamp(JsonElement record, string property) =>
        String(record, property) is { } text && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, out var time)
            ? SessionFormats.Iso(time)
            : null;

    /// <summary>Returns the element as a JSON object, unwrapping a JSON-encoded object string when needed (as Antigravity writes args).</summary>
    public static JsonElement? UnwrapObject(JsonElement? input)
    {
        if (input is { ValueKind: JsonValueKind.Object } obj)
            return obj;
        if (input is not { ValueKind: JsonValueKind.String } text || text.GetString() is not { } raw)
            return null;
        if (!raw.TrimStart().StartsWith('{'))
            return null;
        try
        {
            using var document = JsonDocument.Parse(raw);
            return document.RootElement.ValueKind == JsonValueKind.Object ? document.RootElement.Clone() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Whether an unrecognized record looks like a conversation turn (carries a message object with content, or a top-level
    /// user/assistant role), which warrants a warning so upstream format changes are not missed silently.
    /// </summary>
    public static bool LooksLikeMessage(JsonElement record)
    {
        if (Property(record, "message") is { ValueKind: JsonValueKind.Object } message && Property(message, "content") is not null)
            return true;
        return String(record, "role") is "user" or "assistant";
    }
}

/// <summary>Shared text cleaning helpers for user turns and native session titles.</summary>
internal static partial class TranscriptCleaning
{
    private const string ContinuedPrefix = "This session is being continued from a previous conversation";

    /// <summary>
    /// Replaces slash-command XML tag groups regardless of tag order, returning "/name args" or "/name" while preserving
    /// surrounding whitespace, inner tag mentions inside command-args, and multiple commands in one turn.
    /// </summary>
    public static string ReplaceSlashCommands(string text)
    {
        if (!text.Contains("<command-name>", StringComparison.Ordinal))
            return text;

        var matches = SlashCommandTag().Matches(text);
        if (matches.Count == 0)
            return text;

        var result = new StringBuilder(text.Length);
        var cursor = 0;
        var index = 0;
        while (index < matches.Count)
        {
            var groupStart = matches[index].Index;
            var groupEnd = groupStart + matches[index].Length;
            string? name = null;
            string? args = null;
            var seenTags = new HashSet<string>(StringComparer.Ordinal);

            while (index < matches.Count)
            {
                var current = matches[index];
                var tag = current.Groups[1].Value;
                if (seenTags.Count > 0)
                {
                    if (!IsOnlyWhitespace(text, groupEnd, current.Index) || seenTags.Contains(tag))
                        break;
                }

                seenTags.Add(tag);
                if (tag == "command-name")
                    name = current.Groups[2].Value.Trim().TrimStart('/');
                else if (tag == "command-args")
                    args = current.Groups[2].Value.Trim();
                groupEnd = current.Index + current.Length;
                index++;
            }

            result.Append(text, cursor, groupStart - cursor);
            if (name is not null)
            {
                if (name.Length > 0)
                    result.Append('/').Append(name);
                if (!string.IsNullOrEmpty(args))
                {
                    if (name.Length > 0)
                        result.Append(' ');
                    result.Append(args);
                }
            }
            else
            {
                result.Append(text, groupStart, groupEnd - groupStart);
            }

            cursor = groupEnd;
        }

        result.Append(text, cursor, text.Length - cursor);
        return result.ToString();
    }

    public static string StripSystemReminder(string text) => SystemReminderTag().Replace(text, "");

    public static bool IsContinuedSummary(string text) =>
        text.TrimStart().StartsWith(ContinuedPrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>Removes leading Nerd Font / Private Use Area glyph icons and surrounding whitespace from titles.</summary>
    public static string? CleanTitle(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        var sb = new StringBuilder(raw.Length);
        var leading = true;
        foreach (var rune in raw.EnumerateRunes())
        {
            if (leading && (Rune.IsWhiteSpace(rune) || Rune.GetUnicodeCategory(rune) == UnicodeCategory.PrivateUse))
                continue;
            leading = false;
            sb.Append(rune);
        }

        var cleaned = Whitespace().Replace(sb.ToString(), " ").Trim();
        return cleaned.Length == 0 ? null : cleaned;
    }

    private static bool IsOnlyWhitespace(string text, int from, int to)
    {
        for (var i = from; i < to; i++)
            if (!char.IsWhiteSpace(text[i]))
                return false;
        return true;
    }

    [GeneratedRegex(@"<(command-name|command-message|command-args)>([\s\S]*?)</\1>")]
    private static partial Regex SlashCommandTag();

    [GeneratedRegex(@"<system-reminder>[\s\S]*?</system-reminder>")]
    private static partial Regex SystemReminderTag();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
