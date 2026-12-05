using TacitMemory.Core.Index;
using TacitMemory.Core.Retrieval;

namespace TacitMemory.Core.Tests;

public sealed class RecallTraceTests : CoreTestBase
{
    public RecallTraceTests() => InitReady(withModels: true);

    private async Task Create(string page, string title, params PageSectionInput[] sections)
    {
        var result = await CreatePageAsync(page, title, aliases: [title + "别名", title + "又名"], sections: sections);
        Assert.False(result.IsError, result.Text);
    }

    private Task<RecallTraceReport> Trace(string query, RetrievalOverrides? overrides = null) =>
        Service.Browse.TraceRecallAsync(new RecallTraceRequest(query, MinRerankScore: overrides?.MinRerankScore, TopK: overrides?.TopK, Candidates: overrides?.Candidates));

    private static TraceUnit Section(RecallTraceReport trace, string page, string section) =>
        trace.Units.Single(u => u.Source == page && u.Section == section);

    [Fact]
    public async Task Unreadable_page_is_skipped_and_next_result_takes_its_place()
    {
        // Manual sources prevent deletion from syncing so the index still returns the missing page.
        Home.UseManualSources();
        await Create("ops/rollback", "部署回滚", new PageSectionInput("回滚步骤", "部署失败时先回滚。"));
        await Create("ops/health", "部署健康检查", new PageSectionInput("检查", "部署后检查健康状况。"));
        await Create("ops/noise", "部署杂谈", new PageSectionInput("闲聊", "部署这个词只是顺口提到。"));
        Models.Score = (_, doc) => doc.Contains("回滚", StringComparison.Ordinal) ? 0.9 : doc.Contains("健康", StringComparison.Ordinal) ? 0.5 : 0.2;
        File.Delete(PagePath("ops/rollback"));

        var trace = await Trace("部署", new RetrievalOverrides(TopK: 2));

        Assert.Equal(UnitFate.Unreadable, Section(trace, "ops/rollback", "回滚步骤").Fate);
        Assert.Equal(1, Section(trace, "ops/health", "检查").Result);
        Assert.Equal(2, Section(trace, "ops/noise", "闲聊").Result);
        Assert.Equal(2, trace.Results.Count);
        Assert.Contains("2 result(s)", trace.Text);
    }

    [Fact]
    public async Task Trace_reports_unit_fates_ranks_scores_settings_and_candidate_cutoff()
    {
        Models.Embed = text => text.Contains("健康", StringComparison.Ordinal) || text == "部署" ? [1f, 0f] : [0f, 1f];
        await Create("ops/rollback", "部署回滚", new("回滚步骤", "部署失败时先回滚。"), new("回滚记录", "部署回滚做过两次。"));
        await Create("ops/health", "部署健康检查", new PageSectionInput("检查", "部署后检查健康状况。"));
        await Create("ops/noise", "部署杂谈", new PageSectionInput("闲聊", "部署这个词只是顺口提到。"));
        Models.Score = (_, doc) => doc.Contains("回滚", StringComparison.Ordinal) ? 0.9 : doc.Contains("健康", StringComparison.Ordinal) ? 0.5 : 0.0;

        var trace = await Trace("部署", new RetrievalOverrides(TopK: 1));
        Assert.Equal(UnitFate.Shown, Section(trace, "ops/rollback", "回滚步骤").Fate);
        Assert.Equal(1, Section(trace, "ops/rollback", "回滚步骤").Result);
        Assert.Equal(1, Section(trace, "ops/rollback", "回滚记录").Result);
        Assert.Equal(UnitFate.BeyondTopK, Section(trace, "ops/health", "检查").Fate);
        Assert.Null(Section(trace, "ops/health", "检查").Result);
        Assert.Equal(UnitFate.BelowThreshold, Section(trace, "ops/noise", "闲聊").Fate);
        Assert.Equal(0.0, Section(trace, "ops/noise", "闲聊").RerankScore);
        Assert.Equal("ops/rollback", Assert.Single(trace.Results).Page);
        Assert.Equal(1, trace.Settings.TopK.Value);
        Assert.NotEqual(trace.Settings.TopK.Value, trace.Settings.TopK.Configured);
        Assert.Equal(trace.Settings.Candidates.Configured, trace.Settings.Candidates.Value);
        Assert.Equal(0.20, trace.Settings.MinRerankScore.Configured);
        Assert.Equal(FullTextMethod.Phrase, trace.FullText);
        Assert.All(trace.Units.Where(u => u.FullTextRank is not null), u => Assert.NotNull(u.Bm25));
        Assert.All(trace.Units.Where(u => u.VectorRank is not null), u => Assert.NotNull(u.Distance));
        Assert.Equal(Enumerable.Range(1, trace.Units.Count), trace.Units.Select(u => u.FusedRank));

        // Units past Candidates are marked BeyondCandidates and never reranked.
        var capped = await Trace("部署", new RetrievalOverrides(Candidates: 2));
        Assert.Equal(2, capped.Settings.Candidates.Value);
        var beyond = capped.Units.Where(u => u.Fate == UnitFate.BeyondCandidates).ToList();
        Assert.NotEmpty(beyond);
        Assert.All(beyond, u => Assert.True(u.FusedRank > 2 && u.RerankScore is null));
        Assert.All(capped.Units.Where(u => u.FusedRank <= 2), u => Assert.NotNull(u.RerankScore));
    }

    [Theory]
    [InlineData(null, null, null, null)]
    [InlineData("ops", null, null, null)]
    [InlineData("Bad Name", null, null, null)]
    [InlineData(null, null, null, "activities")]
    [InlineData(null, null, null, "pages")]
    [InlineData(null, "2026-11-01", "2026-11-30", null)]
    public async Task Trace_matches_recall_text_markers_and_counts_across_filters(string? workstream, string? from, string? to, string? kind)
    {
        await Create("ops/rollback", "部署回滚", new("回滚步骤", "部署失败时先回滚。"), new("回滚记录", "部署回滚做过两次。"));
        await Create("web/deploy", "前端部署", new PageSectionInput("步骤", "部署前端前先构建。"));
        Assert.False((await Service.Tools.WriteRecentAsync(new WriteRecentRequest { Text = "部署流程改为先备份再上线。", Workstream = "ops" })).IsError);

        var report = await Service.Browse.TraceRecallAsync(new RecallTraceRequest("部署", workstream, from, to, kind));
        var recall = await RecallAsync(query: "部署", workstream: workstream, from: from, to: to, kind: kind);

        Assert.False(recall.IsError, recall.Text);
        Assert.Equal(recall.Text, report.Text);
        Assert.Equal(Enumerable.Range(1, report.Results.Count), report.Results.Select(r => r.Number));
        foreach (var r in report.Results)
        {
            var marker = r.Kind == "page" ? $"[{r.Number}] page {r.Page}: {r.Title}" : $"[{r.Number}] activity {r.Date} (test-machine) [{r.Code}]";
            Assert.Contains(marker, recall.Text);
        }
        Assert.Equal(report.Results.Count, report.Counts.Results);
        Assert.Equal(report.Units.Count, report.Counts.Fused);
    }

    [Theory]
    [InlineData("2026-13-01", null, null, "from")]
    [InlineData(null, "11/30", null, "to")]
    [InlineData("2026-11-30", "2026-11-01", null, "to")]
    [InlineData(null, null, "everything", "kind")]
    public async Task Recall_and_trace_refuse_the_same_invalid_parameter(string? from, string? to, string? kind, string parameter)
    {
        var recall = await RecallAsync(query: "部署", from: from, to: to, kind: kind);
        var refusal = await Assert.ThrowsAsync<TacitException>(() => Service.Browse.TraceRecallAsync(new RecallTraceRequest("部署", null, from, to, kind)));

        Assert.True(recall.IsError);
        Assert.Contains(parameter, recall.Text.Split('\n')[0]);
        Assert.Equal(parameter, Assert.Single(refusal.Problems!).Path);
    }

    [Fact]
    public async Task Trace_reports_all_validation_problems_and_overrides_match_config()
    {
        var refusal = await Assert.ThrowsAsync<TacitException>(() => Service.Browse.TraceRecallAsync(
            new RecallTraceRequest(" ", "Bad Name", "2026-13-01", "2026-11-01", "persona", MinRerankScore: 2, TopK: 0, Candidates: 3)));
        Assert.Equal(TacitError.RequestInvalid, refusal.Error);
        Assert.Equal(["query", "from", "kind", "minRerankScore", "topK"], refusal.Problems!.Select(p => p.Path));
        Assert.Contains("0 到 1", refusal.Problems!.Single(p => p.Path == "minRerankScore").Message);

        await Create("ops/rollback", "部署回滚", new("回滚步骤", "部署失败时先回滚。"), new("回滚记录", "部署回滚做过两次。"));
        await Create("ops/health", "部署健康检查", new PageSectionInput("检查", "部署后检查健康状况。"));
        await Create("web/deploy", "前端部署", new PageSectionInput("步骤", "部署前端前先构建。"));
        Models.Score = (_, doc) => doc.Contains("回滚", StringComparison.Ordinal) ? 0.9 : doc.Contains("健康", StringComparison.Ordinal) ? 0.4 : 0.1;

        var report = await Service.Browse.TraceRecallAsync(new RecallTraceRequest("部署", MinRerankScore: 0.3, TopK: 1, Candidates: 3));
        CloseService();
        File.WriteAllText(Path.Combine(Home.TacitHome, "config.yaml"), (Models.ModelsYaml() + "retrieval: { minRerankScore: 0.3, topK: 1, candidates: 3 }\n").ReplaceLineEndings("\n"));
        var recall = await RecallAsync(query: "部署");

        Assert.Equal(recall.Text, report.Text);
        Assert.Contains("ops/rollback", recall.Text);
        Assert.DoesNotContain("ops/health", recall.Text);
    }

    [Fact]
    public async Task Degraded_embedding_reranker_single_char_bm25_and_cooldown_match_recall()
    {
        await Create("ops/rollback", "部署回滚", new PageSectionInput("回滚步骤", "部署失败时先回滚。"));
        await Create("ops/health", "部署健康检查", new PageSectionInput("检查", "部署后检查健康状况。"));

        // Embedding down: full-text only (including single CJK char with BM25).
        Models.EmbeddingDown = true;
        var singleChar = await Trace("滚");
        Assert.Equal(FullTextMethod.Phrase, singleChar.FullText);
        var matched = singleChar.Units.Where(u => u.FullTextRank is not null).ToList();
        Assert.NotEmpty(matched);
        Assert.All(matched, u => Assert.NotNull(u.Bm25));

        var embTrace = await Trace("部署");
        var embRecall = await RecallAsync(query: "部署");
        Assert.True(embTrace.Embedding.Configured && !embTrace.Embedding.Answered);
        Assert.NotNull(embTrace.Embedding.Milliseconds);
        Assert.All(embTrace.Units, u => Assert.Null(u.VectorRank));
        Assert.Equal([RecallPipeline.EmbeddingDown], embTrace.Notes);
        Assert.Equal(embRecall.Text, embTrace.Text);

        // Both down: 2 notes matching recall.
        Models.RerankDown = true;
        var bothTrace = await Trace("部署");
        var bothRecall = await RecallAsync(query: "部署");
        Assert.Equal(2, bothTrace.Notes.Count);
        Assert.All(bothTrace.Notes, n => Assert.Contains(n, bothRecall.Text));

        // Reranker failure in trace triggers cooldown for subsequent recall and trace.
        Models.EmbeddingDown = false;
        Models.RerankDown = false;
        var calls = Models.RerankCalls;
        var cooledRecall = await RecallAsync(query: "部署");
        var cooledTrace = await Trace("部署");
        Assert.Equal(calls, Models.RerankCalls);
        Assert.Contains("reranker model is unavailable", cooledRecall.Text);
        Assert.True(cooledTrace.Reranker.CoolingDown && !cooledTrace.Reranker.Answered);
        Assert.All(cooledTrace.Units, u => Assert.Null(u.RerankScore));
        Assert.DoesNotContain(cooledTrace.Units, u => u.Fate == UnitFate.BelowThreshold);
    }

    [Fact]
    public async Task Trace_and_browse_reads_never_increment_usage_counts_while_recall_does()
    {
        await Create("ops/rollback", "部署回滚", new PageSectionInput("回滚步骤", "部署失败时先回滚。"));

        await Trace("部署");
        var brief = await Service.Browse.WorkstreamBriefAsync("ops");
        var page = await Service.Browse.PageAsync("ops", "rollback");
        Assert.Equal("ops/rollback", Assert.Single(brief.Groups.SelectMany(g => g.Pages)).Id);
        Assert.Equal("部署回滚", page.Title);
        Assert.All(await Service.PageCountsAsync(), e => Assert.Equal(0, e.Value));

        await RecallAsync(workstream: "ops");
        Assert.Equal(1, (await Service.PageCountsAsync())["ops/rollback"]);
        await RecallAsync(page: "ops/rollback");
        Assert.Equal(2, (await Service.PageCountsAsync())["ops/rollback"]);
        await RecallAsync(query: "部署");
        Assert.InRange((await Service.PageCountsAsync())["ops/rollback"], 3, long.MaxValue);
    }
}
