using System.Globalization;
using System.Text;
using SimpleExec;
using TacitMemory.Core.Localization;

namespace TacitMemory.Core.Git;

internal sealed class GitCli(string repository, MemoryLanguage language)
{
    private static readonly string[] FixedSettings =
    [
        "-c", "core.quotepath=off",
        "-c", "core.autocrlf=false",
        "-c", "commit.gpgsign=false",
        "-c", "user.name=tacit",
        "-c", "user.email=tacit@localhost",
    ];

    // No BOM: this encoding is also git's stdin, and writing a BOM can cause EPIPE off Windows if git exits early.
    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    internal static readonly TimeSpan RemoteTimeout = TimeSpan.FromSeconds(60);

    internal static readonly TimeSpan CloneTimeout = TimeSpan.FromMinutes(10);

    private const string BatchSsh = "ssh -o BatchMode=yes -o ConnectTimeout=15";

    public string WorkingDirectory => repository;

    public bool IsRepositoryRoot()
    {
        var dotGit = Path.Combine(repository, ".git");
        return Directory.Exists(dotGit) || File.Exists(dotGit);
    }

    public async Task<string> RunAsync(CancellationToken cancellationToken, params string[] args)
    {
        try
        {
            var (output, _) = await Command.ReadAsync(
                "git", [.. FixedSettings, .. args], workingDirectory: repository, encoding: Utf8,
                ct: cancellationToken);
            return output;
        }
        catch (Exception e) when (e is ExitCodeReadException or System.ComponentModel.Win32Exception)
        {
            var detail = e is ExitCodeReadException read ? read.StandardError.Trim() : e.Message;
            throw new TacitException(TacitError.GitFailed, Messages.GitFailed.Format(language, args[0], detail), e);
        }
    }

    public async Task<(int ExitCode, string Output, string Error)> TryRunAsync(CancellationToken cancellationToken, params string[] args)
    {
        var exitCode = 0;
        try
        {
            var (output, error) = await Command.ReadAsync(
                "git", [.. FixedSettings, .. args], workingDirectory: repository, encoding: Utf8,
                handleExitCode: code =>
                {
                    exitCode = code;
                    return true;
                },
                ct: cancellationToken);
            return (exitCode, output, error);
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            throw new TacitException(TacitError.GitFailed, Messages.GitFailed.Format(language, args[0], e.Message), e);
        }
    }

    public Task<string> RunRemoteAsync(CancellationToken cancellationToken, params string[] args) =>
        RunRemoteAsync(RemoteTimeout, cancellationToken, args);

    public async Task<string> RunRemoteAsync(TimeSpan limit, CancellationToken cancellationToken, params string[] args)
    {
        var ownSsh = Environment.GetEnvironmentVariable("GIT_SSH_COMMAND") is { Length: > 0 }
            || Environment.GetEnvironmentVariable("GIT_SSH") is { Length: > 0 }
            || (await TryRunAsync(cancellationToken, "config", "--get", "core.sshCommand")).Output.Trim().Length > 0;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(limit);
        try
        {
            var (output, _) = await Command.ReadAsync(
                "git", [.. FixedSettings, .. args], workingDirectory: repository, encoding: Utf8,
                configureEnvironment: environment =>
                {
                    environment["GIT_TERMINAL_PROMPT"] = "0";
                    environment["GCM_INTERACTIVE"] = "never";
                    if (!ownSsh)
                        environment["GIT_SSH_COMMAND"] = BatchSsh;
                },
                ct: timeout.Token);
            return output;
        }
        catch (OperationCanceledException e) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TacitException(
                TacitError.GitFailed, Messages.GitTimedOut.Format(language, args[0], (int)limit.TotalSeconds), e);
        }
        catch (Exception e) when (e is ExitCodeReadException or System.ComponentModel.Win32Exception)
        {
            var detail = e is ExitCodeReadException read ? read.StandardError.Trim() : e.Message;
            throw new TacitException(TacitError.GitFailed, Messages.GitFailed.Format(language, args[0], detail), e);
        }
    }

    public async Task CommitFileAsync(string message, string path, bool tracked, CancellationToken cancellationToken)
    {
        if (!tracked)
            await RunAsync(cancellationToken, "add", "--", path);
        await RunAsync(cancellationToken, "commit", "--quiet", "-m", message, "--", path);
    }

    public async Task<FileState> FileStateAsync(string path, CancellationToken cancellationToken)
    {
        var status = await RunAsync(cancellationToken, "status", "--porcelain", "--", path);
        if (status.Trim().Length == 0)
            return FileState.Committed;
        return status.StartsWith("??", StringComparison.Ordinal) ? FileState.Untracked : FileState.Changed;
    }

    public async Task<string?> ShowAsync(string commit, string path, CancellationToken cancellationToken)
    {
        var listed = await RunAsync(cancellationToken, "ls-tree", "--name-only", commit, "--", path);
        return listed.Trim().Length == 0 ? null : await RunAsync(cancellationToken, "show", $"{commit}:{path}");
    }

    // Synchronous wait for the synchronous index; callers have no synchronization context so this cannot deadlock.
    public IReadOnlyDictionary<string, DateOnly> LastCommitDays(string folder)
    {
        var days = new Dictionary<string, DateOnly>(StringComparer.Ordinal);
        string output;
        try
        {
            (output, _) = Command.ReadAsync(
                "git", [.. FixedSettings, "log", "--format=%x1f%as", "--name-only", "--relative", "--", folder],
                workingDirectory: repository, encoding: Utf8).GetAwaiter().GetResult();
        }
        catch (ExitCodeReadException)
        {
            return days;
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            throw new TacitException(TacitError.GitFailed, Messages.GitFailed.Format(language, "log", e.Message), e);
        }

        // Each commit starts with its date marked by the separator; the file names after it belong to that commit. The
        // newest commit comes first, so the first date seen for a file is its last commit.
        DateOnly? day = null;
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith('\x1f'))
                day = DateOnly.ParseExact(line[1..], "yyyy-MM-dd", CultureInfo.InvariantCulture);
            else if (line.Length > 0 && day is { } date)
                days.TryAdd(line, date);
        }

        return days;
    }
}

internal enum FileState
{
    Committed,

    Changed,

    Untracked,
}
