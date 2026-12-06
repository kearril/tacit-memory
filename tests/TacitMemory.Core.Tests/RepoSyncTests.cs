using Microsoft.Extensions.Logging.Abstractions;
using TacitMemory.Core.Search;
using TacitMemory.Core.Sync;
using TacitMemory.Core.Writing;

namespace TacitMemory.Core.Tests;

public sealed class RepoSyncTests : IDisposable
{
    private readonly TestHome _home = new();
    private readonly List<IDisposable> _owned = [];

    public RepoSyncTests()
    {
        Directory.CreateDirectory(Remote);
        TestHome.Git(Remote, "init", "-q", "--bare", "-b", "main");
        var seed = _home.PathFor("seed");
        Directory.CreateDirectory(seed);
        TestHome.Git(seed, "init", "-q", "-b", "main");
        File.WriteAllText(Path.Combine(seed, ".gitattributes"), "* text=auto eol=lf\n/candidates.md merge=union\n");
        TestHome.Git(seed, "add", ".");
        TestHome.Git(seed, "-c", "user.name=t", "-c", "user.email=t@example.com", "commit", "-q", "-m", "init");
        TestHome.Git(seed, "remote", "add", "origin", Remote);
        TestHome.Git(seed, "push", "-q", "origin", "main");
    }

    public void Dispose()
    {
        foreach (var owned in _owned)
            owned.Dispose();
        _home.Dispose();
    }

    private string Remote => _home.PathFor("remote.git");

    private sealed class Machine(string name, string memory, MemoryWrites writes, RepoSync sync, WriteJournal journal)
    {
        public string Name => name;
        public string Memory => memory;
        public MemoryWrites Writes => writes;
        public RepoSync Sync => sync;
        public WriteJournal Journal => journal;

        public Task<RepoStatus> SyncAsync(bool manual = false) =>
            writes.ExclusiveAsync(() => sync.SyncAsync(manual, CancellationToken.None), CancellationToken.None);

        public string Read(string relative) => File.ReadAllText(Path.Combine(memory, relative));
    }

    private Machine Clone(string name)
    {
        var memory = _home.PathFor(name + "/memory");
        TestHome.Git(_home.PathFor("."), "clone", "-q", Remote, memory);
        var index = new SearchIndex(_home.PathFor(name + "/cache/index.db"), memory, _home.PathFor(name + "/raw"), "stub");
        _owned.Add(index);
        var journal = new WriteJournal(_home.PathFor(name + "/state/journal-memory.json"));
        MemoryWrites? writes = null;
        var sync = new RepoSync("memory", memory, _home.PathFor(name + "/state"), NullLogger.Instance, journal, (op, ct) => writes!.ReplayAsync(op, ct));
        var gatekeeper = new Gatekeeper(index, (_, _) => Task.FromResult<float[][]?>(null), (_, _, _, _) => Task.FromResult<IReadOnlyDictionary<string, double>?>(null));
        writes = new MemoryWrites(memory, name, _home.Clock, index, gatekeeper,
            new WriteHooks(async ct => await sync.PullAsync(ct), (op, commit) => journal.Add(commit, op)));
        return new Machine(name, memory, writes, sync, journal);
    }

    private static string[] LogLines(Machine machine) =>
        Documents.WorkstreamText.Parse(machine.Read("workstreams/same-ws.md")).Section("Log")!.Body.Split('\n');

    [Fact]
    public async Task Writes_on_two_machines_meet_through_the_remote()
    {
        var a = Clone("box-a");
        var b = Clone("box-b");

        await a.Writes.LogWorkstreamAsync("app-a", "started", false, CancellationToken.None);
        await b.Writes.LogWorkstreamAsync("app-b", "started", false, CancellationToken.None);
        Assert.Equal(RepoState.Synced, (await a.SyncAsync()).State);
        var synced = await b.SyncAsync();
        await a.SyncAsync();

        Assert.Equal((RepoState.Synced, 0), (synced.State, synced.Ahead));
        Assert.True(File.Exists(Path.Combine(a.Memory, "workstreams/app-b.md")));
        Assert.True(File.Exists(Path.Combine(b.Memory, "workstreams/app-a.md")));
        Assert.Empty(b.Journal.Entries);
    }

    [Fact]
    public async Task Conflicting_service_writes_are_replayed_on_top_of_the_remote()
    {
        var a = Clone("box-a");
        var b = Clone("box-b");

        await a.Writes.LogWorkstreamAsync("same-ws", "done on a", false, CancellationToken.None);
        await b.Writes.LogWorkstreamAsync("same-ws", "done on b", false, CancellationToken.None);
        await a.SyncAsync();
        var status = await b.SyncAsync();
        await a.SyncAsync();

        Assert.Equal((RepoState.Synced, 0), (status.State, status.Ahead));
        string[] expected = [$"- 2026-11-02 (box-a): done on a", $"- 2026-11-02 (box-b): done on b"];
        Assert.Equal(expected, LogLines(b));
        Assert.Equal(expected, LogLines(a));
        Assert.Empty(b.Journal.Entries);
    }

    [Fact]
    public async Task Write_pulls_first_so_most_writes_never_conflict()
    {
        var a = Clone("box-a");
        var b = Clone("box-b");
        await a.Writes.LogWorkstreamAsync("same-ws", "done on a", false, CancellationToken.None);
        await a.SyncAsync();

        await b.Writes.LogWorkstreamAsync("same-ws", "done on b", false, CancellationToken.None);

        Assert.Equal(2, LogLines(b).Length);
        Assert.Single(b.Journal.Entries);
    }

    [Fact]
    public async Task Conflicting_hand_edits_pause_until_resolved_with_git()
    {
        var a = Clone("box-a");
        var b = Clone("box-b");
        Directory.CreateDirectory(Path.Combine(a.Memory, "pages"));
        Directory.CreateDirectory(Path.Combine(b.Memory, "pages"));
        File.WriteAllText(Path.Combine(a.Memory, "pages/same.md"), "edited on a\n");
        File.WriteAllText(Path.Combine(b.Memory, "pages/same.md"), "edited on b\n");

        await a.SyncAsync();
        var paused = await b.SyncAsync();

        Assert.Equal(RepoState.Paused, paused.State);
        Assert.Contains(b.Memory, paused.Message, StringComparison.Ordinal);
        Assert.Equal("manual: pages/same.md", TestHome.Git(b.Memory, "log", "-1", "--format=%s").Trim());
        Assert.Equal(RepoState.Paused, (await b.SyncAsync()).State);

        // The user resolves it with git, keeping both lines.
        TestHome.Git(b.Memory, "fetch", "-q", "origin");
        TestHome.Git(b.Memory, "merge", "-q", "-X", "ours", "-m", "merge", "origin/main");
        File.WriteAllText(Path.Combine(b.Memory, "pages/same.md"), "edited on a\nedited on b\n");
        TestHome.Git(b.Memory, "commit", "-q", "-am", "keep both");

        var resumed = await b.SyncAsync(manual: true);

        Assert.Equal((RepoState.Synced, 0), (resumed.State, resumed.Ahead));
    }

    [Fact]
    public async Task Unreachable_remote_keeps_writes_local_until_it_is_back()
    {
        var a = Clone("box-a");
        TestHome.Git(a.Memory, "remote", "set-url", "origin", _home.PathFor("missing.git"));

        var written = await a.Writes.LogWorkstreamAsync("my-app", "offline work", false, CancellationToken.None);
        var offline = await a.SyncAsync();

        Assert.Equal(WriteStatus.Written, written.Status);
        Assert.Equal((RepoState.Offline, 1), (offline.State, offline.Ahead));

        TestHome.Git(a.Memory, "remote", "set-url", "origin", Remote);
        Assert.Equal((RepoState.Synced, 0), ((await a.SyncAsync()).State, a.Sync.Status.Ahead));
    }
}
