namespace TacitMemory.Core.Tests;

public sealed class DuplicatePageTests : CoreTestBase
{
    public DuplicatePageTests() => InitReady(withModels: true);

    private void Pick(string title, double probability) =>
        Models.Choose = (_, options) => PickOption(options, text => text.Contains(title, StringComparison.Ordinal), probability);

    [Fact]
    public async Task Certain_duplicate_page_is_refused_and_points_to_existing_page()
    {
        await CreatePageAsync("tacit-memory/db-upgrade", "数据库升级后扩展丢失");
        Pick("数据库升级后扩展丢失", 0.95);

        var result = await CreatePageAsync("tacit-memory/pg-search", "升级后搜不到中文");

        Assert.True(result.IsError);
        Assert.StartsWith("Refused: Page tacit-memory/db-upgrade already records the same matter.", result.Text);
        Assert.Contains("Next step: Update tacit-memory/db-upgrade instead", result.Text);
        Assert.Matches(@"Related:\ntacit-memory/db-upgrade: 数据库升级后扩展丢失\n- 现象 \[[0-9a-f]{6}\]", result.Text);
        Assert.False(File.Exists(PagePath("tacit-memory/pg-search")));
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(0.2)]
    public async Task Uncertain_or_rejected_duplicate_page_is_created(double probability)
    {
        await CreatePageAsync("tacit-memory/db-upgrade", "数据库升级后扩展丢失");
        Pick("数据库升级后扩展丢失", probability);

        var result = await CreatePageAsync("tacit-memory/pg-search", "升级后搜不到中文");

        Assert.False(result.IsError, result.Text);
        Assert.True(File.Exists(PagePath("tacit-memory/pg-search")));
    }

    [Fact]
    public async Task Configured_thresholds_replace_defaults()
    {
        InitReady("decision:\n  samePage: { certain: 0.99, unlikely: 0.1 }\n", withModels: true);
        await CreatePageAsync("tacit-memory/db-upgrade", "数据库升级后扩展丢失");
        Pick("数据库升级后扩展丢失", 0.95);

        var result = await CreatePageAsync("tacit-memory/pg-search", "升级后搜不到中文");

        Assert.False(result.IsError, result.Text);
    }

    [Fact]
    public async Task Only_same_workstream_pages_are_offered_and_lone_page_skips_question()
    {
        await CreatePageAsync("other-app/db-upgrade", "数据库升级后扩展丢失");

        var lone = await CreatePageAsync("tacit-memory/pg-search", "升级后搜不到中文");
        Assert.False(lone.IsError, lone.Text);
        Assert.Equal(0, Models.DecisionCalls);

        await CreatePageAsync("tacit-memory/deploy", "部署超时");
        var options = new List<string>();
        Models.Choose = (_, offered) =>
        {
            options.AddRange(offered.Values);
            return offered.Keys.ToDictionary(key => key, key => key == offered.Keys.Last() ? 1.0 : 0.0);
        };
        await CreatePageAsync("tacit-memory/db-again", "数据库升级又出问题");

        Assert.Contains(options, option => option.Contains("升级后搜不到中文", StringComparison.Ordinal));
        Assert.DoesNotContain(options, option => option.Contains("数据库升级后扩展丢失", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Question_is_in_english_about_written_page_and_carries_key()
    {
        await CreatePageAsync(
            "tacit-memory/db-upgrade",
            "数据库升级后扩展丢失",
            sections: [new("现象", "升级后中文搜索没有结果。"), new("解决", "重建扩展并重跑索引。")]);

        await CreatePageAsync("tacit-memory/pg-search", "升级后搜不到中文", body: "PGroonga 没装。");

        var (body, authorization) = Models.LastDecision!.Value;
        Assert.Equal("Bearer test-key", authorization);
        Assert.Equal("double-decision", body["model"]!.GetValue<string>());
        var question = body["questions"]!.AsObject().Single().Value!;
        Assert.Equal("choice", question["type"]!.GetValue<string>());
        Assert.StartsWith("The state is a new page", question["instructions"]!.GetValue<string>());
        Assert.Contains("Title: 升级后搜不到中文", body["state"]!.GetValue<string>());
        Assert.Contains("PGroonga 没装。", body["state"]!.GetValue<string>());
        var criteria = question["criteria"]!.AsObject();
        Assert.InRange(criteria.Count, 2, 10);
        Assert.Contains(criteria, option => option.Value!.GetValue<string>().Contains("现象: 升级后中文搜索没有结果。; 解决: 重建扩展并重跑索引。", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Decision_down_creates_page_with_unavailable_note()
    {
        await CreatePageAsync("tacit-memory/db-upgrade", "数据库升级后扩展丢失");
        Models.DecisionDown = true;

        var result = await CreatePageAsync("tacit-memory/pg-search", "升级后搜不到中文");

        Assert.False(result.IsError, result.Text);
        Assert.Contains("decision model is unavailable", result.Text);
        Assert.True(File.Exists(PagePath("tacit-memory/pg-search")));
    }
}
