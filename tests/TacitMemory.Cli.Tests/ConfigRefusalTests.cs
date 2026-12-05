namespace TacitMemory.Cli.Tests;

[Collection(CliCollection.Name)]
public sealed class ConfigRefusalTests : IDisposable
{
    private readonly CliHarness _cli = new();

    public void Dispose() => _cli.Dispose();

    public static TheoryData<string[], string?, string> InvalidConfigCases()
    {
        var data = new TheoryData<string[], string?, string>();
        string[][] commands = [["status"], ["backup"], ["show", "instructions"], ["show", "rules"], ["show", "tools"], ["reindex"]];
        foreach (var args in commands)
        {
            data.Add(args, null, "models.embedding.endpoint");
            data.Add(args, "candidates: { minDays: 2 }\n", "candidates");
            data.Add(args, "limits: { itemLength: 200 }\n", "limits.itemLength");
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(InvalidConfigCases))]
    public async Task Invalid_or_removed_config_exits_3_and_names_key_path(string[] args, string? appendYaml, string expectedKey)
    {
        _cli.InitReady();
        if (appendYaml is null)
            _cli.BreakConfig();
        else
            File.AppendAllText(_cli.ConfigPath, appendYaml);

        var result = await _cli.RunAsync(args);

        Assert.Equal(3, result.ExitCode);
        // status writes config errors to stdout; other commands write them to stderr.
        Assert.Contains(expectedKey, result.Stdout + result.Stderr);
    }

    [Fact]
    public async Task Connect_refuses_removed_endpoint_key_and_accepts_missing_keys_or_models()
    {
        _cli.InitReady();
        _cli.BreakConfig();
        var broken = await _cli.RunAsync(_cli.OmpConnectArgs());
        Assert.Equal(3, broken.ExitCode);
        Assert.Contains("models.embedding.endpoint", broken.Stderr);

        _cli.RemoveDecisionKey();
        Assert.Equal(0, (await _cli.RunAsync(_cli.OmpConnectArgs())).ExitCode);

        _cli.RemoveModels();
        var noModels = await _cli.RunAsync(_cli.OmpConnectArgs());
        Assert.Equal(0, noModels.ExitCode);
        Assert.DoesNotContain("models", noModels.Stderr);
    }

    [Fact]
    public async Task Disconnect_and_show_default_work_when_config_cannot_load()
    {
        _cli.InitReady();
        Assert.Equal(0, (await _cli.RunAsync(_cli.OmpConnectArgs())).ExitCode);
        _cli.BreakConfig();

        Assert.Equal(0, (await _cli.RunAsync(["disconnect", "--client", "omp"])).ExitCode);

        var shown = await _cli.RunAsync(["show", "instructions", "--default"]);
        Assert.Equal(0, shown.ExitCode);
        Assert.NotEmpty(shown.Stdout);
    }

    [Theory]
    [InlineData("stopped")]
    [InlineData("running")]
    [InlineData("foreign")]
    public async Task Status_with_invalid_config_exits_3_and_reports_service_state(string state)
    {
        _cli.InitReady();
        if (state == "running")
            await _cli.StartServiceAsync();
        else if (state == "foreign")
            await _cli.StartForeignListenerAsync();
        _cli.BreakConfig();

        var result = await _cli.RunAsync(["status"]);

        Assert.Equal(3, result.ExitCode);
        Assert.Contains("models.embedding.endpoint", result.Stdout);
        Assert.Empty(result.Stderr);
        if (state == "running")
            Assert.Contains("运行中", result.Stdout);
        else if (state == "stopped")
        {
            Assert.Contains("服务未运行", result.Stdout);
            Assert.Contains($"http://127.0.0.1:{_cli.Port}/mcp", result.Stdout);
        }
        else
            Assert.Contains($"端口 {_cli.Port} 已被其他程序占用", result.Stdout);
    }
}
