using System.Globalization;
using TacitMemory.Core.Retrieval;

namespace TacitMemory.Core.Tests;

public sealed class RetrievalEvolutionTests : CoreTestBase
{
    private DateOnly _day = TestHome.Today;

    public RetrievalEvolutionTests() => InitReady(withModels: true);

    private void GoTo(DateOnly target)
    {
        Home.Clock.Advance(TimeSpan.FromDays(target.DayNumber - _day.DayNumber));
        _day = target;
    }

    private async Task Create(
        string page,
        string type,
        string title,
        string[]? related = null,
        string[]? supersedes = null,
        params (string Name, string Body)[] sections)
    {
        var result = await CreatePageAsync(
            page,
            title,
            type: type,
            aliases: [title + "别名", title + "又名"],
            sections: [.. sections.Select(s => new PageSectionInput(s.Name, s.Body))],
            related: related,
            supersedes: supersedes);
        Assert.False(result.IsError, result.Text);
    }

    private async Task WriteActivity(string text, string? workstream = null)
    {
        var result = await Service.Tools.WriteRecentAsync(new WriteRecentRequest { Text = text, Workstream = workstream });
        Assert.False(result.IsError, result.Text);
    }

    [Fact]
    public async Task Superseded_seed_pulls_active_replacement_via_graph_expansion_and_ranks_it_first()
    {
        await Create("my-app/old-cache", ToolValues.PageTypes.Decision, "进程内缓存", sections: [("决定", "早期采用进程内字典缓存热点数据。")]);
        await Create("my-app/new-cache", ToolValues.PageTypes.Decision, "共享 Valkey 集群", supersedes: ["my-app/old-cache"], sections: [("决定", "改用独立 Valkey 实例统一承接会话。")]);

        // Full-text matches only old-cache; 1-hop graph expansion injects new-cache.
        Models.EmbeddingDown = true;
        Models.Score = (_, doc) => doc.Contains("进程内", StringComparison.Ordinal) ? 0.90 : 0.30;

        var trace = await Service.Browse.TraceRecallAsync(new RecallTraceRequest("进程内字典缓存"));

        Assert.Equal(2, trace.Results.Count);
        Assert.Equal(("my-app/new-cache", PageType.Decision, false), (trace.Results[0].Page, trace.Results[0].PageType, trace.Results[0].Overturned));
        Assert.Equal(("my-app/old-cache", true), (trace.Results[1].Page, trace.Results[1].Overturned));
        Assert.Equal(["my-app/new-cache"], trace.Results[1].SupersededBy);

        var expanded = trace.Units.First(u => u.Source == "my-app/new-cache" && u.GraphOrigin == GraphOrigin.Supersedes);
        Assert.Equal(0.30, expanded.RerankScore);
        Assert.True(expanded.FinalScore > 0.75, $"Expected inherited score ~0.765, got {expanded.FinalScore}");

        Assert.Contains("[1] page my-app/new-cache: 共享 Valkey 集群 (decision)\n", trace.Text);
        Assert.Contains("[2] page my-app/old-cache: 进程内缓存 (decision, overturned -> my-app/new-cache)\n", trace.Text);
        Assert.DoesNotContain("Links:", trace.Text);
    }

    [Fact]
    public async Task Standalone_overturned_decision_still_ranks_first_when_directly_queried()
    {
        await Create("my-app/abandoned-proto", ToolValues.PageTypes.Decision, "弃用的自研协议", sections: [("决定", "尝试自研二进制帧协议。"), ("Overturned", "维护成本过高，已彻底放弃。")]);
        await Create("my-app/other-note", ToolValues.PageTypes.Work, "协议压测记录", sections: [("产出", "记录协议基准数据。")]);
        Models.Score = (_, doc) => doc.Contains("维护成本", StringComparison.Ordinal) ? 0.95 : 0.40;

        var trace = await Service.Browse.TraceRecallAsync(new RecallTraceRequest("自研协议为什么放弃"));

        Assert.Equal("my-app/abandoned-proto", trace.Results[0].Page);
        Assert.True(trace.Results[0].Overturned);
        Assert.Contains("(decision, overturned)\n", trace.Text);
    }

    [Fact]
    public async Task Related_1hop_expansion_injects_linked_neighbor_and_respects_filters_and_links_footer()
    {
        await Create("my-app/gateway-timeout", ToolValues.PageTypes.Incident, "网关超时排查", sections: [("现象", "入口网关间歇性返回 504。")]);
        await Create("my-app/pool-tuning", ToolValues.PageTypes.Decision, "连接池参数规范", related: ["my-app/gateway-timeout"], sections: [("决定", "上游最大连接数保持 64 并发。")]);
        await Create("other-app/cross-ws", ToolValues.PageTypes.Entity, "跨主线依赖", related: ["my-app/gateway-timeout"], sections: [("现状", "另一条主线的上游服务。")]);

        Models.EmbeddingDown = true;
        Models.Score = (_, doc) => doc.Contains("504", StringComparison.Ordinal) ? 0.95 : doc.Contains("连接池", StringComparison.Ordinal) ? 0.80 : 0.75;

        var trace = await Service.Browse.TraceRecallAsync(new RecallTraceRequest("网关 504", Workstream: "my-app"));
        Assert.Contains(trace.Results, r => r.Page == "my-app/gateway-timeout");
        Assert.Contains(trace.Results, r => r.Page == "my-app/pool-tuning");
        Assert.DoesNotContain(trace.Units, u => u.Source == "other-app/cross-ws");
        Assert.Contains(trace.Units, u => u.Source == "my-app/pool-tuning" && u.GraphOrigin == GraphOrigin.Related);
        Assert.Contains("Links: related other-app/cross-ws (entity)", trace.Text);
    }

    [Fact]
    public async Task General_search_applies_activity_prior_and_recency_decay_while_pages_never_decay_and_kind_activities_skips_both()
    {
        await Create("my-app/old-decision", ToolValues.PageTypes.Decision, "缓存架构定型", sections: [("决定", "统一采用共享缓存架构。")]);
        await WriteActivity("调整共享缓存架构的监控阈值。", workstream: "my-app");
        GoTo(_day.AddDays(180));
        await WriteActivity("复盘共享缓存架构的容量规划。", workstream: "my-app");
        Models.Score = (_, _) => 0.90;

        var general = await Service.Browse.TraceRecallAsync(new RecallTraceRequest("共享缓存架构"));
        Assert.Equal(3, general.Results.Count);
        Assert.Equal("page", general.Results[0].Kind);
        Assert.Equal("activity", general.Results[1].Kind);
        Assert.Contains("容量规划", general.Results[1].Text);
        Assert.Equal("activity", general.Results[2].Kind);
        Assert.Contains("监控阈值", general.Results[2].Text);

        var pageUnit = general.Units.First(u => u.Source == "my-app/old-decision" && u.Section == "决定");
        var freshUnit = general.Units.First(u => u.Text.Contains("容量规划", StringComparison.Ordinal));
        var staleUnit = general.Units.First(u => u.Text.Contains("监控阈值", StringComparison.Ordinal));
        Assert.Equal(0.90, pageUnit.FinalScore!.Value, precision: 6);
        Assert.Equal(0.90 * 0.80, freshUnit.FinalScore!.Value, precision: 6);
        Assert.Equal(0.90 * 0.80 * (0.70 + 0.30 * 0.25), staleUnit.FinalScore!.Value, precision: 4);

        var activitiesOnly = await Service.Browse.TraceRecallAsync(new RecallTraceRequest("共享缓存架构", Kind: ToolValues.RecallKinds.Activities));
        Assert.All(activitiesOnly.Units, u => Assert.Equal(0.90, u.FinalScore!.Value, precision: 6));
    }

    [Fact]
    public async Task Two_tier_gating_enforces_default_floor_and_relative_cutoff_and_handles_zero_floor_ties()
    {
        await Create("my-app/primary", ToolValues.PageTypes.Decision, "日志归档策略", sections: [("决定", "日志按日轮转归档。")]);
        await Create("my-app/secondary", ToolValues.PageTypes.Work, "日志压缩任务", sections: [("产出", "归档日志采用 zstd 压缩。")]);
        await Create("my-app/tail", ToolValues.PageTypes.Work, "日志顺带提及", sections: [("产出", "某次顺带提到日志一词。")]);
        await Create("my-app/below-floor", ToolValues.PageTypes.Work, "日志低分噪声", sections: [("产出", "日志噪声低于默认阈值。")]);

        Models.Score = (_, doc) =>
            doc.Contains("按日轮转", StringComparison.Ordinal) ? 0.95
            : doc.Contains("zstd", StringComparison.Ordinal) ? 0.70
            : doc.Contains("顺带提到", StringComparison.Ordinal) ? 0.25
            : 0.15;

        var trace = await Service.Browse.TraceRecallAsync(new RecallTraceRequest("日志"));
        Assert.Equal(["my-app/primary", "my-app/secondary"], trace.Results.Select(r => r.Page));
        Assert.Equal(UnitFate.BelowRelativeFloor, trace.Units.Single(u => u.Source == "my-app/tail" && u.Section == "产出").Fate);
        Assert.Equal(UnitFate.BelowThreshold, trace.Units.Single(u => u.Source == "my-app/below-floor" && u.Section == "产出").Fate);
        Assert.Equal(0.20, trace.Settings.MinRerankScore.Configured);

        // Zero-score tie with minRerankScore=0.0 must not drop tied matches via relative cutoff.
        Models.Score = (_, _) => 0.0;
        var zero = await Service.Browse.TraceRecallAsync(new RecallTraceRequest("日志", MinRerankScore: 0.0));
        Assert.Equal(4, zero.Results.Count);
        Assert.DoesNotContain(zero.Units, u => u.Fate == UnitFate.BelowRelativeFloor);
    }

    [Fact]
    public async Task Activity_slot_cap_reserves_slots_for_pages_in_general_search_only_when_pages_qualify()
    {
        await Create("my-app/page-one", ToolValues.PageTypes.Decision, "构建加速方案甲", sections: [("决定", "启用增量构建缓存甲。")]);
        await Create("my-app/page-two", ToolValues.PageTypes.Decision, "构建加速方案乙", sections: [("决定", "启用并行编译乙。")]);
        for (var i = 1; i <= 4; i++)
        {
            if (i > 1)
                GoTo(_day.AddDays(1));
            await WriteActivity($"第{i}次调整构建加速脚本。", workstream: "my-app");
        }

        Models.Score = (_, doc) => doc.Contains("调整构建加速", StringComparison.Ordinal) ? 1.0 : 0.75;
        var general = await Service.Browse.TraceRecallAsync(new RecallTraceRequest("构建加速", TopK: 5));
        Assert.Equal(2, general.Results.Count(r => r.Kind == "activity"));
        Assert.Equal(2, general.Results.Count(r => r.Kind == "page"));
        Assert.Equal(2, general.Units.Count(u => u.Fate == UnitFate.BeyondActivityCap));

        var activitiesOnly = await Service.Browse.TraceRecallAsync(new RecallTraceRequest("构建加速", Kind: ToolValues.RecallKinds.Activities, TopK: 5));
        Assert.Equal(4, activitiesOnly.Results.Count);
        Assert.DoesNotContain(activitiesOnly.Units, u => u.Fate == UnitFate.BeyondActivityCap);

        Models.Score = (_, doc) => doc.Contains("调整构建加速", StringComparison.Ordinal) ? 0.90 : 0.05;
        var noPages = await Service.Browse.TraceRecallAsync(new RecallTraceRequest("构建加速", TopK: 5));
        Assert.Equal(4, noPages.Results.Count);
        Assert.DoesNotContain(noPages.Units, u => u.Fate == UnitFate.BeyondActivityCap);
    }

    [Fact]
    public async Task Degraded_mode_without_reranker_demotes_overturned_and_promotes_expanded_or_weaker_rrf_replacements()
    {
        await Create("my-app/old-auth", ToolValues.PageTypes.Decision, "Cookie 会话鉴权", sections: [("决定", "早期使用服务器端 Cookie 会话鉴权。")]);
        await Create("my-app/new-auth", ToolValues.PageTypes.Decision, "JWT 无状态令牌", supersedes: ["my-app/old-auth"], sections: [("决定", "迁移到短期签名令牌鉴权。")]);
        await Create("my-app/legacy-queue", ToolValues.PageTypes.Decision, "旧队列轮询", sections: [("决定", "旧队列轮询机制每五秒扫描队列任务表。")]);
        await Create("my-app/event-queue", ToolValues.PageTypes.Decision, "事件驱动队列", supersedes: ["my-app/legacy-queue"], sections: [("决定", "采用通道推送替代轮询。")]);

        Models.EmbeddingDown = true;
        Models.RerankDown = true;

        var chased = await Service.Browse.TraceRecallAsync(new RecallTraceRequest("Cookie 会话鉴权"));
        Assert.False(chased.Reranker.Answered);
        Assert.Equal(["my-app/new-auth", "my-app/old-auth"], chased.Results.Select(r => r.Page));
        Assert.DoesNotContain(chased.Units, u => u.Fate is UnitFate.BelowThreshold or UnitFate.BelowRelativeFloor);

        // Replacement already present in direct candidates with weaker RRF is still promoted above legacy.
        var promoted = await Service.Browse.TraceRecallAsync(new RecallTraceRequest("旧队列轮询 轮询"));
        Assert.Equal(["my-app/event-queue", "my-app/legacy-queue"], promoted.Results.Select(r => r.Page));
    }

    [Fact]
    public async Task Graph_expansion_respects_date_range_and_kind_filters_and_skips_pages_already_in_candidates()
    {
        await Create("my-app/old-plan", ToolValues.PageTypes.Decision, "早期计划", sections: [("决定", "早期采用单机批处理脚本。")]);
        await Create("my-app/already-matched", ToolValues.PageTypes.Work, "关联已命中页", related: ["my-app/old-plan"], sections: [("产出", "单机批处理脚本的压测指标。"), ("补充", "额外压测说明。")]);
        GoTo(_day.AddDays(30));
        await Create("my-app/new-plan", ToolValues.PageTypes.Decision, "新版编排计划", supersedes: ["my-app/old-plan"], related: ["my-app/old-plan"], sections: [("决定", "改用新版编排引擎。")]);

        Models.EmbeddingDown = true;
        Models.Score = (_, _) => 0.85;

        var earlyOnly = await Service.Browse.TraceRecallAsync(new RecallTraceRequest("单机批处理脚本", To: TestHome.Today.AddDays(10).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        Assert.DoesNotContain(earlyOnly.Units, u => u.Source == "my-app/new-plan");
        Assert.DoesNotContain(earlyOnly.Units, u => u.Source == "my-app/already-matched" && u.GraphOrigin == GraphOrigin.Related);

        await WriteActivity("单机批处理脚本调整了日志级别。", workstream: "my-app");
        var activitiesOnly = await Service.Browse.TraceRecallAsync(new RecallTraceRequest("单机批处理脚本", Kind: ToolValues.RecallKinds.Activities));
        Assert.All(activitiesOnly.Units, u => Assert.Equal(GraphOrigin.None, u.GraphOrigin));
    }
}
