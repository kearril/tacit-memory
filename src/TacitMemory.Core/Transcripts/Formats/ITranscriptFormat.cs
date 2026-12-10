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

internal sealed record RecordRead(RecordOutcome Outcome, string? UnknownType = null);

/// <summary>Accumulates entries, metadata and filter signals while reading one session file.</summary>
internal sealed class TranscriptBuilder
{
    private bool _hasCustomTitle;

    public List<TranscriptEntry> Entries { get; } = [];

    public string? Title { get; private set; }

    public string? Cwd { get; private set; }

    public bool HitLegalFilter { get; private set; }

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

    public void MarkFiltered() => HitLegalFilter = true;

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

    // Antigravity may pass a call's arguments as a JSON string.
    public static JsonElement? ParsedObject(string text)
    {
        if (!text.TrimStart().StartsWith('{'))
            return null;
        try
        {
            using var document = JsonDocument.Parse(text);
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

    /// <summary>Replaces slash-command XML blocks regardless of tag order, returning "/name args" or "/name".</summary>
    public static string ReplaceSlashCommands(string text)
    {
        if (!text.Contains("<command-name>", StringComparison.Ordinal))
            return text;
        return SlashCommandBlock().Replace(text, match =>
        {
            var block = match.Value;
            var nameMatch = CommandNameTag().Match(block);
            if (!nameMatch.Success)
                return block;
            var name = nameMatch.Groups[1].Value.Trim().TrimStart('/');
            if (name.Length == 0)
                return "";
            var argsMatch = CommandArgsTag().Match(block);
            var args = argsMatch.Success ? argsMatch.Groups[1].Value.Trim() : "";
            return args.Length == 0 ? "/" + name : "/" + name + " " + args;
        });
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

    [GeneratedRegex(@"(?:[ \t\r\n]*<(?:command-name|command-message|command-args)>[\s\S]*?</(?:command-name|command-message|command-args)>)+")]
    private static partial Regex SlashCommandBlock();

    [GeneratedRegex(@"<command-name>([\s\S]*?)</command-name>")]
    private static partial Regex CommandNameTag();

    [GeneratedRegex(@"<command-args>([\s\S]*?)</command-args>")]
    private static partial Regex CommandArgsTag();

    [GeneratedRegex(@"<system-reminder>[\s\S]*?</system-reminder>")]
    private static partial Regex SystemReminderTag();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
