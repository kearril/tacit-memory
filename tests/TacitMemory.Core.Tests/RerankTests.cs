namespace TacitMemory.Core.Tests;

public sealed class RerankTests : CoreTestBase
{
    public RerankTests() => InitReady(withModels: true);

    private async Task Create(string page, string title, params PageSectionInput[] sections)
    {
        var result = await CreatePageAsync(page, title, aliases: [title + "别名", title + "又名"], sections: sections);
        Assert.False(result.IsError, result.Text);
    }

    private void Configure(string retrieval)
    {
        CloseService();
        File.WriteAllText(Path.Combine(Home.TacitHome, "config.yaml"), (Models.ModelsYaml(decisionKey: "test-key") + retrieval + "\n").ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task Reranker_orders_by_score_sends_title_name_body_and_drops_units_below_floor()
    {
        await Create("ops/health", "部署健康检查", new PageSectionInput("检查", "部署后检查健康状况。"));
        await Create("ops/rollback", "部署回滚方案", new("回滚步骤", "部署失败时先回滚到上一个版本。"), new("无关", "部署的历史沿革。"));
        await Create("ops/noise", "部署杂谈", new PageSectionInput("闲聊", "部署这个词在这里只是顺口提到。"));

        Models.Score = (_, doc) =>
            doc.Contains("回滚步骤", StringComparison.Ordinal) ? 0.9
            : doc.Contains("健康", StringComparison.Ordinal) ? 0.4
            : doc.Contains("顺口提到", StringComparison.Ordinal) ? 0.15
            : 0.0;

        var result = await RecallAsync(query: "部署");
        Assert.False(result.IsError, result.Text);
        Assert.True(result.Text.IndexOf("ops/rollback", StringComparison.Ordinal) < result.Text.IndexOf("ops/health", StringComparison.Ordinal), result.Text);
        Assert.Contains("### 回滚步骤 [", result.Text);
        Assert.DoesNotContain("### 无关 [", result.Text);
        Assert.DoesNotContain("ops/noise", result.Text);
        Assert.Contains(Models.RerankedDocuments, doc => doc.StartsWith("部署回滚方案\n回滚步骤\n", StringComparison.Ordinal) && doc.Contains("先回滚", StringComparison.Ordinal));

        // All units below floor -> plain empty reply.
        Models.Score = (_, _) => 0.0;
        Assert.Equal("No relevant memory.", (await RecallAsync(query: "部署")).Text);
    }

    [Fact]
    public async Task Configured_floor_and_top_k_override_defaults()
    {
        await Create("ops/first", "部署甲", new PageSectionInput("步骤", "部署甲的步骤。"));
        await Create("ops/second", "部署乙", new PageSectionInput("步骤", "部署乙的步骤。"));

        Configure("retrieval: { minRerankScore: 0.5 }");
        Models.Score = (_, _) => 0.3;
        Assert.Equal("No relevant memory.", (await RecallAsync(query: "部署")).Text);

        Configure("retrieval: { topK: 1 }");
        Models.Score = (_, doc) => doc.Contains("部署乙", StringComparison.Ordinal) ? 0.9 : 0.2;
        var top1 = await RecallAsync(query: "部署");
        Assert.Contains("[1] page ops/second", top1.Text);
        Assert.DoesNotContain("[2] ", top1.Text);
        Assert.DoesNotContain("ops/first", top1.Text);
    }

    [Fact]
    public async Task Reranker_outage_skips_filtering_with_note_and_resumes_after_cooldown()
    {
        await Create("ops/rollback", "部署回滚", new PageSectionInput("回滚步骤", "部署失败时先回滚。"));
        Models.RerankDown = true;
        Models.Score = (_, _) => 0.0;

        var down = await RecallAsync(query: "部署");
        Assert.Contains("ops/rollback", down.Text);
        Assert.Contains("reranker model is unavailable", down.Text);
        Assert.DoesNotContain("No relevant memory.", down.Text);

        Models.RerankDown = false;
        Home.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal("No relevant memory.", (await RecallAsync(query: "部署")).Text);
    }
}
