using System.Globalization;
using System.Text;
using System.Text.Json;
using TacitMemory.Core.Documents;
using TacitMemory.Core.Search;
using YamlDotNet.RepresentationModel;

namespace TacitMemory.Benchmarks;

internal sealed record RegressionOptions(
    string CorpusDir,
    string DatasetsDir,
    ModelEndpoint? Embedding,
    ModelEndpoint? Decision,
    string CacheDir,
    bool NoCache,
    IReadOnlyList<double> AbstainThresholds,
    IReadOnlySet<string> Datasets,
    string? SavePath,
    string? BaselinePath);

/// <summary>One query of a dataset: what to search, how, and which sources answer it (none for a negative query).</summary>
internal sealed record RegressionQuery(string Id, string Category, string Query, SearchScope Scope, string? Tag, IReadOnlyList<string> Targets)
{
    public bool Negative => Targets.Count == 0;
}

/// <summary>Where the targets of one query came in the answer, by source, best first; empty when the search abstained.</summary>
internal sealed record QueryOutcome(string Id, string Category, bool Negative, IReadOnlyList<string> Targets, IReadOnlyList<string> Returned, IReadOnlyList<string> Notes);

internal sealed record RegressionMetrics(
    int Positives,
    int Negatives,
    double RecallAt5,
    double HitAt1,
    double AllAt5,
    double Mrr,
    double FalseRejection,
    double Abstention);

internal sealed record ThresholdReport(double Abstain, RegressionMetrics Overall, IReadOnlyDictionary<string, RegressionMetrics> ByCategory, IReadOnlyList<QueryOutcome> Queries);

internal sealed record DatasetReport(string Dataset, IReadOnlyList<ThresholdReport> Thresholds);

internal sealed record RegressionReport(DateTimeOffset GeneratedAt, string EmbeddingModel, string DecisionModel, IReadOnlyList<DatasetReport> Datasets);

/// <summary>
/// Recall and abstention of the v2 search (<see cref="MemorySearch"/>, the code the service runs) on the built-in corpus
/// and on LongMemEval-S, with the real models behind a response cache. Each abstain threshold reruns the same searches;
/// with the cache warm that costs no model calls, so a sweep is cheap.
/// </summary>
internal static class RegressionRunner
{
    public const string Own = "own";
    public const string LongMemEval = "longmemeval";
    private const string LongMemEvalFile = "longmemeval_s_sample80.json";
    private const int TopK = 5;

    public static async Task<int> RunAsync(RegressionOptions options, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        if (options.Embedding is null || options.Decision is null)
        {
            error.WriteLine("regress needs the embedding and decision endpoints (--from-config and/or explicit flags).");
            return 1;
        }
        if (options.Datasets.Except([Own, LongMemEval], StringComparer.OrdinalIgnoreCase).ToList() is [_, ..] unknown)
        {
            error.WriteLine($"Unknown dataset: {string.Join(", ", unknown)}. regress runs {Own} and {LongMemEval}.");
            return 1;
        }

        using var models = new BenchmarkModelClient(options.Embedding, options.Decision, options.CacheDir, options.NoCache);
        Embed embed = async (texts, ct) => await models.EmbedAllAsync(texts, ct);
        Decide decide = async (state, instructions, choices, ct) =>
            (await models.AskDecisionAsync(state, new Dictionary<string, (string, IReadOnlyDictionary<string, string>)> { ["q"] = (instructions, choices) }, ct)).Answers["q"];

        var datasets = new List<DatasetReport>();
        if (options.Datasets.Contains(Own))
        {
            if (Corpus(options.CorpusDir, error) is not { } queries)
                return 1;
            output.WriteLine($"=== {Own}: {queries.Count} queries over {options.CorpusDir} ===");
            datasets.Add(await RunDatasetAsync(Own, options, queries, (_, root) => CopyCorpus(options.CorpusDir, root), embed, decide, output, cancellationToken));
        }
        if (options.Datasets.Contains(LongMemEval))
        {
            var path = Path.Combine(options.DatasetsDir, LongMemEvalFile);
            if (!File.Exists(path))
            {
                error.WriteLine($"LongMemEval-S sample not found: {path}");
                return 1;
            }
            var questions = LongMemEvalQuestions(path);
            output.WriteLine($"=== {LongMemEval}: {questions.Count} questions, each over its own haystack ===");
            datasets.Add(await RunDatasetAsync(
                LongMemEval, options, questions.Select(question => question.Query).ToList(),
                (query, root) => WriteHaystack(questions.First(question => question.Query.Id == query.Id), root), embed, decide, output, cancellationToken));
        }

        var report = new RegressionReport(DateTimeOffset.UtcNow, options.Embedding.Model, options.Decision.Model, datasets);
        foreach (var dataset in datasets)
            Print(output, dataset, Baseline(options.BaselinePath, dataset.Dataset));
        output.WriteLine($"Model cache: embedding hit={models.EmbeddingHits} miss={models.EmbeddingMisses}; decision hit={models.DecisionHits} miss={models.DecisionMisses}");

        var savePath = options.SavePath ?? Path.Combine(BenchmarkPaths.DefaultResultsDir(), "regress-last.json");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(savePath))!);
        await File.WriteAllTextAsync(savePath, JsonSerializer.Serialize(report, BenchmarkStats.JsonOptions), new UTF8Encoding(false), cancellationToken);
        output.WriteLine($"Saved the report to {savePath}");
        return 0;
    }

    /// <summary>
    /// Searches every query once per threshold. A query names the corpus it is searched in through
    /// <paramref name="fill"/>: the built-in corpus is one index for all queries, LongMemEval one per question.
    /// </summary>
    private static async Task<DatasetReport> RunDatasetAsync(
        string name,
        RegressionOptions options,
        IReadOnlyList<RegressionQuery> queries,
        Action<RegressionQuery, string> fill,
        Embed embed,
        Decide decide,
        TextWriter output,
        CancellationToken cancellationToken)
    {
        var shared = name == Own;
        var outcomes = options.AbstainThresholds.ToDictionary(threshold => threshold, _ => new List<QueryOutcome>());
        var root = Path.Combine(Path.GetTempPath(), "tacit-bench-regress-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            SearchIndex? index = null;
            for (var i = 0; i < queries.Count; i++)
            {
                var query = queries[i];
                if (index is null || !shared)
                {
                    index?.Dispose();
                    BenchmarkPaths.TryDeleteDirectory(root);
                    fill(query, root);
                    index = new SearchIndex(Path.Combine(root, "cache", "index.db"), Path.Combine(root, "memory"), Path.Combine(root, "raw"), options.Embedding!.Model);
                    index.SyncAll();
                    await index.FillVectorsAsync((texts, ct) => embed(texts, ct), cancellationToken, batch: 128);
                }

                foreach (var threshold in options.AbstainThresholds)
                {
                    var answer = await new MemorySearch(index, embed, decide, threshold)
                        .SearchAsync(new MemoryQuery(query.Query, query.Scope, query.Tag, TopK: TopK), cancellationToken);
                    var returned = answer.Items.Select(item => item.Chunk.Source).Distinct(StringComparer.Ordinal).ToList();
                    outcomes[threshold].Add(new QueryOutcome(query.Id, query.Category, query.Negative, query.Targets, returned, answer.Notes));
                }
                if ((i + 1) % 10 == 0 || i + 1 == queries.Count)
                    output.WriteLine($"  searched {i + 1}/{queries.Count}");
            }
            index?.Dispose();
        }
        finally
        {
            BenchmarkPaths.TryDeleteDirectory(root);
        }

        return new DatasetReport(name, options.AbstainThresholds
            .Select(threshold => new ThresholdReport(
                threshold,
                Measure(outcomes[threshold]),
                outcomes[threshold].GroupBy(outcome => outcome.Category).OrderBy(group => group.Key, StringComparer.Ordinal)
                    .ToDictionary(group => group.Key, group => Measure(group.ToList())),
                outcomes[threshold]))
            .ToList());
    }

    /// <summary>
    /// Recall@5 is the share of targets in the first five sources, averaged over positive queries; Hit@1 counts a target
    /// first; All@5 every target in the first five; MRR the first target's reciprocal rank. False rejection is a positive
    /// query answered with nothing, abstention a negative one answered with nothing.
    /// </summary>
    internal static RegressionMetrics Measure(IReadOnlyList<QueryOutcome> outcomes)
    {
        var positives = outcomes.Where(outcome => !outcome.Negative).ToList();
        var negatives = outcomes.Where(outcome => outcome.Negative).ToList();
        double Mean(Func<QueryOutcome, double> score) => positives.Count == 0 ? 0 : positives.Average(score);
        static int Rank(QueryOutcome outcome) =>
            outcome.Returned.Select((source, i) => (source, i)).FirstOrDefault(hit => outcome.Targets.Contains(hit.source)) is { source: not null } first ? first.i + 1 : 0;

        return new RegressionMetrics(
            positives.Count,
            negatives.Count,
            Mean(outcome => (double)outcome.Targets.Count(outcome.Returned.Take(TopK).Contains) / outcome.Targets.Count),
            Mean(outcome => Rank(outcome) == 1 ? 1 : 0),
            Mean(outcome => outcome.Targets.All(outcome.Returned.Take(TopK).Contains) ? 1 : 0),
            Mean(outcome => Rank(outcome) is > 0 and var rank ? 1.0 / rank : 0),
            Mean(outcome => outcome.Returned.Count == 0 ? 1 : 0),
            negatives.Count == 0 ? 0 : negatives.Average(outcome => outcome.Returned.Count == 0 ? 1 : 0));
    }

    /// <summary>The corpus queries, or null with the reason on <paramref name="error"/> when a page or query is not valid v2.</summary>
    internal static IReadOnlyList<RegressionQuery>? Corpus(string corpusDir, TextWriter error)
    {
        var problems = new List<string>();
        var pages = Directory.Exists(Path.Combine(corpusDir, "pages"))
            ? Directory.EnumerateFiles(Path.Combine(corpusDir, "pages"), "*.md").Order(StringComparer.Ordinal).ToList()
            : [];
        foreach (var page in pages)
            foreach (var problem in PageText.Parse(File.ReadAllText(page)).Problems)
                problems.Add($"{Path.GetFileName(page)}: {problem.Location}: {problem.Description}");
        var slugs = pages.Select(Path.GetFileNameWithoutExtension).ToHashSet(StringComparer.Ordinal);
        var raws = Directory.Exists(Path.Combine(corpusDir, "raw"))
            ? Directory.EnumerateFiles(Path.Combine(corpusDir, "raw"), "*.jsonl", SearchOption.AllDirectories)
                .Select(file => Path.GetRelativePath(Path.Combine(corpusDir, "raw"), file).Replace('\\', '/')[..^".jsonl".Length])
                .ToHashSet(StringComparer.Ordinal)
            : [];

        var queries = new List<RegressionQuery>();
        var yaml = new YamlStream();
        using (var reader = new StreamReader(Path.Combine(corpusDir, "queries.yaml")))
            yaml.Load(reader);
        var root = (YamlMappingNode)yaml.Documents[0].RootNode;
        foreach (var node in ((YamlSequenceNode)root.Children[new YamlScalarNode("queries")]).Children.Cast<YamlMappingNode>())
        {
            string? Scalar(string key) => node.Children.TryGetValue(new YamlScalarNode(key), out var value) ? ((YamlScalarNode)value).Value : null;
            var id = Scalar("id") ?? "?";
            var targets = new List<string>();
            if (node.Children.TryGetValue(new YamlScalarNode("targets"), out var list))
            {
                foreach (var target in ((YamlSequenceNode)list).Children.Cast<YamlMappingNode>().SelectMany(target => target.Children))
                {
                    var (kind, name) = (((YamlScalarNode)target.Key).Value, ((YamlScalarNode)target.Value).Value ?? "");
                    if (kind == "page" ? !slugs.Contains(name) : kind != "raw" || !raws.Contains(name))
                        problems.Add($"queries.yaml {id}: target {kind}: {name} is not in the corpus.");
                    targets.Add(name);
                }
            }
            var negative = Scalar("negative") == "true";
            if (negative == targets.Count > 0)
                problems.Add($"queries.yaml {id}: a negative query has no targets, a positive one has some.");
            var scope = Scalar("scope") switch
            {
                null => SearchScope.All,
                "pages" => SearchScope.Pages,
                "raw" => SearchScope.Raw,
                var other => Unknown(other),
            };
            queries.Add(new RegressionQuery(id, Scalar("category") ?? "uncategorized", Scalar("query") ?? "", scope, Scalar("tag"), targets));

            SearchScope Unknown(string other)
            {
                problems.Add($"queries.yaml {id}: scope {other} is not pages or raw.");
                return SearchScope.All;
            }
        }

        if (problems.Count == 0)
            return queries;
        error.WriteLine("The corpus is not valid v2:");
        foreach (var problem in problems)
            error.WriteLine("  " + problem);
        return null;
    }

    private static void CopyCorpus(string corpusDir, string root)
    {
        Copy(Path.Combine(corpusDir, "pages"), Path.Combine(root, "memory", "pages"));
        Copy(Path.Combine(corpusDir, "raw"), Path.Combine(root, "raw"));

        static void Copy(string from, string to)
        {
            Directory.CreateDirectory(to);
            if (!Directory.Exists(from))
                return;
            foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(to, Path.GetRelativePath(from, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }
        }
    }

    internal sealed record Haystack(RegressionQuery Query, IReadOnlyList<(string Id, string Month, IReadOnlyList<(string Role, string Text)> Turns)> Sessions);

    /// <summary>
    /// The LongMemEval-S questions with their haystacks as transcripts: each session becomes
    /// raw/lme/user/&lt;YYYY-MM&gt;/&lt;session&gt;.jsonl, and the answer sessions are the targets. Abstention questions
    /// are the negative ones.
    /// </summary>
    internal static IReadOnlyList<Haystack> LongMemEvalQuestions(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var questions = new List<Haystack>();
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            var abstention = item.GetProperty("is_abstention").GetBoolean();
            var ids = item.GetProperty("haystack_session_ids").EnumerateArray().Select(e => Safe(e.GetString()!)).ToList();
            var months = item.GetProperty("haystack_dates").EnumerateArray().Select(e => Month(e.GetString()!)).ToList();
            var sessions = item.GetProperty("haystack_sessions").EnumerateArray()
                .Select((session, i) => (ids[i], months[i], (IReadOnlyList<(string, string)>)session.EnumerateArray()
                    .Select(turn => (turn.GetProperty("role").GetString() ?? "user", turn.GetProperty("content").GetString() ?? ""))
                    .Where(turn => turn.Item2.Trim().Length > 0)
                    .ToList()))
                .ToList();
            var monthOf = ids.Zip(months).GroupBy(pair => pair.First).ToDictionary(group => group.Key, group => group.First().Second, StringComparer.Ordinal);
            var targets = abstention
                ? []
                : item.GetProperty("answer_session_ids").EnumerateArray().Select(e => Safe(e.GetString()!)).Where(monthOf.ContainsKey)
                    .Select(id => $"lme/user/{monthOf[id]}/{id}").Distinct().ToList();
            var query = new RegressionQuery(
                item.GetProperty("question_id").GetString()!,
                abstention ? "abstention" : item.GetProperty("question_type").GetString() ?? "unknown",
                item.GetProperty("question").GetString()!,
                SearchScope.Raw,
                null,
                targets);
            questions.Add(new Haystack(query, sessions));
        }
        return questions;

        static string Safe(string id) => string.Concat(id.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '_'));
    }

    /// <summary>The month of a LongMemEval date such as "2023/05/20 (Sat) 02:21".</summary>
    internal static string Month(string date) =>
        date.Length >= 10 && DateOnly.TryParseExact(date[..10], "yyyy/MM/dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day.ToString("yyyy-MM", CultureInfo.InvariantCulture)
            : "0000-00";

    private static void WriteHaystack(Haystack haystack, string root)
    {
        Directory.CreateDirectory(Path.Combine(root, "memory", "pages"));
        foreach (var (id, month, turns) in haystack.Sessions)
        {
            var folder = Path.Combine(root, "raw", "lme", "user", month);
            Directory.CreateDirectory(folder);
            var lines = new StringBuilder();
            foreach (var (role, text) in turns)
                lines.Append(JsonSerializer.Serialize(new Dictionary<string, string> { ["ts"] = $"{month}-01T00:00:00Z", ["role"] = role, ["text"] = text.Trim() })).Append('\n');
            File.WriteAllText(Path.Combine(folder, id + ".jsonl"), lines.ToString(), new UTF8Encoding(false));
        }
    }

    private static Dictionary<double, RegressionMetrics>? Baseline(string? path, string dataset)
    {
        if (path is null || !File.Exists(path))
            return null;
        var baseline = JsonSerializer.Deserialize<RegressionReport>(File.ReadAllText(path), BenchmarkStats.JsonOptions);
        return baseline?.Datasets.FirstOrDefault(report => report.Dataset == dataset)?.Thresholds.ToDictionary(report => report.Abstain, report => report.Overall);
    }

    private static void Print(TextWriter output, DatasetReport dataset, Dictionary<double, RegressionMetrics>? baseline)
    {
        output.WriteLine();
        output.WriteLine($"=== {dataset.Dataset} ===");
        output.WriteLine($"{"abstain",7} | {"Recall@5",14} | {"Hit@1",14} | {"All@5",14} | {"MRR",14} | {"FalseReject",14} | {"Abstention",14}");
        foreach (var threshold in dataset.Thresholds)
        {
            var now = threshold.Overall;
            var before = baseline?.GetValueOrDefault(threshold.Abstain);
            output.WriteLine(
                $"{threshold.Abstain,7:F2} | {Cell(now.RecallAt5, before?.RecallAt5)} | {Cell(now.HitAt1, before?.HitAt1)} | {Cell(now.AllAt5, before?.AllAt5)} | "
                + $"{Cell(now.Mrr, before?.Mrr)} | {Cell(now.FalseRejection, before?.FalseRejection)} | {Cell(now.Abstention, before?.Abstention)}");
        }

        var first = dataset.Thresholds[0];
        output.WriteLine($"By category at abstain {first.Abstain:F2} (positives/negatives: Recall@5, MRR, abstention):");
        foreach (var (category, metrics) in first.ByCategory)
            output.WriteLine($"  {category,-18} {metrics.Positives,3}/{metrics.Negatives,-3} {metrics.RecallAt5,7:P1} {metrics.Mrr,6:F3} {metrics.Abstention,7:P1}");
        var degraded = first.Queries.Count(query => query.Notes.Count > 0);
        if (degraded > 0)
            output.WriteLine($"  {degraded} searches ran degraded (a model did not answer); see the notes in the report.");
    }

    private static string Cell(double value, double? before) =>
        before is { } old ? $"{value,6:P1} ({value - old:+0.0%;-0.0%;±0.0%})".PadLeft(14) : $"{value,14:P1}";
}
