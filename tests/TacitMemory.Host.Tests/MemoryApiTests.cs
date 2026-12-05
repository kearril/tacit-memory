using System.Net;
using TacitMemory.Core;

namespace TacitMemory.Host.Tests;

public sealed class MemoryApiTests : HostTestBase
{
    private void Write(string file, string text) =>
        File.WriteAllText(Path.Combine(Home.DefaultMemory, file), text.ReplaceLineEndings("\n"));

    [Fact]
    public async Task Persona_endpoint_returns_sections_problems_domains_and_candidates()
    {
        Write("persona.md", """
            ## Red lines
            - 不要删库
              <!-- 2026-10-25 quote「别删库」 -->

            ## Preferences
            随手写的一行

            ## Domain: db-migration
            Trigger: 数据库迁移时
            ### Preferences
            - 验证：先演练

            """);
        Write("candidates.md", """
            ## Candidates

            ### 回答先给结论
            Belongs to: Preferences
            - 2026-11-01 quote「先说结论」

            """);

        var report = await GetNodeAsync("/api/memory/persona");
        var redLines = report["global"]![0]!;
        var entry = redLines["entries"]![0]!;
        var source = entry["sources"]![0]!;
        var problem = report["personaFile"]!["problems"]![0]!;
        var candidate = report["candidates"]![0]!;
        Assert.Equal(("redLines", "不要删库"), (redLines["section"]!.GetValue<string>(), entry["text"]!.GetValue<string>()));
        Assert.Matches("^[0-9a-f]{6}$", entry["code"]!.GetValue<string>());
        Assert.Equal(("2026-10-25", "别删库"), (source["date"]!.GetValue<string>(), source["quote"]!.GetValue<string>()));
        Assert.Equal(("Unrecognized content", 6), (problem["kind"]!.GetValue<string>(), problem["line"]!.GetValue<int>()));
        Assert.Equal("数据库迁移时", report["domains"]![0]!["trigger"]!.GetValue<string>());
        Assert.Equal(("preferences", "global"), (candidate["section"]!.GetValue<string>(), candidate["scope"]!.GetValue<string>()));
        Assert.EndsWith("candidates.md", report["candidatesFile"]!["path"]!.GetValue<string>());
    }

    [Fact]
    public async Task Pages_and_workstreams_endpoints_return_lists_details_and_supersedes_links()
    {
        Write("workstreams.md", "## Workstream\n\n### ops\nBackground: 运维。\n");
        var first = await Service.Tools.WritePageAsync(new WritePageRequest
        {
            Op = ToolValues.WritePageOps.Create,
            Type = ToolValues.PageTypes.Work,
            Page = "ops/rollback",
            Title = "部署回滚",
            Aliases = ["回滚方案", "部署失败回滚"],
            Sections = [new PageSectionInput("产出", "回滚脚本。"), new PageSectionInput("Leftovers", "- 还没做回滚演练")],
        });
        Assert.False(first.IsError, first.Text);

        var second = await Service.Tools.WritePageAsync(new WritePageRequest
        {
            Op = ToolValues.WritePageOps.Create,
            Type = ToolValues.PageTypes.Decision,
            Page = "ops/new-rollback",
            Title = "新回滚方案",
            Aliases = ["新回滚", "自动化回滚"],
            Supersedes = ["ops/rollback"],
            Sections = [new PageSectionInput("决定", "自动回滚。")],
        });
        Assert.False(second.IsError, second.Text);

        var pages = await GetNodeAsync("/api/memory/pages");
        var oldItem = pages["pages"]!.AsArray().Single(p => p!["id"]!.GetValue<string>() == "ops/rollback")!;
        var newItem = pages["pages"]!.AsArray().Single(p => p!["id"]!.GetValue<string>() == "ops/new-rollback")!;
        Assert.Equal(("work", true, false), (oldItem["type"]!.GetValue<string>(), oldItem["overturned"]!.GetValue<bool>(), newItem["overturned"]!.GetValue<bool>()));

        var oldDetail = await GetNodeAsync("/api/memory/pages/ops/rollback");
        Assert.Equal(("部署回滚", true, "leftovers"), (oldDetail["title"]!.GetValue<string>(), oldDetail["overturned"]!.GetValue<bool>(), oldDetail["sections"]![1]!["recognized"]!.GetValue<string>()));
        Assert.Equal(("产出", "回滚脚本。"), (oldDetail["sections"]![0]!["name"]!.GetValue<string>(), oldDetail["sections"]![0]!["body"]!.GetValue<string>().Trim()));
        Assert.Null(oldDetail["sections"]![0]!["recognized"]);
        Assert.EndsWith("rollback.md", oldDetail["file"]!["path"]!.GetValue<string>());
        Assert.Empty(oldDetail["supersedes"]!.AsArray());
        Assert.Equal(("ops/new-rollback", true), (oldDetail["supersededBy"]![0]!["id"]!.GetValue<string>(), oldDetail["supersededBy"]![0]!["exists"]!.GetValue<bool>()));

        var newDetail = await GetNodeAsync("/api/memory/pages/ops/new-rollback");
        Assert.Equal((false, "ops/rollback"), (newDetail["overturned"]!.GetValue<bool>(), newDetail["supersedes"]![0]!["id"]!.GetValue<string>()));
        Assert.Empty(newDetail["supersededBy"]!.AsArray());

        var workstreams = await GetNodeAsync("/api/memory/workstreams");
        Assert.Equal(("ops", 2), (workstreams["established"]![0]!["name"]!.GetValue<string>(), workstreams["established"]![0]!["pages"]!.GetValue<int>()));

        var brief = await GetNodeAsync("/api/memory/workstreams/ops");
        Assert.Equal("运维。", brief["background"]!.GetValue<string>());
        Assert.Contains(brief["groups"]!.AsArray(), g => g!["type"]!.GetValue<string>() == "decision" && g["pages"]![0]!["id"]!.GetValue<string>() == "ops/new-rollback");
    }

    [Fact]
    public async Task Activity_endpoints_return_months_and_month_entries()
    {
        Directory.CreateDirectory(Path.Combine(Home.DefaultMemory, "recent"));
        Write("recent/2026-10.md", "## 2026-10-05\n- [ops] 回滚演练完成\n  <!-- quote「演练一下」 -->\n## Summary\n- 2026-W41：演练\n");

        var months = await GetNodeAsync("/api/memory/activity");
        var month = await GetNodeAsync("/api/memory/activity/2026-10");

        Assert.Equal("2026-10", months["months"]![0]!.GetValue<string>());
        Assert.NotNull(months["current"]);
        var activity = month["days"]![0]!["activities"]![0]!;
        Assert.Equal(("ops", "回滚演练完成"), (activity["workstream"]!.GetValue<string>(), activity["text"]!.GetValue<string>()));
        Assert.Equal("演练一下", activity["sources"]![0]!["quote"]!.GetValue<string>());
        Assert.Equal("week", month["summaries"]![0]!["kind"]!.GetValue<string>());
        Assert.EndsWith("2026-10.md", month["file"]!["path"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("/api/memory/activity/2025-01", HttpStatusCode.NotFound, "MemoryNotFound")]
    [InlineData("/api/memory/activity/2025-13", HttpStatusCode.BadRequest, "RequestInvalid")]
    [InlineData("/api/memory/workstreams/nothing", HttpStatusCode.NotFound, "MemoryNotFound")]
    [InlineData("/api/memory/pages/ops/nothing", HttpStatusCode.NotFound, "MemoryNotFound")]
    [InlineData("/api/memory/pages/Ops!/x", HttpStatusCode.BadRequest, "RequestInvalid")]
    public async Task Missing_memory_is_404_and_invalid_id_is_400(string path, HttpStatusCode status, string code)
    {
        using var response = await Local.GetAsync(Url(path));

        Assert.Equal(status, response.StatusCode);
        Assert.Contains(code, await response.Content.ReadAsStringAsync());
    }
}
