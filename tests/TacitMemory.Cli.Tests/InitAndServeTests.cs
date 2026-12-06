using System.Net;
using System.Net.Sockets;
using TacitMemory.Core.Tests;

namespace TacitMemory.Cli.Tests;

[Collection(CliCollection.Name)]
public sealed class InitAndServeTests : IAsyncLifetime
{
    private readonly CliHarness _cli = new();

    private string Home => _cli.Home.TacitHome;

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _cli.DisposeAsync();

    [Fact]
    public async Task Init_makes_the_home_and_both_repositories_and_changes_nothing_when_run_again()
    {
        var first = await _cli.RunAsync("init");
        var commits = TestHome.Git(_cli.Memory, "rev-list", "--count", "HEAD");
        var second = await _cli.RunAsync("init");

        Assert.Equal(0, first.ExitCode);
        Assert.Contains("Created the memory repository", first.Stdout, StringComparison.Ordinal);
        Assert.Contains("models.embedding and models.decision", first.Stdout, StringComparison.Ordinal);
        foreach (var folder in new[] { "memory/.git", "raw/.git", "cache", "state", "logs" })
            Assert.True(Directory.Exists(Path.Combine(Home, folder)), folder);
        foreach (var absent in new[] { "prompts", "skills", "backups", "bindings.json", "memory/recent" })
            Assert.False(Path.Exists(Path.Combine(Home, absent)), absent);
        Assert.Equal("* text=auto eol=lf\n/candidates.md merge=union\n", File.ReadAllText(Path.Combine(_cli.Memory, ".gitattributes")));
        Assert.Equal("* text=auto eol=lf\n", File.ReadAllText(Path.Combine(_cli.Raw, ".gitattributes")));
        Assert.Contains("## About me", File.ReadAllText(Path.Combine(_cli.Memory, "persona.md")), StringComparison.Ordinal);
        Assert.Empty(TestHome.Git(_cli.Memory, "status", "--porcelain"));
        var config = File.ReadAllText(Path.Combine(Home, "config.yaml"));
        Assert.Contains("name: workstation", config, StringComparison.Ordinal);
        Assert.Contains("TACIT_DECISION_API_KEY", config, StringComparison.Ordinal);

        Assert.Equal(0, second.ExitCode);
        Assert.Contains("Kept the memory repository", second.Stdout, StringComparison.Ordinal);
        Assert.Contains("Kept " + Path.Combine(Home, "config.yaml"), second.Stdout, StringComparison.Ordinal);
        Assert.Equal(commits, TestHome.Git(_cli.Memory, "rev-list", "--count", "HEAD"));
    }

    [Fact]
    public async Task Init_clones_a_remote_with_commits_and_points_an_empty_one_at_origin()
    {
        var filled = _cli.Home.PathFor("filled.git");
        var empty = _cli.Home.PathFor("empty.git");
        TestHome.Git(_cli.Home.Root, "init", "-q", "--bare", filled);
        TestHome.Git(_cli.Home.Root, "init", "-q", "--bare", empty);
        var seed = _cli.Home.PathFor("seed");
        TestHome.Git(_cli.Home.Root, "clone", "-q", filled, seed);
        CliHarness.Commit(seed, "persona.md", "## Must\n- Answer briefly.\n");
        TestHome.Git(seed, "push", "-q", "origin", "HEAD");

        var result = await _cli.RunAsync("init", "--memory-remote", filled, "--raw-remote", empty);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("Cloned the memory repository", result.Stdout, StringComparison.Ordinal);
        Assert.Equal("## Must\n- Answer briefly.\n", File.ReadAllText(Path.Combine(_cli.Memory, "persona.md")));
        Assert.Equal(empty, TestHome.Git(_cli.Raw, "remote", "get-url", "origin").Trim());
        Assert.True(File.Exists(Path.Combine(_cli.Memory, ".gitattributes")));
    }

    [Fact]
    public async Task Check_reads_the_configured_memory_offline_and_fails_on_problems()
    {
        await _cli.InitAsync();
        var clean = await _cli.RunAsync("check");
        File.WriteAllText(Path.Combine(_cli.Memory, "workstreams.md"), "# Workstreams\n");
        var leftover = await _cli.RunAsync("check");
        var elsewhere = await _cli.RunAsync("check", "--memory", _cli.Home.PathFor("nowhere"));
        File.AppendAllText(Path.Combine(Home, "config.yaml"), "language: zh\nbackup: { enabled: true }\n");
        var v1Config = await _cli.RunAsync("check");

        Assert.Equal(0, clean.ExitCode);
        Assert.Contains("no problems", clean.Stdout, StringComparison.Ordinal);
        Assert.Equal(1, leftover.ExitCode);
        Assert.Contains("workstreams.md: v1 only", leftover.Stdout, StringComparison.Ordinal);
        Assert.Equal(1, elsewhere.ExitCode);
        Assert.Contains("the folder does not exist", elsewhere.Stdout, StringComparison.Ordinal);
        Assert.Contains("workstreams.md: v1 only", v1Config.Stdout, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Init_refuses_a_folder_with_files_that_is_not_a_repository()
    {
        Directory.CreateDirectory(_cli.Memory);
        File.WriteAllText(Path.Combine(_cli.Memory, "notes.txt"), "mine");

        var result = await _cli.RunAsync("init");

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("is not a git repository", result.Stderr, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(Home, "config.yaml")));
    }

    [Fact]
    public async Task Init_refuses_a_path_that_differs_from_the_config()
    {
        await _cli.RunAsync("init");

        var result = await _cli.RunAsync("init", "--memory", _cli.Home.PathFor("elsewhere"));

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("memory.path", result.Stderr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Serve_answers_until_cancelled()
    {
        await _cli.InitAsync();
        using var stop = new CancellationTokenSource();
        var serving = _cli.RunAsync(["serve"], cancellationToken: stop.Token);
        using var http = new HttpClient();
        HttpResponseMessage? status = null;
        for (var i = 0; i < 200 && status is null; i++)
        {
            try
            {
                status = await http.GetAsync($"http://127.0.0.1:{_cli.Port}/api/status");
            }
            catch (HttpRequestException)
            {
                await Task.Delay(50);
            }
        }
        await stop.CancelAsync();
        var served = await serving;

        Assert.Equal(HttpStatusCode.OK, status?.StatusCode);
        Assert.Equal(0, served.ExitCode);
        Assert.Contains($"listening on http://127.0.0.1:{_cli.Port}/", served.Stdout, StringComparison.Ordinal);

    }

    [Fact]
    public async Task Serve_on_a_port_in_use_leaves_the_index_alone()
    {
        await _cli.InitAsync();
        using var taken = new TcpListener(IPAddress.Loopback, _cli.Port);
        taken.Start();

        var refused = await _cli.RunAsync("serve");

        Assert.Equal(1, refused.ExitCode);
        Assert.Contains($"Port {_cli.Port} is in use", refused.Stderr, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(Home, "cache", "index.db")));
    }
}
