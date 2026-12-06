using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging.Abstractions;
using TacitMemory.Core;
using TacitMemory.Core.Retrieval;

namespace TacitMemory.Benchmarks;

internal sealed record V2EvalRunOptions(
    string CorpusDir,
    string DatasetsDir,
    ModelEndpoint? Embedding,
    ModelEndpoint? Reranker,
    ModelEndpoint? Decision,
    string CacheDir,
    bool NoCache,
    string? SavePath,
    IReadOnlySet<string> Datasets,
    int MaxConcurrency = 4);

internal sealed record EvalCandidate(
    string Key,
    string Label,
    string Snippet,
    bool IsRaw,
    bool Overturned,
    double RrfScore,
    double RerankRaw,
    double RerankAdjusted,
    IReadOnlyList<string> MatchedTargets);

internal sealed record EvalCaseData(
    string Id,
    string Category,
    string Query,
    bool IsAbstention,
    int ExpectedTargetCount,
    double RerankMs,
    double GateMs,
    double ChoiceMs,
    int GateInputTokens,
    int GateOutputTokens,
    int ChoiceInputTokens,
    int ChoiceOutputTokens,
    IReadOnlyList<EvalCandidate> RerankedPool,
    IReadOnlyList<EvalCandidate> FusedTop16,
    IReadOnlyDictionary<string, double> GateYesProb,
    IReadOnlyDictionary<string, double> ChoiceProb,
    double ChoiceNoneProb);

internal sealed record ArmMetrics(
    string Arm,
    string ConfigLabel,
    int PositiveCount,
    int AbstentionCount,
    double RecallAt5,
    double HitAt1,
    double AllAt5,
    double Mrr,
    double FalseRejectionRate,
    double AbstentionAccuracy,
    double AvgLatencyMs);

internal sealed record DatasetEvalReport(
    string Dataset,
    int PositiveCount,
    int AbstentionCount,
    double AvgRerankMs,
    double AvgGateMs,
    double AvgChoiceMs,
    long GateInputTokens,
    long GateOutputTokens,
    long ChoiceInputTokens,
    long ChoiceOutputTokens,
    IReadOnlyList<ArmMetrics> HeadlineArms,
    IReadOnlyList<ArmMetrics> A0Sweep,
    IReadOnlyList<ArmMetrics> ASweep,
    IReadOnlyList<ArmMetrics> BSweep,
    IReadOnlyDictionary<string, ArmMetrics[]> ByCategoryBest,
    IReadOnlyList<EvalCaseData> Cases);

internal sealed record V2EvalFullReport(
    DateTimeOffset GeneratedAt,
    string? EmbeddingModel,
    string? RerankerModel,
    string? DecisionModel,
    IReadOnlyList<DatasetEvalReport> Datasets);

internal static class V2EvalRunner
{
    private const int TopK = 5;
    private const int ChoicePoolSize = 16;
    private const int SnippetMaxChars = 600;
    private const double RawPrior = 0.85;
    private const double RelativeCutoffRatio = 0.30;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static async Task<int> RunAsync(
        V2EvalRunOptions options,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken)
    {
        if (options.Embedding is null || options.Reranker is null || options.Decision is null)
        {
            error.WriteLine("v2-eval requires embedding, reranker and decision endpoints (use --from-config and/or explicit flags).");
            return 1;
        }

        using var models = new BenchmarkModelClient(options.Embedding, options.Reranker, options.Decision, options.CacheDir, options.NoCache);
        var reports = new List<DatasetEvalReport>();

        if (options.Datasets.Contains("own"))
        {
            output.WriteLine("=== [1/3] Running Own Corpus (92 v1 + 10 v2 raw queries) ===");
            var ownReport = await RunOwnCorpusAsync(options, models, output, cancellationToken);
            reports.Add(ownReport);
            PrintDatasetSummary(output, ownReport);
        }

        if (options.Datasets.Contains("t2"))
        {
            output.WriteLine("\n=== [2/3] Running C-MTEB T2Reranking (80 Chinese queries) ===");
            var t2Report = await RunT2RerankingAsync(options, models, output, cancellationToken);
            reports.Add(t2Report);
            PrintDatasetSummary(output, t2Report);
        }

        if (options.Datasets.Contains("longmemeval"))
        {
            output.WriteLine("\n=== [3/3] Running LongMemEval-S (50 positive + 30 abstention) ===");
            var lmeReport = await RunLongMemEvalAsync(options, models, output, cancellationToken);
            reports.Add(lmeReport);
            PrintDatasetSummary(output, lmeReport);
        }

        var full = new V2EvalFullReport(
            DateTimeOffset.UtcNow,
            options.Embedding.Model,
            options.Reranker.Model,
            options.Decision.Model,
            reports);

        var savePath = options.SavePath ?? Path.Combine(BenchmarkPaths.DefaultResultsDir(), "v2-eval.json");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(savePath))!);
        await File.WriteAllTextAsync(savePath, JsonSerializer.Serialize(full, JsonOptions), new UTF8Encoding(false), cancellationToken);

        output.WriteLine();
        output.WriteLine("=== Cache & Decision Token Usage ===");
        output.WriteLine($"Embedding: hit={models.EmbeddingHits}, miss={models.EmbeddingMisses}");
        output.WriteLine($"Rerank:    hit={models.RerankHits}, miss={models.RerankMisses}");
        output.WriteLine($"Decision:  hit={models.DecisionHits}, miss={models.DecisionMisses} | uncached tokens: in={models.DecisionInputTokens:N0}, out={models.DecisionOutputTokens:N0}");
        output.WriteLine($"Saved full report to {savePath}");
        return 0;
    }

    private static async Task<DatasetEvalReport> RunOwnCorpusAsync(
        V2EvalRunOptions options,
        BenchmarkModelClient models,
        TextWriter output,
        CancellationToken cancellationToken)
    {
        var memorySource = Path.Combine(options.CorpusDir, "memory");
        var rawSource = Path.Combine(options.CorpusDir, "raw");
        var v1Queries = QueryManifest.Load(Path.Combine(options.CorpusDir, "queries.yaml")).Queries;
        var rawQueriesPath = Path.Combine(options.CorpusDir, "raw-queries.yaml");
        var rawQueries = File.Exists(rawQueriesPath) ? QueryManifest.Load(rawQueriesPath).Queries : [];
        var allQueries = v1Queries.Concat(rawQueries).ToList();

        // Build L0 raw hybrid index.
        var rawChunks = RawChunker.LoadRawDirectory(rawSource);
        output.WriteLine($"Loaded {allQueries.Count} own queries and {rawChunks.Count} Layer 0 raw chunks.");
        var rawVectors = rawChunks.Count > 0
            ? await models.EmbedAllAsync(rawChunks.Select(c => c.EmbedText).ToList(), cancellationToken)
            : [];
        using var rawIndex = new ChunkHybridIndex(rawChunks, rawVectors);

        // Pre-embed all query texts for raw chunk search.
        var queryVectors = await models.EmbedAllAsync(allQueries.Select(q => q.Query).ToList(), cancellationToken);

        // Start v1 MemoryService in an isolated temp dir with CachingModelProxy for exact v1 C-page + graph recall.
        var tempRoot = Path.Combine(Path.GetTempPath(), "tacit-v2eval-own-" + Guid.NewGuid().ToString("N")[..8]);
        var userHome = Path.Combine(tempRoot, "home");
        var tacitHome = Path.Combine(userHome, ".tacit");
        var memoryDir = Path.Combine(tacitHome, "memory");
        Directory.CreateDirectory(userHome);

        try
        {
            await using var proxy = await CachingModelProxy.StartAsync(options.Embedding, options.Reranker, options.CacheDir, options.NoCache, cancellationToken);
            var tacit = new Tacit(new TacitOptions { TacitHome = tacitHome, UserHome = userHome, HostName = "bench-box" });
            await tacit.InitAsync(new InitRequest { Language = MemoryLanguage.Zh }, cancellationToken);
            CopyDirectory(memorySource, memoryDir);
            await File.WriteAllTextAsync(
                Path.Combine(tacitHome, "config.yaml"),
                BuildMinimalConfigYaml(proxy.EmbeddingProxyEndpoint!, proxy.RerankerProxyEndpoint!),
                new UTF8Encoding(false),
                cancellationToken);

            using var service = tacit.OpenService(_ => { }, NullLoggerFactory.Instance);
            await service.Maintenance.ReindexAsync(cancellationToken);

            var prepared = new List<(QueryCase Query, List<EvalCandidate> Reranked, List<EvalCandidate> Fused16, double RerankMs)>(allQueries.Count);

            for (var i = 0; i < allQueries.Count; i++)
            {
                var q = allQueries[i];
                // Trace with negative minRerankScore and large topK so we capture the full reranked & fused candidate pool.
                var trace = await service.Browse.TraceRecallAsync(
                    new RecallTraceRequest(
                        Query: q.Query,
                        Workstream: q.Workstream,
                        From: q.From,
                        To: q.To,
                        Kind: q.Kind,
                        MinRerankScore: 0.0,
                        TopK: 30,
                        Candidates: q.Candidates ?? 30),
                    cancellationToken);

                var includeRaw = rawChunks.Count > 0
                    && string.IsNullOrEmpty(q.Workstream)
                    && !string.Equals(q.Kind, "activities", StringComparison.OrdinalIgnoreCase);

                var rawHits = includeRaw ? rawIndex.Search(q.Query, queryVectors[i], candidates: 12) : [];

                // Collect unique C-layer groups (page / activity / summary) from trace.Units.
                var cUnits = trace.Units
                    .Where(u => u.Fate != UnitFate.BeyondCandidates && u.Fate != UnitFate.Unreadable)
                    .ToList();

                var cGroups = GroupOwnCorpusUnits(cUnits, q);
                var rawGroups = GroupRawHits(rawHits, q);

                // Rerank raw chunks with the same Reranker (and also measure batch rerank latency across merged pool).
                var mergedForRerank = new List<(EvalCandidate Cand, string Passage)>();
                foreach (var g in cGroups)
                    mergedForRerank.Add((g.Candidate, g.BestPassage));
                foreach (var g in rawGroups)
                    mergedForRerank.Add((g.Candidate, g.BestPassage));

                var rerankRes = await models.RerankAsync(q.Query, mergedForRerank.Select(x => x.Passage).ToList(), cancellationToken);
                var rerankedList = new List<EvalCandidate>(mergedForRerank.Count);
                for (var idx = 0; idx < mergedForRerank.Count; idx++)
                {
                    var cand = mergedForRerank[idx].Cand;
                    var rawScore = cand.IsRaw ? rerankRes.Scores[idx] : cand.RerankRaw;
                    var adjScore = cand.IsRaw ? rawScore * RawPrior : cand.RerankAdjusted;
                    rerankedList.Add(cand with { RerankRaw = rawScore, RerankAdjusted = adjScore });
                }

                rerankedList.Sort((a, b) => b.RerankAdjusted.CompareTo(a.RerankAdjusted));

                // Fused top-16 for Arm B (sorted by RRF, giving slight tie-break preference to C over raw).
                var fused16 = rerankedList
                    .OrderByDescending(c => c.RrfScore * (c.IsRaw ? 0.90 : 1.0))
                    .Take(ChoicePoolSize)
                    .ToList();

                prepared.Add((q, rerankedList, fused16, rerankRes.UpstreamMs));
            }

            var cases = await EvaluateDecisionArmsAsync(
                prepared.Select(p => (p.Query.Id, p.Query.Category, p.Query.Query, p.Query.Negative, p.Query.Targets.Count, p.Reranked, p.Fused16, p.RerankMs)).ToList(),
                models,
                options.MaxConcurrency,
                output,
                "own",
                cancellationToken);

            return BuildDatasetReport("own", cases);
        }
        finally
        {
            BenchmarkPaths.TryDeleteDirectory(tempRoot);
        }
    }

    private static async Task<DatasetEvalReport> RunT2RerankingAsync(
        V2EvalRunOptions options,
        BenchmarkModelClient models,
        TextWriter output,
        CancellationToken cancellationToken)
    {
        var path = Path.Combine(options.DatasetsDir, "t2reranking_sample80.json");
        using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(path, cancellationToken));
        var rows = doc.RootElement.EnumerateArray().ToList();
        output.WriteLine($"Loaded {rows.Count} T2Reranking queries.");

        var prepared = new List<(string Id, string Category, string Query, bool IsAbstention, int ExpectedTargets, List<EvalCandidate> Reranked, List<EvalCandidate> Fused16, double RerankMs)>(rows.Count);

        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var query = row.GetProperty("query").GetString()!;
            var positives = row.GetProperty("positive").EnumerateArray().Select(e => e.GetString()!).ToList();
            var negatives = row.GetProperty("negative").EnumerateArray().Select(e => e.GetString()!).ToList();

            // Cap candidate pool to 16 (keeping up to 6 positives and filling remaining slots with negatives), then shuffle deterministically.
            var pickedPos = positives.Take(6).ToList();
            var pickedNeg = negatives.Take(Math.Max(0, ChoicePoolSize - pickedPos.Count)).ToList();
            var rawItems = new List<(string Text, bool IsPos, int OrigIdx)>();
            for (var p = 0; p < pickedPos.Count; p++)
                rawItems.Add((pickedPos[p], true, p));
            for (var n = 0; n < pickedNeg.Count; n++)
                rawItems.Add((pickedNeg[n], false, n));

            var rng = new Random(42 + i);
            for (var k = rawItems.Count - 1; k > 0; k--)
            {
                var swap = rng.Next(k + 1);
                (rawItems[k], rawItems[swap]) = (rawItems[swap], rawItems[k]);
            }

            var rerankRes = await models.RerankAsync(query, rawItems.Select(x => ChunkHybridIndex.Clip(x.Text, 1500)).ToList(), cancellationToken);
            var candidates = new List<EvalCandidate>(rawItems.Count);
            for (var idx = 0; idx < rawItems.Count; idx++)
            {
                var item = rawItems[idx];
                var key = $"doc-{idx + 1}";
                IReadOnlyList<string> targets = item.IsPos ? [$"pos-{item.OrigIdx}"] : [];
                candidates.Add(new EvalCandidate(
                    Key: key,
                    Label: $"[passage {idx + 1}]",
                    Snippet: ChunkHybridIndex.Clip(item.Text, SnippetMaxChars),
                    IsRaw: false,
                    Overturned: false,
                    RrfScore: 1.0 / (60 + idx + 1),
                    RerankRaw: rerankRes.Scores[idx],
                    RerankAdjusted: rerankRes.Scores[idx],
                    MatchedTargets: targets));
            }

            var reranked = candidates.OrderByDescending(c => c.RerankAdjusted).ToList();
            // For T2Reranking (pre-selected candidate pool), Arm B receives the exact same shuffled candidates.
            var fused16 = candidates.ToList();
            var expectedCount = Math.Min(TopK, pickedPos.Count);
            prepared.Add(($"t2-{i + 1:D2}", "t2-zh-rerank", query, false, expectedCount, reranked, fused16, rerankRes.UpstreamMs));
        }

        var cases = await EvaluateDecisionArmsAsync(prepared, models, options.MaxConcurrency, output, "t2", cancellationToken);
        return BuildDatasetReport("t2reranking", cases);
    }

    private static async Task<DatasetEvalReport> RunLongMemEvalAsync(
        V2EvalRunOptions options,
        BenchmarkModelClient models,
        TextWriter output,
        CancellationToken cancellationToken)
    {
        var path = Path.Combine(options.DatasetsDir, "longmemeval_s_sample80.json");
        using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(path, cancellationToken));
        var items = doc.RootElement.EnumerateArray().ToList();
        output.WriteLine($"Loaded {items.Count} LongMemEval-S queries. Chunking sessions (~{RawChunker.TargetWindowChars} chars)...");

        // Chunk every question's haystack and collect unique EmbedText strings for batched local embedding.
        var questionHaystacks = new List<(
            string Id,
            string Category,
            string Query,
            bool IsAbstention,
            HashSet<string> AnswerSessions,
            List<RawChunk> Chunks)>(items.Count);
        var uniqueEmbedTexts = new List<string>();
        var embedIndexByText = new Dictionary<string, int>(StringComparer.Ordinal);

        int RegisterText(string text)
        {
            if (!embedIndexByText.TryGetValue(text, out var idx))
            {
                idx = uniqueEmbedTexts.Count;
                embedIndexByText[text] = idx;
                uniqueEmbedTexts.Add(text);
            }
            return idx;
        }

        foreach (var item in items)
        {
            var qid = item.GetProperty("question_id").GetString()!;
            var qtype = item.GetProperty("question_type").GetString() ?? "unknown";
            var query = item.GetProperty("question").GetString()!;
            var isAbs = item.GetProperty("is_abstention").GetBoolean();
            var ansSet = item.GetProperty("answer_session_ids").EnumerateArray().Select(e => e.GetString()!).ToHashSet(StringComparer.Ordinal);
            var sids = item.GetProperty("haystack_session_ids").EnumerateArray().Select(e => e.GetString()!).ToList();
            var dates = item.GetProperty("haystack_dates").EnumerateArray().Select(e => e.GetString()!).ToList();
            var sessions = item.GetProperty("haystack_sessions").EnumerateArray().ToList();

            RegisterText(query);
            var chunks = new List<RawChunk>();
            for (var s = 0; s < sessions.Count; s++)
            {
                var lines = new List<string>();
                foreach (var turn in sessions[s].EnumerateArray())
                {
                    var role = turn.GetProperty("role").GetString() ?? "user";
                    var content = turn.GetProperty("content").GetString() ?? "";
                    if (!string.IsNullOrWhiteSpace(content))
                        lines.Add($"{role}: {content.Trim()}");
                }
                var sessionChunks = RawChunker.ChunkLines(sids[s], dates[s], lines);
                foreach (var c in sessionChunks)
                {
                    RegisterText(c.EmbedText);
                    chunks.Add(c);
                }
            }

            questionHaystacks.Add((qid, isAbs ? "abstention" : qtype, query, isAbs, ansSet, chunks));
        }

        output.WriteLine($"Embedding {uniqueEmbedTexts.Count:N0} unique LongMemEval chunks + queries (cached in SQLite)...");
        var lastReported = 0;
        var allVectors = await models.EmbedAllAsync(uniqueEmbedTexts, cancellationToken, (done, total) =>
        {
            if (done - lastReported >= 2500 || done == total)
            {
                lastReported = done;
                output.WriteLine($"  embedded {done:N0}/{total:N0} ({(double)done / total:P0})");
            }
        });

        var prepared = new List<(string Id, string Category, string Query, bool IsAbstention, int ExpectedTargets, List<EvalCandidate> Reranked, List<EvalCandidate> Fused16, double RerankMs)>(items.Count);

        for (var i = 0; i < questionHaystacks.Count; i++)
        {
            var (qid, category, query, isAbs, ansSet, chunks) = questionHaystacks[i];
            var chunkVectors = new float[chunks.Count][];
            for (var c = 0; c < chunks.Count; c++)
                chunkVectors[c] = allVectors[embedIndexByText[chunks[c].EmbedText]];
            var queryVec = allVectors[embedIndexByText[query]];

            using var hybrid = new ChunkHybridIndex(chunks, chunkVectors);
            var hits = hybrid.Search(query, queryVec, candidates: 30);

            // Deduplicate by session_id keeping best-RRF chunk per session, capped to top-16 sessions.
            var bySession = hits
                .GroupBy(h => h.Chunk.SessionId, StringComparer.Ordinal)
                .Select(g => g.OrderByDescending(h => h.Rrf).First())
                .OrderByDescending(h => h.Rrf)
                .Take(ChoicePoolSize)
                .ToList();

            var rerankRes = await models.RerankAsync(query, bySession.Select(h => ChunkHybridIndex.Clip(h.Chunk.Text, 1500)).ToList(), cancellationToken);
            var candidates = new List<EvalCandidate>(bySession.Count);
            for (var idx = 0; idx < bySession.Count; idx++)
            {
                var hit = bySession[idx];
                var sid = hit.Chunk.SessionId;
                IReadOnlyList<string> matched = !isAbs && ansSet.Contains(sid) ? [sid] : [];
                candidates.Add(new EvalCandidate(
                    Key: sid,
                    Label: $"[raw session {sid}, date {hit.Chunk.Date ?? "unknown"}]",
                    Snippet: ChunkHybridIndex.Clip(hit.Chunk.Text, SnippetMaxChars),
                    IsRaw: true,
                    Overturned: false,
                    RrfScore: hit.Rrf,
                    RerankRaw: rerankRes.Scores[idx],
                    RerankAdjusted: rerankRes.Scores[idx],
                    MatchedTargets: matched));
            }

            var reranked = candidates.OrderByDescending(c => c.RerankAdjusted).ToList();
            var fused16 = candidates.OrderByDescending(c => c.RrfScore).ToList();
            prepared.Add((qid, category, query, isAbs, isAbs ? 0 : ansSet.Count, reranked, fused16, rerankRes.UpstreamMs));
        }

        var cases = await EvaluateDecisionArmsAsync(prepared, models, options.MaxConcurrency, output, "longmemeval", cancellationToken);
        return BuildDatasetReport("longmemeval", cases);
    }

    private static async Task<List<EvalCaseData>> EvaluateDecisionArmsAsync(
        IReadOnlyList<(string Id, string Category, string Query, bool IsAbstention, int ExpectedTargets, List<EvalCandidate> Reranked, List<EvalCandidate> Fused16, double RerankMs)> prepared,
        BenchmarkModelClient models,
        int maxConcurrency,
        TextWriter output,
        string label,
        CancellationToken cancellationToken)
    {
        var results = new EvalCaseData[prepared.Count];
        using var gate = new SemaphoreSlim(Math.Max(1, maxConcurrency));
        var completed = 0;

        var tasks = Enumerable.Range(0, prepared.Count).Select(async idx =>
        {
            await gate.WaitAsync(cancellationToken);
            try
            {
                var item = prepared[idx];

                // Arm A: 1 batched multi-binary jev call on Reranker Top-5.
                var top5 = item.Reranked.Take(TopK).ToList();
                var gateYesProb = new Dictionary<string, double>(StringComparer.Ordinal);
                double gateMs = 0;
                int gateIn = 0, gateOut = 0;

                if (top5.Count > 0)
                {
                    var stateSb = new StringBuilder();
                    stateSb.Append("Query: ").AppendLine(item.Query).AppendLine();
                    var questions = new Dictionary<string, (string Instructions, IReadOnlyDictionary<string, string> Criteria)>(StringComparer.Ordinal);
                    for (var k = 0; k < top5.Count; k++)
                    {
                        var cid = $"p{k + 1}";
                        stateSb.Append(CultureInfo.InvariantCulture, $"[{cid}] {top5[k].Label}\n{top5[k].Snippet}\n\n");
                        questions[cid] = (
                            $"Does candidate [{cid}] directly answer or provide key relevant information for the Query? Be strict: sharing keywords or a similar tech stack without answering the specific question is 'no'.",
                            new Dictionary<string, string>(StringComparer.Ordinal)
                            {
                                ["yes"] = "Yes, directly answers or provides key relevant information for the query.",
                                ["no"] = "No, irrelevant, only tangentially related, or cannot answer the query.",
                            });
                    }

                    var gateRes = await models.AskDecisionAsync(stateSb.ToString(), questions, cancellationToken);
                    gateMs = gateRes.UpstreamMs;
                    gateIn = gateRes.InputTokens;
                    gateOut = gateRes.OutputTokens;
                    for (var k = 0; k < top5.Count; k++)
                        gateYesProb[top5[k].Key] = gateRes.Answers[$"p{k + 1}"]["yes"];
                }

                // Arm B: 1 single choice call on Fused Top-16 + none (NO Reranker).
                var pool = item.Fused16.Take(ChoicePoolSize).ToList();
                var choiceProb = new Dictionary<string, double>(StringComparer.Ordinal);
                double choiceNoneProb = 1.0, choiceMs = 0;
                int choiceIn = 0, choiceOut = 0;

                if (pool.Count > 0)
                {
                    var criteria = new Dictionary<string, string>(StringComparer.Ordinal);
                    for (var k = 0; k < pool.Count; k++)
                        criteria[$"o{k + 1}"] = $"{pool[k].Label}\n{pool[k].Snippet}";
                    criteria["none"] = "None of the candidates can answer or provide relevant information for the query.";

                    var choiceQ = new Dictionary<string, (string Instructions, IReadOnlyDictionary<string, string> Criteria)>(StringComparer.Ordinal)
                    {
                        ["q"] = (
                            "Select the candidate passage that best answers or provides key relevant information for the Query. Prefer current curated pages over overturned pages or raw logs when both answer it. Be strict: if candidates only share keywords or a similar tech stack without answering the specific question, choose 'none'.",
                            criteria),
                    };

                    var choiceRes = await models.AskDecisionAsync($"Query: {item.Query}", choiceQ, cancellationToken);
                    choiceMs = choiceRes.UpstreamMs;
                    choiceIn = choiceRes.InputTokens;
                    choiceOut = choiceRes.OutputTokens;
                    var probs = choiceRes.Answers["q"];
                    choiceNoneProb = probs["none"];
                    for (var k = 0; k < pool.Count; k++)
                        choiceProb[pool[k].Key] = probs[$"o{k + 1}"];
                }

                results[idx] = new EvalCaseData(
                    item.Id,
                    item.Category,
                    item.Query,
                    item.IsAbstention,
                    item.ExpectedTargets,
                    item.RerankMs,
                    gateMs,
                    choiceMs,
                    gateIn,
                    gateOut,
                    choiceIn,
                    choiceOut,
                    item.Reranked,
                    pool,
                    gateYesProb,
                    choiceProb,
                    choiceNoneProb);

                var done = Interlocked.Increment(ref completed);
                if (done % 20 == 0 || done == prepared.Count)
                    output.WriteLine($"  [{label}] decision eval {done}/{prepared.Count}");
            }
            finally
            {
                gate.Release();
            }
        });

        await Task.WhenAll(tasks);
        return results.ToList();
    }

    private static DatasetEvalReport BuildDatasetReport(string datasetName, IReadOnlyList<EvalCaseData> cases)
    {
        var a0Sweep = new[] { 0.00, 0.10, 0.20, 0.30, 0.40, 0.50 }
            .Select(t => ScoreArm(cases, "A0", $"minRerank={t:F2}", c => SelectA0(c, t), c => c.RerankMs))
            .ToList();

        var aSweep = new[] { 0.10, 0.20, 0.30, 0.40, 0.50, 0.60, 0.70, 0.80, 0.90 }
            .Select(t => ScoreArm(cases, "A", $"gateYes>={t:F2}", c => SelectA(c, t), c => c.RerankMs + c.GateMs))
            .ToList();

        var bSweep = new List<ArmMetrics>();
        foreach (var tAbs in new[] { 0.30, 0.40, 0.50, 0.60, 0.70, 0.80, 0.90 })
        {
            foreach (var tItem in new[] { 0.01, 0.02, 0.05, 0.10 })
            {
                bSweep.Add(ScoreArm(
                    cases,
                    "B",
                    $"none<{tAbs:F2},p>={tItem:F2}",
                    c => SelectBAbs(c, tAbs, tItem),
                    c => c.ChoiceMs));
            }
            foreach (var rel in new[] { 0.05, 0.10, 0.20 })
            {
                bSweep.Add(ScoreArm(
                    cases,
                    "B",
                    $"none<{tAbs:F2},rel>={rel:F2}",
                    c => SelectBRel(c, tAbs, rel),
                    c => c.ChoiceMs));
            }
        }

        // Default headline configs: A0 at v1 default 0.20; A and B at best balanced F1/utility or standard 0.50.
        var a0Default = a0Sweep.First(m => m.ConfigLabel == "minRerank=0.20");
        var aBest = PickBestBalanced(aSweep);
        var bBest = PickBestBalanced(bSweep);
        var headline = new List<ArmMetrics> { a0Default, aBest, bBest };

        // Per-category breakdown at the chosen headline configs.
        var byCat = new Dictionary<string, ArmMetrics[]>(StringComparer.Ordinal);
        foreach (var group in cases.GroupBy(c => c.Category, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var subset = group.ToList();
            var a0Cat = ScoreArm(subset, "A0", a0Default.ConfigLabel, c => SelectA0(c, 0.20), c => c.RerankMs);
            var aThresh = double.Parse(aBest.ConfigLabel.Split(">=")[1], CultureInfo.InvariantCulture);
            var aCat = ScoreArm(subset, "A", aBest.ConfigLabel, c => SelectA(c, aThresh), c => c.RerankMs + c.GateMs);
            var bCat = ScoreArm(subset, "B", bBest.ConfigLabel, MakeBSelector(bBest.ConfigLabel), c => c.ChoiceMs);
            byCat[group.Key] = [a0Cat, aCat, bCat];
        }

        return new DatasetEvalReport(
            datasetName,
            PositiveCount: cases.Count(c => !c.IsAbstention),
            AbstentionCount: cases.Count(c => c.IsAbstention),
            AvgRerankMs: cases.Average(c => c.RerankMs),
            AvgGateMs: cases.Average(c => c.GateMs),
            AvgChoiceMs: cases.Average(c => c.ChoiceMs),
            GateInputTokens: cases.Sum(c => (long)c.GateInputTokens),
            GateOutputTokens: cases.Sum(c => (long)c.GateOutputTokens),
            ChoiceInputTokens: cases.Sum(c => (long)c.ChoiceInputTokens),
            ChoiceOutputTokens: cases.Sum(c => (long)c.ChoiceOutputTokens),
            HeadlineArms: headline,
            A0Sweep: a0Sweep,
            ASweep: aSweep,
            BSweep: bSweep,
            ByCategoryBest: byCat,
            Cases: cases);
    }

    private static ArmMetrics PickBestBalanced(IReadOnlyList<ArmMetrics> sweep)
    {
        if (sweep[0].AbstentionCount == 0)
            return sweep.OrderByDescending(m => m.Mrr + 0.5 * m.RecallAt5 - 2.0 * m.FalseRejectionRate).First();

        // Optimize retrieval quality + abstention accuracy while penalizing false rejections heavily.
        return sweep
            .OrderByDescending(m => m.RecallAt5 + 0.5 * m.Mrr + 0.8 * m.AbstentionAccuracy - 1.5 * m.FalseRejectionRate)
            .First();
    }

    private static Func<EvalCaseData, IReadOnlyList<EvalCandidate>> MakeBSelector(string label)
    {
        var parts = label.Split(',');
        var tAbs = double.Parse(parts[0].Split('<')[1], CultureInfo.InvariantCulture);
        if (parts[1].StartsWith("rel>=", StringComparison.Ordinal))
        {
            var rel = double.Parse(parts[1].Split(">=")[1], CultureInfo.InvariantCulture);
            return c => SelectBRel(c, tAbs, rel);
        }
        var tItem = double.Parse(parts[1].Split(">=")[1], CultureInfo.InvariantCulture);
        return c => SelectBAbs(c, tAbs, tItem);
    }

    private static IReadOnlyList<EvalCandidate> SelectA0(EvalCaseData c, double minScore)
    {
        var passed = c.RerankedPool.Where(x => x.RerankAdjusted >= minScore).ToList();
        if (passed.Count == 0)
            return [];
        var best = passed[0].RerankAdjusted;
        var relFloor = best > 0 ? best * RelativeCutoffRatio : double.NegativeInfinity;
        return passed.Where((x, idx) => idx == 0 || x.RerankAdjusted >= relFloor).Take(TopK).ToList();
    }

    private static IReadOnlyList<EvalCandidate> SelectA(EvalCaseData c, double minYesProb) =>
        c.RerankedPool
            .Take(TopK)
            .Where(x => c.GateYesProb.TryGetValue(x.Key, out var p) && p >= minYesProb)
            .ToList();

    private static IReadOnlyList<EvalCandidate> SelectBAbs(EvalCaseData c, double maxNoneProb, double minItemProb)
    {
        if (c.ChoiceNoneProb >= maxNoneProb)
            return [];
        return c.FusedTop16
            .Select(x => (Item: x, Prob: c.ChoiceProb.GetValueOrDefault(x.Key, 0.0)))
            .Where(pair => pair.Prob >= minItemProb)
            .OrderByDescending(pair => pair.Prob)
            .Take(TopK)
            .Select(pair => pair.Item)
            .ToList();
    }

    private static IReadOnlyList<EvalCandidate> SelectBRel(EvalCaseData c, double maxNoneProb, double relRatio)
    {
        if (c.ChoiceNoneProb >= maxNoneProb)
            return [];
        var ordered = c.FusedTop16
            .Select(x => (Item: x, Prob: c.ChoiceProb.GetValueOrDefault(x.Key, 0.0)))
            .OrderByDescending(pair => pair.Prob)
            .ToList();
        if (ordered.Count == 0 || ordered[0].Prob <= 0.001)
            return [];
        var floor = Math.Max(0.01, ordered[0].Prob * relRatio);
        return ordered.Where(pair => pair.Prob >= floor).Take(TopK).Select(pair => pair.Item).ToList();
    }

    private static ArmMetrics ScoreArm(
        IReadOnlyList<EvalCaseData> cases,
        string arm,
        string label,
        Func<EvalCaseData, IReadOnlyList<EvalCandidate>> selector,
        Func<EvalCaseData, double> latencySelector)
    {
        var positives = cases.Where(c => !c.IsAbstention).ToList();
        var abstentions = cases.Where(c => c.IsAbstention).ToList();

        double sumRecall = 0, sumHit1 = 0, sumAll5 = 0, sumMrr = 0;
        var falseRejects = 0;

        foreach (var p in positives)
        {
            var selected = selector(p);
            if (selected.Count == 0)
            {
                falseRejects++;
                continue;
            }

            var hitTargets = new HashSet<string>(StringComparer.Ordinal);
            int? firstHitRank = null;
            for (var i = 0; i < selected.Count; i++)
            {
                if (selected[i].MatchedTargets.Count > 0)
                {
                    firstHitRank ??= i + 1;
                    foreach (var t in selected[i].MatchedTargets)
                        hitTargets.Add(t);
                }
            }

            var denom = Math.Max(1, p.ExpectedTargetCount);
            sumRecall += Math.Min(1.0, (double)hitTargets.Count / denom);
            if (firstHitRank == 1) sumHit1 += 1.0;
            if (hitTargets.Count >= p.ExpectedTargetCount) sumAll5 += 1.0;
            if (firstHitRank is { } rank) sumMrr += 1.0 / rank;
        }

        var correctAbstentions = abstentions.Count(a => selector(a).Count == 0);
        return new ArmMetrics(
            arm,
            label,
            positives.Count,
            abstentions.Count,
            RecallAt5: positives.Count == 0 ? 0 : sumRecall / positives.Count,
            HitAt1: positives.Count == 0 ? 0 : sumHit1 / positives.Count,
            AllAt5: positives.Count == 0 ? 0 : sumAll5 / positives.Count,
            Mrr: positives.Count == 0 ? 0 : sumMrr / positives.Count,
            FalseRejectionRate: positives.Count == 0 ? 0 : (double)falseRejects / positives.Count,
            AbstentionAccuracy: abstentions.Count == 0 ? 1.0 : (double)correctAbstentions / abstentions.Count,
            AvgLatencyMs: cases.Count == 0 ? 0 : cases.Average(latencySelector));
    }

    private static void PrintDatasetSummary(TextWriter output, DatasetEvalReport report)
    {
        output.WriteLine();
        output.WriteLine($"--- {report.Dataset} (pos={report.PositiveCount}, abs={report.AbstentionCount}) ---");
        output.WriteLine($"{"Arm",-4} {"Config",-22} {"Recall@5",9} {"Hit@1",8} {"All@5",8} {"MRR",7} {"FalseRej",9} {"AbsAcc",8} {"AvgMs",8}");
        foreach (var m in report.HeadlineArms)
        {
            var absText = m.AbstentionCount == 0 ? "   N/A" : $"{m.AbstentionAccuracy:P1}";
            output.WriteLine($"{m.Arm,-4} {m.ConfigLabel,-22} {m.RecallAt5,9:P1} {m.HitAt1,8:P1} {m.AllAt5,8:P1} {m.Mrr,7:F3} {m.FalseRejectionRate,9:P1} {absText,8} {m.AvgLatencyMs,7:F0}ms");
        }

        output.WriteLine("  [A sweep: Reranker + jev binary gate]");
        foreach (var m in report.ASweep)
        {
            var absText = m.AbstentionCount == 0 ? "  N/A" : $"{m.AbstentionAccuracy:P1}";
            output.WriteLine($"    {m.ConfigLabel,-16} R@5={m.RecallAt5:P1} Hit@1={m.HitAt1:P1} MRR={m.Mrr:F3} FalseRej={m.FalseRejectionRate:P1} AbsAcc={absText}");
        }

        output.WriteLine("  [B sweep highlights (selected thresholds)]");
        foreach (var m in report.BSweep.Where(m => m.ConfigLabel.Contains("p>=0.05") || m.ConfigLabel.Contains("rel>=0.10")))
        {
            var absText = m.AbstentionCount == 0 ? "  N/A" : $"{m.AbstentionAccuracy:P1}";
            output.WriteLine($"    {m.ConfigLabel,-22} R@5={m.RecallAt5:P1} Hit@1={m.HitAt1:P1} All@5={m.AllAt5:P1} MRR={m.Mrr:F3} FalseRej={m.FalseRejectionRate:P1} AbsAcc={absText}");
        }
    }

    private static List<(EvalCandidate Candidate, string BestPassage)> GroupOwnCorpusUnits(IReadOnlyList<TraceUnit> units, QueryCase query)
    {
        var grouped = units.GroupBy(u => u.Kind is "activity" or "summary" ? (u.Source, u.Code, u.Text) : (u.Source, (string?)null, (string?)null));
        var list = new List<(EvalCandidate, string)>();

        foreach (var g in grouped)
        {
            var items = g.ToList();
            var best = items.OrderByDescending(u => u.FinalScore ?? u.Rrf).First();
            var key = best.Kind is "activity" or "summary"
                ? $"{best.Kind}:{best.Date}:{best.Code}:{best.Text.GetHashCode(StringComparison.Ordinal)}"
                : $"page:{best.Source}";
            var label = best.Kind switch
            {
                "activity" => $"[activity {best.Date} {best.Workstream}]",
                "summary" => $"[summary {best.Date} {best.Section}]",
                _ => $"[page {best.Source}{(best.Overturned ? " (overturned)" : "")}]",
            };

            // Combine up to 2 matched sections so reranker & jev see full context for the page.
            var snippetParts = items
                .OrderByDescending(u => u.FinalScore ?? u.Rrf)
                .Take(2)
                .Select(u => string.IsNullOrEmpty(u.Section) ? u.Text : $"{u.Section}: {u.Text}");
            var fullPassage = string.Join("\n", snippetParts);

            var matchedTargets = new List<string>();
            if (!query.Negative)
            {
                for (var t = 0; t < query.Targets.Count; t++)
                {
                    if (items.Any(u => query.Targets[t].MatchesUnit(u)))
                        matchedTargets.Add($"t{t}");
                }
            }

            list.Add((
                new EvalCandidate(
                    Key: key,
                    Label: label,
                    Snippet: ChunkHybridIndex.Clip(fullPassage, SnippetMaxChars),
                    IsRaw: false,
                    Overturned: best.Overturned,
                    RrfScore: items.Max(u => u.Rrf),
                    RerankRaw: items.Max(u => u.RerankScore ?? 0.0),
                    RerankAdjusted: items.Max(u => u.FinalScore ?? 0.0),
                    MatchedTargets: matchedTargets),
                fullPassage));
        }

        return list;
    }

    private static List<(EvalCandidate Candidate, string BestPassage)> GroupRawHits(IReadOnlyList<ChunkSearchHit> hits, QueryCase query)
    {
        var list = new List<(EvalCandidate, string)>();
        foreach (var g in hits.GroupBy(h => h.Chunk.SessionId, StringComparer.Ordinal))
        {
            var best = g.OrderByDescending(h => h.Rrf).First();
            var sid = best.Chunk.SessionId;
            var matchedTargets = new List<string>();
            if (!query.Negative)
            {
                for (var t = 0; t < query.Targets.Count; t++)
                {
                    if (!string.IsNullOrEmpty(query.Targets[t].Raw) && string.Equals(query.Targets[t].Raw, sid, StringComparison.Ordinal))
                        matchedTargets.Add($"t{t}");
                }
            }

            list.Add((
                new EvalCandidate(
                    Key: $"raw:{sid}",
                    Label: $"[raw session {sid}]",
                    Snippet: ChunkHybridIndex.Clip(best.Chunk.Text, SnippetMaxChars),
                    IsRaw: true,
                    Overturned: false,
                    RrfScore: best.Rrf,
                    RerankRaw: 0,
                    RerankAdjusted: 0,
                    MatchedTargets: matchedTargets),
                best.Chunk.Text));
        }

        return list;
    }

    private static string BuildMinimalConfigYaml(ModelEndpoint embedding, ModelEndpoint reranker)
    {
        var sb = new StringBuilder();
        sb.AppendLine("language: zh");
        sb.AppendLine("models:");
        sb.AppendLine("  embedding:");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    url: '{embedding.Url}'");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    model: '{embedding.Model}'");
        sb.AppendLine("  reranker:");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    url: '{reranker.Url}'");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    model: '{reranker.Model}'");
        return sb.ToString();
    }

    private static void CopyDirectory(string source, string target)
    {
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, file);
            var firstSegment = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
            if (firstSegment is ".git" or ".cache")
                continue;
            var destination = Path.Combine(target, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination, overwrite: true);
        }
    }
}
