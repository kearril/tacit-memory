namespace TacitMemory.Cli.Tests;

[Collection(CliCollection.Name)]
public sealed class BindingCommandTests : IDisposable
{
    private readonly CliHarness _cli = new();

    public void Dispose() => _cli.Dispose();

    private string AgentsMd => Path.Combine(_cli.Home.UserHome, ".omp", "agent", "AGENTS.md");
    private string BindingsJson => Path.Combine(_cli.Home.TacitHome, "bindings.json");

    [Fact]
    public async Task Connect_and_disconnect_expand_home_print_endpoint_and_reject_unbound_name()
    {
        _cli.InitReady();
        Directory.CreateDirectory(Path.Combine(_cli.Home.UserHome, ".omp", "agent", "skills"));

        var connected = await _cli.RunAsync(["connect", "--client", "OMP", "--context", "~/.omp/agent/AGENTS.md", "--skills", "~/.omp/agent/skills"]);
        Assert.Equal(0, connected.ExitCode);
        Assert.Empty(connected.Stderr);
        Assert.Contains($"http://127.0.0.1:{_cli.Port}/mcp", connected.Stdout);
        Assert.Contains("Streamable HTTP", connected.Stdout);
        Assert.True(File.Exists(AgentsMd));

        var disconnected = await _cli.RunAsync(["disconnect", "--client", "OMP"]);
        Assert.Equal(0, disconnected.ExitCode);
        Assert.DoesNotContain("tacit:begin", File.ReadAllText(AgentsMd), StringComparison.Ordinal);

        var unknown = await _cli.RunAsync(["disconnect", "--client", "nobody"]);
        Assert.Equal(1, unknown.ExitCode);
        Assert.Empty(unknown.Stdout);
        Assert.Contains("nobody", unknown.Stderr);
    }

    [Fact]
    public async Task Connect_usage_errors_exit_2_without_writing_files()
    {
        _cli.InitReady();
        Directory.CreateDirectory(Path.GetDirectoryName(AgentsMd)!);

        var missingSkills = await _cli.RunAsync(["connect", "--client", "omp", "--context", "~/.omp/agent/AGENTS.md"]);
        Assert.Equal(2, missingSkills.ExitCode);
        Assert.Contains("--skills", missingSkills.Stderr);
        Assert.Empty(missingSkills.Stdout);
        Assert.False(File.Exists(AgentsMd));
        Assert.False(File.Exists(BindingsJson));

        var badName = await _cli.RunAsync(["connect", "--client", "Open AI", "--context", "~/.omp/agent/AGENTS.md", "--skills", "~/.omp/agent/skills"]);
        Assert.Equal(2, badName.ExitCode);
        Assert.Empty(badName.Stdout);
        Assert.Contains("Open AI", badName.Stderr);
    }
}
