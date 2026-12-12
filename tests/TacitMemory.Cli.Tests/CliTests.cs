using TacitMemory.Core.Tests;

namespace TacitMemory.Cli.Tests;

[Collection(CliCollection.Name)]
public sealed class CliTests : IAsyncLifetime
{
    private readonly CliHarness _cli = new();

    public Task InitializeAsync() => _cli.InitAsync();

    public async Task DisposeAsync() => await _cli.DisposeAsync();

    [Fact]
    public async Task Guide_prints_the_manual_without_a_running_service()
    {
        var result = await _cli.RunAsync("guide");
        var memoryPath = Path.GetFullPath(_cli.Memory);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains($"Memory directory on this machine: {memoryPath}", result.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain(Path.Combine(memoryPath, "persona.md"), result.Stdout, StringComparison.Ordinal);
        Assert.Contains("tacit persona <domain>", result.Stdout, StringComparison.Ordinal);
        Assert.Contains("tacit ws list", result.Stdout, StringComparison.Ordinal);
        Assert.Contains("tacit ws new <name>", result.Stdout, StringComparison.Ordinal);
        Assert.Contains("tacit ws update <name>", result.Stdout, StringComparison.Ordinal);
        Assert.Contains("tacit check", result.Stdout, StringComparison.Ordinal);
        Assert.Contains("Transcripts (raw/)", result.Stdout, StringComparison.Ordinal);
        Assert.Contains("tacit page supersede <new-slug> <old-slug>", result.Stdout, StringComparison.Ordinal);
        Assert.Contains("--file", result.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("tacit rules", result.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("tacit review", result.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("candidates.md", result.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("tacit ws set", result.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("tacit ws log", result.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("tacit ws status", result.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("ws list --status", result.Stdout, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Guide_resolves_configured_memory_path_and_falls_back_when_config_is_missing()
    {
        var customMemory = _cli.Home.PathFor("custom-memory");
        File.WriteAllText(Path.Combine(_cli.Home.TacitHome, "config.yaml"), $"memory:\n  path: {customMemory}\n");

        var configured = await _cli.RunAsync("guide");
        Assert.Equal(0, configured.ExitCode);
        Assert.Contains($"Memory directory on this machine: {Path.GetFullPath(customMemory)}", configured.Stdout, StringComparison.Ordinal);

        File.Delete(Path.Combine(_cli.Home.TacitHome, "config.yaml"));
        var fallback = await _cli.RunAsync("guide");
        Assert.Equal(0, fallback.ExitCode);
        Assert.Contains($"Memory directory on this machine: {Path.GetFullPath(Path.Combine(_cli.Home.TacitHome, "memory"))}", fallback.Stdout, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_command_that_needs_the_service_fails_with_1_when_it_is_not_running()
    {
        var result = await _cli.RunAsync("search", "foo");

        Assert.Equal(1, result.ExitCode);
        Assert.Contains($"tacit serve is not running on 127.0.0.1:{_cli.Port}", result.Stderr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_config_without_models_still_says_the_service_is_not_running()
    {
        File.WriteAllText(Path.Combine(_cli.Home.TacitHome, "config.yaml"), $"server:\n  port: {_cli.Port}\n");

        var result = await _cli.RunAsync("search", "foo");

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("tacit serve is not running", result.Stderr, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("page", "new", "x", "--title", "X", "--body", "text")]
    [InlineData("persona")]
    [InlineData("persona", "")]
    [InlineData("persona", "", "--json")]
    [InlineData("persona", "   ")]
    [InlineData("persona", "linux", "--all")]
    [InlineData("rules", "list")]
    [InlineData("rules", "show", "linux")]
    [InlineData("review")]
    [InlineData("review", "approve")]
    [InlineData("sync", "--repo", "elsewhere")]
    [InlineData("search")]
    [InlineData("page", "get", "..")]
    [InlineData("page")]
    [InlineData("ws", "list", "--status", "active")]
    [InlineData("ws", "set", "app", "--section", "State", "--body", "text")]
    [InlineData("ws", "log", "app", "--body", "text")]
    [InlineData("ws", "status", "app", "done")]
    [InlineData("ws", "new")]
    [InlineData("ws", "new", "app")]
    [InlineData("ws", "new", "app", "--summary", "   ")]
    [InlineData("ws", "update", "app")]
    [InlineData("ws", "update", "", "--log", "hi")]
    public async Task Usage_errors_exit_with_2(params string[] args)
    {
        var result = await _cli.RunAsync(args);

        Assert.Equal(2, result.ExitCode);
        Assert.NotEmpty(result.Stderr);
    }

    [Fact]
    public async Task Arguments_are_checked_before_the_config()
    {
        File.WriteAllText(Path.Combine(_cli.Home.TacitHome, "config.yaml"), "nonsense: [");

        Assert.Equal(2, (await _cli.RunAsync("sync", "--repo", "elsewhere")).ExitCode);
        Assert.Equal(2, (await _cli.RunAsync(["page", "new", "x", "--type", "decision", "--title", "X"], stdinIsTerminal: true)).ExitCode);
        Assert.Equal(1, (await _cli.RunAsync("page", "get", "x")).ExitCode);
    }

    [Fact]
    public async Task A_write_with_no_text_on_a_terminal_exits_2_without_waiting()
    {
        await _cli.StartServiceAsync();

        var result = await _cli.RunAsync(["page", "new", "test-dec2", "--type", "decision", "--title", "X"], stdin: "never read", stdinIsTerminal: true);

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("--body, --file or standard input", result.Stderr, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_cli.Memory, "pages", "test-dec2.md")));
    }

    [Fact]
    public async Task Pages_and_workstreams_go_round_trip_through_the_service()
    {
        await _cli.StartServiceAsync();
        var page = Path.Combine(_cli.Memory, "pages", "test-dec.md");

        Assert.Equal(0, (await _cli.RunAsync("page", "new", "test-dec", "--type", "decision", "--title", "Test", "--tags", "app", "--body", "Use Valkey.")).ExitCode);
        Assert.Contains("verified: 2026-11-02", File.ReadAllText(page), StringComparison.Ordinal);
        Assert.Contains("Use Valkey.", (await _cli.RunAsync("page", "get", "test-dec")).Stdout, StringComparison.Ordinal);
        Assert.Contains("test-dec", (await _cli.RunAsync("page", "history", "test-dec")).Stdout, StringComparison.Ordinal);

        Assert.Equal(0, (await _cli.RunAsync("page", "update", "test-dec", "--append", "--body", "Extra note.")).ExitCode);
        var updated = File.ReadAllText(page);
        Assert.Contains("Use Valkey.", updated, StringComparison.Ordinal);
        Assert.Contains("Extra note.", updated, StringComparison.Ordinal);

        Assert.Equal(0, (await _cli.RunAsync(["page", "corroborate", "test-dec", "--sources", "raw:box/omp/2026-12/s1"], stdin: "", stdinIsTerminal: true)).ExitCode);
        Assert.Contains("raw:box/omp/2026-12/s1", File.ReadAllText(page), StringComparison.Ordinal);

        // Text from standard input, when it is not a terminal.
        Assert.Equal(0, (await _cli.RunAsync(["page", "update", "test-dec", "--append"], stdin: "From stdin.", stdinIsTerminal: false)).ExitCode);
        Assert.Contains("From stdin.", File.ReadAllText(page), StringComparison.Ordinal);

        Assert.Equal(0, (await _cli.RunAsync("ws", "new", "app", "--summary", "App work", "--background", "App bg", "--conventions", "- Rule A", "--state", "Initial")).ExitCode);
        Assert.Equal(0, (await _cli.RunAsync("ws", "update", "app", "--status", "done", "--summary", "App done", "--state", "Wrapped", "--log", "done X")).ExitCode);
        var shown = await _cli.RunAsync("ws", "show", "app");
        Assert.Contains("status: done", shown.Stdout, StringComparison.Ordinal);
        Assert.Contains("summary: App done", shown.Stdout, StringComparison.Ordinal);
        Assert.Contains("2026-11-02 (workstation): done X", shown.Stdout, StringComparison.Ordinal);
        Assert.Contains("Wrapped", shown.Stdout, StringComparison.Ordinal);
        Assert.Contains("app  done  App done", (await _cli.RunAsync("ws", "list")).Stdout, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Workstreams_sort_by_status_cap_logs_to_four_and_enforce_guards()
    {
        await _cli.StartServiceAsync();

        Assert.Equal(0, (await _cli.RunAsync("ws", "new", "zeta-done", "--summary", "Done work")).ExitCode);
        Assert.Equal(0, (await _cli.RunAsync("ws", "update", "zeta-done", "--status", "done")).ExitCode);
        Assert.Equal(0, (await _cli.RunAsync("ws", "new", "beta-paused", "--summary", "Paused work")).ExitCode);
        Assert.Equal(0, (await _cli.RunAsync("ws", "update", "beta-paused", "--status", "paused")).ExitCode);
        Assert.Equal(0, (await _cli.RunAsync("ws", "new", "omega-active", "--summary", "Active omega")).ExitCode);
        Assert.Equal(0, (await _cli.RunAsync("ws", "new", "alpha-active", "--summary", "Active alpha")).ExitCode);

        var listed = await _cli.RunAsync("ws", "list");
        Assert.Equal(0, listed.ExitCode);
        Assert.Equal(
            [
                "alpha-active  active  Active alpha",
                "omega-active  active  Active omega",
                "beta-paused  paused  Paused work",
                "zeta-done  done  Done work",
            ],
            listed.Stdout.TrimEnd().Split('\n'));

        // Duplicate new, missing update, invalid status, and secrets are refused (exit 1).
        Assert.Equal(1, (await _cli.RunAsync("ws", "new", "alpha-active", "--summary", "Dup")).ExitCode);
        Assert.Equal(1, (await _cli.RunAsync("ws", "update", "ghost", "--log", "hi")).ExitCode);
        Assert.False(File.Exists(Path.Combine(_cli.Memory, "workstreams", "ghost.md")));
        Assert.Equal(1, (await _cli.RunAsync("ws", "update", "alpha-active", "--status", "invalid")).ExitCode);
        Assert.Equal(1, (await _cli.RunAsync("ws", "update", "alpha-active", "--summary", "line1\nline2")).ExitCode);

        const string secret = "ghp_123456789012345678901234567890123456";
        Assert.Equal(1, (await _cli.RunAsync("ws", "update", "alpha-active", "--log", "token " + secret)).ExitCode);
        Assert.Equal(0, (await _cli.RunAsync("ws", "update", "alpha-active", "--log", "token " + secret, "--confirm-no-secret")).ExitCode);

        // Rolling log retains only the latest 4 entries.
        for (var i = 1; i <= 6; i++)
            Assert.Equal(0, (await _cli.RunAsync("ws", "update", "omega-active", "--log", $"step {i}")).ExitCode);
        var shown = (await _cli.RunAsync("ws", "show", "omega-active")).Stdout;
        Assert.DoesNotContain("step 1", shown, StringComparison.Ordinal);
        Assert.DoesNotContain("step 2", shown, StringComparison.Ordinal);
        foreach (var i in Enumerable.Range(3, 4))
            Assert.Contains($"- 2026-11-02 (workstation): step {i}", shown, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refused_write_exits_1_with_the_reason_on_stderr()
    {
        await _cli.StartServiceAsync();
        await _cli.RunAsync("page", "new", "cache", "--type", "decision", "--title", "Cache", "--body", "Use Valkey.");

        var again = await _cli.RunAsync("page", "new", "cache", "--type", "decision", "--title", "Cache", "--body", "Use Valkey.");

        Assert.Equal(1, again.ExitCode);
        Assert.Empty(again.Stdout);
        Assert.NotEmpty(again.Stderr);
    }

    [Fact]
    public async Task Json_prints_the_service_answer()
    {
        await _cli.StartServiceAsync();

        var result = await _cli.RunAsync("page", "list", "--json");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("{\"pages\":[]}", result.Stdout.Trim());
    }

    [Fact]
    public async Task Persona_filters_domain_rules_by_this_machine_and_the_client()
    {
        CliHarness.Commit(_cli.Memory, "persona.md",
            "## Must\n\n## Domain: linux\nTrigger: when working on Linux boxes\n\n### Must\n- {workstation} Use apt.\n- {server-box} Use dnf.\n- {omp} Keep output short.\n- {claude} Use plan mode.\n");
        await _cli.StartServiceAsync();

        var machine = await _cli.RunAsync("persona", "linux");
        var omp = await _cli.RunAsync("persona", "linux", "--client", "omp");
        var missing = await _cli.RunAsync("persona", "nonexistent");

        Assert.Equal(0, machine.ExitCode);
        Assert.Contains("Trigger: when working on Linux boxes", machine.Stdout, StringComparison.Ordinal);
        Assert.Contains("- Use apt.", machine.Stdout, StringComparison.Ordinal);
        Assert.Contains("- {omp} Keep output short.", machine.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("Use dnf.", machine.Stdout, StringComparison.Ordinal);

        Assert.Equal(0, omp.ExitCode);
        Assert.Contains("- Use apt.", omp.Stdout, StringComparison.Ordinal);
        Assert.Contains("- Keep output short.", omp.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("{omp}", omp.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("plan mode", omp.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("Use dnf.", omp.Stdout, StringComparison.Ordinal);

        Assert.Equal(1, missing.ExitCode);
        Assert.Contains("nonexistent", missing.Stderr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Raw_show_reads_a_page_of_lines_or_a_line_range()
    {
        CliHarness.Commit(_cli.Raw, "workstation/claude/2026-10/s1.jsonl",
            string.Join('\n', Enumerable.Range(1, 60).Select(n => $$"""{"ts":"2026-10-30T09:{{n % 60:00}}:00Z","role":"user","text":"line {{n}}"}""")) + "\n");
        await _cli.StartServiceAsync();

        var first = (await _cli.RunAsync("raw", "show", "raw:workstation/claude/2026-10/s1", "--limit", "10")).Stdout;
        var range = (await _cli.RunAsync("raw", "show", "workstation/claude/2026-10/s1#L40-52")).Stdout;
        var missing = await _cli.RunAsync("raw", "show", "workstation/claude/2026-10/none");

        Assert.Equal(11, first.TrimEnd().Split('\n').Length);
        Assert.Contains("L10: ", first, StringComparison.Ordinal);
        Assert.DoesNotContain("L11: ", first, StringComparison.Ordinal);
        Assert.Contains("lines 40-52 of 60", range, StringComparison.Ordinal);
        Assert.Contains("\"line 52\"", range, StringComparison.Ordinal);
        Assert.Equal(1, missing.ExitCode);
        Assert.Contains("raw:workstation/claude/2026-10/s1", (await _cli.RunAsync("raw", "list")).Stdout, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Probe_calls_the_models_without_a_running_service()
    {
        var working = await _cli.RunAsync("probe");
        _cli.Models.EmbeddingDown = true;
        var failing = await _cli.RunAsync("probe");
        var decisionOnly = await _cli.RunAsync("probe", "decision");

        Assert.Equal(0, working.ExitCode);
        Assert.Contains("embedding: ok in", working.Stdout, StringComparison.Ordinal);
        Assert.Contains("decision: ok in", working.Stdout, StringComparison.Ordinal);
        Assert.Equal(1, failing.ExitCode);
        Assert.Contains("embedding: failed", failing.Stdout, StringComparison.Ordinal);
        Assert.Equal(0, decisionOnly.ExitCode);
        Assert.DoesNotContain("embedding", decisionOnly.Stdout, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Probe_fails_with_1_when_the_config_lacks_the_models()
    {
        File.WriteAllText(Path.Combine(_cli.Home.TacitHome, "config.yaml"), "machine:\n  name: workstation\n");

        var result = await _cli.RunAsync("probe");

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("embedding: not configured", result.Stdout, StringComparison.Ordinal);
        Assert.Contains("decision: not configured", result.Stdout, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Status_and_sync_report_both_repositories()
    {
        await _cli.StartServiceAsync();

        var status = await _cli.RunAsync("status");
        var sync = await _cli.RunAsync("sync", "--repo", "memory");

        Assert.Equal(0, status.ExitCode);
        Assert.Contains("on workstation", status.Stdout, StringComparison.Ordinal);
        Assert.Contains("memory (", status.Stdout, StringComparison.Ordinal);
        Assert.Contains("raw (", status.Stdout, StringComparison.Ordinal);
        Assert.Contains("API key from config.yaml", status.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("test-key", status.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("candidates", status.Stdout, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, sync.ExitCode);
        Assert.StartsWith("memory (", sync.Stdout, StringComparison.Ordinal);
        Assert.Contains(": local", sync.Stdout, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Raw_scan_force_and_raw_list_limit_show_ended_time_and_title()
    {
        var sessionsDir = Path.Combine(_cli.Home.TacitHome, "sessions-omp");
        Directory.CreateDirectory(sessionsDir);
        var configPath = Path.Combine(_cli.Home.TacitHome, "config.yaml");
        var yaml = File.ReadAllText(configPath).Replace(
            "  - name: claude\n    contextFile: ~/CLAUDE.md",
            $"  - name: claude\n    contextFile: ~/CLAUDE.md\n  - name: omp\n    contextFile: ~/OMP.md\n    sessionsDir: '{sessionsDir}'\n    format: omp",
            StringComparison.Ordinal);
        File.WriteAllText(configPath, yaml);

        await _cli.StartServiceAsync();

        var fresh = Path.Combine(sessionsDir, "recent.jsonl");
        File.WriteAllText(fresh, """
            {"type":"session","cwd":"/tmp/my-app","timestamp":"2026-12-01T09:00:00Z"}
            {"type":"title_change","title":"Fresh active session"}
            {"type":"message","timestamp":"2026-12-01T09:00:00Z","message":{"role":"user","content":"Check whether the forced scan captures active chats."}}
            {"type":"message","timestamp":"2026-12-01T09:05:00Z","message":{"role":"assistant","content":"Forced scan captured it right away."}}
            """ + "\n");
        File.SetLastWriteTimeUtc(fresh, _cli.Home.Clock.GetUtcNow().UtcDateTime.AddMinutes(-1));

        var normalScan = await _cli.RunAsync("raw", "scan");
        Assert.Equal(0, normalScan.ExitCode);
        Assert.Contains("1 sessions still active", normalScan.Stdout, StringComparison.Ordinal);

        var forcedScan = await _cli.RunAsync("raw", "scan", "--force");
        Assert.Equal(0, forcedScan.ExitCode);
        Assert.Contains("Added 1", forcedScan.Stdout, StringComparison.Ordinal);

        var listed = await _cli.RunAsync("raw", "list", "--limit", "1");
        Assert.Equal(0, listed.ExitCode);
        Assert.Contains("2026-12-01T09:05:00.000Z", listed.Stdout, StringComparison.Ordinal);
        Assert.Contains("Fresh active session", listed.Stdout, StringComparison.Ordinal);

        var scanHelp = await _cli.RunAsync("raw", "scan", "--help");
        Assert.Contains("--force", scanHelp.Stdout, StringComparison.Ordinal);
        var guide = await _cli.RunAsync("guide");
        Assert.Contains("--force", guide.Stdout, StringComparison.Ordinal);
    }
}
