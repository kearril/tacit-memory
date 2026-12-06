using System.Text.Json;
using Microsoft.Extensions.Logging;
using TacitMemory.Core.Git;
using TacitMemory.Core.Writing;

namespace TacitMemory.Core.Sync;

internal enum RepoState
{
    /// <summary>Up to date with origin.</summary>
    Synced,

    /// <summary>No origin: commits stay local, which is fine.</summary>
    Local,

    /// <summary>Origin could not be reached; commits wait to be pushed.</summary>
    Offline,

    /// <summary>A conflict needs the user; automatic sync of this repository waits for `tacit sync`.</summary>
    Paused,
}

internal sealed record RepoStatus(string Repo, string Path, RepoState State, int Ahead, string? Message, bool Pulled = false);

/// <summary>A written op and the commit it made, waiting to be pushed.</summary>
internal sealed record JournalEntry(string Commit, WriteOp Op);

/// <summary>
/// The writes of this machine not pushed yet, kept in state/ so a conflicting pull can drop their commits and do the
/// writes again on top of the remote.
/// </summary>
internal sealed class WriteJournal(string path)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, TypeInfoResolver = CoreJson.Default };
    private readonly Lock _gate = new();

    public IReadOnlyList<JournalEntry> Entries
    {
        get
        {
            lock (_gate)
                return Load();
        }
    }

    public void Add(string commit, WriteOp op) => Change(entries => entries.Add(new JournalEntry(commit, op)));

    public void Replace(string commit, string? replacement) =>
        Change(entries =>
        {
            var at = entries.FindIndex(entry => entry.Commit == commit);
            if (at < 0)
                return;
            if (replacement is null)
                entries.RemoveAt(at);
            else
                entries[at] = entries[at] with { Commit = replacement };
        });

    public void Clear() => Change(entries => entries.Clear());

    private void Change(Action<List<JournalEntry>> change)
    {
        lock (_gate)
        {
            var entries = Load();
            change(entries);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(entries, Json.For<List<JournalEntry>>()));
        }
    }

    private List<JournalEntry> Load()
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize(File.ReadAllText(path), Json.For<List<JournalEntry>>()) ?? [] : [];
        }
        catch (JsonException)
        {
            // Without the journal a conflict pauses instead of replaying; nothing is lost.
            return [];
        }
    }
}

/// <summary>
/// Keeps one repository in step with its git origin: commits hand edits, fetches and rebases, pushes. When a rebase
/// conflicts and every local commit is a recorded service write, the commits are dropped and the writes replayed on top
/// of the remote; otherwise the repository is paused until the user resolves it with git and runs `tacit sync`.
/// A failed fetch or push never fails a write: the commits wait for the next sync.
/// </summary>
internal sealed class RepoSync(
    string name,
    string repoPath,
    string stateDirectory,
    ILogger logger,
    WriteJournal? journal = null,
    Func<WriteOp, CancellationToken, Task<(WriteResult Result, string? Commit)>>? replay = null)
{
    private const int Attempts = 3;
    private readonly GitCli _git = new(repoPath, MemoryLanguage.En);
    private readonly SemaphoreSlim _lock = new(1, 1);
    private RepoStatus? _last;

    public string Name => name;

    private string PausePath => Path.Combine(stateDirectory, $"sync-{name}-paused.txt");

    /// <summary>The state of the last sync, or of the pause the user has to clear.</summary>
    public RepoStatus Status =>
        File.Exists(PausePath) ? new RepoStatus(name, repoPath, RepoState.Paused, _last?.Ahead ?? 0, File.ReadAllText(PausePath))
        : _last ?? new RepoStatus(name, repoPath, RepoState.Synced, 0, null);

    /// <summary>Commits each changed file the user edited by hand as "manual: &lt;path&gt;".</summary>
    public async Task CommitHandEditsAsync(CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            await CommitHandEditsLockedAsync(cancellationToken);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Brings in the remote before a write; does not push.</summary>
    public Task<RepoStatus> PullAsync(CancellationToken cancellationToken) => CycleAsync(push: false, manual: false, cancellationToken);

    /// <summary>Pulls and pushes. <paramref name="manual"/> (`tacit sync`) also clears a pause once the user resolved it.</summary>
    public Task<RepoStatus> SyncAsync(bool manual, CancellationToken cancellationToken) => CycleAsync(push: true, manual, cancellationToken);

    private async Task<RepoStatus> CycleAsync(bool push, bool manual, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            _last = await AttemptAsync(push, manual, cancellationToken);
            if (_last.State == RepoState.Paused)
                logger.LogWarning("Sync of {Repo} is paused: {Message}", name, _last.Message);
            return _last;
        }
        catch (TacitException exception) when (exception.Error == TacitError.GitFailed)
        {
            logger.LogWarning("Sync of {Repo} failed: {Message}", name, exception.Message);
            _last = new RepoStatus(name, repoPath, RepoState.Offline, _last?.Ahead ?? 0, exception.Message);
            return _last;
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<RepoStatus> AttemptAsync(bool push, bool manual, CancellationToken cancellationToken)
    {
        if (File.Exists(PausePath))
        {
            if (!manual)
                return Status;
            if (RebaseInProgress)
                return Paused($"A rebase is still in progress in {repoPath}: finish or abort it with git, then run `tacit sync`.");
            File.Delete(PausePath);
        }
        else if (RebaseInProgress)
        {
            return Paused($"A rebase is in progress in {repoPath}: finish or abort it with git, then run `tacit sync`.");
        }

        await CommitHandEditsLockedAsync(cancellationToken);
        if ((await _git.TryRunAsync(cancellationToken, "remote", "get-url", "origin")).ExitCode != 0)
            return new RepoStatus(name, repoPath, RepoState.Local, 0, null);
        if (await BranchAsync(cancellationToken) is not { } branch)
            return Paused($"{repoPath} is not on a branch: check one out with git, then run `tacit sync`.");

        var pulled = false;
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            var tracking = $"refs/remotes/origin/{branch}";
            try
            {
                await _git.RunRemoteAsync(cancellationToken, "fetch", "--quiet", "origin");
            }
            catch (TacitException exception) when (exception.Error == TacitError.GitFailed)
            {
                return new RepoStatus(name, repoPath, RepoState.Offline, await CountAsync(await HasRefAsync(tracking, cancellationToken) ? $"{tracking}..HEAD" : "HEAD", cancellationToken), exception.Message, pulled);
            }

            if (!await HasRefAsync(tracking, cancellationToken))
            {
                // An empty remote: this machine's history starts it.
                if (push)
                    await _git.RunRemoteAsync(cancellationToken, "push", "--quiet", "origin", $"HEAD:refs/heads/{branch}");
                return new RepoStatus(name, repoPath, RepoState.Synced, push ? 0 : await CountAsync("HEAD", cancellationToken), null, pulled);
            }

            if (await CountAsync($"HEAD..{tracking}", cancellationToken) > 0)
            {
                if (await RebaseOntoAsync(tracking, cancellationToken) is { } paused)
                    return paused;
                pulled = true;
            }

            var ahead = await CountAsync($"{tracking}..HEAD", cancellationToken);
            if (!push || ahead == 0)
            {
                if (ahead == 0)
                    journal?.Clear();
                return new RepoStatus(name, repoPath, RepoState.Synced, ahead, null, pulled);
            }

            var pushed = await _git.TryRunAsync(cancellationToken, "push", "--quiet", "origin", $"HEAD:refs/heads/{branch}");
            if (pushed.ExitCode == 0)
            {
                journal?.Clear();
                return new RepoStatus(name, repoPath, RepoState.Synced, 0, null, pulled);
            }

            // Rejected: the remote moved since the fetch; go round again.
            logger.LogInformation("Push of {Repo} was refused, retrying: {Error}", name, pushed.Error.Trim());
        }

        return new RepoStatus(name, repoPath, RepoState.Offline, await CountAsync($"refs/remotes/origin/{branch}..HEAD", cancellationToken), "The remote kept moving; the push is retried at the next sync.", pulled);
    }

    // Null when the local commits now sit on the remote; a paused status when the user has to resolve a conflict.
    private async Task<RepoStatus?> RebaseOntoAsync(string tracking, CancellationToken cancellationToken)
    {
        var local = (await _git.RunAsync(cancellationToken, "rev-list", "--reverse", $"{tracking}..HEAD"))
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
        if (local.Count == 0)
        {
            await _git.RunAsync(cancellationToken, "merge", "--ff-only", "--quiet", tracking);
            return null;
        }

        if ((await _git.TryRunAsync(cancellationToken, "rebase", "--quiet", tracking)).ExitCode == 0)
        {
            // Rebased commits get new ids, in the same order: the journal follows them.
            var rebased = (await _git.RunAsync(cancellationToken, "rev-list", "--reverse", $"{tracking}..HEAD"))
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (rebased.Length == local.Count)
                for (var i = 0; i < local.Count; i++)
                    journal?.Replace(local[i], rebased[i]);
            return null;
        }

        await _git.TryRunAsync(cancellationToken, "rebase", "--abort");
        var recorded = journal?.Entries ?? [];
        if (replay is null || local.Any(commit => recorded.All(entry => entry.Commit != commit)))
            return Paused($"Pulling {name} conflicts with edits made by hand in {repoPath}. Resolve it with git (pull --rebase), then run `tacit sync`.");

        await _git.RunAsync(cancellationToken, "reset", "--hard", "--quiet", tracking);
        foreach (var entry in recorded.Where(entry => local.Contains(entry.Commit)))
        {
            var (result, commit) = await replay(entry.Op, cancellationToken);
            journal!.Replace(entry.Commit, commit);
            if (commit is null)
                logger.LogWarning("A {Kind} write was not replayed after a conflict: {Message}", entry.Op.Kind, result.Message);
        }

        return null;
    }

    private async Task CommitHandEditsLockedAsync(CancellationToken cancellationToken)
    {
        if (RebaseInProgress)
            return;
        var status = await _git.RunAsync(cancellationToken, "status", "--porcelain", "-z", "--untracked-files=all");
        var paths = status.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Where(entry => entry.Length > 3)
            .Select(entry => entry[3..])
            .Distinct()
            .ToList();
        foreach (var path in paths)
        {
            await _git.RunAsync(cancellationToken, "add", "--all", "--", path);
            if ((await _git.TryRunAsync(cancellationToken, "diff", "--cached", "--quiet", "--", path)).ExitCode != 0)
                await _git.RunAsync(cancellationToken, "commit", "--quiet", "-m", $"manual: {path}", "--", path);
        }
    }

    private RepoStatus Paused(string message)
    {
        Directory.CreateDirectory(stateDirectory);
        File.WriteAllText(PausePath, message);
        return new RepoStatus(name, repoPath, RepoState.Paused, _last?.Ahead ?? 0, message);
    }

    private bool RebaseInProgress =>
        Directory.Exists(Path.Combine(repoPath, ".git", "rebase-merge")) || Directory.Exists(Path.Combine(repoPath, ".git", "rebase-apply"));

    private async Task<string?> BranchAsync(CancellationToken cancellationToken)
    {
        var (code, output, _) = await _git.TryRunAsync(cancellationToken, "symbolic-ref", "--quiet", "--short", "HEAD");
        return code == 0 ? output.Trim() : null;
    }

    private async Task<bool> HasRefAsync(string reference, CancellationToken cancellationToken) =>
        (await _git.TryRunAsync(cancellationToken, "rev-parse", "--verify", "--quiet", reference)).ExitCode == 0;

    private async Task<int> CountAsync(string range, CancellationToken cancellationToken) =>
        int.TryParse((await _git.TryRunAsync(cancellationToken, "rev-list", "--count", range)).Output.Trim(), out var count) ? count : 0;
}
