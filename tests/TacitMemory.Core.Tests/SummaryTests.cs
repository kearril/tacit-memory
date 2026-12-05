namespace TacitMemory.Core.Tests;

public sealed class SummaryTests : CoreTestBase
{
    public SummaryTests() => InitReady(withModels: true);

    private string MonthPath(string month = "2026-11") => Path.Combine(Memory, "recent", month + ".md");
    private void WriteMonth(string text, string month = "2026-11") => WriteMemoryFile($"recent/{month}.md", text);
    private Task<ToolResult> Write(string text) => Service.Tools.WriteRecentAsync(new WriteRecentRequest { Text = text });

    [Fact]
    public async Task Week_month_and_cross_year_summaries_are_recalled_with_period_filters_and_case_insensitive_heading()
    {
        WriteMonth("## 2026-11-02\n- 想清楚了画像的分工\n\n## summary\n- 2026-W45：本周整理了画像与记忆结构\n- 2026-11：十一月主要在做记忆重设计\n");
        // 2026-W53 spans 2026-12-28..2027-01-03 (Thursday is 2026-12-31, so it lives in 2026-12.md).
        WriteMonth("## Summary\n- 2026-W53：跨年的一周\n", month: "2026-12");

        var week = await RecallAsync(query: "画像", kind: "activities");
        Assert.False(week.IsError, week.Text);
        Assert.Contains("summary, week starting 2026-11-02", week.Text);
        Assert.Contains("2026-W45：本周整理了画像与记忆结构", week.Text);
        Assert.Contains("想清楚了画像的分工", week.Text);

        var month = await RecallAsync(query: "重设计", kind: "activities");
        Assert.Contains("summary, month starting 2026-11-01", month.Text);
        Assert.Contains("2026-11：十一月主要在做记忆重设计", month.Text);

        // Excluded from pages, workstream filter, and dates outside period; included within period.
        Assert.DoesNotContain("summary,", (await RecallAsync(query: "画像", kind: "pages")).Text);
        Assert.DoesNotContain("summary,", (await RecallAsync(query: "画像", kind: "activities", workstream: "my-app")).Text);
        Assert.DoesNotContain("summary,", (await RecallAsync(query: "画像", kind: "activities", from: "2026-10-01", to: "2026-10-31")).Text);
        Assert.Contains("summary, week starting 2026-11-02", (await RecallAsync(query: "画像", kind: "activities", from: "2026-11-08", to: "2026-11-08")).Text);

        var newYearsDay = await RecallAsync(query: "跨年", kind: "activities", from: "2027-01-01", to: "2027-01-01");
        Assert.Contains("2026-W53：跨年的一周", newYearsDay.Text);
        Assert.Contains("summary, week starting 2026-12-28", newYearsDay.Text);
        Assert.DoesNotContain("跨年的一周", (await RecallAsync(query: "跨年", kind: "activities", from: "2027-01-04", to: "2027-01-10")).Text);
    }

    [Fact]
    public async Task Summary_is_excluded_from_same_topic_check_preserved_on_writes_and_synced_after_hand_edit()
    {
        WriteMonth("## 2026-11-02\n- 早上的活动\n\n## Summary\n- 2026-W45：汇总里的一句话不该被比对\n- 2026-11：本月\n");
        IReadOnlyDictionary<string, string>? offered = null;
        Models.Choose = (_, options) =>
        {
            offered = options;
            return options.Keys.ToDictionary(key => key, _ => 0.0);
        };

        await Write("下午的活动");

        Assert.NotNull(offered);
        Assert.Contains(offered!.Values, t => t.Contains("早上的活动", StringComparison.Ordinal));
        Assert.DoesNotContain(offered.Values, t => t.Contains("汇总里的一句话", StringComparison.Ordinal));
        Assert.Equal(
            "## 2026-11-02\n- 早上的活动\n- 下午的活动\n  <!-- on test-machine -->\n\n## Summary\n- 2026-W45：汇总里的一句话不该被比对\n- 2026-11：本月\n",
            File.ReadAllText(MonthPath()));

        // Hand-edited summary reaches the index on the next write.
        WriteMonth("## 2026-11-02\n- 最早的活动\n\n## Summary\n- 2026-W45：记忆结构在这一周定下来\n");
        await Write("之后的一件事");
        Assert.Contains("2026-W45：记忆结构在这一周定下来", (await RecallAsync(query: "记忆结构", kind: "activities")).Text);
    }

    [Fact]
    public async Task Missing_day_heading_is_inserted_above_summary_section()
    {
        WriteMonth("## Summary\n- 2026-W45：本周\n- 2026-11：本月\n");

        await Write("第一件事");

        Assert.Equal(
            "## 2026-11-02\n- 第一件事\n  <!-- on test-machine -->\n\n## Summary\n- 2026-W45：本周\n- 2026-11：本月\n",
            File.ReadAllText(MonthPath()));
    }
}
