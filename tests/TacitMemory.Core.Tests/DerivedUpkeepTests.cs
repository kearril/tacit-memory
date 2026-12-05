using System.Collections.Concurrent;
using TacitMemory.Core.Logging;
using TacitMemory.Core.Maintenance;
using TacitMemory.Core.Upkeep;

namespace TacitMemory.Core.Tests;

public sealed class DerivedUpkeepTests : IDisposable
{
    private const string Page = "tacit-memory/db-upgrade";

    private readonly TestHome _home = TestHome.WithManualSources();
    private readonly ConcurrentQueue<string> _notices = new();

    public DerivedUpkeepTests() => _home.InitReady();

    public void Dispose() => _home.Dispose();

    private string Memory => _home.DefaultMemory;
    private string PageFile => Path.Combine(Memory, "pages", "tacit-memory", "db-upgrade.md");
    private MemoryService Open() => _home.Tacit().OpenService(_notices.Enqueue, NullLoggerFactory.Instance);
    private bool IndexSyncReported() => _notices.Any(notice => notice.Contains("同步检索索引失败", StringComparison.Ordinal));

    private static WritePageRequest Create() => new()
    {
        Op = "create",
        Type = ToolValues.PageTypes.Incident,
        Page = Page,
        Title = "数据库升级后扩展丢失",
        Aliases = ["全文检索插件失效", "升级后搜索不到中文"],
        Sections = [new("现象", "升级后中文搜索没有结果。"), new("根因", "PGroonga 扩展没有随升级重装。")],
    };

    private async Task SeedPageAsync()
    {
        using var first = Open();
        Assert.False((await first.Tools.WritePageAsync(Create())).IsError);
    }

    private async Task StepRetriesAsync(MemoryService service, int count, Func<bool>? assertNoNotice = null)
    {
        for (var retry = 1; retry <= count; retry++)
        {
            if (assertNoNotice is not null)
                Assert.False(assertNoNotice());
            _home.Clock.Elapse(DerivedUpkeep.Debounce);
            await service.SettledAsync();
        }
    }

    [Fact]
    public async Task Held_file_index_sync_retries_five_times_resets_on_new_change_and_reports_once()
    {
        await SeedPageAsync();
        using var service = Open();

        using (new FileStream(PageFile, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            _home.Sources!.MemoryChanged($"pages/{Page}.md");
            await service.SettledAsync();
            await StepRetriesAsync(service, DerivedUpkeep.RetryLimit - 1, IndexSyncReported);

            // A new change mid-retry restarts the retry budget.
            _home.Sources.MemoryChanged($"pages/{Page}.md");
            await service.SettledAsync();
            await StepRetriesAsync(service, DerivedUpkeep.RetryLimit, IndexSyncReported);
        }

        Assert.Single(_notices, notice => notice.Contains("同步检索索引失败", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Held_file_index_sync_catches_up_on_release_and_after_give_up_even_after_failed_full_sync()
    {
        await SeedPageAsync();
        using var service = Open();
        var updated1 = File.ReadAllText(PageFile).Replace("升级后中文搜索没有结果。", "升级后中文搜索没有结果，Zhparser 也失效。", StringComparison.Ordinal);

        using (var held = new FileStream(PageFile, FileMode.Truncate, FileAccess.Write, FileShare.None))
        {
            using (var writer = new StreamWriter(held, leaveOpen: true))
                writer.Write(updated1);
            _home.Sources!.MemoryChanged($"pages/{Page}.md");
            await service.SettledAsync();
        }
        _home.Clock.Elapse(DerivedUpkeep.Debounce);
        await service.SettledAsync();
        Assert.False(IndexSyncReported());
        Assert.Contains(Page, (await service.Tools.RecallAsync(new RecallRequest { Query = "Zhparser" })).Text);

        var updated2 = updated1.Replace("Zhparser", "PgroongaRetry", StringComparison.Ordinal);
        using (var held = new FileStream(PageFile, FileMode.Truncate, FileAccess.Write, FileShare.None))
        {
            using (var writer = new StreamWriter(held, leaveOpen: true))
                writer.Write(updated2);
            _home.Sources!.MemoryChanged($"pages/{Page}.md");
            await service.SettledAsync();
            await StepRetriesAsync(service, DerivedUpkeep.RetryLimit);
            await Record.ExceptionAsync(() => service.Tools.ConsolidationReportAsync());
        }
        Assert.True(IndexSyncReported());
        Assert.Contains(Page, (await service.Tools.RecallAsync(new RecallRequest { Query = "PgroongaRetry" })).Text);
    }

    [Fact]
    public async Task Prompt_reload_retries_held_file_five_times_then_reports_once()
    {
        var rules = Path.Combine(_home.TacitHome, "prompts", "rules.md");
        File.WriteAllText(rules, "- 用户纠正或打断 Agent\n");
        using var service = Open();

        using (new FileStream(rules, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            _home.Sources!.PromptsChanged();
            await service.SettledAsync();
            await StepRetriesAsync(service, DerivedUpkeep.RetryLimit, () => _notices.Any(n => n.Contains("提示词文档的修改未生效", StringComparison.Ordinal)));
        }

        Assert.Single(_notices, notice => notice.Contains("提示词文档的修改未生效", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Direct_reads_activities_maintenance_flush_and_lost_events_stay_consistent()
    {
        File.WriteAllText(Path.Combine(Memory, "persona.md"), "## Profile\n- 系统：Windows 11\n");
        _home.Bind();
        var agents = Path.Combine(_home.UserHome, ".omp", "agent", "AGENTS.md");
        using var service = Open();

        // Activity writes succeed even while persona.md is locked.
        Assert.False((await service.Tools.WriteRecentAsync(new WriteRecentRequest { Text = "核对恢复演练的备份清单" })).IsError);
        using (new FileStream(Path.Combine(Memory, "persona.md"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.False((await service.Tools.WriteRecentAsync(new WriteRecentRequest { Text = "调整日志轮转天数" })).IsError);

        // Unnotified page edit is still picked up by workstream brief.
        Assert.False((await service.Tools.WritePageAsync(Create())).IsError);
        File.WriteAllText(PageFile, File.ReadAllText(PageFile).Replace("title: 数据库升级后扩展丢失", "title: 数据库升级后两个扩展都丢失", StringComparison.Ordinal));
        Assert.Contains("数据库升级后两个扩展都丢失", (await service.Tools.RecallAsync(new RecallRequest { Workstream = "tacit-memory" })).Text);

        // Scheduled render flushes before maintenance without waiting for debounce.
        File.WriteAllText(Path.Combine(Memory, "persona.md"), "## Profile\n- 系统：Windows 12\n");
        _home.Sources!.MemoryChanged("persona.md");
        await service.Maintenance.ReindexAsync();
        Assert.Contains("- 系统：Windows 12\n", File.ReadAllText(agents));

        // Changed activity file appears in next instructions; EventsLost refreshes everything.
        var recentPath = Path.Combine(Memory, "recent", $"{TestHome.Today:yyyy-MM}.md");
        File.WriteAllText(recentPath, $"## {TestHome.Today:yyyy-MM-dd}\n- 导出脚本改用按月分文件导出，因为单个文件太大。\n");
        _home.Sources.MemoryChanged($"recent/{TestHome.Today:yyyy-MM}.md");
        Assert.Contains("改用按月分文件导出", await service.Tools.ServerInstructionsAsync());

        File.WriteAllText(Path.Combine(Memory, "persona.md"), "## Profile\n- 系统：Linux\n");
        _home.Sources.EventsLost();
        await service.SettledAsync();
        Assert.Contains("- 系统：Linux\n", File.ReadAllText(agents));
        Assert.Contains("按月分文件导出", (await service.Tools.RecallAsync(new RecallRequest { Query = "按月分文件", Kind = "activities" })).Text);
    }

    [Fact]
    public async Task A_change_the_upkeep_fails_to_take_is_reported_and_does_not_reach_the_watcher()
    {
        var notices = new ConcurrentQueue<string>();
        var options = _home.Options() with { Time = new RefusingTime() };
        var log = new ServiceLog(NullLogger.Instance, MemoryLanguage.Zh, notices.Enqueue);
        using var gate = new MaintenanceGate();
        using var upkeep = new DerivedUpkeep(options, log, gate, () => throw new InvalidOperationException("no runtime"));
        using var watch = new FileSourceWatch(Memory, _home.TacitHome, upkeep, log);

        File.WriteAllText(Path.Combine(Memory, "persona.md"), "## Profile\n- 系统：Windows 11\n");

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!notices.Any(notice => notice.Contains("timer refused", StringComparison.Ordinal)))
        {
            Assert.True(DateTime.UtcNow < deadline, "the watcher did not report the failure within 10 s");
            await Task.Delay(50);
        }
        Assert.StartsWith("后台任务失败：", notices.First(notice => notice.Contains("timer refused", StringComparison.Ordinal)));
    }

    private sealed class RefusingTime : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) => new Refusing();

        private sealed class Refusing : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => throw new InvalidOperationException("timer refused");
            public void Dispose() { }
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
