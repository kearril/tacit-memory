namespace TacitMemory.Core.Tests;

public sealed class ProbeTests : CoreTestBase
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    public ProbeTests() => InitReady(withModels: true);

    private TacitConfig Config => Home.Tacit().LoadConfig();

    private void UseModels(string models) =>
        File.WriteAllText(Path.Combine(Home.TacitHome, "config.yaml"), models.ReplaceLineEndings("\n"));

    private async Task<IReadOnlyList<ProbeResult>> ProbeAsync(params ModelRole[] roles) =>
        (await Home.Tacit().ProbeAsync(Config, roles, explicitTargets: false).WaitAsync(Guard)).Results;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Configured_models_succeed_across_generic_and_cloudflare_protocols(bool cloudflare)
    {
        if (cloudflare)
            UseModels(Models.ModelsYaml(rerankerCloudflare: true, decisionCloudflare: true));

        var results = cloudflare
            ? await ProbeAsync(ModelRole.Reranker, ModelRole.Decision)
            : await ProbeAsync(ModelRole.Embedding, ModelRole.Reranker, ModelRole.Decision);

        Assert.All(results, r =>
        {
            Assert.Equal(ProbeOutcome.Succeeded, r.Outcome);
            Assert.Equal(200, r.StatusCode);
        });
        if (cloudflare)
        {
            var rerank = Assert.Single(Models.RerankRequests);
            Assert.Equal("/ai/run/" + ModelDouble.CloudflareRerankModel, rerank.Path);
            Assert.False(rerank.Body.ContainsKey("model"));
            Assert.Single(Models.DecisionRequests);
        }
        else
        {
            Assert.Equal(1, Models.EmbeddingCalls);
            Assert.Equal(1, Models.RerankCalls);
            Assert.Equal(1, Models.DecisionCalls);
        }
    }

    [Theory]
    [InlineData(401, 600, 500)]
    [InlineData(500, 17, 17)]
    public async Task Http_error_fails_once_with_status_and_truncated_body(int status, int bodyLength, int expectedLength)
    {
        var body = status == 500 ? "upstream exploded" : new string('a', bodyLength);
        Models.ScriptEmbedding(ModelReply.StatusWithBody(status, body));

        var result = (await ProbeAsync(ModelRole.Embedding)).Single();

        Assert.Equal(ProbeOutcome.Failed, result.Outcome);
        Assert.Equal(ProbeFailure.HttpStatus, result.Failure);
        Assert.Equal(status, result.StatusCode);
        Assert.Equal(body[..expectedLength], result.ResponseBody);
        Assert.Equal(1, Models.EmbeddingCalls);
    }

    [Theory]
    [InlineData(ModelRole.Embedding, false, "{}")]
    [InlineData(ModelRole.Reranker, false, "{\"results\":[{\"index\":0,\"relevance_score\":0.5}]}")]
    [InlineData(ModelRole.Reranker, true, null)]
    public async Task Invalid_or_unsuccessful_model_reply_fails_as_wrong_format(ModelRole role, bool cloudflare, string? body)
    {
        if (cloudflare)
        {
            Models.CloudflareReportsFailure = true;
            UseModels(Models.ModelsYaml(rerankerCloudflare: true));
        }
        else if (role == ModelRole.Embedding)
        {
            Models.ScriptEmbedding(ModelReply.Body(body!));
        }
        else
        {
            Models.ScriptRerank(ModelReply.Body(body!));
        }

        var result = (await ProbeAsync(role)).Single();

        Assert.Equal(ProbeOutcome.Failed, result.Outcome);
        Assert.Equal(ProbeFailure.WrongFormat, result.Failure);
        Assert.Equal(200, result.StatusCode);
        Assert.Equal(1, role == ModelRole.Embedding ? Models.EmbeddingCalls : Models.RerankCalls);
    }

    [Fact]
    public async Task Timeout_and_dropped_connection_report_timeout_and_network_errors()
    {
        Models.ScriptEmbedding(ModelReply.Hang());
        var probe = ProbeAsync(ModelRole.Embedding);
        await Home.Clock.NextTimerAsync(Limit);
        await Models.EmbeddingRequestsReached(1);
        Home.Clock.Elapse(Limit);
        var timedOut = (await probe).Single();

        Assert.Equal(ProbeOutcome.Failed, timedOut.Outcome);
        Assert.Equal(ProbeFailure.Timeout, timedOut.Failure);
        Assert.Null(timedOut.StatusCode);
        Assert.Equal(Limit, timedOut.Elapsed);
        Assert.Equal(1, Models.EmbeddingCalls);

        Models.ScriptEmbedding(ModelReply.Drop());
        var dropped = (await ProbeAsync(ModelRole.Embedding)).Single();

        Assert.Equal(ProbeOutcome.Failed, dropped.Outcome);
        Assert.Equal(ProbeFailure.Network, dropped.Failure);
        Assert.Null(dropped.StatusCode);
        Assert.Null(dropped.ResponseBody);
        Assert.Equal(2, Models.EmbeddingCalls);
    }

    [Fact]
    public async Task Unconfigured_model_is_never_called()
    {
        UseModels($"models:\n  decision: {{ url: '{Models.DecisionUrl}', model: double-decision }}\n");

        var results = await ProbeAsync(ModelRole.Embedding, ModelRole.Reranker, ModelRole.Decision);

        Assert.Equal(ProbeOutcome.Unconfigured, results[0].Outcome);
        Assert.Equal(ProbeOutcome.Unconfigured, results[1].Outcome);
        Assert.Equal(ProbeOutcome.Succeeded, results[2].Outcome);
        Assert.Equal(TimeSpan.Zero, results[0].Elapsed);
        Assert.Equal(0, Models.EmbeddingCalls);
        Assert.Equal(0, Models.RerankCalls);
    }

    [Fact]
    public async Task Request_uses_built_in_text_only_and_masks_echoed_key()
    {
        const string marker = "MEMORY-MARKER-ZQX";
        WriteMemoryFile("pages/note.md", marker);

        await ProbeAsync(ModelRole.Embedding, ModelRole.Reranker, ModelRole.Decision);

        var sent = Models.EmbeddingRequests.Select(r => r.Body.ToJsonString())
            .Concat(Models.RerankRequests.Select(r => r.Body.ToJsonString()))
            .Concat(Models.DecisionRequests.Select(r => r.Body.ToJsonString()))
            .ToList();
        Assert.Equal(3, sent.Count);
        Assert.All(sent, body => Assert.DoesNotContain(marker, body));

        UseModels(Models.ModelsYaml(embeddingKey: "embed-secret-value"));
        Models.ScriptEmbedding(ModelReply.StatusWithBody(401, "bad key embed-secret-value"));
        var masked = (await ProbeAsync(ModelRole.Embedding)).Single();
        Assert.Equal("bad key ***", masked.ResponseBody);
    }

    [Fact]
    public async Task Failed_probe_leaves_no_cooldown_on_running_service()
    {
        _ = Service;
        Models.ScriptEmbedding(ModelReply.Status(503));

        var result = (await ProbeAsync(ModelRole.Embedding)).Single();

        Assert.Equal(ProbeFailure.HttpStatus, result.Failure);
        Assert.Equal(1, Models.EmbeddingCalls);
        Assert.DoesNotContain("Unavailable auxiliary models", await Service.Tools.ServerInstructionsAsync());

        var recall = await RecallAsync(query: "部署").WaitAsync(Guard);
        Assert.Equal(2, Models.EmbeddingCalls);
        Assert.DoesNotContain("embedding model is unavailable", recall.Text);
    }

    [Fact]
    public async Task Report_lines_use_config_language_glossary_names_and_body_limit()
    {
        Models.ScriptEmbedding(ModelReply.StatusWithBody(401, new string('a', 600)));

        var report = await Home.Tacit().ProbeAsync(Config, [ModelRole.Embedding, ModelRole.Reranker], explicitTargets: true).WaitAsync(Guard);
        var texts = report.Lines.Select(line => line.Text).ToList();

        Assert.Contains("探测结果", texts[0]);
        Assert.Contains(texts, text => text.StartsWith("嵌入模型：失败，HTTP 401，耗时 ", StringComparison.Ordinal));
        Assert.Contains("  响应体前 500 个字符：" + new string('a', 500), texts);
        Assert.Contains("reranker：成功", texts);
        Assert.Equal(StatusLevel.Problem, report.Lines.Single(line => line.Text.StartsWith("嵌入模型", StringComparison.Ordinal)).Level);
        Assert.Equal(StatusLevel.Ok, report.Lines.Single(line => line.Text.StartsWith("reranker", StringComparison.Ordinal)).Level);
    }
}
