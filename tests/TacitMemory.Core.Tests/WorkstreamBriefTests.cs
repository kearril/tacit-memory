using System.Globalization;
using System.Text.RegularExpressions;

namespace TacitMemory.Core.Tests;

public sealed class WorkstreamBriefTests : CoreTestBase
{
    private DateOnly _day = TestHome.Today;

    private void GoTo(string date)
    {
        var target = DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        Home.Clock.Advance(TimeSpan.FromDays(target.DayNumber - _day.DayNumber));
        _day = target;
    }

    private Task<ToolResult> Create(string page, string type, string title, params (string Name, string Body)[] sections) =>
        CreatePageAsync(page, title, type: type, aliases: ["别名一", "别名二"], sections: [.. sections.Select(s => new PageSectionInput(s.Name, s.Body))]);

    private Task<ToolResult> Activity(string text, string? workstream = null) =>
        Service.Tools.WriteRecentAsync(new WriteRecentRequest { Text = text, Workstream = workstream });

    private static int Position(string text, string marker)
    {
        var at = text.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(at >= 0, $"\"{marker}\" is missing from:\n{text}");
        return at;
    }

    [Fact]
    public async Task Brief_orders_sections_groups_pages_by_type_date_and_usage_and_separates_overturned_and_open_items()
    {
        InitReady();
        await Service.Tools.WritePersonaAsync(new WritePersonaRequest { Op = "add", Section = ToolValues.PersonaSections.WorkingRules, Scope = "workstream:my-app", Text = "发版前先跑全量测试 → 避免漏测", Source = "发版前必须跑全量" });
        await Service.Tools.WritePersonaAsync(new WritePersonaRequest { Op = "add", Section = ToolValues.PersonaSections.WorkingRules, Scope = "workstream:other-app", Text = "other workstream rule → elsewhere", Source = "别的项目" });

        await Create("my-app/a-choice", ToolValues.PageTypes.Decision, "甲决定", ("背景", "甲的理由。"));
        await Create("my-app/b-choice", ToolValues.PageTypes.Decision, "乙决定", ("背景", "乙的理由。"));
        await Create("my-app/old-choice", ToolValues.PageTypes.Decision, "旧决定", ("背景", "旧的理由。"), ("Overturned", "被 my-app/replace-sqlite 取代。"));
        await Create("my-app/db-upgrade", ToolValues.PageTypes.Incident, "数据库升级后扩展丢失", ("现象", "升级后搜不到中文。"), ("Leftovers", "- 不该出现在未决事项里"));
        await RecallAsync(page: "my-app/b-choice");
        GoTo("2026-11-03");
        await Create("my-app/release-0-9", ToolValues.PageTypes.Work, "发版 0.9", ("记录", "发版过程。"), ("Leftovers", "- 回填任务还没跑\n- 通知用户升级"));
        await Create("my-app/release-1-0", ToolValues.PageTypes.Work, "发版 1.0", ("记录", "发版过程。"), ("遗留", "- 写成中文小节名的遗留"));
        GoTo("2026-11-04");
        await Create("my-app/ci", ToolValues.PageTypes.Entity, "CI 流水线", ("入口", "见 ~/infra/ci.md。"));
        GoTo("2026-11-05");
        await Create("my-app/replace-sqlite", ToolValues.PageTypes.Decision, "改用 SQLite 向量表", ("背景", "向量检索需要。"));
        WriteMemoryFile("pages/my-app/legacy.md", "---\ntitle: 旧页\naliases: [别名一, 别名二]\ndates: { first: 2026-10-01, last: 2026-10-05 }\n---\n\n## 现象\n旧页的内容。\n");
        WriteMemoryFile("recent/2026-11.md", "## 2026-11-02\n- [my-app] 最近的活动丙\n\n## Summary\n- 2026-W45：本周小结丁\n");

        var text = (await RecallAsync(workstream: "my-app")).Text;

        // Documented section order: header < conventions < open items < pages < activities < summary.
        var pName = Position(text, "Workstream brief: my-app");
        var pConv = Position(text, "发版前先跑全量测试");
        var pOpen = Position(text, "Open items");
        var pDec = Position(text, "Decisions");
        var pInc = Position(text, "Incidents");
        var pWork = Position(text, "\nWork:");
        var pEnt = Position(text, "Entities");
        var pUnt = Position(text, "Untyped");
        var pAct = Position(text, "最近的活动丙");
        var pSum = Position(text, "本周小结丁");
        Assert.True(pName < pConv && pConv < pOpen && pOpen < pDec && pDec < pInc && pInc < pWork && pWork < pEnt && pEnt < pUnt && pUnt < pAct && pAct < pSum, text);

        // Decisions ordered newest first, then by usage count on same date.
        Assert.True(Position(text, "- my-app/replace-sqlite") < Position(text, "- my-app/b-choice"));
        Assert.True(Position(text, "- my-app/b-choice") < Position(text, "- my-app/a-choice"));
        Assert.Contains("- my-app/replace-sqlite: 改用 SQLite 向量表 (aliases: 别名一, 别名二) (last changed 2026-11-05)", text);
        Assert.Contains("- my-app/legacy: 旧页", text);

        // Overturned decision collapses to identifier-only line; open items only from Work "Leftovers".
        Assert.Contains("Overturned: my-app/old-choice", text);
        Assert.DoesNotContain("- my-app/old-choice:", text);
        Assert.DoesNotContain("旧决定", text);
        Assert.Contains("回填任务还没跑", text);
        Assert.Contains("通知用户升级", text);
        Assert.Contains("my-app/release-0-9", text[pOpen..]);
        Assert.DoesNotContain("不该出现在未决事项里", text);
        Assert.DoesNotContain("写成中文小节名的遗留", text);
        Assert.DoesNotContain("other workstream rule", text);
    }

    [Fact]
    public async Task Activities_cap_at_last_3_weekly_summary_matches_active_week_and_date_range_controls_counts()
    {
        InitReady();
        WriteMemoryFile("recent/2026-10.md", "## 2026-10-28\n- [my-app] 十月末的活动\n\n## Summary\n- 2026-W44：第四十四周小结甲\n");
        await Create("my-app/early-page", ToolValues.PageTypes.Decision, "早期页", ("背景", "早期。"));
        await Activity("活动一", workstream: "my-app");
        GoTo("2026-11-03");
        await Activity("活动二", workstream: "my-app");
        GoTo("2026-11-04");
        await Activity("活动三", workstream: "my-app");
        await Activity("别的项目的活动", workstream: "other-app");
        await Activity("没有项目的活动");
        GoTo("2026-11-05");
        await Create("my-app/recent-page", ToolValues.PageTypes.Decision, "近期页", ("背景", "近期。"));
        await Activity("活动四", workstream: "my-app");
        await Activity("活动五", workstream: "my-app");
        File.AppendAllText(Path.Combine(Memory, "recent", "2026-11.md"), "\n## 2026-11-10\n- [other-app] 别的项目\n\n## Summary\n- 2026-W46：第四十六周小结乙\n");

        var full = (await RecallAsync(workstream: "my-app")).Text;
        Assert.Matches(new Regex(@"- 2026-11-05 \(test-machine\) \[[^\]]+\] 活动五"), full);
        Assert.True(Position(full, "活动五") < Position(full, "活动四") && Position(full, "活动四") < Position(full, "活动三"));
        Assert.DoesNotContain("活动二", full);
        Assert.DoesNotContain("活动一", full);
        Assert.DoesNotContain("别的项目的活动", full);
        Assert.DoesNotContain("没有项目的活动", full);
        Assert.Contains("2026-W44：第四十四周小结甲", full);
        Assert.DoesNotContain("2026-W46", full);

        // Date range filters pages and activities, and only listed pages increment usage count.
        var beforeCounts = await Service.PageCountsAsync();
        var ranged = (await RecallAsync(workstream: "my-app", from: "2026-11-05", to: "2026-11-06")).Text;
        await RecallAsync(workstream: "my-app", from: "2026-11-05", to: "2026-11-06");
        Assert.Contains("近期页", ranged);
        Assert.DoesNotContain("早期页", ranged);
        Assert.Contains("活动五", ranged);
        Assert.DoesNotContain("活动三", ranged);
        var afterCounts = await Service.PageCountsAsync();
        Assert.Equal(beforeCounts["my-app/recent-page"] + 2, afterCounts["my-app/recent-page"]);
        Assert.Equal(beforeCounts["my-app/early-page"], afterCounts["my-app/early-page"]);
    }

    [Fact]
    public async Task Established_unestablished_empty_and_kind_refusal_cases_are_handled()
    {
        InitReady();
        await Create("other-app/unrelated", ToolValues.PageTypes.Decision, "别的项目", ("背景", "别的。"));
        Assert.Equal("No relevant memory.", (await RecallAsync(workstream: "my-app")).Text);

        WriteMemoryFile("workstreams.md", "## Workstream\n### my-app\nBackground: 一个应用。\n");
        Assert.StartsWith("Workstream brief: my-app\nBackground: 一个应用。", (await RecallAsync(workstream: "my-app")).Text);

        await Create("my-app/use-pgroonga", ToolValues.PageTypes.Decision, "采用 PGroonga", ("背景", "中文检索需要它。"));
        var noRecent = (await RecallAsync(workstream: "my-app")).Text;
        Assert.StartsWith("Workstream brief: my-app\nBackground: 一个应用。\n\n", noRecent);
        Assert.DoesNotContain("Recent:", noRecent);

        WriteMemoryFile("workstreams.md", "## Workstream\n### my-app\nBackground: 一个应用。\nRecent: 在收尾。\n");
        Assert.StartsWith("Workstream brief: my-app\nBackground: 一个应用。\nRecent: 在收尾。\n", (await RecallAsync(workstream: "my-app")).Text);

        WriteMemoryFile("workstreams.md", "## Workstream\n### other\nBackground: 别的。\n");
        var unestablished = (await RecallAsync(workstream: "my-app")).Text;
        Assert.StartsWith("Workstream brief: my-app\n", unestablished);
        Assert.DoesNotContain("Background:", unestablished);
        Assert.Contains("采用 PGroonga", unestablished);

        var withKind = await RecallAsync(workstream: "my-app", kind: ToolValues.RecallKinds.Pages);
        Assert.True(withKind.IsError);
        Assert.StartsWith("Refused: ", withKind.Text);
        Assert.Contains("kind", withKind.Text);
        Assert.Contains("Next step: ", withKind.Text);
        Assert.DoesNotContain("Workstream brief", withKind.Text);
    }

    [Fact]
    public async Task Brief_exceeding_limit_drops_oldest_pages_first_and_truncates_fixed_parts_when_needed()
    {
        InitReady("limits: { brief: 500 }\n");
        for (var i = 0; i < 6; i++)
        {
            if (i > 0)
                GoTo(TestHome.Today.AddDays(i).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            await Create($"my-app/choice-{i}", ToolValues.PageTypes.Decision, $"第{i}个很长很长的决定标题用来占满简报的长度", ("背景", "理由。"));
        }
        await Activity("一条保留的活动", workstream: "my-app");
        await Service.Tools.WritePersonaAsync(new WritePersonaRequest { Op = "add", Section = ToolValues.PersonaSections.WorkingRules, Scope = "workstream:my-app", Text = "一条保留的约定 → 做法", Source = "原话" });

        var trimmed = await RecallAsync(workstream: "my-app");
        Assert.False(trimmed.IsError, trimmed.Text);
        Assert.True(trimmed.Text.Length <= 500, $"{trimmed.Text.Length} chars:\n{trimmed.Text}");
        var omitted = int.Parse(Regex.Match(trimmed.Text, @"(\d+) page entries omitted").Groups[1].Value, CultureInfo.InvariantCulture);
        var listed = Regex.Matches(trimmed.Text, @"^- my-app/choice-\d+:", RegexOptions.Multiline).Count;
        Assert.Equal(6, listed + omitted);
        Assert.True(omitted > 0);
        Assert.Contains("- my-app/choice-5:", trimmed.Text);
        Assert.DoesNotContain("- my-app/choice-0:", trimmed.Text);
        Assert.Contains("一条保留的活动", trimmed.Text);
        Assert.Contains("一条保留的约定", trimmed.Text);

        // When fixed parts alone exceed limits.brief, cut at the end and mention limits.brief.
        CloseService();
        InitReady("limits: { brief: 300 }\n");
        var filler = new string('长', 120);
        await Activity($"活动甲{filler}", workstream: "fixed-ws");
        GoTo("2026-11-08");
        await Activity($"活动乙{filler}", workstream: "fixed-ws");
        GoTo("2026-11-09");
        await Activity($"活动丙{filler}", workstream: "fixed-ws");

        var hardCut = await RecallAsync(workstream: "fixed-ws");
        Assert.False(hardCut.IsError, hardCut.Text);
        Assert.StartsWith("Workstream brief: fixed-ws", hardCut.Text);
        Assert.True(hardCut.Text.Length <= 300, $"{hardCut.Text.Length} chars");
        Assert.Contains("limits.brief", hardCut.Text);
    }
}
