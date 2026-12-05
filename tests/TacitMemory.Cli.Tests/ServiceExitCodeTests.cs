using TacitMemory.Core;

namespace TacitMemory.Cli.Tests;

[Collection(CliCollection.Name)]
public sealed class ServiceExitCodeTests : IDisposable
{
    private readonly CliHarness _cli = new();

    public ServiceExitCodeTests() => _cli.InitReady();

    public void Dispose() => _cli.Dispose();

    public static TheoryData<string[]> CommandsThatNeedTheService() => new()
    {
        { ["reindex"] },
        { ["backup"] },
        { ["restore", "--from", "missing.zip"] },
        { ["consolidation"] },
    };

    [Theory]
    [MemberData(nameof(CommandsThatNeedTheService))]
    public async Task Command_needing_service_exits_4_when_stopped(string[] args)
    {
        var result = await _cli.RunAsync(args);

        Assert.Equal(4, result.ExitCode);
        Assert.Empty(result.Stdout);
        Assert.Contains("tacit serve", result.Stderr);
    }

    [Fact]
    public async Task Status_reports_stopped_foreign_listener_and_service_refusal_exit_codes()
    {
        var stopped = await _cli.RunAsync(["status"]);
        Assert.Equal(4, stopped.ExitCode);
        Assert.Contains("服务未运行", stopped.Stdout);
        Assert.Contains($"http://127.0.0.1:{_cli.Port}/mcp", stopped.Stdout);
        Assert.Contains($"Web 界面：http://127.0.0.1:{_cli.Port}/ui/", stopped.Stdout);
        Assert.Empty(stopped.Stderr);

        await _cli.StartForeignListenerAsync();
        var foreign = await _cli.RunAsync(["status"]);
        Assert.Equal(4, foreign.ExitCode);
        Assert.Contains($"端口 {_cli.Port} 已被其他程序占用", foreign.Stdout);
    }

    [Fact]
    public async Task Status_exits_1_when_service_refuses_report()
    {
        await _cli.StartRefusingServiceAsync(TacitError.InternalFailure, "the service is under maintenance");

        var result = await _cli.RunAsync(["status"]);

        Assert.Equal(1, result.ExitCode);
        Assert.Empty(result.Stdout);
        Assert.Contains("under maintenance", result.Stderr);
    }

    [Fact]
    public async Task Running_service_handles_status_backup_consolidation_and_refusal_exit_codes()
    {
        await _cli.StartServiceAsync();

        var status = await _cli.RunAsync(["status"]);
        Assert.Equal(0, status.ExitCode);
        Assert.Contains("运行中", status.Stdout);
        Assert.DoesNotContain('\u001b', status.Stdout);
        Assert.DoesNotContain("提示词文档有误", status.Stdout);
        Assert.Empty(status.Stderr);

        var due = await _cli.RunAsync(["consolidation"]);
        Assert.Equal(0, due.ExitCode);
        Assert.Equal("该整理了\n", due.Stdout.ReplaceLineEndings("\n"));
        Assert.Empty(due.Stderr);

        File.WriteAllText(Path.Combine(_cli.Home.DefaultMemory, "workstreams.md"), "## Workstream\n### alpha\nBackground: 有背景的主线。\n");
        var notDue = await _cli.RunAsync(["consolidation"]);
        Assert.Equal(0, notDue.ExitCode);
        Assert.Equal("暂不需要整理\n", notDue.Stdout.ReplaceLineEndings("\n"));

        var defaultBackup = await _cli.RunAsync(["backup"]);
        Assert.Equal(0, defaultBackup.ExitCode);
        Assert.Single(Directory.GetFiles(Path.Combine(_cli.Home.TacitHome, "backups"), "manual-*.zip"));

        var customDir = _cli.Home.PathFor("backups-out");
        Assert.Equal(0, (await _cli.RunAsync(["backup", "--to", customDir])).ExitCode);
        Assert.NotEmpty(Directory.GetFiles(customDir, "*.zip"));

        var refused = await _cli.RunAsync(["restore", "--from", _cli.Home.PathFor("missing.zip"), "--yes"]);
        Assert.Equal(1, refused.ExitCode);
        Assert.Empty(refused.Stdout);
        Assert.NotEmpty(refused.Stderr);
    }

    [Fact]
    public async Task Status_exits_3_and_names_broken_prompt_document_after_reload()
    {
        await _cli.StartServiceAsync();
        File.WriteAllText(Path.Combine(_cli.Home.TacitHome, "prompts", "resident.md"), "外壳\n\n## mainline\n旧节名\n");

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        var result = await _cli.RunAsync(["status"]);
        while (!result.Stdout.Contains("提示词文档有误", StringComparison.Ordinal))
        {
            Assert.True(DateTime.UtcNow < deadline, "the status did not name the document within 10 s");
            // Reload debounces on the test clock, so advance it between polls.
            _cli.Home.Clock.Elapse(TimeSpan.FromMilliseconds(300));
            await Task.Delay(100);
            result = await _cli.RunAsync(["status"]);
        }

        Assert.Equal(3, result.ExitCode);
        Assert.Contains("prompts/resident.md 有误，服务正在使用上一版：", result.Stdout);
        Assert.Contains("mainline", result.Stdout);
    }

    [Theory]
    [InlineData("127.0.0.2", "额外监听：http://127.0.0.2:{0}/")]
    [InlineData("192.0.2.1", "额外监听失败：http://192.0.2.1:{0}/，192.0.2.1 不是本机的地址")]
    public async Task Status_reports_extra_listener_when_bound_or_failed(string host, string expectedFormat)
    {
        _cli.Home.InitReady(extraConfig: $"server:\n  port: {_cli.Port}\n  host: {host}\n");
        _cli.SetAccessPassword();
        await _cli.StartServiceAsync();

        var result = await _cli.RunAsync(["status"]);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains($"Web 界面：http://127.0.0.1:{_cli.Port}/ui/", result.Stdout);
        Assert.Contains(string.Format(expectedFormat, _cli.Port), result.Stdout);
    }
}
