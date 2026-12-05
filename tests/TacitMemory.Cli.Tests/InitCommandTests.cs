using TacitMemory.Core.Tests;

namespace TacitMemory.Cli.Tests;

[Collection(CliCollection.Name)]
public sealed class InitCommandTests : IDisposable
{
    private readonly CliHarness _cli = new();
    private readonly TestHome _source = new();

    public void Dispose()
    {
        _cli.Dispose();
        _source.Dispose();
    }

    private string Memory => _cli.Home.DefaultMemory;

    private string CreateRemote(bool filled = true)
    {
        var remote = Path.Combine(_cli.Home.Root, "remote.git");
        if (!filled)
        {
            TestHome.Git(_cli.Home.Root, "init", "--quiet", "--bare", remote);
            return remote;
        }
        _source.InitReady();
        var branch = TestHome.Git(_source.DefaultMemory, "symbolic-ref", "--short", "HEAD").Trim();
        TestHome.Git(_cli.Home.Root, "init", "--quiet", "--bare", $"--initial-branch={branch}", remote);
        TestHome.Git(_source.DefaultMemory, "push", "--quiet", remote, $"HEAD:refs/heads/{branch}");
        return remote;
    }

    [Fact]
    public async Task Without_language_init_requires_terminal_and_prompts_until_valid()
    {
        var nonTty = await _cli.RunAsync(["init"]);
        Assert.Equal(2, nonTty.ExitCode);
        Assert.Contains("--language", nonTty.Stderr, StringComparison.Ordinal);
        Assert.False(File.Exists(_cli.ConfigPath));

        var eof = await _cli.RunAsync(["init"], stdin: "", stdinIsTerminal: true);
        Assert.Equal(1, eof.ExitCode);
        Assert.False(File.Exists(_cli.ConfigPath));

        var prompted = await _cli.RunAsync(["init"], stdin: "fr\nzh\n", stdinIsTerminal: true);
        Assert.Equal(0, prompted.ExitCode);
        Assert.Equal(2, prompted.Stderr.Split("zh or en", StringSplitOptions.None).Length - 1);
        Assert.Equal("language: zh\n", File.ReadAllText(_cli.ConfigPath));
    }

    [Fact]
    public async Task With_language_in_existing_config_init_does_not_prompt()
    {
        Directory.CreateDirectory(_cli.Home.TacitHome);
        File.WriteAllText(_cli.ConfigPath, "language: en\n");

        var result = await _cli.RunAsync(["init"]);

        Assert.Equal(0, result.ExitCode);
        Assert.DoesNotContain("zh or en", result.Stderr, StringComparison.Ordinal);
        Assert.Equal("language: en\n", File.ReadAllText(_cli.ConfigPath));
    }

    [Fact]
    public async Task Init_with_remote_clones_repository_and_records_sync_remote()
    {
        var remote = CreateRemote();

        var result = await _cli.RunAsync(["init", "--language", "zh", "--remote", remote]);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(
            File.ReadAllText(Path.Combine(_source.DefaultMemory, "persona.md")),
            File.ReadAllText(Path.Combine(Memory, "persona.md")));
        Assert.Contains(remote, File.ReadAllText(_cli.ConfigPath), StringComparison.Ordinal);
        Assert.Equal(remote, TestHome.Git(Memory, "remote", "get-url", "tacit").Trim());
        Assert.Equal("", TestHome.Git(Memory, "status", "--porcelain"));
    }

    [Fact]
    public async Task Init_with_remote_refuses_empty_remote_non_clone_directory_and_mismatched_config()
    {
        var empty = CreateRemote(filled: false);
        var emptyRes = await _cli.RunAsync(["init", "--language", "zh", "--remote", empty]);
        Assert.Equal(1, emptyRes.ExitCode);
        Assert.Contains("tacit sync", emptyRes.Stderr, StringComparison.Ordinal);
        Assert.False(File.Exists(_cli.ConfigPath));
        Assert.False(Directory.Exists(Memory));

        var filled = CreateRemote();
        Directory.CreateDirectory(Memory);
        File.WriteAllText(Path.Combine(Memory, "notes.md"), "已有的笔记\n");
        var dirtyRes = await _cli.RunAsync(["init", "--language", "zh", "--remote", filled]);
        Assert.Equal(1, dirtyRes.ExitCode);
        Assert.Equal(["notes.md"], Directory.GetFileSystemEntries(Memory).Select(Path.GetFileName));
        Assert.False(File.Exists(_cli.ConfigPath));

        Directory.Delete(Memory, recursive: true);
        Directory.CreateDirectory(_cli.Home.TacitHome);
        File.WriteAllText(_cli.ConfigPath, "language: zh\n");
        var existingConfig = await _cli.RunAsync(["init", "--remote", filled]);
        Assert.Equal(1, existingConfig.ExitCode);
        Assert.Contains("sync.remote", existingConfig.Stderr, StringComparison.Ordinal);
        Assert.Equal("language: zh\n", File.ReadAllText(_cli.ConfigPath));
        Assert.False(Directory.Exists(Memory));
    }
}
