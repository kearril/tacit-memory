using System.Net;
using System.Text.Json.Nodes;
using TacitMemory.Core;
using TacitMemory.Host.Api;

namespace TacitMemory.Host.Tests;

public sealed class PromptApiTests : HostTestBase
{
    private string Prompts => Path.Combine(Home.TacitHome, "prompts");

    private Task<PromptList> GetPromptsAsync() => GetJsonAsync<PromptList>("/api/prompts");

    [Fact]
    public async Task Built_in_prompts_serialize_lowercase_names_measures_and_resident_sections()
    {
        var json = await Local.GetStringAsync(Url("/api/prompts"));
        Assert.Contains("\"name\":\"instructions\"", json);
        Assert.Contains("\"name\":\"skill\"", json);
        var node = JsonNode.Parse(json)!;
        Assert.Equal(
            ["red_lines", "working_rules", "preferences", "profile", "situational_rules", "workstreams"],
            node["residentSections"]!.AsArray().Select(name => name!.GetValue<string>()));

        var list = await GetPromptsAsync();
        Assert.Equal([PromptName.Instructions, PromptName.Rules, PromptName.Resident, PromptName.Skill], list.Documents.Select(d => d.Name));
        Assert.All(list.Documents, d => Assert.Equal((true, (string?)null), (d.BuiltIn, d.Hash)));
        Assert.Contains("## Recall", list.Documents[0].Text);
        Assert.StartsWith("## Worth recording\n", list.Documents[1].Text);
        Assert.Contains("## red_lines", list.Documents[2].Text);
        Assert.Equal("", list.Documents[3].Text);

        var instructions = list.Documents[0].Measure;
        Assert.Equal((3000, 4000 - instructions.Length), (instructions.Limit, instructions.ActivityRoom));
        Assert.Equal(new PromptItems(5, 3, 10), list.Documents[1].Measure.Items);
        Assert.Equal(new PromptMeasure(0, 3000, null, null), list.Documents[3].Measure);
    }

    [Fact]
    public async Task Check_returns_measure_and_problems_without_writing_file()
    {
        using var ok = await PostJsonAsync("/api/prompts/skill/check", new PromptDraft("页面标题用中文。"));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var okCheck = await ReadJsonAsync<PromptCheck>(ok);
        Assert.Equal(new PromptMeasure(8, 3000, null, null), okCheck.Measure);
        Assert.Empty(okCheck.Problems);
        Assert.False(File.Exists(Path.Combine(Prompts, "skill.md")));

        var items = string.Concat(Enumerable.Range(1, 11).Select(i => $"- 条目 {i}\n"));
        using var bad = await PostJsonAsync("/api/prompts/rules/check", new PromptDraft("## Worth recording\n" + items + "## Not recorded\n" + items));
        Assert.Equal(HttpStatusCode.OK, bad.StatusCode);
        var badCheck = await ReadJsonAsync<PromptCheck>(bad);
        Assert.Equal(new PromptItems(11, 11, 10), badCheck.Measure.Items);
        Assert.Equal(2, badCheck.Problems.Count);
    }

    [Fact]
    public async Task Save_validates_enforces_hash_conflict_and_delete_restores_built_in()
    {
        var skillPath = Path.Combine(Prompts, "skill.md");

        using var invalid = await PutJsonAsync("/api/prompts/skill", new PromptSave(null, "---\nname: mine\n---\n"));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var invalidError = await ReadJsonAsync<ApiError>(invalid);
        Assert.Equal(TacitError.PromptRejected, invalidError.Error);
        Assert.Equal("skill.md", Assert.Single(invalidError.Problems!).Path);
        Assert.False(File.Exists(skillPath));

        using var saved = await PutJsonAsync("/api/prompts/skill", new PromptSave(null, "页面标题用中文。\r\n"));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var doc = await ReadJsonAsync<PromptSaved>(saved);
        Assert.False(doc.Document.BuiltIn);
        Assert.Equal("页面标题用中文。\n", doc.Document.Text);
        Assert.Matches("^[0-9a-f]{64}$", doc.Document.Hash!);
        Assert.Empty(doc.Notices);
        Assert.Equal("页面标题用中文。\n", File.ReadAllText(skillPath));

        File.WriteAllText(skillPath, "手改的第二版\n");
        using var stale = await PutJsonAsync("/api/prompts/skill", new PromptSave(doc.Document.Hash, "页面上的版本\n"));
        using var unseen = await PutJsonAsync("/api/prompts/skill", new PromptSave(null, "页面上的版本\n"));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(TacitError.PromptChanged, (await ReadJsonAsync<ApiError>(stale)).Error);
        Assert.Equal(HttpStatusCode.Conflict, unseen.StatusCode);
        Assert.Equal("手改的第二版\n", File.ReadAllText(skillPath));

        File.WriteAllText(Path.Combine(Prompts, "rules.md"), "## Worth recording\n- 自定义的标准\n");
        using var deleted = await Local.DeleteAsync(Url("/api/prompts/rules"));
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        var restored = await ReadJsonAsync<PromptSaved>(deleted);
        Assert.True(restored.Document.BuiltIn);
        Assert.StartsWith("## Worth recording\n- The user corrects or interrupts the agent", restored.Document.Text);
        Assert.False(File.Exists(Path.Combine(Prompts, "rules.md")));
    }

    [Fact]
    public async Task Broken_file_reloaded_at_runtime_appears_on_document_and_status()
    {
        File.WriteAllText(Path.Combine(Prompts, "resident.md"), "外壳\n\n## mainline\n旧节名\n");

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        PromptDocumentView resident;
        while ((resident = (await GetPromptsAsync()).Documents.Single(d => d.Name == PromptName.Resident)).Problem is null)
        {
            Assert.True(DateTime.UtcNow < deadline, "the problem did not show within 10 s");
            // Reload debounces on the test clock, so advance it on each poll.
            Home.Clock.Elapse(TimeSpan.FromMilliseconds(300));
            await Task.Delay(50);
        }

        Assert.Contains("mainline", resident.Problem);
        var status = await GetJsonAsync<StatusReport>("/api/status");
        var item = Assert.Single(status.Prompts!.Items);
        Assert.Equal(PromptName.Resident, item.Name);
        Assert.Equal(resident.Problem, item.Problem);
    }

    [Theory]
    [InlineData("tools")]
    [InlineData("Skill")]
    public async Task Unknown_document_name_returns_404_across_routes(string name)
    {
        using var check = await PostJsonAsync($"/api/prompts/{name}/check", new PromptDraft("x"));
        using var put = await PutJsonAsync($"/api/prompts/{name}", new PromptSave(null, "x"));
        using var delete = await Local.DeleteAsync(Url($"/api/prompts/{name}"));

        Assert.Equal(HttpStatusCode.NotFound, check.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, put.StatusCode);
        Assert.Equal(TacitError.PromptUnknown, (await ReadJsonAsync<ApiError>(put)).Error);
        Assert.Equal(HttpStatusCode.NotFound, delete.StatusCode);
    }
}
