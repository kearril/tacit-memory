using TacitMemory.Core.Show;

namespace TacitMemory.Cli.Tests;

[Collection(CliCollection.Name)]
public sealed class HelpAndOutputTests : IDisposable
{
    private readonly CliHarness _cli = new();

    public void Dispose() => _cli.Dispose();

    public static TheoryData<string[]> HelpRequests() => new()
    {
        { [] },
        { ["-h"] },
        { ["--help"] },
        { ["connect", "--help"] },
        { ["CONNECT", "--help"] },
        { ["probe", "--help"] },
        { ["probe", "reranker", "--help"] },
    };

    [Theory]
    [MemberData(nameof(HelpRequests))]
    public async Task Help_and_bare_command_exit_0_and_print_usage_to_stdout(string[] args)
    {
        var result = await _cli.RunAsync(args);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("Usage:", result.Stdout);
        Assert.Empty(result.Stderr);
    }

    [Fact]
    public async Task Overview_help_and_version_include_expected_sections_and_flags()
    {
        var overview = await _cli.RunAsync(["--help"]);
        Assert.Equal(0, overview.ExitCode);
        Assert.Contains("connect", overview.Stdout);
        Assert.Contains("probe", overview.Stdout);
        Assert.Equal(1, overview.Stdout.Split("Exit codes").Length - 1);

        var version = await _cli.RunAsync(["--version"]);
        Assert.Equal(0, version.ExitCode);
        Assert.False(string.IsNullOrWhiteSpace(version.Stdout));
        Assert.Empty(version.Stderr);

        var restoreHelp = await _cli.RunAsync(["restore", "--help"]);
        Assert.Contains("-y, --yes", restoreHelp.Stdout);
        Assert.Contains("--include-config", restoreHelp.Stdout);
        Assert.Contains("--from", restoreHelp.Stdout);
    }

    [Theory]
    [InlineData("restore")]
    [InlineData("backup")]
    [InlineData("init")]
    [InlineData("show")]
    [InlineData("connect")]
    [InlineData("disconnect")]
    public async Task Command_help_shows_no_default_placeholder_or_internal_type(string command)
    {
        var result = await _cli.RunAsync([command, "--help"]);

        Assert.DoesNotContain("[Default", result.Stdout);
        Assert.DoesNotContain("ShowWhat", result.Stdout);
        Assert.DoesNotContain("?>", result.Stdout);
    }

    [Theory]
    [InlineData("instructions", ShowTarget.Instructions)]
    [InlineData("rules", ShowTarget.Rules)]
    [InlineData("resident", ShowTarget.Resident)]
    [InlineData("skill", ShowTarget.Skill)]
    [InlineData("RESIDENT", ShowTarget.Resident)]
    public async Task Show_with_default_writes_only_built_in_text_to_stdout(string target, ShowTarget showTarget)
    {
        _cli.InitReady();
        var expected = (await _cli.Home.Tacit().ShowAsync(showTarget, useDefault: true)).Report;

        var result = await _cli.RunAsync(["show", target, "--default"]);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(expected + Environment.NewLine, result.Stdout);
        Assert.Empty(result.Stderr);
    }

    [Fact]
    public async Task Show_tools_prints_configured_min_aliases_and_no_removed_limit()
    {
        _cli.Home.InitReady(extraConfig: "limits: { page: { minAliases: 3 } }\n");

        var result = await _cli.RunAsync(["show", "tools"]);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("At least 3.", result.Stdout);
        Assert.DoesNotMatch(@"\d+ characters", result.Stdout);
        Assert.Empty(result.Stderr);
    }
}
