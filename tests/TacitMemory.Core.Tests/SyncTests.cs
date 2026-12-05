using System.Diagnostics;
using System.Globalization;

namespace TacitMemory.Core.Tests;

public sealed class SyncTests : IDisposable
{
    private const string Persona = "## Red lines\n\n## Working rules\n\n## Preferences\n- 回答先给结论\n\n## Profile\n";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "tacit-tests", Guid.NewGuid().ToString("N"));
    private readonly TestHome _a = new();
    private readonly TestHome _b = new();
    private readonly List<MemoryService> _services = [];

    public SyncTests()
    {
        Directory.CreateDirectory(_root);
        TestHome.Git(_root, "init", "--bare", "--quiet", "remote.git");
    }

    public void Dispose()
    {
        foreach (var service in _services)
            service.Dispose();
        _a.Dispose();
        _b.Dispose();
        try
        {
            foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private string Remote => Path.Combine(_root, "remote.git");
    private static string SyncConfig(string remote, int? pullMinutes = null) =>
        $"sync:\n  remote: '{remote}'\n" + (pullMinutes is { } minutes ? $"  pullMinutes: {minutes}\n" : "");

    private MemoryService Open(TestHome home, string? remote = null, int? pullMinutes = null)
    {
        home.InitReady(SyncConfig(remote ?? Remote, pullMinutes));
        return Start(home);
    }

    private MemoryService Start(TestHome home)
    {
        var service = home.Tacit().OpenService(_ => { }, NullLoggerFactory.Instance);
        _services.Add(service);
        return service;
    }

    private static string Activities(TestHome home) => File.ReadAllText(Path.Combine(home.DefaultMemory, "recent", "2026-11.md"));
    private static WriteRecentRequest Activity(string text) => new() { Text = text };
    private static string Head(string repo, string reference = "HEAD") => TestHome.Git(repo, "rev-parse", reference).Trim();
    private static string Branch(TestHome home) => TestHome.Git(home.DefaultMemory, "symbolic-ref", "--short", "HEAD").Trim();
    private static Task<StatusReport> Status(MemoryService service) => service.Reports.StatusAsync(new Uri("http://127.0.0.1:18888/mcp"));
    private void Disconnect() => Directory.Move(Remote, Remote + ".away");
    private void Reconnect() => Directory.Move(Remote + ".away", Remote);

    private static void CommitByHand(TestHome home, string file, string text)
    {
        File.WriteAllText(Path.Combine(home.DefaultMemory, file), text.ReplaceLineEndings("\n"));
        TestHome.Git(home.DefaultMemory, "add", file);
        TestHome.Git(home.DefaultMemory, "commit", "--quiet", "-m", $"edit {file} by hand");
    }

    private static int GitExitCode(string directory, params string[] args)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in (string[])["-c", "user.name=tacit", "-c", "user.email=tacit@localhost", .. args])
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode;
    }

    private async Task<(MemoryService A, MemoryService B)> SharedAsync(int? pullMinutes = null)
    {
        var a = Open(_a, pullMinutes: pullMinutes);
        var b = Open(_b, pullMinutes: pullMinutes);
        await a.Maintenance.SyncAsync();
        await b.Maintenance.SyncAsync();
        return (a, b);
    }

    private async Task<(MemoryService A, MemoryService B)> ConflictAsync()
    {
        var (a, b) = await SharedAsync();
        CommitByHand(_a, "persona.md", Persona);
        await a.Maintenance.SyncAsync();
        await b.Maintenance.SyncAsync();
        CommitByHand(_a, "persona.md", Persona.Replace("回答先给结论", "回答先给结论，再给理由"));
        CommitByHand(_b, "persona.md", Persona.Replace("回答先给结论", "回答控制在三段以内"));
        await a.Maintenance.SyncAsync();
        Assert.Equal(SyncOutcome.Conflict, (await b.Maintenance.SyncAsync()).Record!.Outcome);
        return (a, b);
    }

    [Fact]
    public async Task Sync_pushes_initial_history_propagates_writes_and_pulls_before_writes_and_consolidation()
    {
        var a = Open(_a);
        var first = await a.Maintenance.SyncAsync();
        Assert.Equal(SyncOutcome.Synced, first.Record!.Outcome);
        Assert.Equal(Head(_a.DefaultMemory), Head(Remote, Branch(_a)));
        var aStatus = await Status(a);
        Assert.Equal(0, aStatus.Sync!.Unpushed);
        Assert.Equal(SyncOutcome.Synced, aStatus.Sync.Last!.Outcome);

        var b = Open(_b);
        await a.Tools.WriteRecentAsync(Activity("在 A 上把代理分流改成按域名匹配"));
        await a.SettledAsync();
        Assert.Equal(SyncOutcome.Synced, (await b.Maintenance.SyncAsync()).Record!.Outcome);
        Assert.Contains("在 A 上把代理分流改成按域名匹配", Activities(_b));
        Assert.Equal(Head(_a.DefaultMemory), Head(_b.DefaultMemory));

        await a.Tools.WriteRecentAsync(Activity("A 先写的一条"));
        await a.SettledAsync();
        await b.Tools.WriteRecentAsync(Activity("B 后写的一条"));
        await b.SettledAsync();
        var bActs = Activities(_b);
        Assert.True(bActs.IndexOf("A 先写的一条", StringComparison.Ordinal) < bActs.IndexOf("B 后写的一条", StringComparison.Ordinal));
        Assert.Equal(Head(_b.DefaultMemory), Head(Remote, Branch(_b)));
        Assert.Equal("0", TestHome.Git(_b.DefaultMemory, "rev-list", "--count", "--merges", "HEAD").Trim());

        await a.Tools.WriteRecentAsync(Activity("A 写下、B 整理前应已拉到"));
        await a.SettledAsync();
        await b.Tools.ConsolidationReportAsync();
        Assert.Contains("A 写下、B 整理前应已拉到", Activities(_b));
        Assert.Equal(Head(_a.DefaultMemory), Head(_b.DefaultMemory));
    }

    [Fact]
    public async Task Disabled_or_unreachable_remote_keeps_local_writes_working()
    {
        _a.InitReady();
        var disabled = Start(_a);
        var off = await disabled.Maintenance.SyncAsync();
        Assert.False(off.Enabled);
        Assert.Contains("sync.remote", off.Report);
        Assert.Null((await Status(disabled)).Sync!.Remote);
        Assert.False(File.Exists(Path.Combine(_a.TacitHome, "sync.json")));

        var broken = Open(_b, remote: Path.Combine(_root, "missing.git"));
        await broken.Tools.WriteRecentAsync(Activity("远端不可达时也能写入"));
        await broken.SettledAsync();
        var failed = await broken.Maintenance.SyncAsync();
        Assert.Equal(SyncOutcome.Failed, failed.Record!.Outcome);
        Assert.Contains("远端不可达时也能写入", Activities(_b));
        var status = await Status(broken);
        Assert.Equal(SyncOutcome.Failed, status.Sync!.Last!.Outcome);
        Assert.Equal(int.Parse(TestHome.Git(_b.DefaultMemory, "rev-list", "--count", "HEAD").Trim(), CultureInfo.InvariantCulture), status.Sync.Unpushed);
    }

    [Fact]
    public async Task A_remote_with_unrelated_history_is_neither_pulled_nor_pushed_and_pauses_automatic_syncs()
    {
        var a = Open(_a);
        await a.Maintenance.SyncAsync();
        var remoteHead = Head(Remote, Branch(_a));

        _b.InitReady(SyncConfig(Remote));
        TestHome.Git(_b.DefaultMemory, "commit", "--amend", "--quiet", "-m", "init: create memory repo elsewhere");
        var b = Start(_b);

        var result = await b.Maintenance.SyncAsync();
        Assert.Equal(SyncOutcome.Unrelated, result.Record!.Outcome);
        Assert.Contains("tacit sync --use-local", result.Report);
        Assert.Equal(remoteHead, Head(Remote, Branch(_a)));

        var head = Head(_b.DefaultMemory);
        await b.Tools.WriteRecentAsync(Activity("历史不相关时写入照常在本机提交"));
        await b.SettledAsync();
        Assert.NotEqual(head, Head(_b.DefaultMemory));
        Assert.Equal(remoteHead, Head(Remote, Branch(_a)));
        Assert.True((await Status(b)).Sync!.Last!.Paused);
    }

    [Fact]
    public async Task Timed_pull_updates_resident_block_and_offline_commits_push_after_reconnect()
    {
        var (a, b) = await SharedAsync(pullMinutes: 30);
        _b.Bind();

        await a.Tools.WritePersonaAsync(new WritePersonaRequest { Op = "add", Section = "preferences", Text = "代码注释用英文写", Source = "代码注释用英文写" });
        await a.SettledAsync();
        _b.Clock.Elapse(TimeSpan.FromMinutes(30));
        await b.SettledAsync();
        Assert.Contains("代码注释用英文写", File.ReadAllText(Path.Combine(_b.UserHome, ".omp", "agent", "AGENTS.md")));

        Disconnect();
        var written = await a.Tools.WriteRecentAsync(Activity("断网时写下的一条"));
        await a.SettledAsync();
        Assert.False(written.IsError, written.Text);
        Assert.Equal(SyncOutcome.Failed, (await Status(a)).Sync!.Last!.Outcome);
        Assert.Equal(1, (await Status(a)).Sync!.Unpushed);

        Reconnect();
        await a.Maintenance.SyncAsync();
        Assert.Equal(Head(_a.DefaultMemory), Head(Remote, Branch(_a)));
        Assert.Equal(0, (await Status(a)).Sync!.Unpushed);
    }

    [Fact]
    public async Task Concurrent_additions_to_activities_and_candidates_merge_both_sides()
    {
        var (a, b) = await SharedAsync();
        const string candidate = "## Candidates\n### 回答先给结论\nbelongs to: Preferences\n- 2026-11-01 quote「先说结论」\n";
        CommitByHand(_a, "candidates.md", candidate + "\n## Rejection list\n");
        await a.Maintenance.SyncAsync();
        await b.Maintenance.SyncAsync();

        Disconnect();
        await a.Tools.WriteRecentAsync(Activity("A 离线时写的活动"));
        await b.Tools.WriteRecentAsync(Activity("B 离线时写的活动"));
        await a.SettledAsync();
        await b.SettledAsync();
        CommitByHand(_a, "candidates.md", candidate + "- 2026-11-02 quote「A：结论放前面」\n\n## Rejection list\n");
        CommitByHand(_b, "candidates.md", candidate + "- 2026-11-02 quote「B：别绕弯子」\n\n## Rejection list\n");
        Reconnect();

        Assert.Equal(SyncOutcome.Synced, (await a.Maintenance.SyncAsync()).Record!.Outcome);
        Assert.Equal(SyncOutcome.Synced, (await b.Maintenance.SyncAsync()).Record!.Outcome);
        await a.Maintenance.SyncAsync();

        foreach (var home in new[] { _a, _b })
        {
            var acts = Activities(home);
            Assert.Contains("A 离线时写的活动", acts);
            Assert.Contains("B 离线时写的活动", acts);
            Assert.Single(acts.Split('\n'), line => line == "## 2026-11-02");
        }
        var merged = File.ReadAllText(Path.Combine(_b.DefaultMemory, "candidates.md"));
        Assert.Contains("A：结论放前面", merged);
        Assert.Contains("B：别绕弯子", merged);
        Assert.Equal(Head(_a.DefaultMemory), Head(_b.DefaultMemory));
    }

    [Fact]
    public async Task Conflicting_edits_pause_across_restarts_until_manual_rebase_resolution()
    {
        var (a, b) = await ConflictAsync();
        var localHead = Head(_b.DefaultMemory);
        Assert.Contains("回答控制在三段以内", File.ReadAllText(Path.Combine(_b.DefaultMemory, "persona.md")));
        var report = await b.Tools.ConsolidationReportAsync();
        Assert.Contains("### Sync conflicts\n- This machine and the remote both changed persona.md", report);
        Assert.Contains($"pull --rebase tacit {Branch(_b)}", report);

        var remoteHead = Head(Remote, Branch(_b));
        await b.Tools.WriteRecentAsync(Activity("冲突期间照常写入"));
        await b.SettledAsync();
        Assert.Equal(remoteHead, Head(Remote, Branch(_b)));
        b.Dispose();
        b = Start(_b);
        await b.Tools.WriteRecentAsync(Activity("重启后仍然暂停"));
        await b.SettledAsync();
        Assert.Equal(remoteHead, Head(Remote, Branch(_b)));
        Assert.True((await Status(b)).Sync!.Last!.Paused);
        Assert.NotEqual(localHead, Head(_b.DefaultMemory));

        Assert.NotEqual(0, GitExitCode(_b.DefaultMemory, "pull", "--rebase", "tacit", Branch(_b)));
        File.WriteAllText(Path.Combine(_b.DefaultMemory, "persona.md"), Persona.Replace("回答先给结论", "回答先给结论，再给理由\n- 回答控制在三段以内"));
        TestHome.Git(_b.DefaultMemory, "add", "persona.md");
        TestHome.Git(_b.DefaultMemory, "-c", "core.editor=true", "rebase", "--continue");
        var resumed = await b.Maintenance.SyncAsync();

        Assert.Equal(SyncOutcome.Synced, resumed.Record!.Outcome);
        Assert.Equal(Head(_b.DefaultMemory), Head(Remote, Branch(_b)));
        Assert.Contains("### Sync conflicts\nNone.", await b.Tools.ConsolidationReportAsync());
    }

    [Fact]
    public async Task Uncommitted_edits_hold_sync_back_and_autocrlf_manual_pull_keeps_lf()
    {
        var (a, b) = await SharedAsync();
        CommitByHand(_a, "persona.md", Persona);
        await a.Maintenance.SyncAsync();
        var edited = Persona.Replace("回答先给结论", "手改还没提交");
        File.WriteAllText(Path.Combine(_b.DefaultMemory, "persona.md"), edited);
        var head = Head(_b.DefaultMemory);

        var result = await b.Maintenance.SyncAsync();
        Assert.Equal(SyncOutcome.HandEdits, result.Record!.Outcome);
        Assert.Contains("persona.md", result.Report);
        Assert.Equal(edited, File.ReadAllText(Path.Combine(_b.DefaultMemory, "persona.md")));
        Assert.Equal(head, Head(_b.DefaultMemory));
        Assert.False((await Status(b)).Sync!.Last!.Paused);

        TestHome.Git(_b.DefaultMemory, "checkout", "--", "persona.md");
        TestHome.Git(_b.DefaultMemory, "config", "core.autocrlf", "true");
        await a.Tools.WriteRecentAsync(Activity("换行不应被改成 CRLF"));
        await a.SettledAsync();
        TestHome.Git(_b.DefaultMemory, "pull", "--quiet", "--ff-only", "tacit", Branch(_b));
        Assert.DoesNotContain("\r\n", Activities(_b));
        Assert.Equal("", TestHome.Git(_b.DefaultMemory, "status", "--porcelain"));
    }

    [Fact]
    public async Task Restore_pauses_sync_and_choosing_local_replaces_remote_and_resumes_sync()
    {
        var (a, b) = await SharedAsync();
        var backup = await a.Maintenance.BackupAsync(BackupTarget.Local);
        await b.Tools.WriteRecentAsync(Activity("B 在恢复前写的"));
        await b.SettledAsync();

        var restored = await a.Maintenance.RestoreAsync(backup.Location);
        Assert.Contains("tacit sync --use-local", restored.Report);
        var head = Head(_a.DefaultMemory);
        Assert.Equal(SyncOutcome.RestorePaused, (await a.Maintenance.SyncAsync()).Record!.Outcome);
        await a.Tools.WriteRecentAsync(Activity("A 恢复后写的"));
        await a.SettledAsync();
        Assert.DoesNotContain("B 在恢复前写的", Activities(_a));
        Assert.NotEqual(head, Head(_a.DefaultMemory));
        Assert.Equal(Head(_b.DefaultMemory), Head(Remote, Branch(_b)));
        Assert.Contains("tacit sync --use-remote", string.Join('\n', (await Status(a)).Sync!.Lines));

        var preview = await a.Maintenance.PreviewSyncSideAsync(SyncSide.Local);
        var chosen = await a.Maintenance.ChooseSyncSideAsync(new SyncSideChoice(SyncSide.Local, preview.RemoteHead));
        Assert.Equal(1, preview.RemoteOnly);
        Assert.Equal(SyncOutcome.Synced, chosen.Record!.Outcome);
        Assert.Equal(Head(_a.DefaultMemory), Head(Remote, Branch(_a)));
        Assert.False((await Status(a)).Sync!.Last!.Paused);
        await a.Tools.WriteRecentAsync(Activity("选边后自动同步恢复"));
        await a.SettledAsync();
        Assert.Equal(Head(_a.DefaultMemory), Head(Remote, Branch(_a)));
    }

    [Fact]
    public async Task Choosing_remote_resets_after_backup_and_rebuilds_index()
    {
        var (_, b) = await ConflictAsync();

        var preview = await b.Maintenance.PreviewSyncSideAsync(SyncSide.Remote);
        var chosen = await b.Maintenance.ChooseSyncSideAsync(new SyncSideChoice(SyncSide.Remote, preview.RemoteHead));

        Assert.Equal(1, preview.LocalOnly);
        Assert.Equal(SyncOutcome.Synced, chosen.Record!.Outcome);
        Assert.Equal(Head(Remote, Branch(_b)), Head(_b.DefaultMemory));
        Assert.Single(Directory.GetFiles(Path.Combine(_b.TacitHome, "backups"), "manual-*.zip"));
        Assert.Contains("回答先给结论，再给理由", File.ReadAllText(Path.Combine(_b.DefaultMemory, "persona.md")));
        Assert.Contains("回答先给结论，再给理由", (await b.Tools.RecallAsync(new RecallRequest { Query = "再给理由", Kind = ToolValues.RecallKinds.Persona })).Text);
    }

    [Fact]
    public async Task Choosing_a_side_works_mid_rebase_and_rejects_stale_preview()
    {
        var (a, b) = await ConflictAsync();
        var stalePreview = await b.Maintenance.PreviewSyncSideAsync(SyncSide.Local);
        await a.Tools.WriteRecentAsync(Activity("预览之后 A 又推了一条"));
        await a.SettledAsync();
        var remoteHead = Head(Remote, Branch(_b));

        var refused = await Assert.ThrowsAsync<TacitException>(() => b.Maintenance.ChooseSyncSideAsync(new SyncSideChoice(SyncSide.Local, stalePreview.RemoteHead)));
        Assert.Equal(TacitError.RemoteMoved, refused.Error);
        Assert.Equal(remoteHead, Head(Remote, Branch(_b)));
        Assert.Equal(SyncOutcome.Conflict, (await Status(b)).Sync!.Last!.Outcome);

        var localHead = Head(_b.DefaultMemory);
        Assert.NotEqual(0, GitExitCode(_b.DefaultMemory, "pull", "--rebase", "tacit", Branch(_b)));
        var freshPreview = await b.Maintenance.PreviewSyncSideAsync(SyncSide.Local);
        var chosen = await b.Maintenance.ChooseSyncSideAsync(new SyncSideChoice(SyncSide.Local, freshPreview.RemoteHead));
        Assert.Equal(SyncOutcome.Synced, chosen.Record!.Outcome);
        Assert.Equal(localHead, Head(_b.DefaultMemory));
        Assert.Equal(localHead, Head(Remote, Branch(_b)));
        Assert.Equal("", TestHome.Git(_b.DefaultMemory, "status", "--porcelain"));
    }
}
