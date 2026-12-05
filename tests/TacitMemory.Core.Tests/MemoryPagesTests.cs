namespace TacitMemory.Core.Tests;

public sealed class MemoryPagesTests : CoreTestBase
{
    public MemoryPagesTests() => InitReady();

    private async Task Create(string page, string title, string type, string[]? related = null, params PageSectionInput[] sections)
    {
        var result = await CreatePageAsync(page, title, type: type, aliases: [title + "别名", title + "又名"], sections: sections, related: related);
        Assert.False(result.IsError, result.Text);
    }

    [Fact]
    public async Task List_and_page_view_return_headers_related_sources_uses_and_do_not_increment_counts()
    {
        await Create("ops/deploy", "部署", ToolValues.PageTypes.Entity, null, new PageSectionInput("现状", "蓝绿部署。"));
        await Create(
            "ops/rollback", "部署回滚", ToolValues.PageTypes.Decision, ["ops/deploy"],
            new PageSectionInput("决定", "失败先回滚。\n<!-- 2026-11-01 quote「先回滚」 -->"),
            new PageSectionInput("理由", "最快止损<!-- quote「stop the loss」 -->，再查原因。<!-- 备注 -->"));
        await Create("_topics/pgroonga", "PGroonga", ToolValues.PageTypes.Entity, null, new PageSectionInput("现状", "暂不采用。"));
        File.WriteAllText(PagePath("ops/rollback"), File.ReadAllText(PagePath("ops/rollback")).Replace("related: [ops/deploy]", "related: [ops/deploy, ops/gone]"));
        await RecallAsync(page: "ops/rollback");
        var countsBeforeBrowse = await Service.PageCountsAsync();

        var list = await Service.Browse.PagesAsync();
        var page = await Service.Browse.PageAsync("ops", "rollback");

        Assert.Equal(["_topics/pgroonga", "ops/deploy", "ops/rollback"], list.Pages.Select(p => p.Id));
        Assert.Equal(("_topics", "PGroonga", PageType.Entity, (string?)null, 0L), (list.Pages[0].Workstream, list.Pages[0].Title, list.Pages[0].Type, list.Pages[0].WrittenType, list.Pages[0].Uses));
        var rollbackSummary = list.Pages[2];
        Assert.Equal(["部署回滚别名", "部署回滚又名"], rollbackSummary.Aliases);
        Assert.Equal(TestHome.Today.ToString("yyyy-MM-dd"), rollbackSummary.Changed);
        Assert.Equal(rollbackSummary.Changed, rollbackSummary.First);
        Assert.Equal(2L, rollbackSummary.Uses);

        Assert.Equal(("ops/rollback", "ops", "部署回滚", PageType.Decision, (string?)null), (page.Id, page.Workstream, page.Title, page.Type, page.WrittenType));
        Assert.Equal([new RelatedPage("ops/deploy", true), new RelatedPage("ops/gone", false)], page.Related);
        Assert.Equal(["决定", "理由"], page.Sections.Select(s => s.Name));
        Assert.Matches("^[0-9a-f]{6}$", page.Sections[0].Code);
        Assert.Equal((TestHome.Today.ToString("yyyy-MM-dd"), 1L), (page.Sections[0].Changed, page.Sections[0].Uses));
        Assert.Contains("<!-- 2026-11-01 quote「先回滚」 -->", page.Sections[0].Body);
        Assert.Equal([new SourceCommentView("<!-- 2026-11-01 quote「先回滚」 -->", new SourceView("2026-11-01", "先回滚"))], page.Sections[0].Sources);
        Assert.Equal([new SourceCommentView("<!-- quote「stop the loss」 -->", new SourceView(null, "stop the loss"))], page.Sections[1].Sources);
        Assert.Equal(2L, page.Uses);
        Assert.EndsWith(Path.Combine("pages", "ops", "rollback.md"), page.File.Path);
        Assert.Contains(page.File.Problems, problem => problem.Kind == "related");
        Assert.Equal(countsBeforeBrowse, await Service.PageCountsAsync());
    }

    [Fact]
    public async Task Unknown_missing_types_broken_headers_binary_files_and_invalid_ids_are_handled()
    {
        await Create("ops/meeting", "周会", ToolValues.PageTypes.Work, null, new PageSectionInput("产出", "定了排期。"));
        await Create("ops/plain", "备忘", ToolValues.PageTypes.Work, null, new PageSectionInput("产出", "临时记录。"));
        File.WriteAllText(PagePath("ops/meeting"), File.ReadAllText(PagePath("ops/meeting")).Replace("type: work", "type: meeting"));
        File.WriteAllText(PagePath("ops/plain"), File.ReadAllText(PagePath("ops/plain")).Replace("type: work\n", ""));
        WriteMemoryFile("pages/ops/broken.md", "---\ntitle: [unclosed\n---\n\n## 现状\n还能读。\n");
        File.WriteAllBytes(PagePath("ops/binary"), [0xff, 0xfe, 0x41, 0x80]);

        var list = (await Service.Browse.PagesAsync()).Pages.ToDictionary(p => p.Id);
        Assert.Equal(((PageType?)null, "meeting"), (list["ops/meeting"].Type, list["ops/meeting"].WrittenType));
        Assert.Equal(((PageType?)null, (string?)null), (list["ops/plain"].Type, list["ops/plain"].WrittenType));
        Assert.Equal("binary", list["ops/binary"].Title);

        var meeting = await Service.Browse.PageAsync("ops", "meeting");
        var broken = await Service.Browse.PageAsync("ops", "broken");
        var binary = await Service.Browse.PageAsync("ops", "binary");
        Assert.Equal(((PageType?)null, "meeting"), (meeting.Type, meeting.WrittenType));
        Assert.Equal("broken", broken.Title);
        Assert.Equal("还能读。", Assert.Single(broken.Sections).Body.Trim());
        Assert.Contains(broken.File.Problems, p => p.Kind == "yaml header");
        Assert.Equal("binary", binary.Title);
        Assert.Empty(binary.Sections);
        Assert.Equal("encoding", Assert.Single(binary.File.Problems).Kind);

        Assert.Equal(TacitError.MemoryNotFound, (await Assert.ThrowsAsync<TacitException>(() => Service.Browse.PageAsync("ops", "nothing"))).Error);
        Assert.Equal(TacitError.RequestInvalid, (await Assert.ThrowsAsync<TacitException>(() => Service.Browse.PageAsync("Ops!", "x"))).Error);
    }
}
