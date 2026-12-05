using TacitMemory.Core.Tests;

namespace TacitMemory.Cli.Tests;

[Collection(CliCollection.Name)]
public sealed class SyncCommandTests : IDisposable
{
    private readonly CliHarness _cli = new();

    public void Dispose() => _cli.Dispose();

    private string Remote => Path.Combine(_cli.Home.Root, "remote.git");
    private static string Head(string repository) => TestHome.Git(repository, "rev-parse", "HEAD").Trim();

    private async Task StartAsync(bool synced)
    {
        _cli.InitReady();
        if (synced)
        {
            TestHome.Git(_cli.Home.Root, "init", "--quiet", "--bare", Remote);
            File.AppendAllText(_cli.ConfigPath, $"sync:\n  remote: '{Remote}'\n");
        }
        await _cli.StartServiceAsync();
    }

    [Fact]
    public async Task Plain_sync_pushes_when_configured_and_notes_sync_remote_when_off()
    {
        await StartAsync(synced: false);
        var disabled = await _cli.RunAsync(["sync"]);
        Assert.Equal(0, disabled.ExitCode);
        Assert.Contains("sync.remote", disabled.Stdout, StringComparison.Ordinal);

        using var configured = new CliHarness();
        configured.InitReady();
        var remote = Path.Combine(configured.Home.Root, "remote.git");
        TestHome.Git(configured.Home.Root, "init", "--quiet", "--bare", remote);
        File.AppendAllText(configured.ConfigPath, $"sync:\n  remote: '{remote}'\n");
        await configured.StartServiceAsync();

        var synced = await configured.RunAsync(["sync"]);
        Assert.Equal(0, synced.ExitCode);
        Assert.Equal(Head(configured.Home.DefaultMemory), Head(remote));
    }

    [Theory]
    [InlineData(true, "", false)]
    [InlineData(false, "y\n", true)]
    public async Task Confirmed_use_local_pushes_and_exits_0(bool withYesFlag, string stdin, bool isTerminal)
    {
        await StartAsync(synced: true);

        string[] args = withYesFlag ? ["sync", "--use-local", "-y"] : ["sync", "--use-local"];
        var result = await _cli.RunAsync(args, stdin: stdin, stdinIsTerminal: isTerminal);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(Head(_cli.Home.DefaultMemory), Head(Remote));
    }

    [Fact]
    public async Task Unconfirmed_or_invalid_side_choice_leaves_remote_untouched()
    {
        await StartAsync(synced: true);

        var nonTty = await _cli.RunAsync(["sync", "--use-local"], stdinIsTerminal: false);
        Assert.Equal(2, nonTty.ExitCode);
        Assert.Contains("--yes", nonTty.Stderr, StringComparison.Ordinal);

        var declined = await _cli.RunAsync(["sync", "--use-local"], stdin: "n\n", stdinIsTerminal: true);
        Assert.Equal(1, declined.ExitCode);

        var emptyRemote = await _cli.RunAsync(["sync", "--use-remote", "--yes"], stdinIsTerminal: false);
        Assert.Equal(1, emptyRemote.ExitCode);
        Assert.Contains("--use-local", emptyRemote.Stderr, StringComparison.Ordinal);

        Assert.Equal("", TestHome.Git(Remote, "for-each-ref"));
    }
}
