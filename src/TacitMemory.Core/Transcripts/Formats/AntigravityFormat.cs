using System.Text.Json;
using System.Text.RegularExpressions;

namespace TacitMemory.Core.Transcripts.Formats;

/// <summary>Reads Antigravity transcript logs, preferring full transcripts and native toolSummary args.</summary>
internal sealed partial class AntigravityFormat : ITranscriptFormat
{
    public string Name => SessionFormats.Antigravity;

    public IEnumerable<SessionFile> Discover(string sessionsDir)
    {
        foreach (var conversation in Directory.EnumerateDirectories(sessionsDir))
        {
            var logs = Path.Combine(conversation, ".system_generated", "logs");
            // transcript.jsonl cuts long fields short; transcript_full.jsonl, when the client writes it, does not.
            var full = Path.Combine(logs, "transcript_full.jsonl");
            var path = File.Exists(full) ? full : Path.Combine(logs, "transcript.jsonl");
            if (File.Exists(path))
                yield return new SessionFile(conversation, path, Path.GetFileName(conversation));
        }
    }

    public string? Timestamp(JsonElement record) => TranscriptJson.IsoTimestamp(record, "created_at");

    // Tool results are steps of their own (RUN_COMMAND, VIEW_FILE, ...) whose types grow with the client; they come from
    // SYSTEM, except GENERIC tool output steps which carry source MODEL. Only unknown user or model steps warrant a warning.
    public RecordRead ReadRecord(JsonElement record, string ts, TranscriptBuilder builder)
    {
        var type = TranscriptJson.String(record, "type") ?? "";
        switch (type)
        {
            case "USER_INPUT":
                var cleaned = UserRequest(TranscriptJson.String(record, "content"));
                if (string.IsNullOrWhiteSpace(cleaned))
                    builder.MarkFiltered();
                else
                    builder.Add(ts, "user", cleaned);
                return new RecordRead(RecordOutcome.Matched);
            case "PLANNER_RESPONSE":
                builder.Add(ts, "assistant", TranscriptJson.String(record, "content"));
                foreach (var call in TranscriptJson.Array(TranscriptJson.Property(record, "tool_calls")))
                {
                    var args = UnwrapArgs(TranscriptJson.Property(call, "args"));
                    var summary = StripOuterQuotes(args is { ValueKind: JsonValueKind.Object }
                        ? TranscriptJson.String(args.Value, "toolSummary")
                        : null);
                    builder.AddTool(ts, SessionFormats.ToolSummary(TranscriptJson.String(call, "name"), args, summary));
                }
                return new RecordRead(RecordOutcome.Matched);
            case "GENERIC":
                return new RecordRead(RecordOutcome.Ignored);
            default:
                return TranscriptJson.String(record, "source") == "SYSTEM"
                    ? new RecordRead(RecordOutcome.Ignored)
                    : new RecordRead(RecordOutcome.SuspiciousUnknown, type);
        }
    }

    private static JsonElement? UnwrapArgs(JsonElement? raw) =>
        raw is { ValueKind: JsonValueKind.String } text && text.GetString() is { } s && TranscriptJson.ParsedObject(s) is { } parsed
            ? parsed
            : raw;

    private static string? StripOuterQuotes(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var trimmed = text.Trim();
        if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"')
            trimmed = trimmed[1..^1].Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }

    // The prompt sits in <USER_REQUEST>; metadata and settings blocks around it are not the user's words.
    private static string? UserRequest(string? content)
    {
        if (content is null)
            return null;
        var request = UserRequestTag().Match(content);
        return request.Success ? request.Groups[1].Value : MetadataTag().Replace(content, "");
    }

    [GeneratedRegex(@"<USER_REQUEST>\s*([\s\S]*?)\s*</USER_REQUEST>")]
    private static partial Regex UserRequestTag();

    [GeneratedRegex(@"<(ADDITIONAL_METADATA|USER_SETTINGS_CHANGE)>[\s\S]*?</\1>")]
    private static partial Regex MetadataTag();
}
