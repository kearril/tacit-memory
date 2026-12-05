namespace TacitMemory.Core.Tests;

public sealed class ModelProtocolTests : CoreTestBase
{
    public ModelProtocolTests() => InitReady(withModels: true);

    private void Configure(
        string? embeddingKey = null, string? rerankerKey = null, string decisionKey = "test-key",
        bool embeddingCloudflare = false, bool rerankerCloudflare = false, bool decisionCloudflare = false) =>
        File.WriteAllText(
            Path.Combine(Home.TacitHome, "config.yaml"),
            Models.ModelsYaml(
                embeddingKey: embeddingKey,
                rerankerKey: rerankerKey,
                decisionKey: decisionKey,
                embeddingCloudflare: embeddingCloudflare,
                rerankerCloudflare: rerankerCloudflare,
                decisionCloudflare: decisionCloudflare).ReplaceLineEndings("\n"));

    private Task<ToolResult> WriteDeployAsync(string page, string title, string body) =>
        Service.Tools.WritePageAsync(PageRequest(page, title, ToolValues.PageTypes.Work, [title + "别名", title + "又名"], [new("现象", body)]));

    private async Task CreateDeployAsync(string page, string title, string body) =>
        Assert.False((await WriteDeployAsync(page, title, body)).IsError);

    private async Task WriteAndRecallAsync()
    {
        await CreateDeployAsync("ops/deploy", "部署流程", "部署前先备份数据库。");
        await RecallAsync(query: "部署");
    }

    private Task WriteSimilarPageAsync() =>
        CreateDeployAsync("ops/deploy-again", "部署流程的问题", "部署后中文搜索没有结果。");

    [Fact]
    public async Task Generic_requests_hit_configured_urls_and_carry_protocol_fields()
    {
        Configure();
        await WriteAndRecallAsync();
        await WriteSimilarPageAsync();

        Assert.NotEmpty(Models.EmbeddingRequests);
        Assert.All(Models.EmbeddingRequests, r => Assert.Equal(Models.EmbeddingUrl.AbsolutePath, r.Path));
        var embedding = Models.EmbeddingRequests.First();
        Assert.Equal("double-embedding", embedding.Body["model"]!.GetValue<string>());
        Assert.NotEmpty(embedding.Body["input"]!.AsArray());

        Assert.NotEmpty(Models.RerankRequests);
        Assert.All(Models.RerankRequests, r => Assert.Equal(Models.RerankUrl.AbsolutePath, r.Path));
        var rerank = Models.RerankRequests.First();
        Assert.Equal("double-reranker", rerank.Body["model"]!.GetValue<string>());
        Assert.False(string.IsNullOrEmpty(rerank.Body["query"]!.GetValue<string>()));
        Assert.NotEmpty(rerank.Body["documents"]!.AsArray());

        Assert.NotEmpty(Models.DecisionRequests);
        Assert.All(Models.DecisionRequests, r => Assert.Equal(Models.DecisionUrl.AbsolutePath, r.Path));
        var decision = Models.DecisionRequests.Last();
        Assert.Equal("double-decision", decision.Body["model"]!.GetValue<string>());
        Assert.False(string.IsNullOrEmpty(decision.Body["state"]!.GetValue<string>()));
        Assert.Equal("choice", decision.Body["questions"]!.AsObject().Single().Value!["type"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("emb-key", "rer-key", "test-key", false)]
    [InlineData(null, null, "", false)]
    [InlineData(null, "rer-key", "test-key", true)]
    public async Task Requests_carry_bearer_token_only_when_key_is_configured(string? embKey, string? rerKey, string decKey, bool cloudflare)
    {
        Configure(embeddingKey: embKey, rerankerKey: rerKey, decisionKey: decKey, rerankerCloudflare: cloudflare, decisionCloudflare: cloudflare);

        await WriteAndRecallAsync();
        await WriteSimilarPageAsync();

        if (!cloudflare)
        {
            Assert.NotEmpty(Models.EmbeddingRequests);
            Assert.All(Models.EmbeddingRequests, r => Assert.Equal(embKey is null ? null : $"Bearer {embKey}", r.Authorization));
        }
        Assert.NotEmpty(Models.RerankRequests);
        Assert.All(Models.RerankRequests, r => Assert.Equal(rerKey is null ? null : $"Bearer {rerKey}", r.Authorization));
        Assert.NotEmpty(Models.DecisionRequests);
        Assert.All(Models.DecisionRequests, r => Assert.Equal(string.IsNullOrEmpty(decKey) ? null : $"Bearer {decKey}", r.Authorization));
    }

    [Fact]
    public async Task Cloudflare_reranker_requests_carry_query_and_contexts_and_no_model()
    {
        Configure(rerankerCloudflare: true);
        await WriteAndRecallAsync();

        Assert.NotEmpty(Models.RerankRequests);
        Assert.All(Models.RerankRequests, r => Assert.Equal(Models.CloudflareRerankUrl.AbsolutePath, r.Path));
        var body = Models.RerankRequests.First().Body;
        Assert.False(body.ContainsKey("model"));
        Assert.False(body.ContainsKey("documents"));
        Assert.False(string.IsNullOrEmpty(body["query"]!.GetValue<string>()));
        var contexts = body["contexts"]!.AsArray();
        Assert.NotEmpty(contexts);
        Assert.All(contexts, ctx => Assert.False(string.IsNullOrEmpty(ctx!["text"]!.GetValue<string>())));
    }

    [Fact]
    public async Task Cloudflare_reranker_ranks_by_scored_id_and_drops_below_floor()
    {
        Configure(rerankerCloudflare: true);
        await CreateDeployAsync("ops/health", "部署健康检查", "部署后检查健康状况。");
        await CreateDeployAsync("ops/rollback", "部署回滚方案", "部署失败时先回滚到上一个版本。");
        await CreateDeployAsync("ops/noise", "部署杂谈", "部署这个词在这里只是顺口提到。");
        Models.Score = (_, document) => document.Contains("回滚", StringComparison.Ordinal) ? 0.9
            : document.Contains("健康", StringComparison.Ordinal) ? 0.4 : 0.05;

        var result = await RecallAsync(query: "部署");

        Assert.False(result.IsError, result.Text);
        Assert.Contains("ops/rollback", result.Text);
        Assert.True(result.Text.IndexOf("ops/rollback", StringComparison.Ordinal) < result.Text.IndexOf("ops/health", StringComparison.Ordinal), result.Text);
        Assert.DoesNotContain("ops/noise", result.Text);
    }

    [Fact]
    public async Task Cloudflare_decision_sends_system_one_body_and_reads_answer_from_result()
    {
        Configure(decisionCloudflare: true);
        await CreateDeployAsync("ops/deploy", "部署流程", "部署前先备份数据库。");
        Models.Choose = (_, options) => PickOption(options, text => text.Contains("部署流程", StringComparison.Ordinal), 0.95);

        var result = await WriteDeployAsync("ops/deploy-again", "部署流程的问题", "部署后中文搜索没有结果。");

        Assert.True(result.IsError);
        Assert.Contains("already records the same matter", result.Text);
        Assert.NotEmpty(Models.DecisionRequests);
        Assert.All(Models.DecisionRequests, r => Assert.Equal(Models.CloudflareDecisionUrl.AbsolutePath, r.Path));
        var body = Models.DecisionRequests.Last().Body;
        Assert.Equal("double-decision", body["model"]!.GetValue<string>());
        Assert.False(string.IsNullOrEmpty(body["state"]!.GetValue<string>()));
        Assert.Equal("choice", body["questions"]!.AsObject().Single().Value!["type"]!.GetValue<string>());
    }

    [Fact]
    public async Task Embedding_model_with_cloudflare_provider_sends_generic_request()
    {
        Configure(embeddingCloudflare: true);
        await WriteAndRecallAsync();

        Assert.NotEmpty(Models.EmbeddingRequests);
        Assert.All(Models.EmbeddingRequests, r =>
        {
            Assert.Equal(Models.EmbeddingUrl.AbsolutePath, r.Path);
            Assert.Equal("double-embedding", r.Body["model"]!.GetValue<string>());
            Assert.NotEmpty(r.Body["input"]!.AsArray());
        });
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{\"success\":false,\"errors\":[],\"messages\":[]}")]
    [InlineData("{\"success\":true,\"errors\":[],\"messages\":[]}")]
    [InlineData("{\"success\":true,\"result\":{\"response\":[{\"id\":99,\"score\":0.9}]}}")]
    [InlineData("{\"success\":true,\"result\":{\"response\":[{\"id\":0,\"score\":0.9},{\"id\":0,\"score\":0.8}]}}")]
    [InlineData("{\"success\":true,\"result\":{\"response\":[]}}")]
    public async Task Cloudflare_reranker_refusal_or_malformed_reply_is_called_once_and_skipped(string? reply)
    {
        Configure(rerankerCloudflare: true);
        await CreateDeployAsync("ops/deploy", "部署流程", "部署前先备份数据库。");
        if (reply is null)
            Models.CloudflareReportsFailure = true;
        else
            Models.ScriptRerank(ModelReply.Body(reply));
        var before = Models.RerankCalls;

        var result = await RecallAsync(query: "部署");

        Assert.Equal(before + 1, Models.RerankCalls);
        Assert.Contains("ops/deploy", result.Text);
        Assert.Contains("the reranker model is unavailable", result.Text);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{\"success\":false,\"errors\":[],\"messages\":[]}")]
    [InlineData("{\"success\":true,\"errors\":[],\"messages\":[]}")]
    [InlineData("{\"success\":true,\"result\":{\"model\":\"clef-flash\"}}")]
    public async Task Cloudflare_decision_refusal_or_malformed_reply_is_called_once_and_unavailable(string? reply)
    {
        Configure(decisionCloudflare: true);
        await CreateDeployAsync("ops/deploy", "部署流程", "部署前先备份数据库。");
        if (reply is null)
            Models.CloudflareReportsFailure = true;
        else
            Models.ScriptDecision(ModelReply.Body(reply));
        var before = Models.DecisionCalls;

        var result = await WriteDeployAsync("ops/deploy-again", "部署流程的问题", "部署后中文搜索没有结果。");

        Assert.Equal(before + 1, Models.DecisionCalls);
        Assert.False(result.IsError, result.Text);
        Assert.Contains("the decision model is unavailable", result.Text);
    }
}
