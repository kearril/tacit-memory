using Microsoft.Extensions.Logging;
using TacitMemory.Core.Transcripts;

namespace TacitMemory.Core.Tests;

public sealed class TranscriptCaptureTests : IDisposable
{
    private const string Hash = "9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08";
    private const string ApiKey = "sk-proj-abcdefghijklmnop1234567890";
    private const string Bearer = "eyAbcdefghijklmnopqrstu.vwxyz0123456789";

    private readonly TestHome _home = new();
    private readonly CapturingLoggerFactory _logs = new();
    private readonly FixedTime _clock = new(new DateTimeOffset(2026, 11, 2, 10, 0, 0, TimeSpan.Zero));

    public TranscriptCaptureTests()
    {
        Directory.CreateDirectory(Raw);
        TestHome.Git(Raw, "init", "-q", "-b", "main");
    }

    public void Dispose() => _home.Dispose();

    private string Raw => _home.PathFor("raw");
    private string Sessions(string client) => _home.PathFor("sessions-" + client);

    private TranscriptCollector Collector() =>
        new(Raw, _home.PathFor("state"), "workstation", TimeSpan.FromMinutes(5), _clock, _logs.CreateLogger("capture"));

    private Task<TranscriptScan> ScanAsync(bool dryRun = false, bool force = false, params TranscriptSource[] sources) =>
        Collector().ScanAsync(sources.Length > 0 ? sources : [Claude], dryRun, CancellationToken.None, force);

    private TranscriptSource Claude => new("claude", SessionFormats.Claude, Sessions("claude"));
    private TranscriptSource Omp => new("omp", SessionFormats.Omp, Sessions("omp"));
    private TranscriptSource Agy => new("agy", SessionFormats.Antigravity, Sessions("agy"));

    private string WriteSession(string root, string relative, params string[] lines)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Join('\n', lines) + "\n");
        File.SetLastWriteTimeUtc(path, _clock.GetUtcNow().UtcDateTime.AddMinutes(-10));
        return path;
    }

    private string Captured(string relative) => File.ReadAllText(Path.Combine(Raw, relative));

    private int Commits() => TestHome.Git(Raw, "rev-list", "--all", "--count") is var count && int.TryParse(count.Trim(), out var n) ? n : 0;

    private string[] RawFiles() =>
        Directory.EnumerateFiles(Raw, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(Raw, path).Replace('\\', '/'))
            .Where(path => !path.StartsWith(".git/", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToArray();

    private static string ClaudeLine(string type, string content, string ts = "2026-10-30T09:00:00Z") =>
        $$$"""{"type":"{{{type}}}","timestamp":"{{{ts}}}","message":{"role":"{{{type}}}","content":{{{content}}}}}""";

    private string[] ClaudeSession(string ts = "2026-10-30T09:00:00Z") =>
    [
        """{"type":"file-history-snapshot","snapshot":{}}""",
        ClaudeLine("user", $"\"Why does the build fail? Commit {Hash} broke it.\"", ts),
        ClaudeLine("assistant", $$$"""[{"type":"thinking","thinking":"secret plan"},{"type":"text","text":"Let me check with Authorization: Bearer {{{Bearer}}}"},{"type":"tool_use","id":"t1","name":"Bash","input":{"command":"OPENAI_KEY={{{ApiKey}}} make\n  build"}}]""", ts),
        ClaudeLine("user", """[{"type":"tool_result","tool_use_id":"t1","content":"diff --git a/x b/x\n+++ huge stdout"}]""", ts),
        "{not json",
        """{"type":"brand-new-event","timestamp":"2026-10-30T09:01:00Z","message":{"content":"unrecognized turn"}}""",
        ClaudeLine("assistant", """[{"type":"text","text":"Fixed."}]""", ts),
    ];

    [Fact]
    public async Task Claude_session_keeps_dialog_and_tool_summaries_and_masks_credentials()
    {
        WriteSession(Sessions("claude"), "my-app/0f3c2a.jsonl", ClaudeSession());
        WriteSession(Sessions("claude"), "my-app/0f3c2a/subagents/agent-1.jsonl", ClaudeSession());
        WriteSession(Sessions("claude"), "my-app/empty.jsonl", """{"type":"summary","summary":"x"}""", ClaudeLine("user", "\"meta\"").Replace("\"type\":\"user\"", "\"type\":\"user\",\"isMeta\":true"));

        var scan = await ScanAsync();

        Assert.Equal(new TranscriptScan(1, 0, 0, 2), scan);
        Assert.Equal(["workstation/claude/2026-10/0f3c2a.jsonl"], RawFiles());
        Assert.Equal(
            $$"""
            {"ts":"2026-10-30T09:00:00.000Z","role":"user","text":"Why does the build fail? Commit {{Hash}} broke it."}
            {"ts":"2026-10-30T09:00:00.000Z","role":"assistant","text":"Let me check with Authorization: Bearer [REDACTED]"}
            {"ts":"2026-10-30T09:00:00.000Z","role":"tool","summary":"Bash: OPENAI_KEY=[REDACTED] make build"}
            {"ts":"2026-10-30T09:00:00.000Z","role":"assistant","text":"Fixed."}

            """.ReplaceLineEndings("\n"),
            Captured("workstation/claude/2026-10/0f3c2a.jsonl"));
        Assert.Equal(1, Commits());
        Assert.Contains(_logs.Entries, entry => entry.Level == LogLevel.Warning && entry.Message.Contains("unreadable line 5", StringComparison.Ordinal));
        Assert.Contains(_logs.Entries, entry => entry.Level == LogLevel.Warning && entry.Message.Contains("brand-new-event", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Claude_session_silently_skips_known_metadata_records()
    {
        WriteSession(Sessions("claude"), "my-app/meta-only.jsonl",
            """{"type":"mode","mode":"default"}""",
            """{"type":"permission-mode","permissionMode":"default"}""",
            """{"type":"session-owner","sessionId":"s1"}""",
            """{"type":"data-flow-records","records":[]}""",
            """{"type":"cost-state","totalCostUSD":0}""",
            """{"type":"api-request","id":"r1"}""",
            """{"type":"api-request-blob","hash":"h1","message":{"role":"user","content":"cached request body"}}""",
            """{"type":"api-request-shape","shapeHash":"s1"}""",
            """{"type":"relocated","relocatedCwd":"/tmp/my-app"}""",
            """{"type":"file-history-delta","trackingPath":"a.txt"}""",
            """{"type":"derived-from","sessions":[]}""",
            """{"type":"artifact-autoreact-ledger","artifacts":[]}""",
            """{"type":"dev-mods","mods":[]}""",
            """{"type":"artifact-comment-monitor","active":false}""",
            """{"type":"frame-link","url":"https://example.com"}""",
            ClaudeLine("user", "\"Can you inspect the deployment config for this service?\""),
            ClaudeLine("assistant", "\"Sure, checking the deployment config now.\""));

        var scan = await ScanAsync();

        Assert.Equal(new TranscriptScan(1, 0, 0, 0), scan);
        Assert.DoesNotContain(_logs.Entries, entry => entry.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task Omp_session_reads_text_and_tool_calls_but_not_thinking_or_results()
    {
        WriteSession(Sessions("omp"), "--home-dev-my-app--/2026-10-30T09-00-00_1f9d2a6b9c0d1234.jsonl",
            """{"type":"session","version":3,"id":"1f9d2a6b9c0d1234","timestamp":"2026-10-30T09:00:00Z"}""",
            """{"type":"credential_pin","timestamp":"2026-10-30T09:00:00Z"}""",
            """{"type":"model_usage","timestamp":"2026-10-30T09:00:00Z"}""",
            """{"type":"title_change","timestamp":"2026-10-30T09:00:00Z"}""",
            """{"type":"ttsr_injection","timestamp":"2026-10-30T09:00:00Z"}""",
            """{"type":"message","id":"a","timestamp":"2026-10-30T09:00:01Z","message":{"role":"user","content":[{"type":"text","text":"Restart the service"}]}}""",
            """{"type":"message","id":"b","timestamp":"2026-10-30T09:00:02Z","message":{"role":"assistant","content":[{"type":"thinking","thinking":"hmm"},{"type":"toolCall","id":"c","name":"bash","arguments":{"command":"systemctl restart my-app"}},{"type":"toolCall","id":"e","name":"eval","arguments":{"language":"python","title":"Verify port"}},{"type":"text","text":"Restarted."}]}}""",
            """{"type":"message","id":"d","timestamp":"2026-10-30T09:00:03Z","message":{"role":"toolResult","content":[{"type":"text","text":"● my-app.service active"}]}}""");
        WriteSession(Sessions("omp"), "--home-dev-my-app--/2026-10-30T09-00-00_1f9d2a6b9c0d1234/task.jsonl",
            """{"type":"message","id":"a","timestamp":"2026-10-30T09:00:01Z","message":{"role":"user","content":"subagent"}}""");

        await ScanAsync(sources: Omp);

        Assert.Equal(["workstation/omp/2026-10/2026-10-30T09-00-00_1f9d2a6b9c0d1234.jsonl"], RawFiles());
        Assert.Equal(
            """
            {"ts":"2026-10-30T09:00:01.000Z","role":"user","text":"Restart the service"}
            {"ts":"2026-10-30T09:00:02.000Z","role":"tool","summary":"bash: systemctl restart my-app"}
            {"ts":"2026-10-30T09:00:02.000Z","role":"tool","summary":"eval: Verify port"}
            {"ts":"2026-10-30T09:00:02.000Z","role":"assistant","text":"Restarted."}

            """.ReplaceLineEndings("\n"),
            Captured(RawFiles()[0]));
        Assert.DoesNotContain(_logs.Entries, entry => entry.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task Antigravity_session_is_named_by_conversation_and_prefers_the_full_transcript()
    {
        const string conversation = "6a1f0c3e-2b4d-4e8f-9a7b-1c2d3e4f5a6b";
        string[] lines =
        [
            """{"step_index":0,"source":"USER_EXPLICIT","type":"USER_INPUT","status":"DONE","created_at":"2026-10-30T09:00:00Z","content":"<USER_REQUEST>\nSubset the font\n</USER_REQUEST>\n<ADDITIONAL_METADATA>cursor at line 4</ADDITIONAL_METADATA>"}""",
            """{"step_index":1,"source":"MODEL","type":"PLANNER_RESPONSE","status":"DONE","created_at":"2026-10-30T09:00:05Z","thinking":"plan","content":"Running pyftsubset.","tool_calls":[{"name":"run_command","args":{"CommandLine":"pyftsubset font.ttf --text-file=chars.txt","Cwd":"/tmp"}},{"name":"call_mcp_tool","args":{"ServerName":"docs","ToolName":"search_docs"}}]}""",
            """{"step_index":2,"source":"SYSTEM","type":"RUN_COMMAND","status":"DONE","created_at":"2026-10-30T09:00:09Z","content":"Saved font.subset.ttf"}""",
            """{"step_index":3,"source":"MODEL","type":"GENERIC","status":"DONE","created_at":"2026-10-30T09:00:10Z","content":"tool output"}""",
        ];
        WriteSession(Sessions("agy"), $"{conversation}/.system_generated/logs/transcript.jsonl", "{\"type\":\"USER_INPUT\",\"content\":\"cut short\"}");
        WriteSession(Sessions("agy"), $"{conversation}/.system_generated/logs/transcript_full.jsonl", lines);

        await ScanAsync(sources: Agy);

        Assert.Equal([$"workstation/agy/2026-10/{conversation}.jsonl"], RawFiles());
        Assert.Equal(
            """
            {"ts":"2026-10-30T09:00:00.000Z","role":"user","text":"Subset the font"}
            {"ts":"2026-10-30T09:00:05.000Z","role":"assistant","text":"Running pyftsubset."}
            {"ts":"2026-10-30T09:00:05.000Z","role":"tool","summary":"run_command: pyftsubset font.ttf --text-file=chars.txt"}
            {"ts":"2026-10-30T09:00:05.000Z","role":"tool","summary":"call_mcp_tool: search_docs"}

            """.ReplaceLineEndings("\n"),
            Captured(RawFiles()[0]));
        Assert.DoesNotContain(_logs.Entries, entry => entry.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task Antigravity_subagent_session_without_user_input_is_skipped()
    {
        const string subagent = "b2c3d4e5-1111-4222-8333-444455556666";
        WriteSession(Sessions("agy"), $"{subagent}/.system_generated/logs/transcript_full.jsonl",
            """{"step_index":0,"source":"SYSTEM","type":"SYSTEM_MESSAGE","status":"DONE","created_at":"2026-10-30T09:00:00Z","content":"Subagent prompt"}""",
            """{"step_index":1,"source":"MODEL","type":"PLANNER_RESPONSE","status":"DONE","created_at":"2026-10-30T09:00:05Z","content":"Subagent findings."}""");

        Assert.Equal(new TranscriptScan(0, 0, 0, 0), await ScanAsync(sources: Agy));
        Assert.Empty(RawFiles());
        Assert.Equal(0, Commits());
    }

    [Fact]
    public async Task Second_scan_of_unchanged_sessions_writes_and_commits_nothing()
    {
        var path = WriteSession(Sessions("claude"), "my-app/0f3c2a.jsonl", ClaudeSession());
        await ScanAsync();
        var commits = Commits();

        Assert.Equal(new TranscriptScan(0, 0, 0, 0), await ScanAsync());
        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddSeconds(-30));
        Assert.Equal(new TranscriptScan(0, 0, 0, 0), await ScanAsync());
        Assert.Equal(commits, Commits());
    }

    [Fact]
    public async Task Session_resumed_next_month_updates_the_file_of_its_first_month()
    {
        var path = WriteSession(Sessions("claude"), "my-app/0f3c2a.jsonl", ClaudeSession());
        await ScanAsync();

        File.AppendAllText(path, ClaudeLine("user", "\"Back again in November\"", "2026-11-01T08:00:00Z") + "\n");
        File.SetLastWriteTimeUtc(path, _clock.GetUtcNow().UtcDateTime.AddMinutes(-6));

        Assert.Equal(new TranscriptScan(0, 1, 0, 2), await ScanAsync());
        Assert.Equal(["workstation/claude/2026-10/0f3c2a.jsonl"], RawFiles());
        Assert.EndsWith("""{"ts":"2026-11-01T08:00:00.000Z","role":"user","text":"Back again in November"}""" + "\n", Captured(RawFiles()[0]), StringComparison.Ordinal);
        Assert.Equal(2, Commits());
    }

    [Fact]
    public async Task Session_changed_within_the_idle_window_waits_for_a_later_scan()
    {
        var path = WriteSession(Sessions("claude"), "my-app/0f3c2a.jsonl", ClaudeSession());
        File.SetLastWriteTimeUtc(path, _clock.GetUtcNow().UtcDateTime.AddMinutes(-1));

        Assert.Equal(new TranscriptScan(0, 0, 1, 0), await ScanAsync());
        Assert.Empty(RawFiles());

        _clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(new TranscriptScan(1, 0, 0, 2), await ScanAsync());
    }

    [Fact]
    public async Task Dry_run_counts_without_touching_raw_or_its_history()
    {
        WriteSession(Sessions("claude"), "my-app/0f3c2a.jsonl", ClaudeSession());
        WriteSession(Sessions("omp"), "proj/s1.jsonl",
            """{"type":"message","timestamp":"2026-10-30T09:00:01Z","message":{"role":"user","content":"Check auth failure with token=abcd1234efgh in config"}}""",
            """{"type":"message","timestamp":"2026-10-30T09:00:02Z","message":{"role":"assistant","content":"The token looks expired, please rotate it."}}""");

        var scan = await ScanAsync(dryRun: true, sources: [Claude, Omp]);
        Assert.Equal(new TranscriptScan(2, 0, 0, 3), scan);
        Assert.Empty(RawFiles());
        Assert.Equal(0, Commits());
        Assert.False(File.Exists(Path.Combine(_home.PathFor("state"), "transcripts.json")));
        Assert.Equal(scan, await ScanAsync(dryRun: true, sources: [Claude, Omp]));
    }

    [Fact]
    public async Task Capture_under_autocrlf_writes_lf_without_bom_and_stays_idempotent()
    {
        TestHome.Git(Raw, "config", "core.autocrlf", "true");
        WriteSession(Sessions("claude"), "my-app/0f3c2a.jsonl", ClaudeSession().Select(line => line + "\r").ToArray());

        await ScanAsync();
        var bytes = File.ReadAllBytes(Path.Combine(Raw, RawFiles()[0]));
        var committed = TestHome.Git(Raw, "show", "HEAD:" + RawFiles()[0]);

        Assert.DoesNotContain((byte)'\r', bytes);
        Assert.NotEqual(0xEF, bytes[0]);
        Assert.DoesNotContain('\r', committed);
        Assert.Equal(new TranscriptScan(0, 0, 0, 0), await ScanAsync());
    }

    [Fact]
    public async Task Same_session_name_in_two_project_folders_gets_two_files()
    {
        WriteSession(Sessions("claude"), "app-a/0f3c2a.jsonl", ClaudeSession());
        WriteSession(Sessions("claude"), "app-b/0f3c2a.jsonl", ClaudeSession());

        await ScanAsync();

        var files = RawFiles();
        Assert.Equal(2, files.Length);
        Assert.Contains("workstation/claude/2026-10/0f3c2a.jsonl", files);
        Assert.Matches(@"^workstation/claude/2026-10/0f3c2a-[0-9a-f]{8}\.jsonl$", files.Single(file => file != "workstation/claude/2026-10/0f3c2a.jsonl"));
    }

    [Fact]
    public async Task Unreadable_line_skips_only_that_line()
    {
        WriteSession(Sessions("claude"), "my-app/0f3c2a.jsonl",
            ClaudeLine("user", "\"broken \\ud83d text\""),
            ClaudeLine("user", "\"Still here and asking about the failing unit test\""),
            ClaudeLine("assistant", "\"Investigating the unit test failure now.\""));

        Assert.Equal(new TranscriptScan(1, 0, 0, 0), await ScanAsync());
        Assert.Contains("Still here", Captured(RawFiles()[0]), StringComparison.Ordinal);
        Assert.Contains(_logs.Entries, entry => entry.Message.Contains("unreadable line 1", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Command_output_in_user_text_is_not_kept()
    {
        WriteSession(Sessions("claude"), "my-app/0f3c2a.jsonl",
            ClaudeLine("user", "\"<bash-input>ls</bash-input>\""),
            ClaudeLine("user", "\"<bash-stdout>secret.txt\\nnotes.md</bash-stdout><bash-stderr></bash-stderr>\""),
            ClaudeLine("user", "\"Summarize\"").Replace("\"type\":\"user\"", "\"type\":\"user\",\"isCompactSummary\":true"),
            ClaudeLine("assistant", "\"Listed the project workspace files for you.\""));

        await ScanAsync();

        Assert.Equal(
            """
            {"ts":"2026-10-30T09:00:00.000Z","role":"user","text":"<bash-input>ls</bash-input>"}
            {"ts":"2026-10-30T09:00:00.000Z","role":"assistant","text":"Listed the project workspace files for you."}

            """.ReplaceLineEndings("\n"),
            Captured(RawFiles()[0]));
    }

    [Fact]
    public async Task Slash_commands_read_as_typed_and_a_session_of_local_commands_alone_is_skipped()
    {
        const string command = "\"<command-name>/kit-ship</command-name>\\n  <command-message>kit-ship</command-message>\\n  <command-args>spec.md</command-args>\"";
        WriteSession(Sessions("claude"), "my-app/0f3c2a.jsonl", ClaudeLine("user", command), ClaudeLine("assistant", "\"Starting implementation of spec.md on a new branch.\""));
        WriteSession(Sessions("claude"), "my-app/config-only.jsonl",
            ClaudeLine("user", "\"<command-name>/config</command-name>\\n  <command-message>config</command-message>\\n  <command-args></command-args>\""),
            ClaudeLine("user", "\"<local-command-stdout>Set theme to dark</local-command-stdout>\""));

        await ScanAsync();

        Assert.Equal(["workstation/claude/2026-10/0f3c2a.jsonl"], RawFiles());
        Assert.StartsWith("""{"ts":"2026-10-30T09:00:00.000Z","role":"user","text":"/kit-ship spec.md"}""", Captured(RawFiles()[0]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Antigravity_session_stays_one_file_when_the_full_transcript_appears_later()
    {
        const string conversation = "6a1f0c3e-2b4d-4e8f-9a7b-1c2d3e4f5a6b";
        const string user = """{"type":"USER_INPUT","source":"USER_EXPLICIT","created_at":"2026-10-30T09:00:00Z","content":"<USER_REQUEST>Subset the web font files for faster loading</USER_REQUEST>"}""";
        const string reply1 = """{"type":"PLANNER_RESPONSE","source":"MODEL","created_at":"2026-10-30T09:00:02Z","content":"Starting font subsetting now."}""";
        WriteSession(Sessions("agy"), $"{conversation}/.system_generated/logs/transcript.jsonl", user, reply1);
        await ScanAsync(sources: Agy);

        WriteSession(Sessions("agy"), $"{conversation}/.system_generated/logs/transcript_full.jsonl", user, reply1,
            """{"type":"PLANNER_RESPONSE","source":"MODEL","created_at":"2026-10-30T09:00:05Z","content":"Done."}""");

        Assert.Equal(new TranscriptScan(0, 1, 0, 0), await ScanAsync(sources: Agy));
        Assert.Equal([$"workstation/agy/2026-10/{conversation}.jsonl"], RawFiles());
    }

    [Fact]
    public async Task Failed_commit_is_retried_by_the_next_scan()
    {
        WriteSession(Sessions("claude"), "my-app/0f3c2a.jsonl", ClaudeSession());
        var lockFile = Path.Combine(Raw, ".git", "index.lock");
        File.WriteAllText(lockFile, "");

        await Assert.ThrowsAsync<TacitException>(() => ScanAsync());
        File.Delete(lockFile);

        Assert.Equal(new TranscriptScan(0, 0, 0, 0), await ScanAsync());
        Assert.Equal(1, Commits());
        Assert.Equal("", TestHome.Git(Raw, "status", "--porcelain"));
    }

    [Fact]
    public async Task Capture_commits_only_its_own_folder()
    {
        File.WriteAllText(Path.Combine(Raw, "notes.md"), "mine\n");
        TestHome.Git(Raw, "add", "notes.md");
        WriteSession(Sessions("claude"), "my-app/0f3c2a.jsonl", ClaudeSession());

        await ScanAsync();

        Assert.Equal("workstation/claude/2026-10/0f3c2a.jsonl", TestHome.Git(Raw, "show", "--name-only", "--format=", "HEAD").Trim());
        Assert.Equal("A  notes.md", TestHome.Git(Raw, "status", "--porcelain").Trim());
    }

    [Fact]
    public async Task Session_file_with_a_bom_keeps_its_first_line()
    {
        var path = Path.Combine(Sessions("claude"), "my-app", "0f3c2a.jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path,
            ClaudeLine("user", "\"First message with enough content to pass filtering\"") + "\n"
            + ClaudeLine("assistant", "\"Acknowledged and ready to help.\"") + "\n",
            new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        File.SetLastWriteTimeUtc(path, _clock.GetUtcNow().UtcDateTime.AddMinutes(-10));

        await ScanAsync();

        Assert.Contains("First message", Captured(RawFiles()[0]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unreadable_state_reads_every_session_again_without_new_commits()
    {
        WriteSession(Sessions("claude"), "my-app/0f3c2a.jsonl", ClaudeSession());
        await ScanAsync();
        File.WriteAllText(Path.Combine(_home.PathFor("state"), "transcripts.json"), "{ not json");

        Assert.Equal(new TranscriptScan(0, 0, 0, 0), await ScanAsync());
        Assert.Equal(1, Commits());
    }

    [Fact]
    public async Task Raw_file_deleted_by_the_user_is_not_written_back_while_its_session_is_unchanged()
    {
        WriteSession(Sessions("claude"), "my-app/0f3c2a.jsonl", ClaudeSession());
        await ScanAsync();
        File.Delete(Path.Combine(Raw, RawFiles()[0]));

        Assert.Equal(new TranscriptScan(0, 0, 0, 0), await ScanAsync());
        Assert.Empty(RawFiles());
    }

    [Theory]
    [InlineData("Authorization: Basic dXNlcjpwYXNzd29yZA==", "Authorization: Basic [REDACTED]")]
    [InlineData("key ghp_abcdefghijklmnopqrstuvwxyz0123456789", "key [REDACTED]")]
    [InlineData("github_pat_11ABCDEFG0123456789_abcdefghijklmnop", "[REDACTED]")]
    [InlineData("AIzaSyA-abcdefghijklmnopqrstuvwxyz012345", "[REDACTED]")]
    [InlineData("aws AKIAIOSFODNN7EXAMPLE", "aws [REDACTED]")]
    [InlineData("xoxb-1234567890-abcdefghij", "[REDACTED]")]
    [InlineData("glpat-abcdefghij0123456789", "[REDACTED]")]
    [InlineData("git clone https://deploy:s3cr3t@git.example.com/repo.git", "git clone https://[REDACTED]@git.example.com/repo.git")]
    [InlineData("jwt eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dozjgNryP4J3jVmNHl0w5N_XgL0n3I9PlFUP0THsR8U", "jwt [REDACTED]")]
    [InlineData("DB_PASSWORD=hunter2!", "DB_PASSWORD=[REDACTED]")]
    [InlineData("\"api_key\": \"abc123def456\"", "\"api_key\": \"[REDACTED]\"")]
    [InlineData("DB_PASSWORD=supersecret", "DB_PASSWORD=[REDACTED]")]
    [InlineData("password: letmein", "password: [REDACTED]")]
    [InlineData("password=my.secret.pass", "password=[REDACTED]")]
    [InlineData("PASSWORD=Pa(ss)w0rd!", "PASSWORD=[REDACTED]")]
    [InlineData("connect(password=abc123)", "connect(password=[REDACTED])")]
    [InlineData("secret_key = 'abcd1234'", "secret_key = '[REDACTED]'")]
    [InlineData("Authorization: Basic dXNlcjpwYXNz", "Authorization: Basic [REDACTED]")]
    [InlineData("authorization: bearer abcdefabcdefabcdefabcdef", "authorization: bearer [REDACTED]")]
    [InlineData("curl -H \"Authorization: Bearer abcdefghijklmnopqrstuvwxyzabcdef\"", "curl -H \"Authorization: Bearer [REDACTED]\"")]
    [InlineData("export AWS_SECRET_ACCESS_KEY=wJalrXUtnFEMIK7MDENGbPxRfiCYEXAMPLEKEY", "export AWS_SECRET_ACCESS_KEY=[REDACTED]")]
    [InlineData("curl -H 'x-api-key: 0a1b2c3d4e5f'", "curl -H 'x-api-key: [REDACTED]'")]
    [InlineData("stripe sk_live_abcdefghijklmnop1234", "stripe [REDACTED]")]
    [InlineData("postgres://app:p@ssw0rd@db.example.com/app", "postgres://[REDACTED]@db.example.com/app")]
    [InlineData("-----BEGIN OPENSSH PRIVATE KEY-----\nb3BlbnNzaC1rZXk\n-----END OPENSSH PRIVATE KEY-----", "[REDACTED]")]
    public void Credentials_are_masked(string text, string expected)
    {
        var count = 0;

        Assert.Equal(expected, Redaction.Apply(text, ref count));
        Assert.Equal(1, count);
    }

    [Theory]
    [InlineData("commit 9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08")]
    [InlineData("max_tokens=4096 and token_count: 12")]
    [InlineData("C:/Users/dev/src/my-app/node_modules/.pnpm/some-very-long-package-name@1.2.3/dist/index.js")]
    [InlineData("the password is weak, rotate the secret soon")]
    [InlineData("This is a basic implementation with a basic understanding of Git")]
    [InlineData("Use Bearer authentication for the API")]
    [InlineData("login(password: string, token: string) {}")]
    [InlineData("def f(token=None, secret=None):")]
    [InlineData("apiKey: process.env.API_KEY")]
    [InlineData("npm i @acme/ui-sk-components-library-v2")]
    [InlineData("token_count: 12345, token_limit=8192, TOKEN_EXPIRY_SECONDS=3600")]
    [InlineData("password_min_length: 1234 and secret_version: v1234 and api_key_id = 20241101")]
    public void Ordinary_text_is_left_alone(string text)
    {
        var count = 0;

        Assert.Equal(text, Redaction.Apply(text, ref count));
        Assert.Equal(0, count);
    }

    [Fact]
    public void Long_delimited_strings_do_not_trigger_quadratic_backtracking()
    {
        var hyphens = string.Concat(Enumerable.Repeat("a-", 8000));
        var underscores = string.Concat(Enumerable.Repeat("a_", 8000));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var count = 0;

        Assert.Equal(hyphens, Redaction.Apply(hyphens, ref count));
        Assert.Empty(Decisions.CredentialCheck.Find([new Decisions.WrittenText("body", underscores)]));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"Took {watch.Elapsed.TotalMilliseconds:F0} ms");
    }

    [Fact]
    public async Task Sessions_dir_casing_change_does_not_duplicate_on_case_insensitive_fs()
    {
        if (OperatingSystem.IsLinux())
            return;
        WriteSession(Sessions("claude"), "my-app/0f3c2a.jsonl", ClaudeSession());
        await ScanAsync();

        var upperDir = Path.Combine(Path.GetDirectoryName(Sessions("claude"))!, Path.GetFileName(Sessions("claude")).ToUpperInvariant());
        var rescan = await ScanAsync(sources: new TranscriptSource("claude", SessionFormats.Claude, upperDir));

        Assert.Equal(new TranscriptScan(0, 0, 0, 0), rescan);
        Assert.Equal(["workstation/claude/2026-10/0f3c2a.jsonl"], RawFiles());
    }

    [Fact]
    public async Task Native_tool_intents_win_over_raw_commands_and_preserve_short_paths()
    {
        var longIntent = "Reviewing the full configuration migration strategy across every service module so nothing breaks during the final release rollout";
        WriteSession(Sessions("omp"), "proj/intents.jsonl",
            """{"type":"message","timestamp":"2026-10-30T09:00:00Z","message":{"role":"user","content":"Check the design doc and update the settings file"}}""",
            $$$"""{"type":"message","timestamp":"2026-10-30T09:00:02Z","message":{"role":"assistant","content":[{"type":"toolCall","id":"1","name":"read","intent":"Reading UI design doc","arguments":{"path":"C:\\Users\\dev\\repo\\docs\\design.md"}},{"type":"toolCall","id":"2","name":"write","intent":"Updating design.md header","arguments":{"path":"docs/design.md"}},{"type":"toolCall","id":"3","name":"edit","intent":"{{{longIntent}}}","arguments":{"path":"src/Core/SettingsLoader.cs"}},{"type":"text","text":"All checked."}]}}""");

        WriteSession(Sessions("claude"), "proj/claude-desc.jsonl",
            ClaudeLine("user", "\"Inspect git history and read the config loader\""),
            ClaudeLine("assistant", """[{"type":"tool_use","id":"1","name":"Bash","input":{"command":"git log --stat -n 50","description":"Check recent commits"}},{"type":"tool_use","id":"2","name":"Read","input":{"file_path":"/workspace/src/Core/ConfigFile.cs","description":"Inspect config schema"}},{"type":"text","text":"Done checking."}]"""));

        const string conv = "11111111-2222-3333-4444-555555555555";
        WriteSession(Sessions("agy"), $"{conv}/.system_generated/logs/transcript_full.jsonl",
            """{"type":"USER_INPUT","source":"USER_EXPLICIT","created_at":"2026-10-30T09:00:00Z","content":"<USER_REQUEST>Run the unit tests across the project</USER_REQUEST>"}""",
            """{"type":"PLANNER_RESPONSE","source":"MODEL","created_at":"2026-10-30T09:00:05Z","content":"Running now.","tool_calls":[{"name":"run_command","args":"{\"CommandLine\":\"dotnet test TacitMemory.slnx\",\"toolSummary\":\"\\\"Run unit test suite\\\"\"}"}]}""");

        await ScanAsync(sources: [Omp, Claude, Agy]);

        var omp = Captured("workstation/omp/2026-10/intents.jsonl");
        Assert.Contains("\"summary\":\"read: Reading UI design doc (docs/design.md)\"", omp, StringComparison.Ordinal);
        Assert.Contains("\"summary\":\"write: Updating design.md header\"", omp, StringComparison.Ordinal);
        Assert.DoesNotContain("(docs/design.md)\"\n{\"ts\":\"2026-10-30T09:00:02.000Z\",\"role\":\"tool\",\"summary\":\"write", omp, StringComparison.Ordinal);
        Assert.Contains("… (Core/SettingsLoader.cs)\"", omp, StringComparison.Ordinal);

        var claude = Captured("workstation/claude/2026-10/claude-desc.jsonl");
        Assert.Contains("\"summary\":\"Bash: Check recent commits\"", claude, StringComparison.Ordinal);
        Assert.Contains("\"summary\":\"Read: Inspect config schema (Core/ConfigFile.cs)\"", claude, StringComparison.Ordinal);

        var agy = Captured($"workstation/agy/2026-10/{conv}.jsonl");
        Assert.Contains("\"summary\":\"run_command: Run unit test suite\"", agy, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unknown_record_sentinels_stay_quiet_on_telemetry_and_warn_on_message_like_or_large_zero_extract()
    {
        // New telemetry types on OMP and Claude produce zero warnings in normal sessions.
        WriteSession(Sessions("omp"), "proj/telemetry.jsonl",
            """{"type":"session","cwd":"/tmp/my-app","timestamp":"2026-10-30T09:00:00Z"}""",
            """{"type":"service_tier_change","tier":"pro"}""",
            """{"type":"call","id":"1"}""",
            """{"type":"change","path":"a.cs"}""",
            """{"type":"commit","sha":"abc"}""",
            """{"type":"message","timestamp":"2026-10-30T09:00:01Z","message":{"role":"user","content":"Check whether the proxy splits DNS traffic properly"}}""",
            """{"type":"message","timestamp":"2026-10-30T09:00:02Z","message":{"role":"assistant","content":"Verified the DNS split rules look right."}}""");

        // Tiny open-and-close header session (< 10 lines) produces zero warnings.
        WriteSession(Sessions("omp"), "proj/empty-open.jsonl",
            """{"type":"session","timestamp":"2026-10-30T09:00:00Z"}""",
            """{"type":"model_change","model":"x"}""",
            """{"type":"session_exit","code":0}""");

        // Large file (>= 10 JSON lines) with only unknown non-message types triggers one file-level warning.
        var unknownLines = Enumerable.Range(0, 12).Select(i => $$$"""{"type":"v9_event","seq":{{{i}}}}""").ToArray();
        WriteSession(Sessions("claude"), "proj/v9-only.jsonl", unknownLines);

        // Large file where turns were legally filtered (isSidechain) triggers zero warnings.
        var sidechainLines = Enumerable.Range(0, 10)
            .Select(i => $$$"""{"type":"user","isSidechain":true,"timestamp":"2026-10-30T09:00:00Z","message":{"role":"user","content":"sub {{{i}}}"}}""")
            .Append("""{"type":"custom_telemetry","x":1}""")
            .ToArray();
        WriteSession(Sessions("claude"), "proj/sidechain-only.jsonl", sidechainLines);

        // Unknown type carrying top-level role: assistant triggers one deduplicated per-type warning.
        WriteSession(Sessions("omp"), "proj/suspicious.jsonl",
            """{"type":"agent_reply","role":"assistant","text":"future format 1"}""",
            """{"type":"agent_reply","role":"assistant","text":"future format 2"}""",
            """{"type":"message","timestamp":"2026-10-30T09:00:01Z","message":{"role":"user","content":"Check whether the new client format still works"}}""",
            """{"type":"message","timestamp":"2026-10-30T09:00:02Z","message":{"role":"assistant","content":"Everything looks good here."}}""");

        await ScanAsync(sources: [Omp, Claude]);

        var warnings = _logs.Entries.Where(entry => entry.Level == LogLevel.Warning).Select(entry => entry.Message).ToList();
        Assert.DoesNotContain(warnings, msg => msg.Contains("service_tier_change", StringComparison.Ordinal) || msg.Contains("empty-open", StringComparison.Ordinal));
        Assert.DoesNotContain(warnings, msg => msg.Contains("sidechain-only", StringComparison.Ordinal));
        Assert.Single(warnings, msg => msg.Contains("v9-only.jsonl", StringComparison.Ordinal) && msg.Contains("v9_event", StringComparison.Ordinal));
        Assert.Single(warnings, msg => msg.Contains("agent_reply", StringComparison.Ordinal));
    }

    [Fact]
    public async Task User_noise_tags_reversed_slash_commands_and_omp_compaction_are_cleaned_without_touching_assistant_text()
    {
        WriteSession(Sessions("claude"), "proj/noise.jsonl",
            ClaudeLine("user", "\"<task-notification><task-id>1</task-id><status>completed</status></task-notification>\""),
            ClaudeLine("user", "\"<system-reminder>forked</system-reminder><local-command-caveat>x</local-command-caveat><ide_opened_file>a.cs</ide_opened_file><ide_selection>foo</ide_selection>Real question about deployment logs\""),
            ClaudeLine("user", "\"[Request interrupted by user]\""),
            ClaudeLine("user", "\"[Request interrupted by user for tool use]\""),
            ClaudeLine("user", "\"<command-message>kit-review</command-message>\\n<command-name>/kit-review</command-name>\\n<command-args>branch</command-args>\""),
            ClaudeLine("assistant", "\"Keep <task-notification> and <system-reminder> mentions in assistant prose intact.\""));

        WriteSession(Sessions("omp"), "proj/omp-clean.jsonl",
            """{"type":"message","timestamp":"2026-10-30T09:00:00Z","message":{"role":"user","content":"<system-reminder>note</system-reminder>\nThis session is being continued from a previous conversation that ran out of context."}}""",
            """{"type":"message","timestamp":"2026-10-30T09:00:01Z","message":{"role":"user","content":"<command-message>skill</command-message><command-name>skill</command-name><command-args>check build</command-args>"}}""",
            """{"type":"message","timestamp":"2026-10-30T09:00:02Z","message":{"role":"assistant","content":"Finished reviewing the build skill output."}}""");

        await ScanAsync(sources: [Claude, Omp]);

        var claude = Captured("workstation/claude/2026-10/noise.jsonl");
        Assert.Contains("\"role\":\"user\",\"text\":\"Real question about deployment logs\"", claude, StringComparison.Ordinal);
        Assert.Contains("\"role\":\"user\",\"text\":\"/kit-review branch\"", claude, StringComparison.Ordinal);
        Assert.DoesNotContain("//kit-review", claude, StringComparison.Ordinal);
        Assert.DoesNotContain("Request interrupted", claude, StringComparison.Ordinal);
        Assert.DoesNotContain("ide_opened_file", claude, StringComparison.Ordinal);
        Assert.Contains("Keep <task-notification> and <system-reminder> mentions in assistant prose intact.", claude, StringComparison.Ordinal);

        var omp = Captured("workstation/omp/2026-10/omp-clean.jsonl");
        Assert.DoesNotContain("continued from a previous conversation", omp, StringComparison.Ordinal);
        Assert.Contains("\"role\":\"user\",\"text\":\"/skill check build\"", omp, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Quality_filter_drops_unanswered_and_tiny_probes_but_keeps_slash_commands_and_tool_sessions()
    {
        WriteSession(Sessions("claude"), "proj/unanswered.jsonl",
            ClaudeLine("user", "\"Anyone there checking the server status today?\""));
        WriteSession(Sessions("claude"), "proj/ping.jsonl",
            ClaudeLine("user", "\"ping?\""),
            ClaudeLine("assistant", "\"pong!\""));
        WriteSession(Sessions("claude"), "proj/slash-work.jsonl",
            ClaudeLine("user", "\"<command-name>/commit</command-name><command-message>commit</command-message>\""),
            ClaudeLine("assistant", """[{"type":"tool_use","id":"1","name":"Bash","input":{"command":"git status","description":"Check git status"}},{"type":"text","text":"Committed."}]"""));
        WriteSession(Sessions("claude"), "proj/short-with-tool.jsonl",
            ClaudeLine("user", "\"status?\""),
            ClaudeLine("assistant", """[{"type":"tool_use","id":"1","name":"Bash","input":{"command":"uptime"}},{"type":"text","text":"ok"}]"""));

        var scan = await ScanAsync();

        Assert.Equal(new TranscriptScan(2, 0, 0, 0), scan);
        Assert.Equal(["workstation/claude/2026-10/short-with-tool.jsonl", "workstation/claude/2026-10/slash-work.jsonl"], RawFiles());
    }

    [Fact]
    public async Task Force_scan_captures_active_sessions_while_honoring_mtime_cache_and_dry_run()
    {
        var path = WriteSession(Sessions("claude"), "my-app/active.jsonl", ClaudeSession());
        File.SetLastWriteTimeUtc(path, _clock.GetUtcNow().UtcDateTime.AddMinutes(-1));

        Assert.Equal(new TranscriptScan(0, 0, 1, 0), await ScanAsync());
        Assert.Equal(new TranscriptScan(1, 0, 0, 2), await ScanAsync(dryRun: true, force: true));
        Assert.Empty(RawFiles());

        Assert.Equal(new TranscriptScan(1, 0, 0, 2), await ScanAsync(force: true));
        Assert.Single(RawFiles());

        // Same mtime on a subsequent forced scan does not re-read or write again.
        Assert.Equal(new TranscriptScan(0, 0, 0, 0), await ScanAsync(force: true));
        Assert.Equal(1, Commits());
    }

    [Fact]
    public async Task Meta_line_records_sanitized_title_and_cwd_and_updates_when_resumed_without_shifting_ended()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var projectDir = Path.Combine(home, "projects", "my-app").Replace('\\', '/');
        var ompPath = WriteSession(Sessions("omp"), "proj/titled.jsonl",
            $$$"""{"type":"session","cwd":"{{{projectDir}}}","timestamp":"2026-10-30T09:00:00Z"}""",
            """{"type":"title","title":"\uE792 Initial auth setup"}""",
            $$$"""{"type":"title_change","title":"\uDB80\uDFD8 UI: Polish web with {{{ApiKey}}}"}""",
            """{"type":"message","timestamp":"2026-10-30T09:00:01Z","message":{"role":"user","content":"Please inspect the header spacing across desktop widths"}}""",
            """{"type":"message","timestamp":"2026-10-30T09:05:00Z","message":{"role":"assistant","content":"Tightened the header spacing and verified both widths."}}""");

        WriteSession(Sessions("claude"), "proj/claude-titled.jsonl",
            $$$"""{"type":"user","cwd":"https://user:s3cr3t@git.example.com/repo","timestamp":"2026-10-30T10:00:00Z","message":{"role":"user","content":"Review the database connection pooling configuration"}}""",
            """{"type":"assistant","timestamp":"2026-10-30T10:01:00Z","message":{"role":"assistant","content":"Pool limits look safe for the expected load."}}""",
            """{"type":"ai-title","aiTitle":"Auto pooling review"}""",
            """{"type":"custom-title","customTitle":"Custom DB pool audit"}""",
            """{"type":"ai-title","aiTitle":"Later auto title ignored"}""");

        var scan = await ScanAsync(sources: [Omp, Claude]);
        Assert.Equal(new TranscriptScan(2, 0, 0, 2), scan);

        var ompLines = Captured("workstation/omp/2026-10/titled.jsonl").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("""{"ts":"2026-10-30T09:00:01.000Z","role":"meta","title":"UI: Polish web with [REDACTED]","cwd":"~/projects/my-app"}""", ompLines[0]);

        var claudeLines = Captured("workstation/claude/2026-10/claude-titled.jsonl").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("""{"ts":"2026-10-30T10:00:00.000Z","role":"meta","title":"Custom DB pool audit","cwd":"https://[REDACTED]@git.example.com/repo"}""", claudeLines[0]);

        // Later title_change updates meta.title without advancing the session's ended timestamp.
        File.AppendAllText(ompPath, """{"type":"title_change","timestamp":"2026-11-01T12:00:00Z","title":"Final header polish"}""" + "\n");
        File.SetLastWriteTimeUtc(ompPath, _clock.GetUtcNow().UtcDateTime.AddMinutes(-6));
        Assert.Equal(new TranscriptScan(0, 1, 0, 0), await ScanAsync(sources: Omp));

        var updatedHeadTail = TranscriptFiles.ReadHeadTail(Path.Combine(Raw, "workstation/omp/2026-10/titled.jsonl"));
        Assert.NotNull(updatedHeadTail);
        Assert.Equal("Final header polish", updatedHeadTail!.Title);
        Assert.Equal(new DateTimeOffset(2026, 10, 30, 9, 5, 0, TimeSpan.Zero), updatedHeadTail.Ended);
    }

    [Fact]
    public async Task Slash_commands_preserve_whitespace_nested_tag_text_and_multiple_commands_and_tool_only_file_has_zero_warnings()
    {
        WriteSession(Sessions("claude"), "proj/slash-edge.jsonl",
            ClaudeLine("user", "\"Run:\\n  <command-name>/check</command-name><command-args>mention <command-name>foo</command-name> safely</command-args>\\n<command-name>/sync</command-name><command-message>sync</command-message>\""),
            ClaudeLine("assistant", """[{"type":"tool_use","id":"1","name":"Read","input":{"file_path":"docs/line1\nline2.md","description":"Inspect spec"}},{"type":"text","text":"Handled both commands cleanly."}]"""));

        var toolResultOnly = Enumerable.Range(0, 10)
            .Select(i => ClaudeLine("user", $$$"""[{"type":"tool_result","tool_use_id":"t{{{i}}}","content":"ok"}]"""))
            .Append("""{"type":"custom_telemetry","x":1}""")
            .ToArray();
        WriteSession(Sessions("claude"), "proj/tool-results-only.jsonl", toolResultOnly);

        await ScanAsync();

        var captured = Captured("workstation/claude/2026-10/slash-edge.jsonl");
        Assert.Contains("Run:\\n  /check mention <command-name>foo</command-name> safely\\n/sync", captured, StringComparison.Ordinal);
        Assert.Contains("\"summary\":\"Read: Inspect spec (docs/line1 line2.md)\"", captured, StringComparison.Ordinal);
        Assert.DoesNotContain(_logs.Entries, entry => entry.Level == LogLevel.Warning);
    }
}
