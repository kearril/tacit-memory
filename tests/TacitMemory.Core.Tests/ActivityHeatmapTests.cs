using System.Text;

namespace TacitMemory.Core.Tests;

public sealed class ActivityHeatmapTests : IDisposable
{
    private readonly TestHome _home = new();
    private readonly MemoryService _service;

    public ActivityHeatmapTests()
    {
        _home.InitReady();
        _service = _home.Tacit().OpenService(_ => { }, new CapturingLoggerFactory());
    }

    public void Dispose()
    {
        _service.Dispose();
        _home.Dispose();
    }

    private string Recent => Path.Combine(_home.DefaultMemory, "recent");

    private void WriteMonth(string month, string text)
    {
        Directory.CreateDirectory(Recent);
        File.WriteAllText(Path.Combine(Recent, month + ".md"), text.ReplaceLineEndings("\n"), new UTF8Encoding(false));
    }

    private void Commit(string subject, DateOnly day) =>
        TestHome.Git(
            _home.DefaultMemory,
            "-c", "user.name=test", "-c", "user.email=test@example.com",
            "commit", "--allow-empty", "-m", subject, $"--date={day:yyyy-MM-dd}T12:00:00");

    [Fact]
    public async Task Activities_count_once_by_workstream_or_unlabeled_across_month_files()
    {
        WriteMonth("2026-10", """
            ## 2026-10-30
            - [alpha] 第一条
              续行不计
              <!-- 来源「对话」 -->
            - [alpha] 第二条
            - [my-app] 第三条
            - 没有标注的一条

            ## Summary
            - 2026-W44：汇总不计
            """);
        WriteMonth("2026-11", """
            ## 2026-11-02
            - [my-app] 今天
            ## 2026-11-03
            - [my-app] 明天之后不返回
            """);

        var report = await _service.Reports.ActivityAsync();

        Assert.Equal(new DateOnly(2025, 11, 3), report.From);
        Assert.Equal(new DateOnly(2026, 11, 2), report.To);
        Assert.Equal([new DateOnly(2026, 10, 30), new DateOnly(2026, 11, 2)], report.Days.Select(day => day.Day));
        Assert.Equal([new WorkstreamCount("alpha", 2), new WorkstreamCount("my-app", 1)], report.Days[0].Workstreams);
        Assert.Equal(1, report.Days[0].Unlabeled);
        Assert.Equal([new WorkstreamCount("my-app", 1)], report.Days[1].Workstreams);
        Assert.Empty(report.SkippedFiles);
    }

    [Fact]
    public async Task Window_starts_52_weeks_before_this_week_and_earlier_files_are_not_opened()
    {
        WriteMonth("2025-11", """
            ## 2025-11-02
            - 窗口之前一天
            ## 2025-11-03
            - 窗口第一天
            """);
        // Invalid UTF-8 before the window: must not be opened or reported as skipped.
        File.WriteAllBytes(Path.Combine(Recent, "2025-10.md"), [0x23, 0x23, 0x20, 0xC3, 0x28]);

        var report = await _service.Reports.ActivityAsync();

        var day = Assert.Single(report.Days);
        Assert.Equal(new DateOnly(2025, 11, 3), day.Day);
        Assert.Equal(1, day.Unlabeled);
        Assert.Empty(report.SkippedFiles);
    }

    [Fact]
    public async Task Non_utf8_month_file_is_skipped_and_named_while_other_months_count()
    {
        Directory.CreateDirectory(Recent);
        File.WriteAllBytes(Path.Combine(Recent, "2026-09.md"), [0x23, 0x23, 0x20, 0xC3, 0x28]);
        WriteMonth("2026-10", """
            ## 2026-10-01
            - [my-app] 照常计数
            """);

        var report = await _service.Reports.ActivityAsync();

        Assert.Equal(["recent/2026-09.md"], report.SkippedFiles);
        Assert.Equal(new DateOnly(2026, 10, 1), Assert.Single(report.Days).Day);
    }

    [Fact]
    public async Task Consolidation_days_collect_unique_consolidate_commits_inside_the_window()
    {
        Commit("consolidate: 窗口之前", new DateOnly(2025, 10, 1));
        Commit("consolidate: 第一次", new DateOnly(2026, 10, 20));
        Commit("consolidate: 同一天第二次", new DateOnly(2026, 10, 20));
        Commit("record: 不是整理", new DateOnly(2026, 10, 21));
        Commit("consolidate: 第二次", new DateOnly(2026, 10, 27));

        var report = await _service.Reports.ActivityAsync();

        Assert.Equal([new DateOnly(2026, 10, 20), new DateOnly(2026, 10, 27)], report.ConsolidationDays);
        Assert.False(report.HistoryUnreadable);
    }

    [Fact]
    public async Task Unreadable_git_history_sets_flag_and_still_counts_activity_days()
    {
        WriteMonth("2026-10", """
            ## 2026-10-30
            - 照常计数
            """);
        Directory.Move(Path.Combine(_home.DefaultMemory, ".git"), Path.Combine(_home.DefaultMemory, ".git-moved"));

        var report = await _service.Reports.ActivityAsync();

        Assert.True(report.HistoryUnreadable);
        Assert.Empty(report.ConsolidationDays);
        Assert.Single(report.Days);
    }

    [Fact]
    public async Task Empty_activity_log_returns_empty_window()
    {
        var report = await _service.Reports.ActivityAsync();

        Assert.Equal(new DateOnly(2025, 11, 3), report.From);
        Assert.Equal(new DateOnly(2026, 11, 2), report.To);
        Assert.Empty(report.Days);
        Assert.Empty(report.SkippedFiles);
    }
}
