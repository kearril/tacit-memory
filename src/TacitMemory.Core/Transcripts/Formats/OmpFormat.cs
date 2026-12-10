using System.Text.Json;

namespace TacitMemory.Core.Transcripts.Formats;

/// <summary>Reads Oh My Pi (omp) session logs, using native titles, cwd and toolCall.intent summaries.</summary>
internal sealed class OmpFormat : ITranscriptFormat
{
    public string Name => SessionFormats.Omp;

    public IEnumerable<SessionFile> Discover(string sessionsDir)
    {
        foreach (var path in Directory.EnumerateFiles(sessionsDir, "*.jsonl", SearchOption.AllDirectories))
        {
            // omp keeps subagent logs and auxiliary files in a folder named after the parent session file.
            var parent = Path.GetDirectoryName(path)!;
            if (!File.Exists(parent + ".jsonl"))
                yield return new SessionFile(path, path, Path.GetFileNameWithoutExtension(path));
        }
    }

    public string? Timestamp(JsonElement record) => TranscriptJson.IsoTimestamp(record, "timestamp");

    public RecordRead ReadRecord(JsonElement record, string ts, TranscriptBuilder builder)
    {
        var type = TranscriptJson.String(record, "type") ?? "";
        if (type == "session")
        {
            builder.SetCwd(TranscriptJson.String(record, "cwd"));
            return new RecordRead(RecordOutcome.Ignored);
        }

        if (type is "title" or "title_change")
        {
            builder.SetTitle(TranscriptCleaning.CleanTitle(TranscriptJson.String(record, "title")), priority: false);
            return new RecordRead(RecordOutcome.Ignored);
        }

        if (type != "message")
            return TranscriptJson.LooksLikeMessage(record)
                ? new RecordRead(RecordOutcome.SuspiciousUnknown, type)
                : new RecordRead(RecordOutcome.Ignored, type);

        if (TranscriptJson.Property(record, "message") is not { } message
            || TranscriptJson.Property(message, "content") is not { } content)
            return new RecordRead(RecordOutcome.Filtered);

        var role = TranscriptJson.String(message, "role");
        if (role is not ("user" or "assistant"))
            return new RecordRead(RecordOutcome.Ignored);

        var before = builder.Entries.Count;
        if (content.ValueKind == JsonValueKind.String)
        {
            AddText(builder, ts, role, content.GetString());
            return new RecordRead(builder.Entries.Count > before ? RecordOutcome.Matched : RecordOutcome.Filtered);
        }

        foreach (var block in TranscriptJson.Array(content))
        {
            switch (TranscriptJson.String(block, "type"))
            {
                case "text":
                    AddText(builder, ts, role, TranscriptJson.String(block, "text"));
                    break;
                case "toolCall" when role == "assistant":
                    var intent = TranscriptJson.String(block, "intent");
                    builder.AddTool(ts, SessionFormats.ToolSummary(TranscriptJson.String(block, "name"), TranscriptJson.Property(block, "arguments"), intent));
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

        var cleaned = TranscriptCleaning.ReplaceSlashCommands(TranscriptCleaning.StripSystemReminder(raw)).Trim();
        if (cleaned.Length > 0 && !TranscriptCleaning.IsContinuedSummary(cleaned))
            builder.Add(ts, role, cleaned);
    }
}
