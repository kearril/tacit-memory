using TacitMemory.Core.Search;

namespace TacitMemory.Core.Tests;

public sealed class MemorySearchTests : IDisposable
{
    private readonly TestHome _home = new();
    private readonly SearchIndex _index;
    private readonly List<IReadOnlyDictionary<string, string>> _asked = [];
    private Func<IReadOnlyDictionary<string, string>, IReadOnlyDictionary<string, double>?> _answer = _ => null;
    private bool _embedDown;

    public MemorySearchTests() => _index = new SearchIndex(_home.PathFor("cache/index.db"), Memory, Raw, "stub-embed");

    public void Dispose()
    {
        _index.Dispose();
        _home.Dispose();
    }

    private string Memory => _home.PathFor("memory");
    private string Raw => _home.PathFor("raw");

    private MemorySearch Search => new(_index, EmbedAsync, DecideAsync);

    private Task<float[][]?> EmbedAsync(IReadOnlyList<string> texts, CancellationToken _) =>
        Task.FromResult<float[][]?>(_embedDown ? null : texts.Select(text =>
        {
            var vector = new float[64];
            foreach (var word in text.ToLowerInvariant().Split([' ', '\n', '.', ',', ':'], StringSplitOptions.RemoveEmptyEntries))
                vector[(word.GetHashCode(StringComparison.Ordinal) & 0x7fffffff) % 64] += 1;
            return vector;
        }).ToArray());

    private Task<IReadOnlyDictionary<string, double>?> DecideAsync(string state, string instructions, IReadOnlyDictionary<string, string> options, CancellationToken _)
    {
        _asked.Add(options);
        return Task.FromResult(_answer(options));
    }

    // Gives each option whose text contains a marker its probability, the rest 0, and "none" what is left.
    private static Func<IReadOnlyDictionary<string, string>, IReadOnlyDictionary<string, double>?> Answer(double none, params (string Marker, double P)[] picks) =>
        options =>
        {
            var result = options.Keys.ToDictionary(key => key, _ => 0.0);
            result["none"] = none;
            foreach (var (marker, p) in picks)
                result[options.First(option => option.Key != "none" && option.Value.Contains(marker, StringComparison.Ordinal)).Key] = p;
            return result;
        };

    private void Page(string slug, string title, string body, string extra = "", string type = "decision")
    {
        Directory.CreateDirectory(Path.Combine(Memory, "pages"));
        File.WriteAllText(Path.Combine(Memory, "pages", slug + ".md"), $"---\ntitle: {title}\ntype: {type}\nverified: 2026-11-01\n{extra}---\n{body}\n");
    }

    private void Transcript(string id, params (string Role, string Text)[] turns)
    {
        var path = Path.Combine(Raw, id + ".jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Concat(turns.Select(turn =>
            $$"""{"ts":"2026-10-30T09:00:00.000Z","role":"{{turn.Role}}","text":"{{turn.Text}}"}""" + "\n")));
    }

    private async Task Index()
    {
        _index.SyncAll();
        await _index.FillVectorsAsync((texts, ct) => EmbedAsync(texts, ct), CancellationToken.None);
    }

    // The slug of each page option, in option order: "[page <slug>]" or "[page <slug> (deprecated)]".
    private static List<string> PageSlugs(IReadOnlyDictionary<string, string> options) =>
        options.Where(option => option.Key != "none").Select(option => option.Value.Split(' ', 3)[1].TrimEnd(']')).ToList();

    private Task<SearchAnswer> Ask(string query, SearchScope scope = SearchScope.All, string? tag = null) =>
        Search.SearchAsync(new MemoryQuery(query, scope, tag), CancellationToken.None);

    [Fact]
    public async Task Likely_none_returns_no_memory()
    {
        Page("valkey", "Valkey", "Use Valkey for the session cache.");
        await Index();
        _answer = Answer(0.88, ("Valkey", 0.12));

        var answer = await Ask("session cache");

        Assert.Empty(answer.Items);
        Assert.Equal("No relevant memory.\n", answer.Render());
        Assert.Single(_asked);
    }

    [Fact]
    public async Task No_option_reaching_one_percent_returns_no_memory()
    {
        Page("valkey", "Valkey", "Use Valkey for the session cache.");
        Page("backup", "Backups", "Snapshot the session cache nightly.");
        await Index();
        _answer = Answer(0.40, ("Valkey", 0.005), ("Snapshot", 0.009));

        Assert.Empty((await Ask("session cache")).Items);
    }

    [Fact]
    public async Task Kept_options_come_in_probability_order_with_full_chunks_and_dates()
    {
        Page("valkey", "Valkey", "Use Valkey for the session cache.");
        Page("backup", "Backups", "Snapshot the session cache nightly.");
        Page("eviction", "Eviction", "The session cache evicts with allkeys-lru.");
        await Index();
        _answer = Answer(0.02, ("Snapshot", 0.94), ("Valkey", 0.03));

        var answer = await Ask("session cache");

        Assert.Equal(["backup", "valkey"], answer.Items.Select(item => item.Chunk.Source));
        Assert.Equal([0.94, 0.03], answer.Items.Select(item => item.Probability!.Value));
        Assert.Equal(
            "[page backup] Backups (decision, verified 2026-11-01)\nSnapshot the session cache nightly.\n\n"
            + "[page valkey] Valkey (decision, verified 2026-11-01)\nUse Valkey for the session cache.\n",
            answer.Render());
    }

    [Fact]
    public async Task No_hits_skip_the_decision_model()
    {
        Page("valkey", "Valkey", "Use Valkey for the session cache.");
        _index.SyncAll();
        _embedDown = true;

        var answer = await Ask("kubernetes");

        Assert.Empty(answer.Items);
        Assert.Empty(_asked);
        Assert.StartsWith("No relevant memory.", answer.Render(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Decision_model_gets_the_whole_transcript_chunk()
    {
        var filler = string.Join(' ', Enumerable.Range(1, 110).Select(n => $"word{n:000}"));
        var fact = "the staging database password rotates every friday";
        Transcript("workstation/claude/2026-10/s1", ("user", "rotation question " + filler + " " + fact));
        await Index();
        _answer = Answer(0.05, ("rotates every friday", 0.9));

        var answer = await Ask("rotation question");

        var option = _asked.Single().Values.Single(text => text.StartsWith("[raw ", StringComparison.Ordinal));
        Assert.True(option.IndexOf(fact, StringComparison.Ordinal) > 900, option.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var item = Assert.Single(answer.Items);
        Assert.EndsWith(fact, item.Chunk.Text, StringComparison.Ordinal);
        Assert.StartsWith("[raw transcript, 2026-10] raw:workstation/claude/2026-10/s1#L1-1\n", answer.Render(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Curated_page_leads_the_pool_among_many_transcripts()
    {
        Page("deploy-steps", "Deploy steps", "Deploy with make release then tag the build.");
        for (var n = 0; n < 520; n++)
            Transcript($"workstation/claude/2026-10/s{n:000}", ("user", $"deploy again {n}"), ("assistant", "deploy finished"));
        await Index();
        _answer = Answer(0.1, ("make release", 0.9));

        var answer = await Ask("deploy");

        var options = _asked.Single();
        Assert.Equal(17, options.Count);
        Assert.StartsWith("[page deploy-steps]", options["o1"], StringComparison.Ordinal);
        Assert.Equal(15, options.Values.Count(text => text.StartsWith("[raw ", StringComparison.Ordinal)));
        Assert.Equal("deploy-steps", answer.Items.Single().Chunk.Source);
    }

    [Fact]
    public async Task Deprecated_hit_brings_its_replacement_before_it()
    {
        Page("redis-choice", "Redis", "Memcached was dropped; use Redis.", "deprecated: true\n");
        Page("valkey-choice", "Valkey", "Use Valkey for the cache.", "supersedes: [redis-choice]\n");
        await Index();
        _answer = Answer(0.1, ("Memcached", 0.6), ("Use Valkey", 0.3));

        var answer = await Ask("Memcached", SearchScope.Pages, tag: null);

        var options = _asked.Single();
        Assert.StartsWith("[page valkey-choice] Valkey", options["o1"], StringComparison.Ordinal);
        Assert.StartsWith("[page redis-choice (deprecated)] Redis", options["o2"], StringComparison.Ordinal);
        Assert.Contains("Deprecated; replaced by valkey-choice.", answer.Render(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Replacement_is_brought_in_despite_the_tag_but_links_follow_it()
    {
        Page("redis-choice", "Redis", "Memcached was dropped; use Redis. See [[cache-howto]] and [[db-notes]].", "tags: [my-app]\ndeprecated: true\n");
        Page("valkey-choice", "Valkey", "Use Valkey for the cache.", "supersedes: [redis-choice]\n");
        Page("cache-howto", "Cache how-to", "Flush with FLUSHALL.", "tags: [my-app]\n");
        Page("db-notes", "DB notes", "Postgres 17.", "tags: [db]\n");
        await Index();
        _answer = Answer(0.1, ("Memcached", 0.6));

        await Ask("Memcached", tag: "my-app");

        Assert.Equal(["valkey-choice", "redis-choice", "cache-howto"], PageSlugs(_asked.Single()));
    }

    [Fact]
    public async Task Wikilink_neighbour_joins_the_pool_after_its_seed()
    {
        Page("incident-a", "Incident A", "Outage caused by the cert renewal. Fix in [[cert-runbook]].");
        Page("cert-runbook", "Cert runbook", "Run certbot renew on the gateway.");
        await Index();
        _answer = Answer(0.1, ("Outage", 0.5), ("certbot", 0.4));

        var answer = await Ask("outage");

        Assert.Equal(["incident-a", "cert-runbook"], answer.Items.Select(item => item.Chunk.Source));
        Assert.Contains("Links: cert-runbook", answer.Render(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Decision_model_down_returns_the_pool_order_unranked()
    {
        Page("valkey", "Valkey", "Use Valkey for the session cache.");
        for (var n = 0; n < 6; n++)
            Transcript($"workstation/claude/2026-10/s{n}", ("user", $"session cache question {n}"));
        await Index();

        var answer = await Ask("session cache");

        Assert.Equal(5, answer.Items.Count);
        Assert.Equal("valkey", answer.Items[0].Chunk.Source);
        Assert.All(answer.Items, item => Assert.Null(item.Probability));
        Assert.Equal([MemorySearch.Unranked], answer.Notes);
    }

    [Fact]
    public async Task Embedding_model_down_searches_full_text_and_still_ranks()
    {
        Page("valkey", "Valkey", "Use Valkey for the session cache.");
        await Index();
        _embedDown = true;
        _answer = Answer(0.1, ("Valkey", 0.9));

        var answer = await Ask("session cache");

        Assert.Equal("valkey", Assert.Single(answer.Items).Chunk.Source);
        Assert.Equal([MemorySearch.FullTextOnly], answer.Notes);
        Assert.EndsWith("Note: full-text only (embedding model unavailable).\n", answer.Render(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Both_models_down_give_full_text_order_with_both_notes()
    {
        Page("valkey", "Valkey", "Use Valkey for the session cache.");
        Transcript("workstation/claude/2026-10/s1", ("user", "session cache is cold"));
        await Index();
        _embedDown = true;

        var answer = await Ask("session cache");

        Assert.Equal(["valkey", "workstation/claude/2026-10/s1"], answer.Items.Select(item => item.Chunk.Source));
        Assert.Equal([MemorySearch.FullTextOnly, MemorySearch.Unranked], answer.Notes);
    }

    [Fact]
    public async Task Tag_or_raw_scope_keeps_to_one_layer()
    {
        Page("valkey", "Valkey", "Use Valkey for the session cache.", "tags: [my-app]\n");
        Transcript("workstation/claude/2026-10/s1", ("user", "session cache is cold"));
        await Index();

        var tagged = await Ask("session cache", tag: "my-app");
        var raw = await Ask("session cache", SearchScope.Raw);

        Assert.Equal(["valkey"], tagged.Items.Select(item => item.Chunk.Source));
        Assert.Equal(["workstation/claude/2026-10/s1"], raw.Items.Select(item => item.Chunk.Source));
    }

    [Fact]
    public async Task Pool_takes_eight_of_each_layer_pages_first()
    {
        for (var n = 0; n < 10; n++)
        {
            Page($"page-{n}", $"Page {n}", $"release checklist item {n}");
            Transcript($"workstation/omp/2026-10/s{n}", ("user", $"release checklist talk {n}"));
        }

        await Index();
        _answer = Answer(0.9);

        await Ask("release checklist");

        var options = _asked.Single().Where(option => option.Key != "none").Select(option => option.Value).ToList();
        Assert.Equal(16, options.Count);
        Assert.All(options.Take(8), text => Assert.StartsWith("[page ", text, StringComparison.Ordinal));
        Assert.All(options.Skip(8), text => Assert.StartsWith("[raw ", text, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Replacement_chain_is_followed_to_the_active_page()
    {
        Page("cache-c", "Memcached", "Memcached for sessions.", "deprecated: true\n");
        Page("cache-b", "Redis", "Redis for sessions.", "supersedes: [cache-c]\ndeprecated: true\n");
        Page("cache-a", "Valkey", "Valkey for sessions.", "supersedes: [cache-b, cache-a]\n");
        await Index();
        _embedDown = true;
        _answer = Answer(0.1, ("Memcached", 0.9));

        var answer = await Ask("Memcached");

        Assert.Equal(["cache-a", "cache-c"], PageSlugs(_asked.Single()));
        Assert.Contains("Deprecated; replaced by cache-a.", answer.Render(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Links_hint_names_only_other_existing_pages()
    {
        Page("incident-a", "Incident A", "Outage. See [[incident-a]], [[missing-page]] and [[cert-runbook]].");
        Page("cert-runbook", "Cert runbook", "Run certbot renew.");
        await Index();
        _answer = Answer(0.1, ("Outage", 0.9));

        var answer = await Ask("outage");

        Assert.Equal(["cert-runbook"], answer.Items.Single().Links);
    }

    [Fact]
    public async Task Page_without_type_or_date_renders_cleanly()
    {
        Directory.CreateDirectory(Path.Combine(Memory, "pages"));
        File.WriteAllText(Path.Combine(Memory, "pages", "bare.md"), "---\ntitle: Bare\n---\nOutage notes.\n");
        await Index();
        _answer = Answer(0.1, ("Outage", 0.9));

        Assert.StartsWith("[page bare] Bare\nOutage notes.", (await Ask("outage")).Render(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("  ", false, null, 5)]
    [InlineData("cache", false, null, 0)]
    [InlineData("cache", true, "my-app", 5)]
    public async Task Invalid_query_is_refused_before_any_model_call(string query, bool rawScope, string? tag, int topK)
    {
        var request = new MemoryQuery(query, rawScope ? SearchScope.Raw : SearchScope.All, tag, TopK: topK);
        await Assert.ThrowsAsync<ArgumentException>(() => Search.SearchAsync(request, CancellationToken.None));
        Assert.Empty(_asked);
    }

    [Fact]
    public async Task Transcript_meta_title_and_project_name_are_searchable_and_lines_start_past_meta()
    {
        var path = Path.Combine(Raw, "workstation", "omp", "2026-12", "s1.jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """
            {"ts":"2026-12-01T09:00:00.000Z","role":"meta","title":"Aurora shader calibration","cwd":"~/projects/helios-engine"}
            {"ts":"2026-12-01T09:00:00.000Z","role":"user","text":"The lighting curve looks flat on high-DPI displays."}
            {"ts":"2026-12-01T09:01:00.000Z","role":"assistant","text":"Switched the tone curve to sRGB."}
            """ + "\n");
        await Index();
        _answer = Answer(0.05, ("lighting curve", 0.95));

        var byTitle = await Ask("Aurora shader", SearchScope.Raw);
        var byProject = await Ask("helios-engine", SearchScope.Raw);

        var hit = Assert.Single(byTitle.Items);
        Assert.Equal("Aurora shader calibration", hit.RawTitle);
        Assert.Equal(2, hit.Chunk.LineFrom);
        Assert.Equal(3, hit.Chunk.LineTo);
        Assert.StartsWith("[raw workstation/omp/2026-12/s1] Aurora shader calibration\n", _asked[0]["o1"], StringComparison.Ordinal);
        Assert.Contains("[raw transcript, 2026-12] raw:workstation/omp/2026-12/s1#L2-3 — Aurora shader calibration", byTitle.Render(), StringComparison.Ordinal);
        Assert.Single(byProject.Items);
    }

    [Fact]
    public async Task Legacy_index_rows_storing_raw_id_as_title_do_not_leak_path_as_title()
    {
        const string id = "workstation/claude/2026-11/legacy";
        Transcript(id, ("user", "Legacy indexed session about queue backpressure."));
        await Index();

        // Simulate an index.db created by an earlier build where sources.title held the raw id.
        using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={_home.PathFor("cache/index.db")};Pooling=false"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE sources SET title = id WHERE id = @id";
            cmd.Parameters.AddWithValue("@id", id);
            cmd.ExecuteNonQuery();
        }

        _answer = Answer(0.05, ("backpressure", 0.95));
        var answer = await Ask("queue backpressure", SearchScope.Raw);

        var hit = Assert.Single(answer.Items);
        Assert.Null(hit.RawTitle);
        Assert.DoesNotContain($" — {id}", answer.Render(), StringComparison.Ordinal);
    }
}
