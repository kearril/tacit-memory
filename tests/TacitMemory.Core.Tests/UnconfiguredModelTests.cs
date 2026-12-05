using Microsoft.Extensions.Logging;
using TacitMemory.Core.Index;

namespace TacitMemory.Core.Tests;

public sealed class UnconfiguredModelTests : CoreTestBase
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(30);
    private readonly CapturingLoggerFactory _logs = new();

    public UnconfiguredModelTests() => InitReady(withModels: true);

    protected override void DisposeResources() => Models.ReleaseEmbeddings();

    private MemoryService LoggedService => OpenService(_logs);

    private string EmbeddingLine => $"embedding: {{ url: '{Models.EmbeddingUrl}', model: double-embedding }}";
    private string DecisionLine => $"decision: {{ url: '{Models.DecisionUrl}', model: double-decision, apiKey: test-key }}";

    private void WriteModels(params string[] lines)
    {
        CloseService();
        var models = lines.Length == 0 ? "" : "models:\n" + string.Concat(lines.Select(line => "  " + line + "\n"));
        File.WriteAllText(Path.Combine(Home.TacitHome, "config.yaml"), "language: zh\n" + models);
    }

    private Task<ToolResult> CreateBackupPageAsync() =>
        CreatePageAsync("tacit-memory/backup", "备份", "每日自动备份到 zip", aliases: ["备份方式", "备份问题"], sections: [new("要点", "每日自动备份到 zip")]).WaitAsync(Guard);

    private Task<ToolResult> WriteEntryAsync(string text) =>
        Service.Tools.WriteRecentAsync(new WriteRecentRequest { Text = text }).WaitAsync(Guard);

    private Task<ToolResult> AddPreferenceAsync(string text) =>
        Service.Tools.WritePersonaAsync(new WritePersonaRequest { Op = "add", Section = "preferences", Text = text, Source = text }).WaitAsync(Guard);

    private int StoredVectors(string? model)
    {
        CloseService();
        using var index = new MemoryIndex(Memory, model, () => TestHome.Today, () => new Dictionary<string, DateOnly>());
        return index.Counts().Vectors;
    }

    [Fact]
    public async Task Without_any_model_writes_and_recalls_succeed_without_notes_or_calls()
    {
        WriteModels();

        var page = await CreateBackupPageAsync();
        var proposed = await Service.Tools.WritePersonaAsync(new WritePersonaRequest
        {
            Op = "propose",
            Section = "preferences",
            Text = "沟通：先要结论",
            Source = "先要结论",
        }).WaitAsync(Guard);
        var added = await AddPreferenceAsync("回复别太长");
        var first = await WriteEntryAsync("整理了备份方案");
        var second = await WriteEntryAsync("备份方案又改了一版");
        var recall = await RecallAsync(query: "备份").WaitAsync(Guard);

        foreach (var result in new[] { page, proposed, added, first, second, recall })
        {
            Assert.False(result.IsError, result.Text);
            Assert.DoesNotContain("Note:", result.Text);
        }
        Assert.Contains("备份", recall.Text);
        Assert.Equal(0, Models.EmbeddingCalls);
        Assert.Equal(0, Models.RerankCalls);
        Assert.Equal(0, Models.DecisionCalls);
        Assert.DoesNotContain("Unavailable auxiliary models", await Service.Tools.ServerInstructionsAsync());
    }

    [Fact]
    public async Task Unavailable_configured_models_report_unavailability_in_writes_and_instructions()
    {
        WriteModels(EmbeddingLine, DecisionLine);
        Models.EmbeddingDown = true;
        Models.DecisionDown = true;

        var page = await CreateBackupPageAsync();
        await WriteEntryAsync("整理了备份方案");
        var second = await WriteEntryAsync("备份方案又改了一版");
        var instructions = await Service.Tools.ServerInstructionsAsync();

        Assert.Contains("embedding model is unavailable", page.Text);
        Assert.Contains("decision model is unavailable", second.Text);
        Assert.Contains("- Unavailable auxiliary models: ", instructions);
        Assert.Contains("decision", instructions);
        Assert.DoesNotContain("reranker", instructions);
    }

    [Fact]
    public async Task Partial_model_configuration_skips_unconfigured_calls_and_reports_states()
    {
        WriteModels(EmbeddingLine);

        await WriteEntryAsync("整理了备份方案");
        var second = await WriteEntryAsync("备份方案又改了一版");
        var recall = await RecallAsync(query: "备份").WaitAsync(Guard);
        var status = await Service.Reports.StatusAsync(new Uri("http://127.0.0.1:18888/mcp")).WaitAsync(Guard);

        Assert.DoesNotContain("Note:", second.Text);
        Assert.DoesNotContain("reranker", recall.Text);
        Assert.Equal(0, Models.DecisionCalls);
        Assert.Equal(0, Models.RerankCalls);

        var items = status.Models!.Items;
        Assert.Equal(ModelState.Available, items.Single(item => item.Role == "embedding").State);
        Assert.Equal(ModelState.Unconfigured, items.Single(item => item.Role == "reranker").State);
        Assert.Equal(ModelState.Unconfigured, items.Single(item => item.Role == "decision").State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Consolidation_marks_unconfigured_categories_and_only_runs_configured_embeddings(bool withEmbedding)
    {
        WriteModels(withEmbedding ? [EmbeddingLine] : []);
        await AddPreferenceAsync("沟通：先要结论");
        await AddPreferenceAsync("回复别太长");

        var report = await Service.Tools.ConsolidationReportAsync().WaitAsync(Guard);
        var section = ReportSection(report, "Conflicting persona entries");

        Assert.Contains("Not checked (not configured)", section);
        Assert.DoesNotContain("unavailable", section);
        Assert.Equal(0, Models.DecisionCalls);
        Assert.True(withEmbedding ? Models.EmbeddingCalls > 0 : Models.EmbeddingCalls == 0);
    }

    [Fact]
    public void Startup_log_names_unconfigured_models_without_urls_or_keys()
    {
        WriteModels(EmbeddingLine);
        _ = LoggedService;

        var line = Assert.Single(_logs.Entries, entry => entry.Level == LogLevel.Information && entry.Message.Contains("reranker", StringComparison.Ordinal));
        Assert.Contains("decision", line.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Models.DecisionUrl.Host, line.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("test-key", line.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("embedding", line.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Removing_embedding_model_preserves_vectors_and_changing_model_rebuilds_them()
    {
        WriteModels(EmbeddingLine);
        await CreateBackupPageAsync();
        await Service.SettledAsync().WaitAsync(Guard);
        var stored = StoredVectors("double-embedding");
        Assert.True(stored > 0);

        WriteModels();
        _ = Service;
        await Service.SettledAsync().WaitAsync(Guard);
        Assert.Equal(stored, StoredVectors(null));

        var callsBefore = Models.EmbeddingCalls;
        WriteModels(EmbeddingLine);
        _ = Service;
        await Service.SettledAsync().WaitAsync(Guard);
        Assert.Equal(callsBefore, Models.EmbeddingCalls);
        Assert.Equal(stored, StoredVectors("double-embedding"));

        WriteModels(EmbeddingLine.Replace("double-embedding", "another-embedding", StringComparison.Ordinal));
        _ = Service;
        await Service.SettledAsync().WaitAsync(Guard);
        Assert.True(Models.EmbeddingCalls > callsBefore);
        Assert.True(StoredVectors("another-embedding") > 0);
    }

    [Fact]
    public async Task Reindex_without_embedding_model_rebuilds_full_text_and_reports_unconfigured()
    {
        WriteModels();
        await CreateBackupPageAsync();

        var result = await Service.Maintenance.ReindexAsync().WaitAsync(Guard);

        Assert.Equal(0, result.Vectors);
        Assert.False(result.VectorsPending);
        Assert.True(result.Units > 0);
        Assert.Contains("嵌入模型未配置", result.Report);
        Assert.DoesNotContain("向量将在模型恢复后补齐", result.Report);
        Assert.Contains("备份", (await RecallAsync(query: "备份").WaitAsync(Guard)).Text);
    }

    [Fact]
    public async Task Cached_decision_is_ignored_once_decision_model_is_removed()
    {
        WriteModels(EmbeddingLine, DecisionLine);
        await AddPreferenceAsync("沟通：先要结论");
        await AddPreferenceAsync("回复别太长");
        await Service.Tools.ConsolidationReportAsync().WaitAsync(Guard);
        await Service.SettledAsync().WaitAsync(Guard);
        var asked = Models.DecisionCalls;
        Assert.True(asked > 0);

        WriteModels(EmbeddingLine);
        var report = await Service.Tools.ConsolidationReportAsync().WaitAsync(Guard);

        Assert.Contains("Not checked (not configured)", ReportSection(report, "Conflicting persona entries"));
        Assert.Equal(asked, Models.DecisionCalls);
    }
}
