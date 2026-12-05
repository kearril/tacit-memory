using System.Net;
using Microsoft.Extensions.Logging;

namespace TacitMemory.Core.Tests;

public sealed class StatusTests : CoreTestBase
{
    private static readonly Uri Endpoint = new("http://127.0.0.1:18888/mcp");

    public StatusTests() => InitReady(withModels: true);

    private string ConfigPath => Path.Combine(Home.TacitHome, "config.yaml");

    [Fact]
    public async Task Running_service_reports_endpoint_uptime_models_logs_and_no_extra_listener()
    {
        var running = Service;
        Home.Clock.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(7));

        var report = await running.Reports.StatusAsync(Endpoint);
        var service = Assert.IsType<ServiceStatus>(report.Service);
        Assert.True(service.Running);
        Assert.Equal(Endpoint, service.Endpoint);
        Assert.False(string.IsNullOrWhiteSpace(service.Version));
        Assert.Equal(307, service.UptimeSeconds);
        Assert.False(service.OtherProgramAnswered);
        Assert.Null(service.ExtraListener);
        Assert.Equal(new Uri("http://127.0.0.1:18888/ui/"), service.WebAddress);
        Assert.Equal(
            ["运行中", "地址：http://127.0.0.1:18888/mcp", $"版本：{service.Version}", "已运行：5 分钟 7 秒", "Web 界面：http://127.0.0.1:18888/ui/"],
            service.Lines);
        Assert.DoesNotContain(service.Lines, line => line.StartsWith("额外监听", StringComparison.Ordinal));

        var models = Assert.IsType<ModelsStatus>(report.Models);
        Assert.Equal(["embedding", "reranker", "decision"], models.Items.Select(item => item.Role));
        Assert.All(models.Items, item => Assert.Equal(ModelState.Available, item.State));
        Assert.Equal("辅助模型", models.Title);
        Assert.Equal(3, models.Lines.Count);
        Assert.Null(report.Config);

        var logs = report.Logs!;
        Assert.Equal(Path.Combine(Home.TacitHome, "logs"), logs.Directory);
        Assert.Equal(0, logs.Warnings);
        Assert.Equal(0, logs.Errors);
        Assert.Contains("今天没有警告与错误", logs.Lines);
        Assert.Null(((IStatusColumn)logs).LineLevels()[^1]);

        Home.Clock.Advance(TimeSpan.FromDays(1) + TimeSpan.FromHours(1) + TimeSpan.FromMinutes(57) + TimeSpan.FromSeconds(57));
        Assert.Contains("已运行：1 天 2 小时 3 分钟 4 秒", Assert.IsType<ServiceStatus>((await running.Reports.StatusAsync(Endpoint)).Service).Lines);
    }

    [Fact]
    public async Task Model_cooldown_reports_remaining_seconds_recovers_and_coexists_with_unconfigured()
    {
        File.WriteAllText(ConfigPath, $"language: zh\nmodels:\n  embedding: {{ url: '{Models.EmbeddingUrl}', model: double-embedding }}\n  decision: {{ url: '{Models.DecisionUrl}', model: double-decision, apiKey: test-key }}\n");
        Models.EmbeddingDown = true;
        await RecallAsync(query: "部署");
        Home.Clock.Advance(TimeSpan.FromSeconds(10));

        var cooling = Assert.IsType<ModelsStatus>((await Service.Reports.StatusAsync(Endpoint)).Models);
        Assert.Equal(["embedding", "reranker", "decision"], cooling.Items.Select(item => item.Role));
        Assert.Equal(ModelState.CoolingDown, Assert.Single(cooling.Items, item => item.Role == "embedding").State);
        Assert.Equal(20, Assert.Single(cooling.Items, item => item.Role == "embedding").CoolingSeconds);
        Assert.Equal(ModelState.Unconfigured, Assert.Single(cooling.Items, item => item.Role == "reranker").State);
        Assert.Equal(ModelState.Available, Assert.Single(cooling.Items, item => item.Role == "decision").State);
        Assert.Equal(["embedding：冷却中，剩余 20 秒", "reranker：未配置", "decision：可用"], cooling.Lines);
        Assert.Equal(new StatusLevel?[] { StatusLevel.Attention, null, StatusLevel.Ok }, ((IStatusColumn)cooling).LineLevels());

        Home.Clock.Advance(TimeSpan.FromSeconds(20));
        var after = Assert.Single(Assert.IsType<ModelsStatus>((await Service.Reports.StatusAsync(Endpoint)).Models).Items, item => item.Role == "embedding");
        Assert.Equal(ModelState.Available, after.State);
        Assert.Null(after.CoolingSeconds);
    }

    [Fact]
    public async Task Offline_report_and_not_running_hints_distinguish_idle_and_occupied_port()
    {
        var tacit = Home.Tacit();
        var config = tacit.LoadConfig();

        var idleReport = await tacit.OfflineStatus(config);
        var idle = Assert.IsType<ServiceStatus>(idleReport.Service);
        Assert.False(idle.Running);
        Assert.False(idle.OtherProgramAnswered);
        Assert.Equal(Endpoint, idle.Endpoint);
        Assert.Null(idle.Version);
        Assert.Null(idle.UptimeSeconds);
        Assert.Null(idleReport.Models);
        Assert.Null(idleReport.Config);
        Assert.Equal(Path.Combine(Home.TacitHome, "logs"), idleReport.Logs!.Directory);
        Assert.Equal(["服务未运行", "地址：http://127.0.0.1:18888/mcp", "Web 界面：http://127.0.0.1:18888/ui/"], idle.Lines);

        var occupied = Assert.IsType<ServiceStatus>((await tacit.OfflineStatus(config, portAnsweredByOther: true)).Service);
        Assert.False(occupied.Running);
        Assert.True(occupied.OtherProgramAnswered);
        Assert.Equal(
            [$"服务未运行：端口 {config.Port} 已被其他程序占用", $"地址：http://127.0.0.1:{config.Port}/mcp", $"Web 界面：http://127.0.0.1:{config.Port}/ui/"],
            occupied.Lines);

        Assert.Equal("服务未运行，先执行 tacit serve。", tacit.ServiceNotRunningMessage(config.Language, config.Port, portAnsweredByOther: false));
        Assert.Equal(
            $"端口 {config.Port} 已被其他程序占用，常驻服务未运行。请先执行 tacit serve，或在 config.yaml 中修改 server.port。",
            tacit.ServiceNotRunningMessage(config.Language, config.Port, portAnsweredByOther: true));
    }

    [Fact]
    public async Task Logs_column_counts_todays_warnings_and_errors_across_all_report_modes()
    {
        var logs = Path.Combine(Home.TacitHome, "logs");
        Directory.CreateDirectory(logs);
        File.WriteAllText(Path.Combine(logs, $"tacit-{TestHome.Today:yyyyMMdd}.log"), """
            2026-11-02 09:00:00.000 +00:00 WRN 一
            2026-11-02 09:00:01.000 +00:00 INF 二
            2026-11-02 09:00:02.000 +00:00 WRN 三
            2026-11-02 09:00:03.000 +00:00 ERR 四

            """.ReplaceLineEndings("\n"));
        File.WriteAllText(Path.Combine(logs, $"tacit-{TestHome.Today.AddDays(-1):yyyyMMdd}.log"), "2026-11-01 09:00:00.000 +00:00 ERR 昨天\n");
        var tacit = Home.Tacit();

        var running = (await Service.Reports.StatusAsync(Endpoint)).Logs!;
        var offline = (await tacit.OfflineStatus(tacit.LoadConfig())).Logs!;
        File.WriteAllText(ConfigPath, "language: zh\nmodels:\n  embedding: { endpoint: 'nope' }\n");
        var invalid = tacit.InvalidConfigStatus(Assert.Throws<TacitException>(() => tacit.LoadConfig()), tacit.ReadLooseSettings()).Logs!;

        foreach (var column in new[] { running, offline, invalid })
        {
            Assert.Equal(2, column.Warnings);
            Assert.Equal(1, column.Errors);
            Assert.Contains("今天：2 条警告，1 条错误", column.Lines);
            Assert.Equal(StatusLevel.Problem, ((IStatusColumn)column).LineLevels()[^1]);
        }
    }

    [Fact]
    public async Task A_log_that_cannot_be_read_today_leaves_the_counts_unknown_and_says_why()
    {
        var logs = Path.Combine(Home.TacitHome, "logs");
        Directory.CreateDirectory(logs);
        var path = Path.Combine(logs, $"tacit-{TestHome.Today:yyyyMMdd}.log");
        File.WriteAllText(path, "2026-11-02 09:00:00.000 +00:00 ERR 一\n");

        LogsStatus column;
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            column = (await Service.Reports.StatusAsync(Endpoint)).Logs!;

        Assert.Null(column.Warnings);
        Assert.Null(column.Errors);
        Assert.StartsWith("无法读取今天的日志：", column.Lines[^1]);
        Assert.Equal(StatusLevel.Problem, ((IStatusColumn)column).LineLevels()[^1]);
    }

    [Theory]
    [InlineData("language: zh\nmodels:\n  embedding: { endpoint: 'nope' }\nserver:\n  port: 19001\n", 19001, MemoryLanguage.Zh)]
    [InlineData(null, 18888, MemoryLanguage.En)]
    [InlineData("server: { port: 19001\n", 18888, MemoryLanguage.En)]
    [InlineData("server:\n  port: 70000\n", 18888, MemoryLanguage.En)]
    [InlineData("server:\n  port: many\n", 18888, MemoryLanguage.En)]
    [InlineData("models:\n  embedding: { endpoint: 'nope' }\n", 18888, MemoryLanguage.En)]
    [InlineData("language: en\nmodels:\n  embedding: { endpoint: 'nope' }\n", 18888, MemoryLanguage.En)]
    public void Loose_settings_read_valid_port_and_language_or_fall_back_to_defaults(string? yaml, int expectedPort, MemoryLanguage expectedLanguage)
    {
        if (yaml is null)
            File.Delete(ConfigPath);
        else
            File.WriteAllText(ConfigPath, yaml);

        var loose = Home.Tacit().ReadLooseSettings();

        Assert.Equal(expectedPort, loose.Port);
        Assert.Equal(expectedLanguage, loose.Language);
    }

    [Fact]
    public void Invalid_config_status_reports_errors_loose_port_occupied_port_and_language()
    {
        File.WriteAllText(ConfigPath, "language: zh\nmodels:\n  embedding: { endpoint: 'nope' }\nserver:\n  port: 19001\n");
        var tacit = Home.Tacit();
        var error = Assert.Throws<TacitException>(() => tacit.LoadConfig());

        var report = tacit.InvalidConfigStatus(error, tacit.ReadLooseSettings());
        var service = Assert.IsType<ServiceStatus>(report.Service);
        Assert.False(service.Running);
        Assert.False(service.OtherProgramAnswered);
        Assert.Equal(new Uri("http://127.0.0.1:19001/mcp"), service.Endpoint);
        Assert.Equal(["服务未运行", "地址：http://127.0.0.1:19001/mcp", "Web 界面：http://127.0.0.1:19001/ui/"], service.Lines);
        Assert.Null(report.Models);
        Assert.Equal(Path.Combine(Home.TacitHome, "logs"), report.Logs!.Directory);
        var config = Assert.IsType<ConfigStatus>(report.Config);
        Assert.Contains(config.Lines, line => line.Contains("models.embedding.endpoint", StringComparison.Ordinal));
        Assert.Contains(config.Lines, line => line.Contains("models.embedding.url", StringComparison.Ordinal));
        Assert.DoesNotContain(config.Lines, line => line.Contains("models.reranker", StringComparison.Ordinal));

        var occupied = Assert.IsType<ServiceStatus>(tacit.InvalidConfigStatus(error, tacit.ReadLooseSettings(), portAnsweredByOther: true).Service);
        Assert.True(occupied.OtherProgramAnswered);
        Assert.Equal(["服务未运行：端口 19001 已被其他程序占用", "地址：http://127.0.0.1:19001/mcp", "Web 界面：http://127.0.0.1:19001/ui/"], occupied.Lines);

        File.WriteAllText(ConfigPath, "language: en\nmodels:\n  embedding: { endpoint: 'nope' }\n");
        var english = tacit.InvalidConfigStatus(Assert.Throws<TacitException>(() => tacit.LoadConfig()), tacit.ReadLooseSettings());
        Assert.Equal(
            ["The service is not running", "Address: http://127.0.0.1:18888/mcp", "Web interface: http://127.0.0.1:18888/ui/"],
            Assert.IsType<ServiceStatus>(english.Service).Lines);
        Assert.Equal("Config", english.Config!.Title);
    }

    [Fact]
    public async Task Extra_listener_reports_bound_failed_with_warning_and_offline_state()
    {
        var logs = new CapturingLoggerFactory();
        var service = OpenService(logs);

        service.RecordExtraListener(IPAddress.Parse("192.168.1.10"), 18888, failureReason: null);
        var bound = Assert.IsType<ServiceStatus>((await service.Reports.StatusAsync(Endpoint)).Service);
        Assert.Equal("额外监听：http://192.168.1.10:18888/", bound.Lines[^1]);
        Assert.Equal(new ExtraListenerStatus(new Uri("http://192.168.1.10:18888/"), null), bound.ExtraListener);
        Assert.Equal(StatusLevel.Ok, bound.LineLevels()[^1]);

        service.RecordExtraListener(IPAddress.Parse("192.0.2.1"), 18888, "192.0.2.1 不是本机的地址");
        var failed = Assert.IsType<ServiceStatus>((await service.Reports.StatusAsync(Endpoint)).Service);
        Assert.True(failed.Running);
        Assert.Equal("额外监听失败：http://192.0.2.1:18888/，192.0.2.1 不是本机的地址", failed.Lines[^1]);
        Assert.NotNull(failed.ExtraListener!.FailureReason);
        Assert.Equal(StatusLevel.Problem, failed.LineLevels()[^1]);
        Assert.Equal(StatusLevel.Ok, failed.LineLevels()[0]);
        var warning = Assert.Single(logs.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains("http://192.0.2.1:18888/", warning.Message);

        File.AppendAllText(ConfigPath, "server:\n  host: 192.168.1.10\n");
        var tacit = Home.Tacit();
        var offline = Assert.IsType<ServiceStatus>((await tacit.OfflineStatus(tacit.LoadConfig())).Service);
        Assert.False(offline.Running);
        Assert.Equal("额外监听：http://192.168.1.10:18888/（服务未运行）", offline.Lines[^1]);
        Assert.Equal(new ExtraListenerStatus(new Uri("http://192.168.1.10:18888/"), null), offline.ExtraListener);
        Assert.Equal([StatusLevel.Attention, StatusLevel.Attention, null, null], offline.LineLevels());
    }
}
