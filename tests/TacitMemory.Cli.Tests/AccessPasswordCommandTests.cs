using System.IO.Compression;

namespace TacitMemory.Cli.Tests;

[Collection(CliCollection.Name)]
public sealed class AccessPasswordCommandTests : IDisposable
{
    private const string Password = "correct horse";

    private readonly CliHarness _cli = new();

    public AccessPasswordCommandTests() => _cli.InitReady();

    public void Dispose() => _cli.Dispose();

    [Fact]
    public async Task Local_commands_work_with_access_password_and_backups_exclude_state_file()
    {
        _cli.SetAccessPassword(Password);
        await _cli.StartServiceAsync();

        var status = await _cli.RunAsync(["status"]);
        Assert.Equal(0, status.ExitCode);
        Assert.Contains("运行中", status.Stdout);
        Assert.DoesNotContain(Password, status.Stdout + status.Stderr, StringComparison.Ordinal);

        var reindex = await _cli.RunAsync(["reindex"]);
        Assert.Equal(0, reindex.ExitCode);
        Assert.Empty(reindex.Stderr);

        var directory = _cli.Home.PathFor("backups-out");
        Assert.Equal(0, (await _cli.RunAsync(["backup", "--to", directory])).ExitCode);
        var zip = Assert.Single(Directory.GetFiles(directory, "*.zip"));
        using (var archive = ZipFile.OpenRead(zip))
            Assert.DoesNotContain(archive.Entries, e => e.FullName.Contains("access.json", StringComparison.Ordinal));

        Assert.Equal(0, (await _cli.RunAsync(["restore", "--from", zip, "--yes"])).ExitCode);
        Assert.True(_cli.Home.Tacit().OpenAccess(NullLoggerFactory.Instance).PasswordSet);
    }

    [Fact]
    public async Task Serve_with_non_loopback_host_and_no_password_exits_3()
    {
        _cli.Home.InitReady(extraConfig: $"server:\n  port: {_cli.Port}\n  host: 127.0.0.2\n");

        var result = await _cli.RunAsync(["serve"]);

        Assert.Equal(3, result.ExitCode);
        Assert.Contains("server.host", result.Stderr, StringComparison.Ordinal);
    }
}
