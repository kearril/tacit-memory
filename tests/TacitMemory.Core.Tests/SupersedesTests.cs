namespace TacitMemory.Core.Tests;

public sealed class SupersedesTests : CoreTestBase
{
    public SupersedesTests() => InitReady();

    private Task<ToolResult> CreateDecision(string page, string title, string[]? supersedes = null, params (string Name, string Body)[] sections) =>
        CreatePageAsync(
            page,
            title,
            type: ToolValues.PageTypes.Decision,
            supersedes: supersedes,
            sections: sections.Length > 0
                ? [.. sections.Select(s => new PageSectionInput(s.Name, s.Body))]
                : [new PageSectionInput("决定", title + "的内容。")]);

    [Fact]
    public async Task Create_and_update_header_persist_supersedes_and_recall_page_shows_both_directions()
    {
        Assert.False((await CreateDecision("my-app/old-cache", "进程内缓存方案")).IsError);
        var created = await CreateDecision("my-app/new-cache", "共享 Valkey 缓存方案", supersedes: ["my-app/old-cache"]);

        Assert.False(created.IsError, created.Text);
        Assert.Contains("supersedes: [my-app/old-cache]\n", File.ReadAllText(PagePath("my-app/new-cache")));

        Assert.Contains("Supersedes: my-app/old-cache\n", (await RecallAsync(page: "my-app/new-cache")).Text);
        Assert.Contains("Superseded by: my-app/new-cache\n", (await RecallAsync(page: "my-app/old-cache")).Text);

        var cleared = await Service.Tools.WritePageAsync(new WritePageRequest { Op = ToolValues.WritePageOps.UpdateHeader, Page = "my-app/new-cache", Supersedes = [] });
        Assert.False(cleared.IsError, cleared.Text);
        Assert.DoesNotContain("supersedes:", File.ReadAllText(PagePath("my-app/new-cache")));

        var restored = await Service.Tools.WritePageAsync(new WritePageRequest { Op = ToolValues.WritePageOps.UpdateHeader, Page = "my-app/new-cache", Supersedes = ["my-app/old-cache"] });
        Assert.False(restored.IsError, restored.Text);
        Assert.Contains("supersedes: [my-app/old-cache]\n", File.ReadAllText(PagePath("my-app/new-cache")));
    }

    [Fact]
    public async Task Write_page_refuses_missing_self_cyclic_and_misplaced_supersedes()
    {
        Assert.False((await CreateDecision("my-app/v1", "方案 V1")).IsError);
        Assert.False((await CreateDecision("my-app/v2", "方案 V2", supersedes: ["my-app/v1"])).IsError);
        Assert.False((await CreateDecision("my-app/v3", "方案 V3", supersedes: ["my-app/v2"])).IsError);

        var missing = await CreateDecision("my-app/missing-ref", "引用缺失", supersedes: ["my-app/nope"]);
        Assert.True(missing.IsError);
        Assert.Contains("supersedes: page my-app/nope does not exist", missing.Text);

        var self = await Service.Tools.WritePageAsync(new WritePageRequest { Op = ToolValues.WritePageOps.UpdateHeader, Page = "my-app/v1", Supersedes = ["my-app/v1"] });
        Assert.True(self.IsError);
        Assert.Contains("is this page itself", self.Text);

        var cycle = await Service.Tools.WritePageAsync(new WritePageRequest { Op = ToolValues.WritePageOps.UpdateHeader, Page = "my-app/v1", Supersedes = ["my-app/v3"] });
        Assert.True(cycle.IsError);
        Assert.Contains("cycle", cycle.Text, StringComparison.OrdinalIgnoreCase);

        var misplaced = await Service.Tools.WritePageAsync(new WritePageRequest { Op = ToolValues.WritePageOps.UpsertSection, Page = "my-app/v1", Section = "备注", Body = "内容", Supersedes = ["my-app/v2"] });
        Assert.True(misplaced.IsError);
        Assert.Contains("Parameter supersedes does not apply to op upsert_section", misplaced.Text);
    }

    [Fact]
    public async Task Format_check_reports_missing_self_and_cyclic_supersedes_and_clears_once_fixed()
    {
        Assert.False((await CreateDecision("my-app/a", "决定甲")).IsError);
        Assert.False((await CreateDecision("my-app/b", "决定乙", supersedes: ["my-app/a"])).IsError);

        var path = PagePath("my-app/a");
        File.WriteAllText(path, File.ReadAllText(path).Replace("type: decision\n", "supersedes: [my-app/missing, my-app/a, my-app/b]\ntype: decision\n"));

        var report = await Service.Tools.ConsolidationReportAsync();
        Assert.Contains("pages/my-app/a.md", report);
        Assert.Contains("my-app/missing", report);
        Assert.Contains("this page itself", report);
        Assert.Contains("cycle", report, StringComparison.OrdinalIgnoreCase);

        File.WriteAllText(path, File.ReadAllText(path).Replace("supersedes: [my-app/missing, my-app/a, my-app/b]\n", ""));
        Assert.DoesNotContain("pages/my-app/a.md", ReportSection(await Service.Tools.ConsolidationReportAsync(), "Format and rule violations"));
    }

    [Fact]
    public async Task Page_browse_and_workstream_brief_expose_supersedes_and_overturned_status()
    {
        Assert.False((await CreateDecision("my-app/old-choice", "旧方案")).IsError);
        Assert.False((await CreateDecision("my-app/new-choice", "新方案", supersedes: ["my-app/old-choice"])).IsError);
        Assert.False((await CreateDecision("my-app/abandoned", "单独废止", null, ("决定", "旧做法。"), ("Overturned", "已取消，不再使用。"))).IsError);

        var oldView = await Service.Browse.PageAsync("my-app", "old-choice");
        var newView = await Service.Browse.PageAsync("my-app", "new-choice");
        var abandonedView = await Service.Browse.PageAsync("my-app", "abandoned");
        var byId = (await Service.Browse.PagesAsync()).Pages.ToDictionary(p => p.Id);

        Assert.True(oldView.Overturned);
        Assert.Empty(oldView.Supersedes);
        Assert.Equal([new RelatedPage("my-app/new-choice", true)], oldView.SupersededBy);

        Assert.False(newView.Overturned);
        Assert.Equal([new RelatedPage("my-app/old-choice", true)], newView.Supersedes);
        Assert.Empty(newView.SupersededBy);

        Assert.True(abandonedView.Overturned);
        Assert.Empty(abandonedView.SupersededBy);

        Assert.True(byId["my-app/old-choice"].Overturned);
        Assert.False(byId["my-app/new-choice"].Overturned);
        Assert.True(byId["my-app/abandoned"].Overturned);

        var brief = await RecallAsync(workstream: "my-app");
        Assert.False(brief.IsError, brief.Text);
        Assert.Contains("Overturned: my-app/abandoned, my-app/old-choice", brief.Text);
        Assert.DoesNotContain("- my-app/old-choice:", brief.Text);
        Assert.DoesNotContain("- my-app/abandoned:", brief.Text);
        Assert.Contains("- my-app/new-choice: 新方案", brief.Text);
    }
}
