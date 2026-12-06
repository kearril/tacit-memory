using System.Text.Json;
using System.Text.Json.Nodes;
using TacitMemory.Core.Tests;

namespace TacitMemory.Benchmarks.Tests;

public sealed class RegressionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "tacit-regress-test-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly ModelDouble _models = new();

    public RegressionTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        _models.Dispose();
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private string[] Args(params string[] more) =>
    [
        "regress",
        "--embedding-url", _models.EmbeddingUrl.ToString(), "--embedding-model", "double-embedding",
        "--decision-url", _models.DecisionUrl.ToString(), "--decision-model", "double-decision",
        "--cache-dir", Path.Combine(_root, "cache"), "--save", Path.Combine(_root, "report.json"),
        .. more,
    ];

    /// <summary>A decision model that knows the answers: it picks an option naming a target of the query, else none with <paramref name="none"/>.</summary>
    private void Oracle(IReadOnlyDictionary<string, IReadOnlyList<string>> targets, double none = 1.0) =>
        _models.Choose = (query, options) =>
        {
            var hit = options.FirstOrDefault(option => targets.GetValueOrDefault(query, []).Any(target =>
                option.Value.StartsWith($"[page {target}]", StringComparison.Ordinal) || option.Value.StartsWith($"[raw {target}]", StringComparison.Ordinal))).Key;
            // Without a hit, what "none" leaves is spread over the excerpts.
            return options.Keys.ToDictionary(key => key, key =>
                hit is not null ? (key == hit ? 0.95 : 0.0) : key == "none" ? none : (1 - none) / (options.Count - 1));
        };

    private async Task<JsonNode> ReportAsync() => JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(_root, "report.json")))!;

    [Fact]
    public async Task The_built_in_corpus_is_valid_v2_and_an_oracle_finds_most_targets_and_abstains_on_negatives()
    {
        var corpus = Path.Combine(BenchmarkPaths.BenchmarksRoot(), "corpus");
        var queries = RegressionRunner.Corpus(corpus, Console.Error)!;
        Oracle(queries.ToDictionary(query => query.Query, query => query.Targets));
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var exit = await BenchmarkApp.RunAsync(Args("--datasets", "own"), stdout, stderr);

        Assert.Equal("", stderr.ToString());
        Assert.Equal(0, exit);
        var overall = (await ReportAsync())["datasets"]![0]!["thresholds"]![0]!["overall"]!;
        Assert.Equal(queries.Count(query => !query.Negative), overall["positives"]!.GetValue<int>());
        Assert.True(overall["negatives"]!.GetValue<int>() > 0);
        Assert.Equal(1.0, overall["abstention"]!.GetValue<double>());
        Assert.True(overall["recallAt5"]!.GetValue<double>() > 0.5, stdout.ToString());
        Assert.Contains("=== own ===", stdout.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Longmemeval_haystacks_become_transcripts_and_each_threshold_is_reported()
    {
        var datasets = Path.Combine(_root, "datasets");
        Directory.CreateDirectory(datasets);
        await File.WriteAllTextAsync(Path.Combine(datasets, "longmemeval_s_sample80.json"), """
            [
              {"question_id": "q1", "question_type": "single-session-user", "question": "Which city did I move to last spring?",
               "is_abstention": false, "answer_session_ids": ["s/2"],
               "haystack_session_ids": ["s1", "s/2"], "haystack_dates": ["2023/04/02 (Sun) 10:00", "2023/05/20 (Sat) 02:21"],
               "haystack_sessions": [
                 [{"role": "user", "content": "I baked sourdough bread today."}, {"role": "assistant", "content": "Nice crust!"}],
                 [{"role": "user", "content": "I moved to Lisbon last spring and love the city."}, {"role": "assistant", "content": "Lisbon is lovely."}]
               ]},
              {"question_id": "q2_abs", "question_type": "single-session-user", "question": "What is my dog's name?",
               "is_abstention": true, "answer_session_ids": [],
               "haystack_session_ids": ["s3"], "haystack_dates": ["2023/06/01 (Thu) 09:00"],
               "haystack_sessions": [[{"role": "user", "content": "My cat is called Miso."}]]}
            ]
            """);
        // Not certain enough of "none" to abstain at 0.9, certain enough at 0.5.
        Oracle(new Dictionary<string, IReadOnlyList<string>> { ["Which city did I move to last spring?"] = ["lme/user/2023-05/s_2"] }, none: 0.6);
        var stderr = new StringWriter();

        var exit = await BenchmarkApp.RunAsync(Args("--datasets", "longmemeval", "--datasets-dir", datasets, "--abstain", "0.5,0.9"), new StringWriter(), stderr);

        Assert.Equal("", stderr.ToString());
        Assert.Equal(0, exit);
        var thresholds = (await ReportAsync())["datasets"]![0]!["thresholds"]!.AsArray();
        Assert.Equal([0.5, 0.9], thresholds.Select(threshold => threshold!["abstain"]!.GetValue<double>()));
        Assert.All(thresholds, threshold => Assert.Equal(1.0, threshold!["overall"]!["hitAt1"]!.GetValue<double>()));
        Assert.Equal(1.0, thresholds[0]!["overall"]!["abstention"]!.GetValue<double>());
        Assert.Equal(0.0, thresholds[1]!["overall"]!["abstention"]!.GetValue<double>());
        Assert.Equal("abstention", thresholds[0]!["queries"]![1]!["category"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_corpus_that_is_not_v2_is_refused_with_its_problems()
    {
        var corpus = Path.Combine(_root, "corpus");
        Directory.CreateDirectory(Path.Combine(corpus, "pages"));
        await File.WriteAllTextAsync(Path.Combine(corpus, "pages", "old.md"), "---\ntitle: Old\ntype: incident\naliases: [a]\n---\nBody\n");
        await File.WriteAllTextAsync(Path.Combine(corpus, "queries.yaml"), "queries:\n  - id: q1\n    category: c\n    query: old\n    negative: false\n    targets:\n      - page: missing\n");
        var stderr = new StringWriter();

        var exit = await BenchmarkApp.RunAsync(Args("--datasets", "own", "--corpus", corpus), new StringWriter(), stderr);

        Assert.Equal(1, exit);
        Assert.Contains("old.md", stderr.ToString(), StringComparison.Ordinal);
        Assert.Contains("aliases", stderr.ToString(), StringComparison.Ordinal);
        Assert.Contains("target page: missing is not in the corpus", stderr.ToString(), StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_root, "report.json")));
    }

    [Fact]
    public async Task An_unknown_dataset_or_threshold_is_refused()
    {
        var stderr = new StringWriter();

        Assert.Equal(1, await BenchmarkApp.RunAsync(Args("--datasets", "t2"), new StringWriter(), stderr));
        Assert.Equal(1, await BenchmarkApp.RunAsync(Args("--abstain", "1.5"), new StringWriter(), stderr));

        Assert.Contains("Unknown dataset: t2", stderr.ToString(), StringComparison.Ordinal);
        Assert.Contains("Invalid abstain threshold: 1.5", stderr.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Measure_scores_ranks_and_abstentions()
    {
        QueryOutcome[] outcomes =
        [
            new("a", "c", false, ["x", "y"], ["x", "z", "y"], []),
            new("b", "c", false, ["x"], ["z", "x"], []),
            new("c", "c", false, ["x"], [], []),
            new("d", "c", true, [], [], []),
            new("e", "c", true, [], ["z"], []),
        ];

        var metrics = RegressionRunner.Measure(outcomes);

        Assert.Equal(3, metrics.Positives);
        Assert.Equal(2, metrics.Negatives);
        Assert.Equal(2.0 / 3, metrics.RecallAt5, 6);
        Assert.Equal(1.0 / 3, metrics.HitAt1, 6);
        Assert.Equal(2.0 / 3, metrics.AllAt5, 6);
        Assert.Equal(0.5, metrics.Mrr, 6);
        Assert.Equal(1.0 / 3, metrics.FalseRejection, 6);
        Assert.Equal(0.5, metrics.Abstention, 6);
    }
}
