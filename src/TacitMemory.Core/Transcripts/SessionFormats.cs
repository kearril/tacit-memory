using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace TacitMemory.Core.Transcripts;

/// <summary>One normalized transcript record: a user or assistant text, or a one-line tool summary (role "tool").</summary>
internal sealed record TranscriptEntry(string Ts, string Role, string Text)
{
    public bool IsDialog => Role is "user" or "assistant";
}

/// <summary>
/// Reads the session files of Claude Code, omp and Antigravity into normalized entries. Thinking, tool output and images
/// are never read. A broken line or an unknown record type is skipped with a warning; the rest of the file still counts.
/// </summary>
internal static partial class SessionFormats
{
    public const string Claude = "claude";
    public const string Omp = "omp";
    public const string Antigravity = "antigravity";

    /// <summary>The format a client name implies when the configuration names none, or null.</summary>
    public static string? Infer(string client) => client switch
    {
        Claude or Omp or Antigravity => client,
        "agy" => Antigravity,
        _ => null,
    };

    /// <summary>The session files under a client's sessions directory, with the session name each one gets.</summary>
    public static IEnumerable<(string Path, string Session)> Discover(string format, string sessionsDir)
    {
        if (!Directory.Exists(sessionsDir))
            yield break;

        if (format == Antigravity)
        {
            foreach (var conversation in Directory.EnumerateDirectories(sessionsDir))
            {
                var logs = Path.Combine(conversation, ".system_generated", "logs");
                // transcript.jsonl cuts long fields short; transcript_full.jsonl, when the client writes it, does not.
                var full = Path.Combine(logs, "transcript_full.jsonl");
                var path = File.Exists(full) ? full : Path.Combine(logs, "transcript.jsonl");
                if (File.Exists(path))
                    yield return (path, Path.GetFileName(conversation));
            }

            yield break;
        }

        foreach (var path in Directory.EnumerateFiles(sessionsDir, "*.jsonl", SearchOption.AllDirectories))
        {
            if (IsSubagentLog(format, path))
                continue;
            yield return (path, Path.GetFileNameWithoutExtension(path));
        }
    }

    // Claude Code keeps subagent logs under <session>/subagents/; omp keeps them in a folder named after the session file.
    private static bool IsSubagentLog(string format, string path)
    {
        var parent = Path.GetDirectoryName(path)!;
        return format == Claude
            ? parent.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Contains("subagents")
            : File.Exists(parent + ".jsonl");
    }

    public static List<TranscriptEntry> Read(string format, IEnumerable<string> lines, string fallbackTs, ILogger logger, string source)
    {
        var entries = new List<TranscriptEntry>();
        var warned = new HashSet<string>(StringComparer.Ordinal);
        var lastTs = fallbackTs;
        var number = 0;
        foreach (var line in lines)
        {
            number++;
            if (line.Trim().Length == 0)
                continue;
            JsonElement record;
            try
            {
                using var document = JsonDocument.Parse(line);
                record = document.RootElement.Clone();
            }
            catch (JsonException)
            {
                logger.LogWarning("Skipped a broken JSON line {Line} in {Source}.", number, source);
                continue;
            }

            if (record.ValueKind != JsonValueKind.Object)
            {
                logger.LogWarning("Skipped line {Line} in {Source}: not a JSON object.", number, source);
                continue;
            }

            var ts = Ts(record, format) ?? lastTs;
            lastTs = ts;
            var unknown = format switch
            {
                Claude => ReadClaude(record, ts, entries),
                Omp => ReadOmp(record, ts, entries),
                _ => ReadAntigravity(record, ts, entries),
            };
            if (unknown is not null && warned.Add(unknown))
                logger.LogWarning("Skipped records of unknown type {Type} in {Source}, first at line {Line}.", unknown, source, number);
        }

        return entries;
    }

    private static string? Ts(JsonElement record, string format) =>
        String(record, format == Antigravity ? "created_at" : "timestamp") is { } text && DateTimeOffset.TryParse(text, out var time)
            ? time.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture)
            : null;

    private static readonly HashSet<string> ClaudeSkipped =
        ["summary", "system", "file-history-snapshot", "attachment", "progress", "queue-operation", "custom-title", "agent-name", "tag", "last-prompt"];

    // Returns the record type when it is unknown, so the caller can warn once per type.
    private static string? ReadClaude(JsonElement record, string ts, List<TranscriptEntry> entries)
    {
        var type = String(record, "type") ?? "";
        if (type is not ("user" or "assistant"))
            return ClaudeSkipped.Contains(type) ? null : type;
        if (Bool(record, "isSidechain") || Bool(record, "isMeta") || !record.TryGetProperty("message", out var message))
            return null;

        if (!message.TryGetProperty("content", out var content))
            return null;
        if (content.ValueKind == JsonValueKind.String)
        {
            Add(entries, ts, type, content.GetString());
            return null;
        }

        foreach (var block in Array(content))
        {
            switch (String(block, "type"))
            {
                case "text":
                    Add(entries, ts, type, String(block, "text"));
                    break;
                case "tool_use" when type == "assistant":
                    entries.Add(new TranscriptEntry(ts, "tool", ToolSummary(String(block, "name"), Property(block, "input"))));
                    break;
            }
        }

        return null;
    }

    private static readonly HashSet<string> OmpSkipped =
    [
        "session", "title", "model_change", "thinking_level_change", "compaction", "branch_summary", "custom", "custom_message",
        "label", "session_exit", "session_info",
    ];

    private static string? ReadOmp(JsonElement record, string ts, List<TranscriptEntry> entries)
    {
        var type = String(record, "type") ?? "";
        if (type != "message")
            return OmpSkipped.Contains(type) ? null : type;
        if (!record.TryGetProperty("message", out var message))
            return null;
        var role = String(message, "role");
        if (role is not ("user" or "assistant") || !message.TryGetProperty("content", out var content))
            return null;

        if (content.ValueKind == JsonValueKind.String)
        {
            Add(entries, ts, role, content.GetString());
            return null;
        }

        foreach (var block in Array(content))
        {
            switch (String(block, "type"))
            {
                case "text":
                    Add(entries, ts, role, String(block, "text"));
                    break;
                case "toolCall" when role == "assistant":
                    entries.Add(new TranscriptEntry(ts, "tool", ToolSummary(String(block, "name"), Property(block, "arguments"))));
                    break;
            }
        }

        return null;
    }

    // Tool results arrive as their own step types (RUN_COMMAND, VIEW_FILE, ...), which grow with the client.
    private static readonly HashSet<string> AntigravitySkipped =
    [
        "RUN_COMMAND", "VIEW_FILE", "LIST_DIRECTORY", "GREP_SEARCH", "SEARCH_WEB", "CODE_ACTION", "READ_URL_CONTENT",
        "CONVERSATION_HISTORY", "CHECKPOINT", "SYSTEM_MESSAGE", "GENERIC",
    ];

    private static string? ReadAntigravity(JsonElement record, string ts, List<TranscriptEntry> entries)
    {
        var type = String(record, "type") ?? "";
        switch (type)
        {
            case "USER_INPUT":
                Add(entries, ts, "user", UserRequest(String(record, "content")));
                return null;
            case "PLANNER_RESPONSE":
                Add(entries, ts, "assistant", String(record, "content"));
                foreach (var call in Array(Property(record, "tool_calls")))
                    entries.Add(new TranscriptEntry(ts, "tool", ToolSummary(String(call, "name"), Property(call, "args"))));
                return null;
            default:
                return AntigravitySkipped.Contains(type) ? null : type;
        }
    }

    // The prompt sits in <USER_REQUEST>; metadata and settings blocks around it are not the user's words.
    private static string? UserRequest(string? content)
    {
        if (content is null)
            return null;
        var request = UserRequestTag().Match(content);
        return request.Success ? request.Groups[1].Value : MetadataTag().Replace(content, "");
    }

    private static readonly string[] SummaryKeys =
    [
        "command", "commandline", "cmd", "file_path", "filepath", "path", "absolutepath", "targetfile", "notebook_path",
        "pattern", "query", "url", "description", "prompt",
    ];

    private const int SummaryLength = 160;

    /// <summary>"name: argument", where the argument is the command, path or query the call is about, cut to one short line.</summary>
    public static string ToolSummary(string? name, JsonElement? input)
    {
        var head = string.IsNullOrWhiteSpace(name) ? "tool" : name.Trim();
        var line = Whitespace().Replace(Argument(input) ?? "", " ").Trim();
        if (line.Length > SummaryLength)
            line = line[..SummaryLength] + "…";
        return line.Length == 0 ? head : head + ": " + line;
    }

    private static string? Argument(JsonElement? input)
    {
        if (input is { ValueKind: JsonValueKind.String } text)
            return ParsedObject(text.GetString()!) is { } parsed ? Argument(parsed) : text.GetString();
        if (input is not { ValueKind: JsonValueKind.Object } fields)
            return null;
        var strings = fields.EnumerateObject().Where(field => field.Value.ValueKind == JsonValueKind.String).ToList();
        var preferred = SummaryKeys
            .SelectMany(key => strings.Where(field => string.Equals(field.Name, key, StringComparison.OrdinalIgnoreCase)))
            .FirstOrDefault();
        return (preferred.Value.ValueKind == JsonValueKind.String ? preferred : strings.FirstOrDefault()).Value is { ValueKind: JsonValueKind.String } value
            ? value.GetString()
            : null;
    }

    // Antigravity may pass a call's arguments as a JSON string.
    private static JsonElement? ParsedObject(string text)
    {
        if (!text.TrimStart().StartsWith('{'))
            return null;
        try
        {
            using var document = JsonDocument.Parse(text);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void Add(List<TranscriptEntry> entries, string ts, string role, string? text)
    {
        if (!string.IsNullOrWhiteSpace(text))
            entries.Add(new TranscriptEntry(ts, role, text.Trim()));
    }

    private static JsonElement? Property(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : null;

    private static string? String(JsonElement element, string name) =>
        Property(element, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    private static bool Bool(JsonElement element, string name) => Property(element, name) is { ValueKind: JsonValueKind.True };

    private static IEnumerable<JsonElement> Array(JsonElement? element) =>
        element is { ValueKind: JsonValueKind.Array } array ? array.EnumerateArray() : [];

    [GeneratedRegex(@"<USER_REQUEST>\s*([\s\S]*?)\s*</USER_REQUEST>")]
    private static partial Regex UserRequestTag();

    [GeneratedRegex(@"<(ADDITIONAL_METADATA|USER_SETTINGS_CHANGE)>[\s\S]*?</\1>")]
    private static partial Regex MetadataTag();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
