using TacitMemory.Core;
using TacitMemory.Core.Tests;

namespace TacitMemory.Cli.Tests;

[Collection(CliCollection.Name)]
public sealed class ProbeCommandTests : IDisposable
{
    private readonly CliHarness _cli = new();

    public void Dispose() => _cli.Dispose();

    public static TheoryData<string[]> WorkingTargets() => new()
    {
        { ["probe"] },
        { ["probe", "embedding"] },
        { ["probe", "Reranker"] },
        { ["PROBE", "DECISION"] },
    };

    [Theory]
    [MemberData(nameof(WorkingTargets))]
    public async Task Probing_working_models_exits_0_and_reports_success(string[] args)
    {
        using var models = new ModelDouble();
        _cli.InitReady(models);

        var result = await _cli.RunAsync(args);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("成功", result.Stdout);
        Assert.Contains("config.yaml", result.Stdout);
        Assert.Empty(result.Stderr);
    }

    [Fact]
    public async Task Failed_or_unconfigured_named_model_exits_1_while_untargeted_probe_skips_unconfigured()
    {
        using var downModels = new ModelDouble { EmbeddingDown = true };
        _cli.InitReady(downModels);
        var failed = await _cli.RunAsync(["probe", "embedding"]);
        Assert.Equal(1, failed.ExitCode);
        Assert.Contains("HTTP 404", failed.Stdout);
        Assert.Empty(failed.Stderr);

        _cli.RemoveModels();
        var missingNamed = await _cli.RunAsync(["probe", "reranker"]);
        Assert.Equal(1, missingNamed.ExitCode);
        Assert.Contains("未配置", missingNamed.Stdout);
        Assert.DoesNotContain("跳过", missingNamed.Stdout);

        using var partial = new ModelDouble();
        File.WriteAllText(
            _cli.ConfigPath,
            $"language: zh\nserver:\n  port: {_cli.Port}\nmodels:\n  decision: {{ url: '{partial.DecisionUrl}', model: double-decision }}\n");
        var skipped = await _cli.RunAsync(["probe"]);
        Assert.Equal(0, skipped.ExitCode);
        Assert.Equal(2, skipped.Stdout.Split("未配置，跳过").Length - 1);
        Assert.Contains("成功", skipped.Stdout);
        Assert.Empty(skipped.Stderr);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("embedding")]
    public async Task Unloadable_config_exits_3(string? target)
    {
        _cli.InitReady();
        _cli.BreakConfig();

        string[] args = target is null ? ["probe"] : ["probe", target];
        var result = await _cli.RunAsync(args);

        Assert.Equal(3, result.ExitCode);
        Assert.Empty(result.Stdout);
    }

    [Fact]
    public async Task Probe_runs_without_service_or_initialized_memory_and_follows_language()
    {
        using var models = new ModelDouble();
        Directory.CreateDirectory(_cli.Home.TacitHome);
        File.WriteAllText(_cli.ConfigPath, $"server:\n  port: {_cli.Port}\n{models.ModelsYaml()}");

        var bare = await _cli.RunAsync(["probe"]);
        Assert.Equal(0, bare.ExitCode);
        Assert.Empty(bare.Stderr);
        Assert.False(Directory.Exists(_cli.Home.DefaultMemory));

        using var enCli = new CliHarness();
        enCli.Home.InitReady(extraConfig: $"server:\n  port: {enCli.Port}\n", models: models, language: MemoryLanguage.En);
        var en = await enCli.RunAsync(["probe", "reranker"]);
        Assert.Equal(0, en.ExitCode);
        Assert.Contains("succeeded", en.Stdout);
        Assert.Contains("config.yaml", en.Stdout);
    }

    [Fact]
    public async Task Probe_report_redacts_api_keys_and_strips_control_characters()
    {
        using var models = new ModelDouble();
        _cli.InitReady(models);
        models.ScriptDecision(ModelReply.StatusWithBody(401, "rejected test-key"));
        var redacted = await _cli.RunAsync(["probe", "decision"]);
        Assert.Equal(1, redacted.ExitCode);
        Assert.Contains("rejected ***", redacted.Stdout);
        Assert.DoesNotContain("test-key", redacted.Stdout + redacted.Stderr);

        models.ScriptEmbedding(ModelReply.StatusWithBody(500, "line one\n\u001b[31mred\tend"));
        var plain = await _cli.RunAsync(["probe", "embedding"]);
        Assert.Equal(1, plain.ExitCode);
        Assert.Contains("line one", plain.Stdout);
        Assert.DoesNotContain(plain.Stdout, c => char.IsControl(c) && c is not ('\r' or '\n'));
    }
}
