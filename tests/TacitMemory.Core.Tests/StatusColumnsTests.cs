using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace TacitMemory.Core.Tests;

public sealed class StatusColumnsTests : CoreTestBase
{
    private static readonly Uri Endpoint = new("http://127.0.0.1:18888/mcp");
    private const string TwoDayCandidate = "## Candidates\n\n### 回答尽量简短\nBelongs to: Preferences\n- 2026-10-30 quote「别写那么长」\n- 2026-10-31 quote「直接说结论」\n\n## Rejection list\n";

    public StatusColumnsTests() => InitReady(withModels: true);

    private string PersonaMd => Path.Combine(Memory, "persona.md");
    private string CandidatesMd => Path.Combine(Memory, "candidates.md");
    private string AgentsMd => Path.Combine(Home.UserHome, ".omp", "agent", "AGENTS.md");
    private string SkillsFolder => Path.Combine(Home.UserHome, ".omp", "agent", "skills");
    private string SkillLink => Path.Combine(SkillsFolder, "tacit-memory");
    private string BackupsDirectory => Path.Combine(Home.TacitHome, "backups");
    private DateOnly InitDay => DateOnly.ParseExact(Git("log", "-1", "--format=%as").Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private void ClockOn(DateOnly day) =>
        Home.Clock.Advance(new DateTimeOffset(day.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero) - Home.Clock.GetUtcNow());

    private void CommitOn(DateOnly day, string message)
    {
        var date = $"{day:yyyy-MM-dd}T10:00:00+00:00";
        var start = new ProcessStartInfo("git") { WorkingDirectory = Memory, UseShellExecute = false };
        foreach (var arg in new[] { "-c", "user.name=tacit", "-c", "user.email=tacit@localhost", "commit", "--allow-empty", "-m", message })
            start.ArgumentList.Add(arg);
        start.Environment["GIT_AUTHOR_DATE"] = date;
        start.Environment["GIT_COMMITTER_DATE"] = date;
        using var process = Process.Start(start)!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    private async Task<StatusReport> OfflineReport()
    {
        var tacit = Home.Tacit();
        return await tacit.OfflineStatus(tacit.LoadConfig());
    }

    private void ConfigureEmbeddingOnly() => File.WriteAllText(
        Path.Combine(Home.TacitHome, "config.yaml"),
        $"language: zh\nmodels:\n  embedding: {{ url: '{Models.EmbeddingUrl}', model: double-embedding }}\n");

    private static BindingCheck OnlyBinding(StatusReport report) =>
        Assert.Single(Assert.IsType<BindingsStatus>(report.Bindings).Items);

    private List<(string Path, string Bytes)> Snapshot() =>
        new[] { Home.TacitHome, Home.UserHome }
            .SelectMany(root => Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            // Derived index stays open while service runs.
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}.cache{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(path => (path, Convert.ToBase64String(File.ReadAllBytes(path))))
            .ToList();

    private void WriteBackup(string name, DateTime written)
    {
        Directory.CreateDirectory(BackupsDirectory);
        var path = Path.Combine(BackupsDirectory, name);
        File.WriteAllBytes(path, []);
        File.SetLastWriteTime(path, written);
    }

    private void PointSkillLinkAt(string target)
    {
        Directory.Delete(SkillLink, recursive: false);
        Directory.CreateDirectory(target);
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(SkillLink, target);
            return;
        }
        var start = new ProcessStartInfo("cmd") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in new[] { "/c", "mklink", "/J", SkillLink, target })
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    [Fact]
    public async Task Bindings_report_empty_then_healthy_after_connect()
    {
        var empty = await OfflineReport();
        Assert.Empty(empty.Bindings!.Items);
        Assert.Equal(["没有绑定的客户端。"], empty.Bindings.Lines);

        Home.Bind();
        var connected = await OfflineReport();
        Assert.Null(OnlyBinding(connected).Problem);
        Assert.Equal(SkillsFolder, OnlyBinding(connected).SkillsFolder);
        var line = Assert.Single(connected.Bindings!.Lines);
        Assert.Contains("omp：正常", line);
        Assert.Contains(SkillsFolder, line);
    }

    [Theory]
    [InlineData("missing-context", BindingProblem.ContextFileMissing, "上下文文件不存在")]
    [InlineData("non-utf8", BindingProblem.ContextFileNotUtf8, "不是 UTF-8")]
    [InlineData("missing-end", BindingProblem.MarkersIncomplete, "起止标记不完整或重复")]
    [InlineData("repeated-markers", BindingProblem.MarkersIncomplete, "起止标记不完整或重复")]
    [InlineData("wrong-link", BindingProblem.SkillLinkNotTacit, "tacit-memory")]
    [InlineData("missing-command", BindingProblem.SkillLinkNotTacit, "tacit-remember")]
    public async Task Broken_binding_is_reported_without_writing_anything(string scenario, BindingProblem expected, string expectedText)
    {
        Home.Bind();
        string? expectedLink = null;
        if (scenario == "missing-context") File.Delete(AgentsMd);
        else if (scenario == "non-utf8") File.WriteAllBytes(AgentsMd, Encoding.Latin1.GetBytes("# régles\n"));
        else if (scenario == "missing-end") File.WriteAllText(AgentsMd, File.ReadAllText(AgentsMd).Replace("<!-- tacit:end -->", "", StringComparison.Ordinal));
        else if (scenario == "repeated-markers") { var text = File.ReadAllText(AgentsMd); File.WriteAllText(AgentsMd, text + "\n" + text); }
        else if (scenario == "wrong-link") { PointSkillLinkAt(Path.Combine(Home.Root, "elsewhere")); expectedLink = SkillLink; }
        else { expectedLink = Path.Combine(SkillsFolder, "tacit-remember"); Directory.Delete(expectedLink, recursive: false); }

        var before = Snapshot();
        var report = await OfflineReport();

        var binding = OnlyBinding(report);
        Assert.Equal(expected, binding.Problem);
        Assert.Contains(expectedText, Assert.Single(report.Bindings!.Lines));
        if (expectedLink is not null)
        {
            Assert.Equal(expectedLink, binding.SkillLink);
            Assert.Contains(expectedLink, Assert.Single(report.Bindings!.Lines));
        }
        Assert.Equal(before, Snapshot());
    }

    [Theory]
    [InlineData(true, BindingProblem.ContextFileMissing, "上下文文件不存在")]
    [InlineData(false, BindingProblem.SkillLinkNotTacit, "没有指向 tacit")]
    public async Task Shared_binding_problem_is_reported_once_on_the_first_client(bool breakContext, BindingProblem expected, string expectedLine)
    {
        Home.Bind();
        Home.Bind("beta");
        if (breakContext) File.Delete(AgentsMd);
        else PointSkillLinkAt(Path.Combine(Home.Root, "elsewhere"));
        var before = Snapshot();

        var report = await OfflineReport();
        var items = Assert.IsType<BindingsStatus>(report.Bindings).Items;
        Assert.Equal(2, items.Count);
        Assert.Equal(expected, items[0].Problem);
        Assert.Equal(["beta"], items[0].SharedWith);
        Assert.Null(items[1].Problem);
        Assert.Equal(["omp"], items[1].SharedWith);
        if (!breakContext) Assert.Equal(SkillLink, items[0].SkillLink);
        Assert.Single(report.Bindings!.Lines, line => line.Contains(expectedLine, StringComparison.Ordinal));
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public async Task Offline_models_column_is_omitted_when_all_configured_and_matches_online_when_unconfigured()
    {
        Assert.Null((await OfflineReport()).Models);
        ConfigureEmbeddingOnly();
        var offline = Assert.IsType<ModelsStatus>((await OfflineReport()).Models);
        var online = Assert.IsType<ModelsStatus>((await Service.Reports.StatusAsync(Endpoint)).Models);

        Assert.Equal("辅助模型", offline.Title);
        Assert.Equal(["reranker", "decision"], offline.Items.Select(item => item.Role));
        Assert.All(offline.Items, item => Assert.Equal(ModelState.Unconfigured, item.State));
        Assert.Equal(["reranker：未配置", "decision：未配置"], offline.Lines);
        Assert.Equal(["embedding：可用", "reranker：未配置", "decision：未配置"], online.Lines);
    }

    [Fact]
    public async Task Consolidation_column_tracks_init_and_consolidate_commits_ignoring_checkup_and_missing_history()
    {
        var init = InitDay;
        ClockOn(init.AddDays(9));
        var initial = (await OfflineReport()).Consolidation!;
        Assert.Equal(init, initial.LastConsolidationDay);
        Assert.Equal(9, initial.DaysSince);
        Assert.Contains("尚未整理", Assert.Single(initial.Lines));

        CommitOn(init.AddDays(3), "checkup: first");
        ClockOn(init.AddDays(10));
        Assert.Equal(init, (await OfflineReport()).Consolidation!.LastConsolidationDay);
        Assert.Equal(10, (await OfflineReport()).Consolidation!.DaysSince);

        CommitOn(init.AddDays(3), "consolidate: first");
        CommitOn(init.AddDays(5), "consolidate: second");
        var consolidated = (await OfflineReport()).Consolidation!;
        Assert.Equal(init.AddDays(5), consolidated.LastConsolidationDay);
        Assert.Equal(5, consolidated.DaysSince);
        Assert.Contains($"{init.AddDays(5):yyyy-MM-dd}", Assert.Single(consolidated.Lines));

        using var noBaseline = new TestHome();
        noBaseline.InitReady(models: Models);
        TestHome.Git(noBaseline.DefaultMemory, "commit", "--amend", "--allow-empty", "-m", "setup");
        var never = (await noBaseline.Tacit().OfflineStatus(noBaseline.Tacit().LoadConfig())).Consolidation!;
        Assert.Null(never.LastConsolidationDay);
        Assert.Null(never.DaysSince);
        Assert.Equal(["从未整理（仓库没有 consolidate: 或 init: 提交）"], never.Lines);
    }

    [Fact]
    public async Task Pending_counts_match_reminder_include_unsummarized_weeks_call_no_models_and_degrade_on_errors()
    {
        File.WriteAllText(PersonaMd, "## Red lines\n- 不要删库\n\n## Preferences\n随手写的一行\n- 沟通：先要结论\n");
        File.WriteAllText(CandidatesMd, TwoDayCandidate.ReplaceLineEndings("\n"));
        File.WriteAllText(Path.Combine(Memory, "workstreams.md"), "## Workstream\n### alpha\nBackground: 有背景的主线。\n");
        var lastWeek = TestHome.Today.AddDays(-14);
        WriteMemoryFile(Path.Combine("recent", lastWeek.ToString("yyyy-MM", CultureInfo.InvariantCulture) + ".md"), $"## {lastWeek:yyyy-MM-dd}\n- 做了一件事\n");
        File.AppendAllText(Path.Combine(Home.TacitHome, "config.yaml"), "consolidation:\n  remindCandidates: 1\n");

        var service = Service;
        await service.SettledAsync();
        var callsBefore = Models.EmbeddingCalls + Models.RerankCalls + Models.DecisionCalls;

        var pending = Assert.IsType<PendingStatus>((await service.Reports.StatusAsync(Endpoint)).Pending);
        await OfflineReport();
        var reminder = await service.Tools.ServerInstructionsAsync();

        Assert.Equal(callsBefore, Models.EmbeddingCalls + Models.RerankCalls + Models.DecisionCalls);
        Assert.Equal(1, pending.Candidates);
        Assert.Equal(StatusLevel.Attention, pending.LineLevels()[0]);
        Assert.True(pending.FormatProblems > 0);
        Assert.False(pending.WorkstreamEmpty);
        Assert.Equal(1, pending.UnsummarizedWeeks);
        Assert.Contains("待汇总的周：1", pending.Lines);
        Assert.Contains($"- Persona candidates: {pending.Candidates}.", reminder);
        Assert.Contains($"- Format and rule problems: {pending.FormatProblems}.", reminder);
        Assert.Contains("- Weeks to summarize: 1.", reminder);
        Assert.DoesNotContain("- Workstream:", reminder);

        File.WriteAllBytes(CandidatesMd, Encoding.Latin1.GetBytes("## Candidates\n- café\n"));
        var nonUtf8 = (await OfflineReport()).Pending!;
        Assert.Null(nonUtf8.Candidates);
        Assert.Contains("未统计", nonUtf8.Lines[0]);

        Directory.Move(Path.Combine(Memory, ".git"), Path.Combine(Memory, ".git-set-aside"));
        var degraded = await service.Reports.StatusAsync(Endpoint);
        Assert.Null(degraded.Consolidation!.DaysSince);
        Assert.Contains("无法读取记忆仓库的历史", Assert.Single(degraded.Consolidation.Lines));
        Assert.Null(degraded.Pending!.Candidates);
        Assert.Null(degraded.Pending.WorkstreamEmpty);
        Assert.Contains("无法统计待处理问题", Assert.Single(degraded.Pending.Lines));
        Assert.NotNull(degraded.Bindings);
        Assert.NotNull(degraded.Backups);
        Assert.NotNull(degraded.Secrets);
        Assert.NotNull(degraded.Logs);
    }

    [Fact]
    public async Task Backups_column_reports_none_then_newest_of_the_three_backup_kinds()
    {
        var empty = (await OfflineReport()).Backups!;
        Assert.Null(empty.Latest);
        Assert.Null(empty.LatestAt);
        Assert.Equal(["没有本地备份", "云端备份：未配置"], empty.Lines);

        WriteBackup("auto-2026-10-30.zip", new DateTime(2026, 10, 30, 9, 0, 0));
        WriteBackup("auto-2026-11-01.zip", new DateTime(2026, 11, 1, 8, 0, 0));
        WriteBackup("manual-2026-11-01-093000.zip", new DateTime(2026, 11, 1, 9, 30, 0));
        WriteBackup("pre-restore-2026-11-02-101500.zip", new DateTime(2026, 11, 2, 10, 15, 0));
        WriteBackup("notes.zip", new DateTime(2026, 11, 9, 0, 0, 0));
        WriteBackup("auto-2026-11-03.zip.partial", new DateTime(2026, 11, 9, 0, 0, 0));

        var backups = (await OfflineReport()).Backups!;
        Assert.Equal("pre-restore-2026-11-02-101500.zip", backups.Latest);
        Assert.Equal(new DateTime(2026, 11, 2, 10, 15, 0), backups.LatestAt!.Value.LocalDateTime);
        Assert.Contains(backups.Lines, line => line.Contains("pre-restore-2026-11-02-101500.zip", StringComparison.Ordinal));
        Assert.Contains(backups.Lines, line => line.Contains("2026-11-02 10:15", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("models.decision.apiKey", null, null, null, SecretSource.ConfigFile, false, "来自配置文件", "test-key")]
    [InlineData("models.decision.apiKey", null, "TACIT_DECISION_API_KEY", "env-decision-secret", SecretSource.Environment, true, "配置文件中的值未生效", "env-decision-secret")]
    [InlineData("backup.webdav.password", "backup:\n  webdav: { url: https://dav.example/tacit/ }\n", null, null, null, false, "未设置", null)]
    [InlineData("backup.webdav.password", "backup:\n  webdav: { url: https://dav.example/tacit/, username: me }\n", "TACIT_WEBDAV_PASSWORD", "env-webdav-secret", SecretSource.Environment, false, "来自环境变量", "env-webdav-secret")]
    public async Task Secret_sources_report_origin_override_and_redact_values(string key, string? extraConfig, string? envVar, string? envValue, SecretSource? expectedSource, bool expectedOverridden, string expectedLineText, string? redactedValue)
    {
        if (extraConfig is not null) InitReady(extraConfig, withModels: true);
        if (envVar is not null && envValue is not null) Home.EnvironmentVariables[envVar] = envValue;

        var secrets = (await OfflineReport()).Secrets!;
        var item = Assert.Single(secrets.Items, entry => entry.Key == key);
        Assert.Equal(expectedSource, item.Source);
        Assert.Equal(expectedOverridden, item.Overridden);
        Assert.Contains(expectedLineText, Assert.Single(secrets.Lines, line => line.StartsWith(key, StringComparison.Ordinal)));
        var all = string.Join("\n", secrets.Lines);
        if (redactedValue is not null) Assert.DoesNotContain(redactedValue, all);
        Assert.DoesNotContain("test-key", all);
    }

    [Fact]
    public async Task Model_secrets_handle_mixed_sources_missing_keys_and_unconfigured_slots()
    {
        File.WriteAllText(Path.Combine(Home.TacitHome, "config.yaml"), ("language: zh\n" + Models.ModelsYaml(embeddingKey: "emb-config-secret", decisionKey: "test-key")).ReplaceLineEndings("\n"));
        Home.EnvironmentVariables["TACIT_RERANKER_API_KEY"] = "rer-env-secret";

        var mixed = (await OfflineReport()).Secrets!;
        Assert.Equal(["models.embedding.apiKey", "models.reranker.apiKey", "models.decision.apiKey"], mixed.Items.Select(item => item.Key));
        Assert.Equal([SecretSource.ConfigFile, SecretSource.Environment, SecretSource.ConfigFile], mixed.Items.Select(item => item.Source));
        Assert.DoesNotContain("emb-config-secret", string.Join("\n", mixed.Lines));
        Assert.DoesNotContain("rer-env-secret", string.Join("\n", mixed.Lines));

        Home.EnvironmentVariables.Clear();
        File.WriteAllText(Path.Combine(Home.TacitHome, "config.yaml"), ("language: zh\n" + Models.ModelsYaml(decisionKey: string.Empty)).ReplaceLineEndings("\n"));
        var noKeys = await OfflineReport();
        Assert.Null(Assert.Single(noKeys.Secrets!.Items, item => item.Key == "models.embedding.apiKey").Source);
        Assert.Null(noKeys.Config);
        Assert.All(((IStatusColumn)noKeys.Secrets).LineLevels(), level => Assert.Null(level));

        ConfigureEmbeddingOnly();
        Home.EnvironmentVariables["TACIT_DECISION_API_KEY"] = "dec-env-secret";
        var partial = (await OfflineReport()).Secrets!;
        Assert.Equal(["models.embedding.apiKey"], partial.Items.Select(item => item.Key));
        Assert.Equal(
            ["models.embedding.apiKey：未设置（环境变量 TACIT_EMBEDDING_API_KEY 与配置文件都没有）", "models.reranker：未配置，不需要密钥", "models.decision：未配置，不需要密钥", "backup.webdav：未配置，不需要密钥"],
            partial.Lines);
    }

    [Fact]
    public async Task Shared_columns_match_online_and_offline_and_clients_column_formats_history()
    {
        var emptyClients = (await OfflineReport()).Clients!;
        Assert.Equal("客户端", emptyClients.Title);
        Assert.Equal("尚无客户端连接过服务。", Assert.Single(emptyClients.Lines));
        Assert.Empty(emptyClients.Items);
        Assert.All(((IStatusColumn)emptyClients).LineLevels(), level => Assert.Null(level));

        Home.Bind();
        var init = InitDay;
        CommitOn(init.AddDays(2), "consolidate: a");
        WriteBackup("auto-2026-11-01.zip", new DateTime(2026, 11, 1, 8, 0, 0));
        ClockOn(init.AddDays(4));
        Service.RecordClient(new ClientObservation("probe-client", "1.2.3", "2026-07-28", ["sampling"], ["io.example/tasks", "io.example/apps"]));

        var before = Snapshot();
        var running = await Service.Reports.StatusAsync(Endpoint);
        var offline = await OfflineReport();
        Assert.Equal(offline.Bindings!.Lines, running.Bindings!.Lines);
        Assert.Equal(offline.Consolidation!.Lines, running.Consolidation!.Lines);
        Assert.Equal(offline.Consolidation.DaysSince, running.Consolidation.DaysSince);
        Assert.Equal(offline.Pending!.Lines, running.Pending!.Lines);
        Assert.Equal(offline.Backups!.Lines, running.Backups!.Lines);
        Assert.Equal(offline.Secrets!.Lines, running.Secrets!.Lines);
        Assert.Equal(offline.Logs!.Lines, running.Logs!.Lines);
        Assert.Equal(offline.Clients!.Lines, running.Clients!.Lines);
        Assert.Null(offline.Models);
        Assert.NotNull(running.Models);
        Assert.Equal(before, Snapshot());

        var line = Assert.Single(offline.Clients.Lines);
        Assert.StartsWith("probe-client：", line, StringComparison.Ordinal);
        Assert.DoesNotContain("1.2.3", line, StringComparison.Ordinal);
        Assert.Contains("2026-07-28", line, StringComparison.Ordinal);
        Assert.Contains("能力：sampling，扩展：io.example/apps, io.example/tasks", line, StringComparison.Ordinal);

        Service.RecordClient(new ClientObservation("probe-client", "1.2.4", "2026-07-28", ["elicitation"], ["io.example/extra"]));
        Service.RecordClient(new ClientObservation("probe-client", "1.2.4", "2026-07-28", [], []));
        Service.RecordClient(new ClientObservation("minimal-client", "1.0.0", "2025-11-25", [], []));
        CloseService();
        var merged = (await OfflineReport()).Clients!.Lines;
        Assert.Contains(merged, l => l.StartsWith("probe-client：", StringComparison.Ordinal) && l.EndsWith("能力：elicitation, sampling，扩展：io.example/apps, io.example/extra, io.example/tasks", StringComparison.Ordinal));
        Assert.Contains(merged, l => l.StartsWith("minimal-client：", StringComparison.Ordinal) && l.EndsWith("能力：无，扩展：无", StringComparison.Ordinal));
    }
}
