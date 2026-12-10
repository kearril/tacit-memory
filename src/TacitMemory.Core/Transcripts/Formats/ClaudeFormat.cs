using System.Text.Json;
using System.Text.RegularExpressions;

namespace TacitMemory.Core.Transcripts.Formats;

/// <summary>Reads Claude Code session logs, stripping system injections and prioritizing tool input descriptions.</summary>
internal sealed partial class ClaudeFormat : ITranscriptFormat
{
    public string Name => SessionFormats.Claude;

    public IEnumerable<SessionFile> Discover(string sessionsDir)
    {
        foreach (var path in Directory.EnumerateFiles(sessionsDir, "*.jsonl", SearchOption.AllDirectories))
        {
            var parent = Path.GetDirectoryName(path)!;
            var segments = Path.GetRelativePath(sessionsDir, parent).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!segments.Contains("subagents"))
                yield return new SessionFile(path, path, Path.GetFileNameWithoutExtension(path));
        }
    }

    public string? Timestamp(JsonElement record) => TranscriptJson.IsoTimestamp(record, "timestamp");

    public RecordRead ReadRecord(JsonElement record, string ts, TranscriptBuilder builder)
    {
        builder.SetCwd(TranscriptJson.String(record, "cwd"));
        var type = TranscriptJson.String(record, "type") ?? "";
        if (type == "custom-title")
        {
            builder.SetTitle(TranscriptCleaning.CleanTitle(TranscriptJson.String(record, "customTitle") ?? TranscriptJson.String(record, "title")), priority: true);
            return new RecordRead(RecordOutcome.Ignored);
        }

        if (type == "ai-title")
        {
            builder.SetTitle(TranscriptCleaning.CleanTitle(TranscriptJson.String(record, "aiTitle") ?? TranscriptJson.String(record, "title")), priority: false);
            return new RecordRead(RecordOutcome.Ignored);
        }

        if (type == "api-request-blob")
            return new RecordRead(RecordOutcome.Ignored);

        if (type is not ("user" or "assistant"))
            return TranscriptJson.LooksLikeMessage(record)
                ? new RecordRead(RecordOutcome.SuspiciousUnknown, type)
                : new RecordRead(RecordOutcome.Ignored, type);

        // Sidechains are subagent turns; meta, compaction summaries and API errors are not what anyone said.
        if (TranscriptJson.Bool(record, "isSidechain")
            || TranscriptJson.Bool(record, "isMeta")
            || TranscriptJson.Bool(record, "isCompactSummary")
            || TranscriptJson.Bool(record, "isApiErrorMessage"))
            return new RecordRead(RecordOutcome.Filtered);

        if (TranscriptJson.Property(record, "message") is not { } message
            || TranscriptJson.Property(message, "content") is not { } content)
            return new RecordRead(RecordOutcome.Filtered);

        var before = builder.Entries.Count;
        if (content.ValueKind == JsonValueKind.String)
        {
            AddText(builder, ts, type, content.GetString());
            return new RecordRead(builder.Entries.Count > before ? RecordOutcome.Matched : RecordOutcome.Filtered);
        }

        foreach (var block in TranscriptJson.Array(content))
        {
            switch (TranscriptJson.String(block, "type"))
            {
                case "text":
                    AddText(builder, ts, type, TranscriptJson.String(block, "text"));
                    break;
                case "tool_use" when type == "assistant":
                    var input = TranscriptJson.Property(block, "input");
                    var description = input is { ValueKind: JsonValueKind.Object } ? TranscriptJson.String(input.Value, "description") : null;
                    builder.AddTool(ts, SessionFormats.ToolSummary(TranscriptJson.String(block, "name"), input, description));
                    break;
            }
        }

        return new RecordRead(builder.Entries.Count > before ? RecordOutcome.Matched : RecordOutcome.Filtered);
    }

    private static void AddText(TranscriptBuilder builder, string ts, string role, string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return;
        if (role == "assistant")
        {
            builder.Add(ts, role, raw);
            return;
        }

        var cleaned = CleanUserText(raw);
        if (!string.IsNullOrWhiteSpace(cleaned))
            builder.Add(ts, role, cleaned);
    }

    private static string? CleanUserText(string text)
    {
        var stripped = TranscriptCleaning.ReplaceSlashCommands(NoiseTag().Replace(text, "")).Trim();
        if (stripped.Length == 0 || InterruptedPlaceholder().IsMatch(stripped))
            return null;
        return stripped;
    }

    [GeneratedRegex(@"<(bash-stdout|bash-stderr|local-command-stdout|local-command-stderr|task-notification|system-reminder|local-command-caveat|ide_opened_file|ide_selection)>[\s\S]*?</\1>")]
    private static partial Regex NoiseTag();

    [GeneratedRegex(@"^\[Request interrupted by user(?: for tool use)?\]$")]
    private static partial Regex InterruptedPlaceholder();
}
