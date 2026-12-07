using TacitMemory.Core.Documents;
using TacitMemory.Core.Search;
using TacitMemory.Core.Writing;

namespace TacitMemory.Core.Tests;

public sealed class MemoryWritesTests : IDisposable
{
    private const string Secret = "sk-proj-abcdefghijklmnopqrstuvwxyz0123456789";
    private const string PemKey = "-----BEGIN RSA PRIVATE KEY-----\nMIIEowIBAAKCAQEA1234567890abcdef\n-----END RSA PRIVATE KEY-----";

    private readonly TestHome _home = new();
    private readonly SearchIndex _index;
    private readonly List<IReadOnlyDictionary<string, string>> _asked = [];
    private Func<IReadOnlyDictionary<string, string>, IReadOnlyDictionary<string, double>?> _answer = _ => new Dictionary<string, double> { ["none"] = 0.88 };
    private bool _embedDown;

    public MemoryWritesTests()
    {
        Directory.CreateDirectory(Memory);
        TestHome.Git(Memory, "init", "-q", "-b", "main");
        TestHome.Git(Memory, "config", "user.name", "Test");
        TestHome.Git(Memory, "config", "user.email", "test@example.com");
        _index = new SearchIndex(_home.PathFor("cache/index.db"), Memory, _home.PathFor("raw"), "stub-embed");
        var gatekeeper = new Gatekeeper(_index, EmbedAsync, DecideAsync);
        Writes = new MemoryWrites(Memory, "workstation", _home.Clock, _index, gatekeeper);
    }

    public void Dispose()
    {
        _index.Dispose();
        _home.Dispose();
    }

    private string Memory => _home.PathFor("memory");

    private MemoryWrites Writes { get; }

    private static string Today => TestHome.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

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

    private string File(string relative) => System.IO.File.ReadAllText(Path.Combine(Memory, relative));

    private bool Exists(string relative) => System.IO.File.Exists(Path.Combine(Memory, relative));

    private void Seed(string relative, string text)
    {
        var path = Path.Combine(Memory, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, text);
        TestHome.Git(Memory, "add", "--", relative);
        TestHome.Git(Memory, "commit", "-q", "-m", "seed " + relative);
    }

    private int Commits() => Exists(".git/HEAD") && TestHome.Git(Memory, "rev-list", "--all", "--count").Trim() is var count && int.TryParse(count, out var n) ? n : 0;

    private string Status() => TestHome.Git(Memory, "status", "--porcelain").Trim();

    private Task<WriteResult> NewPage(string slug, string title, string body, bool force = false, bool confirmNoSecret = false, string type = "decision") =>
        Writes.NewPageAsync(new PageInput(slug, title, type, body, Force: force, ConfirmNoSecret: confirmNoSecret), CancellationToken.None);

    private static RuleInput Rule(string section, string text, string? domain = null, string? trigger = null)
    {
        var (tags, rest) = ApplyTags.Split(text);
        return new RuleInput(section, domain, trigger, tags, rest);
    }

    [Fact]
    public async Task Secrets_are_refused_everywhere_even_with_force_and_pass_with_confirm_no_secret()
    {
        Seed("persona.md", "## Must\n- Never push to main without asking.\n");
        var commits = Commits();

        var page = await NewPage("deploy-key", "Deploy key", "The key is " + Secret, force: true);
        var pem = await NewPage("tls", "TLS", PemKey, force: true);
        var log = await Writes.LogWorkstreamAsync("my-app", "token " + Secret, false, CancellationToken.None);
        var rule = await Writes.AddRuleAsync(Rule("Defaults", "Use key " + Secret), confirmed: true, force: true, confirmNoSecret: false, CancellationToken.None);

        Assert.All<WriteResult>([page, pem, log, rule], outcome => Assert.Equal(WriteStatus.Refused, outcome.Status));
        Assert.Contains("--confirm-no-secret", page.Message, StringComparison.Ordinal);
        Assert.False(Exists("pages/deploy-key.md"));
        Assert.False(Exists("pages/tls.md"));
        Assert.False(Exists("workstreams/my-app.md"));
        Assert.DoesNotContain(Secret, File("persona.md"), StringComparison.Ordinal);
        Assert.Equal(commits, Commits());
        Assert.Empty(_asked);

        var example = await NewPage("key-format", "Key format", "Keys look like " + Secret, confirmNoSecret: true);
        Assert.Equal(WriteStatus.Written, example.Status);
        Assert.Contains(Secret, File("pages/key-format.md"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task New_page_on_an_existing_slug_is_refused_and_the_file_kept()
    {
        Assert.Equal(WriteStatus.Written, (await NewPage("valkey", "Valkey", "Use Valkey for the session cache.")).Status);
        var before = File("pages/valkey.md");

        var again = await NewPage("valkey", "Other", "Something else.", force: true);

        Assert.Equal(WriteStatus.Refused, again.Status);
        Assert.Contains("page update", again.Message, StringComparison.Ordinal);
        Assert.Contains("supersede", again.Message, StringComparison.Ordinal);
        Assert.Equal(before, File("pages/valkey.md"));
    }

    [Fact]
    public async Task New_page_has_the_header_and_lands_as_one_commit()
    {
        var outcome = await Writes.NewPageAsync(
            new PageInput("valkey", "Valkey 替代 Redis", "decision", "## Decision\nUse Valkey.\n", ["my-app", "cache", "my-app"], ["raw:workstation/claude/2026-10/s1"]),
            CancellationToken.None);

        Assert.Equal(WriteStatus.Written, outcome.Status);
        Assert.Equal(
            $"---\ntitle: Valkey 替代 Redis\ntype: decision\ntags: [my-app, cache]\nverified: {Today}\n---\n\n## Decision\nUse Valkey.\n\n## Sources\n- raw:workstation/claude/2026-10/s1\n",
            File("pages/valkey.md"));
        Assert.Equal("page: new valkey", TestHome.Git(Memory, "log", "-1", "--format=%s").Trim());
        Assert.Equal("", Status());
        Assert.Equal("valkey", Assert.Single(_index.Search(Layers.Page, "Valkey", null, new SearchFilter())).Source);
    }

    [Theory]
    [InlineData("decision")]
    [InlineData("lesson")]
    [InlineData("reference")]
    public async Task Update_replaces_or_appends_the_body_and_refreshes_verified(string type)
    {
        Seed("pages/cache.md", $"---\ntitle: Cache\ntype: {type}\nverified: 2026-01-01\n---\nOld text.\n\n## Sources\n- raw:a/claude/2026-01/s0\n");

        var replaced = await Writes.UpdatePageAsync(new PageInput("cache", Body: "New text."), CancellationToken.None);
        Assert.Equal(WriteStatus.Written, replaced.Status);
        Assert.Equal($"---\ntitle: Cache\ntype: {type}\nverified: {Today}\n---\n\nNew text.\n\n## Sources\n- raw:a/claude/2026-01/s0\n", File("pages/cache.md"));

        await Writes.UpdatePageAsync(new PageInput("cache", Body: "More text.", Append: true), CancellationToken.None);
        Assert.Equal($"---\ntitle: Cache\ntype: {type}\nverified: {Today}\n---\n\nNew text.\n\nMore text.\n\n## Sources\n- raw:a/claude/2026-01/s0\n", File("pages/cache.md"));
    }

    [Fact]
    public async Task Update_can_retitle_and_retype_without_a_body()
    {
        Seed("pages/cache.md", "---\ntitle: Cache\ntype: lesson\nverified: 2026-01-01\n---\nText.\n");

        var outcome = await Writes.UpdatePageAsync(new PageInput("cache", Title: "Cache layer", Type: "decision"), CancellationToken.None);

        Assert.Equal(WriteStatus.Written, outcome.Status);
        Assert.Equal($"---\ntitle: Cache layer\ntype: decision\nverified: {Today}\n---\n\nText.\n", File("pages/cache.md"));
    }

    [Fact]
    public async Task Workstream_set_and_status_can_set_the_summary()
    {
        await Writes.SetWorkstreamAsync("my-app", "State", "Migrating.", "Cache migration", false, CancellationToken.None);
        Assert.Equal("Cache migration", WorkstreamText.Parse(File("workstreams/my-app.md")).Summary);

        await Writes.SetWorkstreamStatusAsync("my-app", "paused", "Waiting on infra", CancellationToken.None);
        var workstream = WorkstreamText.Parse(File("workstreams/my-app.md"));
        Assert.Equal(("paused", "Waiting on infra"), (workstream.Status, workstream.Summary));
    }

    [Fact]
    public async Task Update_of_a_missing_page_is_refused()
    {
        var outcome = await Writes.UpdatePageAsync(new PageInput("missing", Body: "Text."), CancellationToken.None);

        Assert.Equal(WriteStatus.Refused, outcome.Status);
        Assert.False(Exists("pages/missing.md"));
    }

    [Fact]
    public async Task Corroborate_adds_new_sources_once_and_refreshes_verified()
    {
        Seed("pages/cache.md", "---\ntitle: Cache\ntype: lesson\nverified: 2026-01-01\n---\nWarm in batches.\n\n## Sources\n- raw:box/omp/2026-11/s0\n");

        var outcome = await Writes.CorroboratePageAsync("cache", ["raw:box/omp/2026-12/s1", "raw:box/omp/2026-11/s0", "raw:box/omp/2026-12/s1"], false, CancellationToken.None);

        Assert.Equal(WriteStatus.Written, outcome.Status);
        Assert.Equal(
            $"---\ntitle: Cache\ntype: lesson\nverified: {Today}\n---\n\nWarm in batches.\n\n## Sources\n- raw:box/omp/2026-11/s0\n- raw:box/omp/2026-12/s1\n",
            File("pages/cache.md"));
        Assert.Empty(_asked);
    }

    [Fact]
    public async Task Gate_writes_with_one_decision_call_when_none_is_likely()
    {
        await NewPage("old-page", "Session cache choice", "Use Valkey for the session cache.", force: true);
        _answer = _ => new Dictionary<string, double> { ["o1"] = 0.12, ["none"] = 0.88 };

        var outcome = await NewPage("new-page", "Backup schedule", "Snapshot the session cache nightly.");

        Assert.Equal(WriteStatus.Written, outcome.Status);
        var options = Assert.Single(_asked);
        Assert.Equal(["o1", "none"], options.Keys);
        Assert.True(Exists("pages/new-page.md"));
    }

    [Fact]
    public async Task Gate_blocks_a_likely_duplicate_and_force_writes_it()
    {
        await NewPage("old-page", "Session cache choice", "Use Valkey for the session cache.", force: true);
        var before = File("pages/old-page.md");
        var commits = Commits();
        _answer = _ => new Dictionary<string, double> { ["o1"] = 0.85, ["none"] = 0.15 };

        var blocked = await NewPage("new-page", "Cache choice", "Valkey for the session cache.");

        Assert.Equal(WriteStatus.Blocked, blocked.Status);
        var similar = Assert.Single(blocked.Similar);
        Assert.Equal("page old-page", similar.Label);
        Assert.Contains("Session cache choice", similar.Text, StringComparison.Ordinal);
        Assert.Contains("Use Valkey", similar.Text, StringComparison.Ordinal);
        Assert.Equal(0.85, similar.Probability);
        Assert.Contains("--force", blocked.Message, StringComparison.Ordinal);
        Assert.False(Exists("pages/new-page.md"));
        Assert.Equal(before, File("pages/old-page.md"));
        Assert.Equal(commits, Commits());

        var forced = await NewPage("new-page", "Cache choice", "Valkey for the session cache.", force: true);

        Assert.Equal(WriteStatus.Written, forced.Status);
        Assert.Single(_asked);
    }

    [Fact]
    public async Task Gate_leaves_deprecated_pages_out_of_the_options()
    {
        Seed("pages/old-page.md", "---\ntitle: Redis cache\ntype: decision\ndeprecated: true\n---\nUse Redis for the session cache.\n");
        _index.SyncAll();

        var outcome = await NewPage("new-page", "Valkey cache", "Use Valkey for the session cache.");

        Assert.Equal(WriteStatus.Written, outcome.Status);
        Assert.Empty(_asked);
    }

    [Fact]
    public async Task Rules_for_two_machines_do_not_check_each_other_but_untagged_ones_do()
    {
        Seed("persona.md", "## Defaults\n- {workstation} Use pwsh 7 for scripts.\n");

        var other = await Writes.AddRuleAsync(Rule("Defaults", "{server-box} Use bash for scripts."), confirmed: true, force: false, confirmNoSecret: false, CancellationToken.None);
        Assert.Equal(WriteStatus.Written, other.Status);
        Assert.Empty(_asked);

        var client = await Writes.AddRuleAsync(Rule("Defaults", "{workstation,claude} Use pwsh for scripts."), confirmed: true, force: false, confirmNoSecret: false, CancellationToken.None);
        Assert.Equal(WriteStatus.Written, client.Status);
        Assert.Equal(["o1", "none"], Assert.Single(_asked).Keys);
        Assert.Contains("{workstation} Use pwsh 7", _asked[0]["o1"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Decision_model_down_aborts_the_write()
    {
        await NewPage("old-page", "Session cache choice", "Use Valkey for the session cache.", force: true);
        Seed("persona.md", "## Defaults\n- Use pwsh 7 for scripts.\n");
        var commits = Commits();
        _answer = _ => null;

        var page = await NewPage("new-page", "Cache", "Valkey for the session cache.");
        var rule = await Writes.AddRuleAsync(Rule("Defaults", "Use pwsh for scripts."), confirmed: false, force: false, confirmNoSecret: false, CancellationToken.None);

        Assert.Equal(WriteStatus.DecisionDown, page.Status);
        Assert.Equal(WriteStatus.DecisionDown, rule.Status);
        Assert.False(Exists("pages/new-page.md"));
        Assert.False(Exists("candidates.md"));
        Assert.Equal(commits, Commits());
        Assert.Equal("", Status());
    }

    [Fact]
    public async Task Embedding_model_down_still_gates_with_full_text_candidates()
    {
        await NewPage("old-page", "Session cache choice", "Use Valkey for the session cache.", force: true);
        Seed("persona.md", "## Defaults\n- Use pwsh 7 for scripts.\n- Keep commits small.\n");
        _embedDown = true;
        _answer = _ => new Dictionary<string, double> { ["o1"] = 0.9, ["none"] = 0.1 };

        var page = await NewPage("new-page", "Cache", "Valkey for the session cache.");
        var rule = await Writes.AddRuleAsync(Rule("Defaults", "Use pwsh for scripts."), confirmed: false, force: false, confirmNoSecret: false, CancellationToken.None);

        Assert.Equal(WriteStatus.Blocked, page.Status);
        Assert.Equal("page old-page", page.Similar[0].Label);
        Assert.Equal(WriteStatus.Blocked, rule.Status);
        Assert.Equal("Defaults rule", rule.Similar[0].Label);
        Assert.Contains("pwsh 7", rule.Similar[0].Text, StringComparison.Ordinal);
        Assert.Equal(2, _asked.Count);
    }

    [Fact]
    public async Task Workstream_log_keeps_the_latest_ten_lines_and_every_commit()
    {
        for (var n = 1; n <= 12; n++)
            Assert.Equal(WriteStatus.Written, (await Writes.LogWorkstreamAsync("my-app", $"step {n}", false, CancellationToken.None)).Status);

        var log = WorkstreamText.Parse(File("workstreams/my-app.md")).Section("Log")!.Body.Split('\n');
        Assert.Equal(Enumerable.Range(3, 10).Select(n => $"- {Today} (workstation): step {n}"), log);
        Assert.Equal(12, Commits());

        await Writes.SetWorkstreamStatusAsync("my-app", "done", null, CancellationToken.None);

        Assert.Equal("done", WorkstreamText.Parse(File("workstreams/my-app.md")).Status);
        Assert.Equal(log, WorkstreamText.Parse(File("workstreams/my-app.md")).Section("Log")!.Body.Split('\n'));
        Assert.Equal("ws: status my-app done", TestHome.Git(Memory, "log", "-1", "--format=%s").Trim());
    }

    [Fact]
    public async Task New_workstream_starts_from_the_template()
    {
        await Writes.SetWorkstreamAsync("my-app", "State", "Migrating the cache to Valkey.", null, false, CancellationToken.None);

        var workstream = WorkstreamText.Parse(File("workstreams/my-app.md"));
        Assert.Empty(workstream.Problems);
        Assert.Equal("active", workstream.Status);
        Assert.Equal("Migrating the cache to Valkey.", workstream.Section("State")!.Body);
        Assert.Equal(["Background", "Conventions", "State", "Log"], workstream.Sections.Select(section => section.Name));
    }

    [Fact]
    public async Task Rules_go_to_candidates_until_approved_or_rejected()
    {
        Seed("persona.md", "## Must\n- Never push to main without asking.\n");

        var added = await Writes.AddRuleAsync(Rule("defaults", "Prefer small commits."), confirmed: false, force: false, confirmNoSecret: false, CancellationToken.None);
        await Writes.AddRuleAsync(Rule("Must", "Ask before deleting a branch."), confirmed: false, force: false, confirmNoSecret: false, CancellationToken.None);

        Assert.Equal(WriteStatus.Written, added.Status);
        Assert.Equal("## Must\n- Never push to main without asking.\n", File("persona.md"));
        var candidates = Writes.Candidates()!.Items;
        Assert.Equal([1, 2], candidates.Select(candidate => candidate.Number));
        Assert.Equal(("Defaults", "Prefer small commits."), (candidates[0].Section, candidates[0].Text));

        Assert.Equal(WriteStatus.Written, (await Writes.ApproveAsync([1], CancellationToken.None)).Status);
        Assert.Equal(["Prefer small commits."], PersonaText.Parse(File("persona.md")).Section("Defaults")!.Rules.Select(rule => rule.Text));
        Assert.Equal(["Ask before deleting a branch."], Writes.Candidates()!.Items.Select(candidate => candidate.Text));
        Assert.Equal(["candidates.md", "persona.md"], TestHome.Git(Memory, "show", "--name-only", "--format=", "HEAD").Trim().Split('\n'));

        Assert.Equal(WriteStatus.Written, (await Writes.RejectAsync([1], CancellationToken.None)).Status);
        Assert.Empty(Writes.Candidates()!.Items);
        Assert.DoesNotContain("Ask before deleting", File("persona.md"), StringComparison.Ordinal);
        Assert.Equal(WriteStatus.Refused, (await Writes.ApproveAsync([1], CancellationToken.None)).Status);
    }

    [Fact]
    public async Task A_review_of_a_candidate_that_moved_is_refused_and_changes_nothing()
    {
        Seed("persona.md", "## Must\n- Never push to main without asking.\n");
        Seed("candidates.md", "- [defaults] Prefer small commits.\n- [must] Ask before deleting a branch.\n");
        // Read while both were waiting; then the first was dealt with elsewhere, so number 2 is gone and 1 is the other rule.
        TestHome.Git(Memory, "rm", "-q", "candidates.md");
        Seed("candidates.md", "- [must] Ask before deleting a branch.\n");
        var persona = File("persona.md");
        var candidates = File("candidates.md");

        var approved = await Writes.ApproveAsync([1], CancellationToken.None, expected: ["Prefer small commits."]);
        var rejected = await Writes.RejectAsync([1], CancellationToken.None, expected: ["Prefer small commits."]);

        Assert.Equal(WriteStatus.Refused, approved.Status);
        Assert.Equal(WriteStatus.Refused, rejected.Status);
        Assert.Equal(persona, File("persona.md"));
        Assert.Equal(candidates, File("candidates.md"));
        Assert.Equal(WriteStatus.Written, (await Writes.ApproveAsync([1], CancellationToken.None, expected: ["Ask before deleting a branch."])).Status);
        Assert.Contains("Ask before deleting a branch.", File("persona.md"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Confirmed_rule_in_a_new_domain_needs_a_trigger()
    {
        Seed("persona.md", "## Must\n- Never push to main without asking.\n");

        var refused = await Writes.AddRuleAsync(Rule("Must", "Use 1.1.1.1 for DNS.", domain: "network"), confirmed: true, force: false, confirmNoSecret: false, CancellationToken.None);
        var added = await Writes.AddRuleAsync(Rule("Must", "Use 1.1.1.1 for DNS.", domain: "network", trigger: "DNS or proxy work"), confirmed: true, force: false, confirmNoSecret: false, CancellationToken.None);

        Assert.Equal(WriteStatus.Refused, refused.Status);
        Assert.Equal(WriteStatus.Written, added.Status);
        var domain = PersonaText.Parse(File("persona.md")).Domain("network")!;
        Assert.Equal("DNS or proxy work", domain.Trigger);
        Assert.Equal(["Use 1.1.1.1 for DNS."], domain.Sections.Single().Rules.Select(rule => rule.Text));
    }

    [Fact]
    public async Task Broken_persona_is_refused_rather_than_rewritten()
    {
        Seed("persona.md", "## Preferences\n- old v1 heading\n");

        var outcome = await Writes.AddRuleAsync(Rule("Must", "Ask first."), confirmed: true, force: true, confirmNoSecret: false, CancellationToken.None);

        Assert.Equal(WriteStatus.Refused, outcome.Status);
        Assert.Contains("persona.md", outcome.Message, StringComparison.Ordinal);
        Assert.Equal("## Preferences\n- old v1 heading\n", File("persona.md"));
    }

    [Fact]
    public async Task Supersede_needs_the_old_page_and_changes_both_in_one_commit()
    {
        var missing = await Writes.SupersedePageAsync(new PageInput("new-dec", "Valkey", "decision", "Use Valkey."), "missing-slug", CancellationToken.None);
        Assert.Equal(WriteStatus.Refused, missing.Status);
        Assert.False(Exists("pages/new-dec.md"));

        Seed("pages/old-slug.md", "---\ntitle: Redis\ntype: decision\nverified: 2026-01-01\n---\nUse Redis.\n");
        var commits = Commits();

        var outcome = await Writes.SupersedePageAsync(new PageInput("new-dec", "Valkey", "decision", "Use Valkey."), "old-slug", CancellationToken.None);

        Assert.Equal(WriteStatus.Written, outcome.Status);
        Assert.Equal(commits + 1, Commits());
        Assert.Equal(["pages/new-dec.md", "pages/old-slug.md"], TestHome.Git(Memory, "show", "--name-only", "--format=", "HEAD").Trim().Split('\n'));
        Assert.Equal(["old-slug"], PageText.Parse(File("pages/new-dec.md")).Supersedes);
        var old = PageText.Parse(File("pages/old-slug.md"));
        Assert.True(old.Deprecated);
        Assert.Contains("Use Redis.", File("pages/old-slug.md"), StringComparison.Ordinal);
        Assert.Empty(_index.Search(Layers.Page, "Redis", null, new SearchFilter(ActiveOnly: true)));
    }

    [Fact]
    public async Task Persona_that_is_not_utf8_is_refused_rather_than_overwritten()
    {
        var path = Path.Combine(Memory, "persona.md");
        byte[] gbk = [0x23, 0x23, 0x20, 0x4D, 0x75, 0x73, 0x74, 0x0A, 0x2D, 0x20, 0xC4, 0xE3, 0xBA, 0xC3, 0x0A];
        System.IO.File.WriteAllBytes(path, gbk);

        var outcome = await Writes.AddRuleAsync(Rule("Must", "Ask first."), confirmed: true, force: true, confirmNoSecret: false, CancellationToken.None);

        Assert.Equal(WriteStatus.Refused, outcome.Status);
        Assert.Equal(gbk, System.IO.File.ReadAllBytes(path));
    }

    [Fact]
    public async Task Write_that_changes_nothing_succeeds_without_a_commit()
    {
        await Writes.LogWorkstreamAsync("my-app", "step 1", false, CancellationToken.None);
        var commits = Commits();

        var outcome = await Writes.SetWorkstreamStatusAsync("my-app", "active", null, CancellationToken.None);

        Assert.Equal(WriteStatus.Written, outcome.Status);
        Assert.Equal(commits, Commits());
    }

    [Fact]
    public async Task Failed_commit_keeps_the_file_saved_and_says_so()
    {
        System.IO.File.WriteAllText(Path.Combine(Memory, ".git", "index.lock"), "");

        var outcome = await NewPage("valkey", "Valkey", "Use Valkey.", force: true);

        Assert.Equal(WriteStatus.Written, outcome.Status);
        Assert.Contains("Not committed", outcome.Message, StringComparison.Ordinal);
        Assert.True(Exists("pages/valkey.md"));
        Assert.Single(_index.Search(Layers.Page, "Valkey", null, new SearchFilter()));
    }

    [Fact]
    public async Task Superseding_back_reactivates_the_page_without_a_cycle()
    {
        Seed("pages/aaa.md", "---\ntitle: Redis\ntype: decision\n---\nUse Redis.\n");
        await Writes.SupersedePageAsync(new PageInput("bbb", "Valkey", "decision", "Use Valkey."), "aaa", CancellationToken.None);

        var outcome = await Writes.SupersedePageAsync(new PageInput("aaa"), "bbb", CancellationToken.None);

        Assert.Equal(WriteStatus.Written, outcome.Status);
        var aaa = PageText.Parse(File("pages/aaa.md"));
        var bbb = PageText.Parse(File("pages/bbb.md"));
        Assert.False(aaa.Deprecated);
        Assert.Equal(["bbb"], aaa.Supersedes);
        Assert.True(bbb.Deprecated);
        Assert.Empty(bbb.Supersedes);
    }

    [Fact]
    public async Task Secrets_in_a_trigger_or_section_name_are_refused()
    {
        Seed("persona.md", "## Must\n- Never push to main without asking.\n");

        var trigger = await Writes.AddRuleAsync(Rule("Must", "x", domain: "db", trigger: Secret), confirmed: true, force: true, confirmNoSecret: false, CancellationToken.None);
        var section = await Writes.SetWorkstreamAsync("my-app", Secret, "text", null, false, CancellationToken.None);
        var blank = await Writes.SetWorkstreamAsync("my-app", " ", "text", null, false, CancellationToken.None);

        Assert.All<WriteResult>([trigger, section, blank], result => Assert.Equal(WriteStatus.Refused, result.Status));
        Assert.DoesNotContain(Secret, File("persona.md"), StringComparison.Ordinal);
        Assert.False(Exists("workstreams/my-app.md"));
    }

    [Fact]
    public async Task Rule_is_not_inserted_into_a_fenced_block()
    {
        Seed("persona.md", "## Must\n- Ask first.\n\n## About me\n```md\n## Not a heading\n```\n");

        await Writes.AddRuleAsync(Rule("About me", "Works across two machines."), confirmed: true, force: true, confirmNoSecret: false, CancellationToken.None);

        Assert.Equal("## Must\n- Ask first.\n\n## About me\n```md\n## Not a heading\n```\n- Works across two machines.\n", File("persona.md"));
    }
}
