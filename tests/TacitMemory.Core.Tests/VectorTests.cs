using System.Collections.Concurrent;

namespace TacitMemory.Core.Tests;

public sealed class VectorTests : CoreTestBase
{
    private static readonly float[] Travel = [1f, 0f];
    private static readonly float[] Elsewhere = [0f, 1f];
    private static readonly float[] Middle = Normalize([0.6f, 0.8f]);

    public VectorTests()
    {
        Models.Embed = text => text.Contains("差旅", StringComparison.Ordinal) || text.Contains("出差", StringComparison.Ordinal) ? Travel : Elsewhere;
        InitReady(withModels: true);
    }

    private Task<ToolResult> Create(string page, string title, string body) =>
        CreatePageAsync(page, title, body, aliases: [title + "别名", title + "又名"], sections: [new("内容", body)]);

    [Fact]
    public async Task Semantic_vector_recall_embeds_title_with_sections_keeps_title_visible_to_reranker_and_reembeds_on_rename()
    {
        var embedded = new ConcurrentBag<string>();
        var baseEmbed = Models.Embed;
        Models.Embed = text => { embedded.Add(text); return baseEmbed(text); };
        // Title unit itself scores 0 so only a section that includes the page title passes rerank.
        Models.Score = (_, doc) => doc.Contains("别名", StringComparison.Ordinal) ? 0 : doc.Contains("差旅", StringComparison.Ordinal) ? 1 : 0;

        await Create("company/reimburse", "差旅报销流程", "票据贴好后交给财务，月底统一打款。");
        await Service.SettledAsync();
        Assert.Contains("差旅报销流程\n内容\n票据贴好后交给财务，月底统一打款。", embedded);
        Assert.Contains("差旅报销流程\n差旅报销流程别名\n差旅报销流程又名", embedded);

        var result = await RecallAsync(query: "出差的钱怎么拿回来");
        Assert.Contains("company/reimburse", result.Text);
        Assert.Contains("### 内容", result.Text);
        Assert.Contains("月底统一打款", result.Text);
        Assert.DoesNotContain("embedding model is unavailable", result.Text);

        // Renaming re-embeds sections under the new title.
        var renamed = await Service.Tools.WritePageAsync(new WritePageRequest { Op = "update_header", Page = "company/reimburse", Title = "异地差旅报销" });
        Assert.False(renamed.IsError, renamed.Text);
        await Service.SettledAsync();
        Assert.Contains("异地差旅报销\n内容\n票据贴好后交给财务，月底统一打款。", embedded);
    }

    [Fact]
    public async Task Full_text_plus_vector_ranks_above_full_text_alone()
    {
        Models.Embed = text => text.Contains("近邻", StringComparison.Ordinal) ? Travel : text.Contains("填充", StringComparison.Ordinal) ? Middle : Elsewhere;
        await Create("p/words-only", "全文页", "部署失败 部署失败 部署失败，日志里全是部署失败。");
        await Create("p/both", "近邻页", "部署失败一次，近邻。");
        foreach (var n in Enumerable.Range(1, 4))
            await Create($"p/filler-{n}", $"填充页{n}", $"无关的填充内容{n}。");
        var stored = Models.Embed;
        Models.Embed = text => text == "部署失败" ? Travel : stored(text);

        var result = await RecallAsync(query: "部署失败");
        Assert.True(result.Text.IndexOf("p/both", StringComparison.Ordinal) < result.Text.IndexOf("p/words-only", StringComparison.Ordinal), result.Text);
    }

    [Fact]
    public async Task Embedding_outage_falls_back_to_full_text_and_model_or_dimension_changes_rebuild_vectors()
    {
        Models.EmbeddingDown = true;
        var written = await Create("company/reimburse", "差旅报销流程", "票据贴好后交给财务。");
        var byWords = await RecallAsync(query: "报销流程");
        var bySense = await RecallAsync(query: "出差的钱怎么拿回来");
        Assert.False(written.IsError, written.Text);
        Assert.Contains("embedding model is unavailable", written.Text);
        Assert.Contains("company/reimburse", byWords.Text);
        Assert.Contains("embedding model is unavailable", byWords.Text);
        Assert.DoesNotContain("company/reimburse", bySense.Text);

        // Recovery after cooldown backfills vectors.
        Models.EmbeddingDown = false;
        Home.Clock.Advance(TimeSpan.FromMinutes(1));
        await RecallAsync(query: "随便查一下");
        await Service.SettledAsync();
        Assert.Contains("company/reimburse", (await RecallAsync(query: "出差的钱怎么拿回来")).Text);

        // Switching embedding model regenerates vectors on restart.
        CloseService();
        File.WriteAllText(Path.Combine(Home.TacitHome, "config.yaml"), Models.ModelsYaml("another-embedding").ReplaceLineEndings("\n"));
        var callsBefore = Models.EmbeddingCalls;
        _ = Service;
        await Service.SettledAsync();
        Assert.True(Models.EmbeddingCalls > callsBefore);
        Assert.Contains("company/reimburse", (await RecallAsync(query: "出差的钱怎么拿回来")).Text);

        // Changing vector dimension drops and regenerates vectors.
        var original = Models.Embed;
        Models.Embed = text => [.. original(text), .. new float[8]];
        await RecallAsync(query: "出差");
        await Service.SettledAsync();
        Assert.Contains("company/reimburse", (await RecallAsync(query: "出差的钱怎么拿回来")).Text);
    }

    private static float[] Normalize(float[] v)
    {
        var len = MathF.Sqrt(v.Sum(x => x * x));
        return v.Select(x => x / len).ToArray();
    }
}
