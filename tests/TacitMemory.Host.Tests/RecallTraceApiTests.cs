using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using TacitMemory.Core;
using TacitMemory.Host.Api;

namespace TacitMemory.Host.Tests;

public sealed class RecallTraceApiTests : HostTestBase
{
    [Fact]
    public async Task Trace_returns_settings_stages_results_text_and_units()
    {
        var created = await Service.Tools.WritePageAsync(new WritePageRequest
        {
            Op = "create",
            Type = ToolValues.PageTypes.Work,
            Page = "ops/rollback",
            Title = "部署回滚",
            Aliases = ["回滚方案", "部署失败回滚"],
            Sections = [new PageSectionInput("回滚步骤", "部署失败时先回滚。")],
        });
        Assert.False(created.IsError, created.Text);

        using var response = await PostJsonAsync("/api/recall/trace", new { query = "部署", topK = 3 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        Assert.Equal((3d, "phrase"), (json["settings"]!["topK"]!["value"]!.GetValue<double>(), json["fullText"]!.GetValue<string>()));
        var result = json["results"]!.AsArray()[0]!;
        Assert.Equal(("page", "ops/rollback", "work", false), (result["kind"]!.GetValue<string>(), result["page"]!.GetValue<string>(), result["pageType"]!.GetValue<string>(), result["overturned"]!.GetValue<bool>()));
        var shown = result["sections"]!.AsArray()[0]!;
        Assert.Equal("回滚步骤", shown["name"]!.GetValue<string>());
        Assert.Null(shown["recognized"]);
        Assert.Contains("ops/rollback", json["text"]!.GetValue<string>());
        var unit = json["units"]!.AsArray().First(u => u!["section"]?.GetValue<string>() == "回滚步骤")!;
        Assert.Equal(("shown", "none", false, 1), (unit["fate"]!.GetValue<string>(), unit["graphOrigin"]!.GetValue<string>(), unit["overturned"]!.GetValue<bool>(), unit["result"]!.GetValue<int>()));
        Assert.NotNull(unit["finalScore"]);
        Assert.NotNull(unit["fusedRank"]);
        var report = JsonSerializer.Deserialize<RecallTraceReport>(json.ToJsonString(), ManagementApiJson.Options)!;
        Assert.Equal(report.Results.Count, report.Counts.Results);
    }

    [Fact]
    public async Task Bad_parameters_return_400_with_all_problems_and_log_without_query()
    {
        using var ok = await PostJsonAsync("/api/recall/trace", new { query = "部署回滚的秘密查询" });
        using var refused = await PostJsonAsync("/api/recall/trace", new { query = "", from = "昨天", candidates = 0 });
        using var refusedWithQuery = await PostJsonAsync("/api/recall/trace", new { query = "另一条秘密查询", topK = 0 });

        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, refusedWithQuery.StatusCode);
        var error = await ReadJsonAsync<ApiError>(refused);
        Assert.Equal(TacitError.RequestInvalid, error.Error);
        Assert.Equal(["query", "from", "candidates"], error.Problems!.Select(p => p.Path));

        await Logs.WaitForAsync(entry => Logs.Entries.Count(e => e.Message.Contains("/api/recall/trace", StringComparison.Ordinal)) >= 2);
        var traced = Logs.Entries.Where(entry => entry.Message.Contains("/api/recall/trace", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, traced.Count);
        Assert.All(traced, entry => Assert.Contains("400", entry.Message, StringComparison.Ordinal));
        Assert.DoesNotContain(Logs.Entries, entry => entry.Message.Contains("秘密查询", StringComparison.Ordinal));
    }
}
