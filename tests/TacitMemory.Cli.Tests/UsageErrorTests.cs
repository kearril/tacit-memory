namespace TacitMemory.Cli.Tests;

[Collection(CliCollection.Name)]
public sealed class UsageErrorTests : IDisposable
{
    private readonly CliHarness _cli = new();

    public void Dispose() => _cli.Dispose();

    public static TheoryData<string[], string> UsageErrors() => new()
    {
        { ["foo"], "foo" },
        { ["show"], "instructions" },
        { ["show", "bogus"], "bogus" },
        { ["show", "bogus"], "consolidate." },
        { ["show", "bogus"], "rules," },
        { ["connect"], "--client" },
        { ["connect", "--client", "omp"], "--context" },
        { ["init", "--language", "fr"], "zh, en" },
        { ["status", "--bogus"], "--bogus" },
        { ["connect", "--client", "omp", "--bogus"], "--bogus" },
        { ["connect", "--client", "omp", "--context", "x"], "--skills" },
        { ["connect", "--client", "omp", "--skills", "x"], "--context" },
        { ["connect", "--client", "a_b", "--context", "x", "--skills", "y"], "a_b" },
        { ["disconnect"], "--client" },
        { ["init", "extra"], "extra" },
        { ["backup", "--to", "x", "--remote"], "--remote" },
        { ["restore"], "--from" },
        { ["restore", "x.zip"], "x.zip" },
        { ["restore", "--from", "x.zip", "--remote"], "--remote" },
        { ["show", "tools", "--default"], "--default" },
        { ["show", "remember", "--default"], "--default" },
        { ["show", "consolidate", "--default"], "--default" },
        { ["show", "--default"], "--default" },
        { ["probe", "bogus"], "bogus" },
        { ["PROBE", "BOGUS"], "BOGUS" },
        { ["probe", "embedding", "extra"], "extra" },
        { ["probe", "decision", "--default"], "--default" },
        { ["CONNECT"], "--client" },
        { ["Show", "BOGUS"], "BOGUS" },
        { ["restore", "--from", ""], "--from" },
        { ["backup", "--to", "  "], "--to" },
        { ["init", "--memory", ""], "--memory" },
        { ["connect", "--client", "omp", "--context", "", "--skills", "x"], "--context" },
        { ["sync", "--use-local", "--use-remote"], "--use-remote" },
        { ["sync", "--yes"], "--use-local" },
        { ["init", "--remote", " "], "--remote" },
    };

    [Theory]
    [MemberData(nameof(UsageErrors))]
    public async Task Usage_error_exits_2_with_reason_on_stderr_only(string[] args, string reason)
    {
        var result = await _cli.RunAsync(args);

        Assert.Equal(2, result.ExitCode);
        Assert.Empty(result.Stdout);
        Assert.Contains(reason, result.Stderr);
    }

    [Fact]
    public async Task Usage_error_precedes_config_load_and_enum_values_are_case_insensitive()
    {
        _cli.InitReady();
        _cli.BreakConfig();
        var error = await _cli.RunAsync(["backup", "--to", "x", "--remote"]);
        Assert.Equal(2, error.ExitCode);
        Assert.Contains("--remote", error.Stderr);

        using var fresh = new CliHarness();
        var ok = await fresh.RunAsync(["init", "--language", "ZH"]);
        Assert.Equal(0, ok.ExitCode);
        Assert.Empty(ok.Stderr);
    }

    [Theory]
    [InlineData("restore", "--from", "")]
    [InlineData("backup", "--to", "   ")]
    [InlineData("init", "--memory", "")]
    public async Task Blank_path_option_exits_2_with_single_line_on_stderr(string command, string option, string value)
    {
        var result = await _cli.RunAsync([command, option, value]);

        Assert.Equal(2, result.ExitCode);
        Assert.Empty(result.Stdout);
        Assert.Single(result.Stderr.Trim().Split('\n'));
        Assert.DoesNotContain("   at ", result.Stderr, StringComparison.Ordinal);
    }
}
