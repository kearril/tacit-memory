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

    [Fact]
    public async Task Secrets_are_refused_everywhere_even_with_force_and_pass_with_confirm_no_secret()
    {
        var commits = Commits();

        var page = await NewPage("deploy-key", "Deploy key", "The key is " + Secret, force: true);
        var pem = await NewPage("tls", "TLS", PemKey, force: true);
        var wsNew = await Writes.NewWorkstreamAsync(new WorkstreamInput("my-app", Summary: "token " + Secret), CancellationToken.None);

        Assert.All<WriteResult>([page, pem, wsNew], outcome => Assert.Equal(WriteStatus.Refused, outcome.Status));
        Assert.Contains("--confirm-no-secret", page.Message, StringComparison.Ordinal);
        Assert.False(Exists("pages/deploy-key.md"));
        Assert.False(Exists("pages/tls.md"));
        Assert.False(Exists("workstreams/my-app.md"));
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
    public async Task Workstream_new_and_update_modify_fields_in_single_commits()
    {
        var created = await Writes.NewWorkstreamAsync(
            new WorkstreamInput("my-app", Summary: "Cache migration", Background: "Moving off Redis.", Conventions: "- Keep idempotent.", State: "Migrating."),
            CancellationToken.None);
        Assert.Equal(WriteStatus.Written, created.Status);
        Assert.Equal("ws: new my-app", TestHome.Git(Memory, "log", "-1", "--format=%s").Trim());

        var initial = WorkstreamText.Parse(File("workstreams/my-app.md"));
        Assert.Empty(initial.Problems);
        Assert.Equal(("active", "Cache migration"), (initial.Status, initial.Summary));
        Assert.Equal(["Background", "Conventions", "State", "Log"], initial.Sections.Select(section => section.Name));
        Assert.Equal("Moving off Redis.", initial.Section("Background")!.Body);
        Assert.Equal("- Keep idempotent.", initial.Section("Conventions")!.Body);
        Assert.Equal("Migrating.", initial.Section("State")!.Body);

        var commitsBefore = Commits();
        var updated = await Writes.UpdateWorkstreamAsync(
            new WorkstreamInput("my-app", Status: "paused", Summary: "Waiting on infra", Background: "New bg.", Conventions: "- Rule 2.", State: "Paused.", Log: "Handed off"),
            CancellationToken.None);
        Assert.Equal(WriteStatus.Written, updated.Status);
        Assert.Equal(commitsBefore + 1, Commits());
        Assert.Equal("ws: update my-app", TestHome.Git(Memory, "log", "-1", "--format=%s").Trim());

        var workstream = WorkstreamText.Parse(File("workstreams/my-app.md"));
        Assert.Equal(("paused", "Waiting on infra"), (workstream.Status, workstream.Summary));
        Assert.Equal("New bg.", workstream.Section("Background")!.Body);
        Assert.Equal("- Rule 2.", workstream.Section("Conventions")!.Body);
        Assert.Equal("Paused.", workstream.Section("State")!.Body);
        Assert.Equal($"- {Today} (workstation): Handed off", workstream.Section("Log")!.Body);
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
    public async Task Decision_model_down_aborts_the_write()
    {
        await NewPage("old-page", "Session cache choice", "Use Valkey for the session cache.", force: true);
        var commits = Commits();
        _answer = _ => null;

        var page = await NewPage("new-page", "Cache", "Valkey for the session cache.");

        Assert.Equal(WriteStatus.DecisionDown, page.Status);
        Assert.False(Exists("pages/new-page.md"));
        Assert.Equal(commits, Commits());
        Assert.Equal("", Status());
    }

    [Fact]
    public async Task Embedding_model_down_still_gates_with_full_text_candidates()
    {
        await NewPage("old-page", "Session cache choice", "Use Valkey for the session cache.", force: true);
        _embedDown = true;
        _answer = _ => new Dictionary<string, double> { ["o1"] = 0.9, ["none"] = 0.1 };

        var page = await NewPage("new-page", "Cache", "Valkey for the session cache.");

        Assert.Equal(WriteStatus.Blocked, page.Status);
        Assert.Equal("page old-page", page.Similar[0].Label);
        Assert.Single(_asked);
    }

    [Fact]
    public async Task Workstream_log_keeps_the_latest_four_lines_and_every_commit()
    {
        Assert.Equal(WriteStatus.Written, (await Writes.NewWorkstreamAsync(new WorkstreamInput("my-app", Summary: "App work"), CancellationToken.None)).Status);
        for (var n = 1; n <= 6; n++)
            Assert.Equal(WriteStatus.Written, (await Writes.UpdateWorkstreamAsync(new WorkstreamInput("my-app", Log: $"step {n}"), CancellationToken.None)).Status);

        var log = WorkstreamText.Parse(File("workstreams/my-app.md")).Section("Log")!.Body.Split('\n');
        Assert.Equal(Enumerable.Range(3, 4).Select(n => $"- {Today} (workstation): step {n}"), log);
        Assert.Equal(7, Commits());

        await Writes.UpdateWorkstreamAsync(new WorkstreamInput("my-app", Status: "done"), CancellationToken.None);

        Assert.Equal("done", WorkstreamText.Parse(File("workstreams/my-app.md")).Status);
        Assert.Equal(log, WorkstreamText.Parse(File("workstreams/my-app.md")).Section("Log")!.Body.Split('\n'));
        Assert.Equal("ws: update my-app", TestHome.Git(Memory, "log", "-1", "--format=%s").Trim());
    }

    [Fact]
    public async Task Workstream_new_and_update_enforce_existence_and_input_rules()
    {
        Assert.Equal(WriteStatus.Refused, (await Writes.NewWorkstreamAsync(new WorkstreamInput("my-app", Summary: " "), CancellationToken.None)).Status);
        Assert.Equal(WriteStatus.Refused, (await Writes.NewWorkstreamAsync(new WorkstreamInput("my-app", Summary: "line1\nline2"), CancellationToken.None)).Status);
        Assert.Equal(WriteStatus.Refused, (await Writes.UpdateWorkstreamAsync(new WorkstreamInput("ghost", Log: "hi"), CancellationToken.None)).Status);
        Assert.False(Exists("workstreams/ghost.md"));

        Assert.Equal(WriteStatus.Written, (await Writes.NewWorkstreamAsync(new WorkstreamInput("my-app", Summary: "Initial"), CancellationToken.None)).Status);
        Assert.Equal(WriteStatus.Refused, (await Writes.NewWorkstreamAsync(new WorkstreamInput("my-app", Summary: "Duplicate"), CancellationToken.None)).Status);
        Assert.Equal(WriteStatus.Refused, (await Writes.UpdateWorkstreamAsync(new WorkstreamInput("my-app"), CancellationToken.None)).Status);
        Assert.Equal(WriteStatus.Refused, (await Writes.UpdateWorkstreamAsync(new WorkstreamInput("my-app", Status: "bogus"), CancellationToken.None)).Status);
        Assert.Equal(WriteStatus.Refused, (await Writes.UpdateWorkstreamAsync(new WorkstreamInput("my-app", Summary: "a\nb"), CancellationToken.None)).Status);
        Assert.Equal(WriteStatus.Refused, (await Writes.UpdateWorkstreamAsync(new WorkstreamInput("my-app", Summary: "   "), CancellationToken.None)).Status);
        Assert.Equal(WriteStatus.Refused, (await Writes.UpdateWorkstreamAsync(new WorkstreamInput("my-app", Log: "   "), CancellationToken.None)).Status);

        var secret = await Writes.UpdateWorkstreamAsync(new WorkstreamInput("my-app", State: "token " + Secret), CancellationToken.None);
        Assert.Equal(WriteStatus.Refused, secret.Status);
        var confirmed = await Writes.UpdateWorkstreamAsync(new WorkstreamInput("my-app", State: "token " + Secret, ConfirmNoSecret: true), CancellationToken.None);
        Assert.Equal(WriteStatus.Written, confirmed.Status);
    }

    [Fact]
    public async Task Workstream_blank_section_clears_idempotently_without_extra_blank_lines()
    {
        await Writes.NewWorkstreamAsync(new WorkstreamInput("my-app", Summary: "Demo", Background: "", State: "Running."), CancellationToken.None);
        Assert.DoesNotContain("## Background\n\n\n## Conventions", File("workstreams/my-app.md"), StringComparison.Ordinal);

        await Writes.UpdateWorkstreamAsync(new WorkstreamInput("my-app", State: ""), CancellationToken.None);
        var afterFirstClear = File("workstreams/my-app.md");
        Assert.DoesNotContain("## State\n\n\n## Log", afterFirstClear, StringComparison.Ordinal);
        var commits = Commits();

        var secondClear = await Writes.UpdateWorkstreamAsync(new WorkstreamInput("my-app", State: "   "), CancellationToken.None);
        Assert.Equal(WriteStatus.Written, secondClear.Status);
        Assert.Equal(afterFirstClear, File("workstreams/my-app.md"));
        Assert.Equal(commits, Commits());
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
    public async Task Write_that_changes_nothing_succeeds_without_a_commit()
    {
        await Writes.NewWorkstreamAsync(new WorkstreamInput("my-app", Summary: "App"), CancellationToken.None);
        var commits = Commits();

        var outcome = await Writes.UpdateWorkstreamAsync(new WorkstreamInput("my-app", Status: "active"), CancellationToken.None);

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
    public async Task Replay_handles_legacy_workstream_operations()
    {
        var set = await Writes.ReplayAsync(new WriteOp(WriteOp.WorkstreamSet, Name: "legacy", Section: "State", Content: "Migrating.", Summary: "Legacy ws", Id: "leg-1"), CancellationToken.None);
        var log = await Writes.ReplayAsync(new WriteOp(WriteOp.WorkstreamLog, Name: "legacy", Content: "done 1", Id: "leg-2", Date: new DateOnly(2026, 11, 1)), CancellationToken.None);
        var status = await Writes.ReplayAsync(new WriteOp(WriteOp.WorkstreamStatus, Name: "legacy", Status: "paused", Summary: "Paused legacy", Id: "leg-3"), CancellationToken.None);

        Assert.All([set, log, status], entry =>
        {
            Assert.Equal(WriteStatus.Written, entry.Result.Status);
            Assert.NotNull(entry.Commit);
        });
        var parsed = WorkstreamText.Parse(File("workstreams/legacy.md"));
        Assert.Equal(("paused", "Paused legacy"), (parsed.Status, parsed.Summary));
        Assert.Equal("Migrating.", parsed.Section("State")!.Body);
        Assert.Equal("- 2026-11-01 (workstation): done 1", parsed.Section("Log")!.Body);
    }

    [Theory]
    [InlineData(WriteOp.RuleAdd)]
    [InlineData(WriteOp.ReviewApprove)]
    [InlineData(WriteOp.ReviewReject)]
    public async Task Replay_skips_retired_persona_and_review_operations(string kind)
    {
        var commits = Commits();

        var (result, commit) = await Writes.ReplayAsync(new WriteOp(kind, Id: "legacy-" + kind), CancellationToken.None);

        Assert.Equal(WriteStatus.Written, result.Status);
        Assert.Null(commit);
        Assert.Equal(commits, Commits());
    }
}
