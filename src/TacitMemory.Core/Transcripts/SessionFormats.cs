using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace TacitMemory.Core.Transcripts;

/// <summary>One normalized transcript record: a user or assistant text, or a one-line tool summary (role "tool").</summary>
internal sealed record TranscriptEntry(string Ts, string Role, string Text);

/// <summary>
/// A session file found under a client's sessions directory. <see cref="Key"/> stays the same for the session when the
/// file it is read from changes, as when Antigravity starts writing its full transcript next to the short one.
/// </summary>
internal sealed record SessionFile(string Key, string Path, string Session);

/// <summary>
/// Reads the session files of Claude Code, omp and Antigravity into normalized entries. Thinking, tool output and images
/// are never read. A broken line or an unknown record type is skipped with a warning; the rest of the file still counts.
/// </summary>
internal static partial class SessionFormats
{
    public const string Claude = "claude";
    public const string Omp = "omp";
    public const string Antigravity = "antigravity";

    private const int SummaryLength = 160;

    public static IEnumerable<SessionFile> Discover(string format, string sessionsDir)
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
                    yield return new SessionFile(conversation, path, Path.GetFileName(conversation));
            }

            yield break;
        }

        foreach (var path in Directory.EnumerateFiles(sessionsDir, "*.jsonl", SearchOption.AllDirectories))
        {
            if (!IsSubagentLog(format, sessionsDir, path))
                yield return new SessionFile(path, path, Path.GetFileNameWithoutExtension(path));
        }
    }

    // Claude Code keeps subagent logs under <session>/subagents/; omp keeps them in a folder named after the session file.
    private static bool IsSubagentLog(string format, string sessionsDir, string path)
    {
        var parent = Path.GetDirectoryName(path)!;
        return format == Claude
            ? Path.GetRelativePath(sessionsDir, parent).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Contains("subagents")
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
            try
            {
                using var document = JsonDocument.Parse(line);
                var record = document.RootElement;
                if (record.ValueKind != JsonValueKind.Object)
                {
                    logger.LogWarning("Skipped line {Line} in {Source}: not a JSON object.", number, source);
                    continue;
                }

                var ts = Ts(record, format) ?? lastTs;
                lastTs = ts;
                var read = new List<TranscriptEntry>();
                var unknown = format switch
                {
                    Claude => ReadClaude(record, ts, read),
                    Omp => ReadOmp(record, ts, read),
                    _ => ReadAntigravity(record, ts, read),
                };
                entries.AddRange(read);
                if (unknown is not null && warned.Add(unknown))
                    logger.LogWarning("Skipped records of unknown type {Type} in {Source}, first at line {Line}.", unknown, source, number);
            }
            catch (Exception exception) when (exception is JsonException or InvalidOperationException)
            {
                // InvalidOperationException: a string with a lone surrogate, as a client's truncation can leave behind.
                logger.LogWarning("Skipped unreadable line {Line} in {Source}.", number, source);
            }
        }

        return entries;
    }

    public static string Iso(DateTimeOffset time) =>
        time.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    private static string? Ts(JsonElement record, string format) =>
        String(record, format == Antigravity ? "created_at" : "timestamp") is { } text && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, out var time)
            ? Iso(time)
            : null;

    private static readonly HashSet<string> ClaudeSkipped =
    [
        "summary", "system", "file-history-snapshot", "file-history-delta", "attachment", "progress", "queue-operation",
        "custom-title", "agent-name", "tag", "last-prompt", "ai-title", "mode", "permission-mode", "session-owner",
        "relocated", "derived-from", "cost-state", "data-flow-records", "artifact-autoreact-ledger",
        "api-request", "api-request-blob", "api-request-route", "api-request-shape", "atis-latch", "pr-link", "tools-used",
    ];

    // Returns the record type when it is unknown, so the caller can warn once per type.
    private static string? ReadClaude(JsonElement record, string ts, List<TranscriptEntry> entries)
    {
        var type = String(record, "type") ?? "";
        if (type is not ("user" or "assistant"))
            return ClaudeSkipped.Contains(type) ? null : type;
        // Sidechains are subagent turns; meta, compaction summaries and API errors are not what anyone said.
        if (Bool(record, "isSidechain") || Bool(record, "isMeta") || Bool(record, "isCompactSummary") || Bool(record, "isApiErrorMessage")
            || Property(record, "message") is not { } message || Property(message, "content") is not { } content)
            return null;

        if (content.ValueKind == JsonValueKind.String)
        {
            Add(entries, ts, type, type == "user" ? WithoutCommandOutput(content.GetString()) : content.GetString());
            return null;
        }

        foreach (var block in Array(content))
        {
            switch (String(block, "type"))
            {
                case "text":
                    Add(entries, ts, type, type == "user" ? WithoutCommandOutput(String(block, "text")) : String(block, "text"));
                    break;
                case "tool_use" when type == "assistant":
                    entries.Add(new TranscriptEntry(ts, "tool", ToolSummary(String(block, "name"), Property(block, "input"))));
                    break;
            }
        }

        return null;
    }

    // Output of "!" shell commands and local slash commands reaches the log as user text, and a slash command itself as
    // tags around its name and arguments: kept as the user typed it, "/name args".
    private static string? WithoutCommandOutput(string? text) =>
        text is null ? null : SlashCommandTag().Replace(CommandOutputTag().Replace(text, ""), match => (match.Groups[1].Value + " " + match.Groups[2].Value).Trim());

    private static readonly HashSet<string> OmpSkipped =
    [
        "session", "title", "title_change", "model_change", "model_usage", "thinking_level_change", "compaction",
        "branch_summary", "custom", "custom_message", "label", "session_exit", "session_info", "credential_pin",
        "ttsr_injection",
    ];

    private static string? ReadOmp(JsonElement record, string ts, List<TranscriptEntry> entries)
    {
        var type = String(record, "type") ?? "";
        if (type != "message")
            return OmpSkipped.Contains(type) ? null : type;
        if (Property(record, "message") is not { } message || Property(message, "content") is not { } content)
            return null;
        var role = String(message, "role");
        if (role is not ("user" or "assistant"))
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

    // Tool results are steps of their own (RUN_COMMAND, VIEW_FILE, ...) whose types grow with the client; they come from
    // SYSTEM, except GENERIC tool output steps which carry source MODEL. Only unknown user or model steps warrant a warning.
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
            case "GENERIC":
                return null;
            default:
                return String(record, "source") == "SYSTEM" ? null : type;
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
        "pattern", "query", "url", "toolname", "title", "description", "prompt",
    ];

    /// <summary>"name: argument" on one line, where the argument is the command, path or query the call is about.</summary>
    public static string ToolSummary(string? name, JsonElement? input)
    {
        var head = string.IsNullOrWhiteSpace(name) ? "tool" : name.Trim();
        var line = Whitespace().Replace(Argument(input) ?? "", " ").Trim();
        return line.Length == 0 ? head : head + ": " + line;
    }

    /// <summary>Cuts a tool summary to its short form; run after redaction, so a cut never leaves a key fragment unmasked.</summary>
    public static string Shorten(string summary) => summary.Length <= SummaryLength ? summary : summary[..SummaryLength] + "…";

    private static string? Argument(JsonElement? input)
    {
        if (input is { ValueKind: JsonValueKind.String } text && text.GetString() is { } value)
            return ParsedObject(value) is { } parsed ? Argument(parsed) : value;
        if (input is not { ValueKind: JsonValueKind.Object } fields)
            return null;
        var strings = fields.EnumerateObject()
            .Where(field => field.Value.ValueKind == JsonValueKind.String)
            .Select(field => (field.Name, Value: field.Value.GetString()!))
            .ToList();
        foreach (var key in SummaryKeys)
            foreach (var (fieldName, fieldValue) in strings)
                if (string.Equals(fieldName, key, StringComparison.OrdinalIgnoreCase))
                    return fieldValue;
        // Otherwise the first single-line argument: a multi-line one is file content, not what the call is about.
        return strings.Select(field => field.Value).FirstOrDefault(field => !field.Contains('\n'));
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

    [GeneratedRegex(@"<(bash-stdout|bash-stderr|local-command-stdout|local-command-stderr)>[\s\S]*?</\1>")]
    private static partial Regex CommandOutputTag();

    [GeneratedRegex(@"<command-name>([^<]*)</command-name>\s*<command-message>[^<]*</command-message>\s*(?:<command-args>([\s\S]*?)</command-args>)?")]
    private static partial Regex SlashCommandTag();

    [GeneratedRegex(@"<USER_REQUEST>\s*([\s\S]*?)\s*</USER_REQUEST>")]
    private static partial Regex UserRequestTag();

    [GeneratedRegex(@"<(ADDITIONAL_METADATA|USER_SETTINGS_CHANGE)>[\s\S]*?</\1>")]
    private static partial Regex MetadataTag();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
