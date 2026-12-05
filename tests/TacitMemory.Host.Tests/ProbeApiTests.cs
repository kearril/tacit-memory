using System.Net;
using System.Text.Json;
using TacitMemory.Core;
using TacitMemory.Core.Tests;
using TacitMemory.Host.Api;

namespace TacitMemory.Host.Tests;

public sealed class ProbeApiTests : HostTestBase
{
    private protected override ModelDouble CreateModels() => new();

    private async Task<ProbeReport> ProbeAsync()
    {
        using var response = await PostRawAsync("/api/probe", "{}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJsonAsync<ProbeReport>(response);
    }

    [Fact]
    public async Task Probes_three_models_in_order_and_serializes_elapsed_milliseconds()
    {
        using var response = await PostRawAsync("/api/probe", "{}");
        var body = await response.Content.ReadAsStringAsync();

        var report = JsonSerializer.Deserialize<ProbeReport>(body, ManagementApiJson.Options)!;
        Assert.Equal([ModelRole.Embedding, ModelRole.Reranker, ModelRole.Decision], report.Results.Select(r => r.Role));
        Assert.All(report.Results, r => Assert.Equal(ProbeOutcome.Succeeded, r.Outcome));
        Assert.Contains("\"elapsedMilliseconds\":", body);
        Assert.DoesNotContain("\"elapsed\":", body);
        Assert.Equal(3, report.Lines.Count(line => line.Level is not null));
    }

    [Fact]
    public async Task Failed_model_is_reported_in_200_response()
    {
        Models!.EmbeddingDown = true;

        var report = await ProbeAsync();

        var embedding = report.Results.Single(r => r.Role == ModelRole.Embedding);
        Assert.Equal(ProbeOutcome.Failed, embedding.Outcome);
        Assert.NotNull(embedding.Failure);
        Assert.All(report.Results.Where(r => r.Role != ModelRole.Embedding), r => Assert.Equal(ProbeOutcome.Succeeded, r.Outcome));
    }

    [Fact]
    public async Task Reads_updated_config_and_returns_409_when_config_is_invalid()
    {
        var configPath = Path.Combine(Home.TacitHome, "config.yaml");
        File.WriteAllText(configPath, "");
        var calls = (Models!.EmbeddingCalls, Models.RerankCalls, Models.DecisionCalls);

        var report = await ProbeAsync();
        Assert.All(report.Results, r => Assert.Equal(ProbeOutcome.Unconfigured, r.Outcome));
        Assert.Equal(calls, (Models.EmbeddingCalls, Models.RerankCalls, Models.DecisionCalls));

        File.WriteAllText(configPath, "server: [");
        using var response = await PostRawAsync("/api/probe", "{}");
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(TacitError.ConfigInvalid, (await ReadJsonAsync<ApiError>(response)).Error);
    }
}
