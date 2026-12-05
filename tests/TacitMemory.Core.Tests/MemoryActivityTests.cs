using System.Text.RegularExpressions;

namespace TacitMemory.Core.Tests;

public sealed class MemoryActivityTests : CoreTestBase
{
    public MemoryActivityTests() => InitReady();

    private void WriteMonth(string month, string text) => WriteMemoryFile($"recent/{month}.md", text);

    [Fact]
    public async Task Months_and_month_detail_group_days_sources_machine_summaries_and_handle_missing_or_malformed()
    {
        // Current month without file is empty; missing past month is not found.
        var emptyCurrent = await Service.Browse.ActivityMonthAsync(TestHome.Today.ToString("yyyy-MM"));
        Assert.Empty(emptyCurrent.Days);
        Assert.Empty(emptyCurrent.Summaries);
        Assert.Equal(TacitError.MemoryNotFound, (await Assert.ThrowsAsync<TacitException>(() => Service.Browse.ActivityMonthAsync("2025-01"))).Error);

        WriteMonth("2026-09", "## 2026-09-03\n- 九月的一条\n");
        WriteMonth("2026-10", """
            ## 2026-10-05
            - [my-app] 发版完成，因为测试都过了
              <!-- on dev-box quote「确认发布」 -->
            - 一条没有主线的
            ## 2026-10-30
            - [my-app] 修了回滚
            ## Summary
            - 2026-W41：一周的汇总
            - 2026-10：一个月的汇总
            """);
        WriteMonth("2026-11", "## 2026-11-01\n- 十一月的一条\n");
        WriteMemoryFile("recent/notes.md", "不是月份文件\n");

        var months = await Service.Browse.ActivityMonthsAsync();
        Assert.Equal(["2026-11", "2026-10", "2026-09"], months.Months);
        Assert.Equal(TestHome.Today.ToString("yyyy-MM"), months.Current);

        var month = await Service.Browse.ActivityMonthAsync("2026-10");
        Assert.Equal("2026-10", month.Month);
        Assert.EndsWith(Path.Combine("recent", "2026-10.md"), month.File.Path);
        Assert.Empty(month.File.Problems);
        Assert.Equal(["2026-10-05", "2026-10-30"], month.Days.Select(d => d.Date));
        var first = month.Days[0].Activities;
        Assert.Equal(("my-app", "发版完成，因为测试都过了", "dev-box"), (first[0].Workstream, first[0].Text, first[0].Machine));
        Assert.Empty(first[0].Lines);
        Assert.Equal([new SourceView(null, "确认发布")], first[0].Sources);
        Assert.Matches("^[0-9a-f]{6}$", first[0].Code);
        Assert.Equal(((string?)null, (string?)null), (first[1].Workstream, first[1].Machine));
        Assert.Empty(first[1].Sources);
        Assert.Equal(["week", "month"], month.Summaries.Select(s => s.Kind));
        Assert.Equal(("2026-W41", "2026-10-05", "2026-10-11", "一周的汇总"), (month.Summaries[0].Label, month.Summaries[0].First, month.Summaries[0].Last, month.Summaries[0].Text));

        // Malformed file reports line problems while still parsing valid days.
        WriteMonth("2026-08", "- 在日期标题之前\n## 2026/08/05\n- 日期写错了\n## 2026-08-06\n- 照常读出\n");
        var bad = await Service.Browse.ActivityMonthAsync("2026-08");
        Assert.Equal([1, 2, 3], bad.File.Problems.Select(p => p.Line));
        Assert.Equal("照常读出", Assert.Single(Assert.Single(bad.Days).Activities).Text);
    }

    [Theory]
    [InlineData("2026-13")]
    [InlineData("2026-1")]
    [InlineData("latest")]
    public async Task Invalid_month_format_is_refused(string month)
    {
        Assert.Equal(TacitError.RequestInvalid, (await Assert.ThrowsAsync<TacitException>(() => Service.Browse.ActivityMonthAsync(month))).Error);
    }

    [Fact]
    public async Task Codes_match_write_recent_and_usage_counts_isolate_browse_and_trace_from_recall()
    {
        var written = await Service.Tools.WriteRecentAsync(new WriteRecentRequest { Text = "核对恢复演练的备份清单", Workstream = "my-app" });
        var other = await Service.Tools.WriteRecentAsync(new WriteRecentRequest { Text = "调整日志轮转天数" });
        var code = Regex.Match(written.Text, @"\[([0-9a-f]{6}(?:-\d+)?)\]").Groups[1].Value;
        var otherCode = Regex.Match(other.Text, @"\[([0-9a-f]{6}(?:-\d+)?)\]").Groups[1].Value;

        var month = await Service.Browse.ActivityMonthAsync(TestHome.Today.ToString("yyyy-MM"));
        Assert.Contains(month.Days.SelectMany(d => d.Activities), a => a.Code == code);
        Assert.Equal(0, (await Service.ActivityCountsAsync(TestHome.Today))[code]);

        await RecallAsync(query: "恢复演练的备份清单");
        var afterRecall = await Service.ActivityCountsAsync(TestHome.Today);
        Assert.Equal(1, afterRecall[code]);
        Assert.Equal(0, afterRecall[otherCode]);

        // Browse and trace must not increment usage counts.
        await Service.Browse.ActivityMonthsAsync();
        await Service.Browse.ActivityMonthAsync(TestHome.Today.ToString("yyyy-MM"));
        await Service.Browse.TraceRecallAsync(new RecallTraceRequest("恢复演练的备份清单"));
        Assert.Equal(afterRecall, await Service.ActivityCountsAsync(TestHome.Today));
    }

    [Fact]
    public async Task Identical_activity_text_across_months_does_not_fail_browse()
    {
        WriteMonth("2026-10", "## 2026-10-15\n- [my-app] 复核备份校验清单\n");
        WriteMonth("2026-11", "## 2026-11-15\n- [my-app] 复核备份校验清单\n");
        await Service.Maintenance.ReindexAsync();

        var month = await Service.Browse.ActivityMonthAsync("2026-11");
        Assert.Equal("复核备份校验清单", Assert.Single(Assert.Single(month.Days).Activities).Text);
    }
}
