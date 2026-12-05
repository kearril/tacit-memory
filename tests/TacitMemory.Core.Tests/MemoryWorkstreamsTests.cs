namespace TacitMemory.Core.Tests;

public sealed class MemoryWorkstreamsTests : CoreTestBase
{
    private async Task Create(string page, string type, string title, params (string Name, string Body)[] sections)
    {
        var result = await CreatePageAsync(page, title, type: type, aliases: ["别名一", "别名二"], sections: [.. sections.Select(s => new PageSectionInput(s.Name, s.Body))]);
        Assert.False(result.IsError, result.Text);
    }

    private async Task Activity(string text, string? workstream)
    {
        var result = await Service.Tools.WriteRecentAsync(new WriteRecentRequest { Text = text, Workstream = workstream });
        Assert.False(result.IsError, result.Text);
    }

    [Fact]
    public async Task List_returns_established_unestablished_case_insensitive_fields_and_file_problems()
    {
        InitReady();
        WriteMemoryFile("workstreams.md", "## workstream\n\n### my-app\nbackground : 一个应用。\nRECENT:在做发版。\n\n### quiet\nBackground: 还没有内容。\n\n### no-background\nRecent: 缺背景。\n");
        await Create("my-app/release", ToolValues.PageTypes.Work, "发版", ("产出", "发了 0.9。"));
        await Create("side/idea", ToolValues.PageTypes.Entity, "点子", ("现状", "还在想。"));
        await Activity("my-app 发版完成，因为测试都过了。", "my-app");
        await Activity("记了一个旁支的想法，因为以后可能用到。", "loose");

        var list = await Service.Browse.WorkstreamsAsync();

        Assert.Equal(["my-app", "quiet"], list.Established.Select(i => i.Name));
        var app = list.Established[0];
        Assert.Equal(("一个应用。", "在做发版。", 1, TestHome.Today.ToString("yyyy-MM-dd")), (app.Background, app.Recent, app.Pages, app.LastActivity));
        Assert.Equal((0, (string?)null), (list.Established[1].Pages, list.Established[1].LastActivity));
        Assert.Equal(["loose", "side"], list.Unestablished.Select(i => i.Name));
        Assert.Null(list.Unestablished[0].Background);
        Assert.Equal(1, list.Unestablished[1].Pages);
        Assert.Equal(Path.Combine(Memory, "workstreams.md"), list.File.Path);
        Assert.Equal(10, Assert.Single(list.File.Problems).Line);
    }

    [Fact]
    public async Task Brief_returns_structured_sections_and_counts_nothing_unlike_recall()
    {
        InitReady();
        WriteMemoryFile("workstreams.md", "## Workstream\n\n### my-app\nBackground: 一个应用。\n");
        WriteMemoryFile("persona.md", "## Workstream: my-app\n### Working rules\n- 发版 → 先跑全量测试\n  <!-- 2026-11-01 quote「先全量」 -->\n");
        await Create("my-app/use-pg", ToolValues.PageTypes.Decision, "采用 PG", ("决定", "用 PG。"));
        await Create("my-app/old-db", ToolValues.PageTypes.Decision, "旧库", ("决定", "用旧库。"), ("Overturned", "被 my-app/use-pg 推翻。"));
        await Create("my-app/release", ToolValues.PageTypes.Work, "发版", ("产出", "发了 0.9。"), ("Leftovers", "补发布说明\n\n补签名"));
        for (var i = 0; i < 4; i++)
            await Activity($"第 {i} 条进展，因为要测试最近活动只列三条。", "my-app");
        await RecallAsync(page: "my-app/use-pg");
        var before = await Service.PageCountsAsync();

        var brief = await Service.Browse.WorkstreamBriefAsync("my-app");

        Assert.True(brief.Established);
        Assert.Equal("一个应用。", brief.Background);
        var convention = Assert.Single(Assert.Single(brief.Conventions).Entries);
        Assert.Equal("发版 → 先跑全量测试", convention.Text);
        Assert.Contains(new SourceView("2026-11-01", "先全量"), convention.Sources);
        var open = Assert.Single(brief.OpenItems);
        Assert.Equal("my-app/release", open.Page);
        Assert.Equal(["补发布说明", "补签名"], open.Lines);
        Assert.Equal([PageType.Decision, PageType.Work], brief.Groups.Select(g => g.Type));
        var decision = Assert.Single(brief.Groups[0].Pages);
        Assert.Equal(("my-app/use-pg", 1L), (decision.Id, decision.Uses));
        Assert.Equal(["my-app/old-db"], brief.Overturned);
        Assert.Equal(3, brief.Activities.Count);
        Assert.Equal(before, await Service.PageCountsAsync());

        var text = (await RecallAsync(workstream: "my-app")).Text;
        foreach (var page in brief.Groups.SelectMany(g => g.Pages))
            Assert.Contains($"- {page.Id}: {page.Title}", text);
        foreach (var activity in brief.Activities)
            Assert.Contains($"[{activity.Code}]", text);
        Assert.NotEqual(before, await Service.PageCountsAsync());
    }

    [Fact]
    public async Task Brief_is_not_truncated_where_recall_brief_is()
    {
        InitReady("limits: { brief: 600 }\n");
        for (var i = 0; i < 12; i++)
            await Create($"my-app/page-{i:00}", ToolValues.PageTypes.Entity, $"第 {i} 页的标题写得长一些", ("现状", "内容。"));

        var brief = await Service.Browse.WorkstreamBriefAsync("my-app");
        var text = (await RecallAsync(workstream: "my-app")).Text;

        Assert.Equal(12, brief.Groups.Sum(g => g.Pages.Count));
        Assert.Contains("page entries omitted", text);
    }

    [Theory]
    [InlineData("nothing")]
    [InlineData("../pages")]
    public async Task Missing_or_invalid_workstream_brief_is_not_found(string name)
    {
        InitReady();
        Assert.Equal(TacitError.MemoryNotFound, (await Assert.ThrowsAsync<TacitException>(() => Service.Browse.WorkstreamBriefAsync(name))).Error);
    }
}
