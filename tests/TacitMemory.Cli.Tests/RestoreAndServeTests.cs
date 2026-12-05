using System.Text.RegularExpressions;
using TacitMemory.Core;

namespace TacitMemory.Cli.Tests;

[Collection(CliCollection.Name)]
public sealed class RestoreConfirmationTests : IAsyncLifetime
{
    private readonly CliHarness _cli = new();
    private string _zip = string.Empty;

    private string Persona => Path.Combine(_cli.Home.DefaultMemory, "persona.md");

    public async Task InitializeAsync()
    {
        _cli.InitReady();
        await _cli.StartServiceAsync();
        File.WriteAllText(Persona, "before");

        var directory = _cli.Home.PathFor("backups-out");
        Assert.Equal(0, (await _cli.RunAsync(["backup", "--to", directory])).ExitCode);
        _zip = Directory.GetFiles(directory, "*.zip").Single();

        File.WriteAllText(Persona, "after");
    }

    public Task DisposeAsync()
    {
        _cli.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Non_terminal_without_yes_exits_2_and_declined_terminal_prompt_exits_1_without_restoring()
    {
        var nonTty = await _cli.RunAsync(["restore", "--from", _zip], stdinIsTerminal: false);
        Assert.Equal(2, nonTty.ExitCode);
        Assert.Contains("--yes", nonTty.Stderr);
        Assert.Equal("after", File.ReadAllText(Persona));

        var declined = await _cli.RunAsync(["restore", "--from", _zip], stdin: "n\n", stdinIsTerminal: true);
        Assert.Equal(1, declined.ExitCode);
        Assert.Equal("after", File.ReadAllText(Persona));
    }

    [Theory]
    [InlineData("--yes")]
    [InlineData("-y")]
    public async Task Yes_flag_restores_without_prompt_and_exits_0(string flag)
    {
        var result = await _cli.RunAsync(["restore", "--from", _zip, flag], stdinIsTerminal: false);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("before", File.ReadAllText(Persona));
    }

    [Fact]
    public async Task Old_config_flag_is_refused_and_include_config_is_accepted()
    {
        Assert.Equal(2, (await _cli.RunAsync(["restore", "--from", _zip, "--config", "--yes"])).ExitCode);
        Assert.Equal(0, (await _cli.RunAsync(["restore", "--from", _zip, "--include-config", "--yes"])).ExitCode);
    }
}

[Collection(CliCollection.Name)]
public sealed class ServeTests : IDisposable
{
    private readonly CliHarness _cli = new();

    public void Dispose() => _cli.Dispose();

    private async Task<CliResult> RunServeUntilAsync(string marker)
    {
        using var stop = new CancellationTokenSource();
        var run = _cli.RunAsync(["serve"], cancellationToken: stop.Token);
        for (var waited = 0; waited < 300 && !run.IsCompleted && !_cli.Stdout.Contains(marker, StringComparison.Ordinal); waited++)
            await Task.Delay(100);
        Assert.Contains(marker, _cli.Stdout);
        stop.Cancel();
        return await run;
    }

    [Fact]
    public async Task Serve_exits_1_on_taken_port_and_3_on_broken_config()
    {
        _cli.InitReady();
        using (var taken = CliHarness.Occupy(_cli.Port))
        {
            var takenResult = await _cli.RunAsync(["serve"]);
            Assert.Equal(1, takenResult.ExitCode);
            Assert.Contains(_cli.Port.ToString(), takenResult.Stderr);
        }

        _cli.BreakConfig();
        Assert.Equal(3, (await _cli.RunAsync(["serve"])).ExitCode);
    }

    [Fact]
    public async Task Serve_writes_startup_log_and_exits_0_on_cancellation()
    {
        _cli.InitReady();

        var result = await RunServeUntilAsync("127.0.0.1");
        Assert.Equal(0, result.ExitCode);

        var file = Path.Combine(_cli.Home.TacitHome, "logs", $"tacit-{DateTime.Now:yyyyMMdd}.log");
        Assert.Contains(
            File.ReadAllLines(file),
            line => Regex.IsMatch(line, @"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} [+-]\d{2}:\d{2} INF 常驻服务已启动：http://127\.0\.0\.1:\d+/mcp"));

        using var service = _cli.Home.Tacit().OpenService(_ => { }, NullLoggerFactory.Instance);
        var started = Assert.Single(
            service.Reports.ServiceLog($"{DateTime.Now:yyyy-MM-dd}").Entries,
            entry => entry.Message.StartsWith("常驻服务已启动", StringComparison.Ordinal));
        Assert.Equal(ServiceLogLevel.Information, started.Level);
        Assert.Equal(DateOnly.FromDateTime(DateTime.Now), DateOnly.FromDateTime(started.Time!.Value.LocalDateTime));
    }

    [Theory]
    [InlineData("127.0.0.2", "额外监听", "额外监听：http://127.0.0.2:{0}/", null)]
    [InlineData("192.0.2.1", "127.0.0.1", "额外监听（http://192.0.2.1:{0}/）绑定失败", "额外监听：")]
    public async Task Serve_reports_bound_or_failed_extra_listener_and_exits_0(string host, string marker, string expectedFormat, string? absentText)
    {
        _cli.Home.InitReady(extraConfig: $"server:\n  port: {_cli.Port}\n  host: {host}\n");
        _cli.SetAccessPassword();

        var result = await RunServeUntilAsync(marker);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("127.0.0.1", result.Stdout);
        Assert.Contains(string.Format(expectedFormat, _cli.Port), result.Stdout);
        if (absentText is not null)
            Assert.DoesNotContain(absentText, result.Stdout);
    }
}
