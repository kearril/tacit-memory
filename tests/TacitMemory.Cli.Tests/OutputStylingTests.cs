using System.Text.RegularExpressions;
using TacitMemory.Core.Tests;

namespace TacitMemory.Cli.Tests;

[Collection(CliCollection.Name)]
public sealed class OutputStylingTests : IDisposable
{
    private readonly CliHarness _cli = new();

    public void Dispose() => _cli.Dispose();

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public async Task Status_styling_follows_terminal_and_NO_COLOR_with_identical_words(bool isTerminal, bool noColor, bool expectEscape)
    {
        _cli.InitReady();
        var pipe = await _cli.RunAsync(["status"]);
        var result = await _cli.RunAsync(["status"], stdoutIsTerminal: isTerminal, noColor: noColor);

        Assert.Equal((4, pipe.ExitCode), (pipe.ExitCode, result.ExitCode));
        Assert.Equal(expectEscape, result.Stdout.Contains(OutputWords.Escape));
        if (!expectEscape)
            Assert.Equal(pipe.Stdout, result.Stdout);
        else
            Assert.Equal(OutputWords.Of(pipe.Stdout), OutputWords.Of(result.Stdout));
    }

    [Theory]
    [InlineData("no-models")]
    [InlineData("with-logs")]
    [InlineData("extra-host")]
    public async Task Status_sections_preserve_words_across_pipe_and_terminal(string scenario)
    {
        _cli.InitReady();
        string expectedFragment;
        if (scenario == "no-models")
        {
            _cli.RemoveModels();
            expectedFragment = "embedding：未配置";
        }
        else if (scenario == "with-logs")
        {
            var logs = Path.Combine(_cli.Home.TacitHome, "logs");
            Directory.CreateDirectory(logs);
            File.WriteAllText(Path.Combine(logs, $"tacit-{TestHome.Today:yyyyMMdd}.log"), "2026-11-02 09:00:00.000 +00:00 WRN 额外监听绑定失败\n");
            expectedFragment = "今天：1 条警告，0 条错误";
        }
        else
        {
            File.AppendAllText(_cli.ConfigPath, "  host: 192.168.1.10\n");
            expectedFragment = $"额外监听：http://192.168.1.10:{_cli.Port}/（服务未运行）";
        }

        var pipe = await _cli.RunAsync(["status"]);
        var styled = await _cli.RunAsync(["status"], stdoutIsTerminal: true);

        Assert.Equal((4, 4), (pipe.ExitCode, styled.ExitCode));
        Assert.Contains(expectedFragment, pipe.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain(OutputWords.Escape, pipe.Stdout);
        Assert.Contains(OutputWords.Escape, styled.Stdout);
        Assert.Equal(OutputWords.Of(pipe.Stdout), OutputWords.Of(styled.Stdout));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public async Task Connect_styling_follows_terminal_and_NO_COLOR_and_prints_endpoint(bool isTerminal, bool noColor, bool expectEscape)
    {
        _cli.InitReady();

        var result = await _cli.RunAsync(_cli.OmpConnectArgs(), stdoutIsTerminal: isTerminal, noColor: noColor);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(expectEscape, result.Stdout.Contains(OutputWords.Escape));
        Assert.Contains($"http://127.0.0.1:{_cli.Port}/mcp", OutputWords.Plain(result.Stdout));
    }

    [Fact]
    public async Task Refused_wait_at_terminal_stderr_still_exits_4_with_message()
    {
        _cli.InitReady();

        var result = await _cli.RunAsync(["reindex"], stderrIsTerminal: true);

        Assert.Equal(4, result.ExitCode);
        Assert.Empty(result.Stdout);
        Assert.Contains("tacit serve", OutputWords.Plain(result.Stderr));
    }
}

[Collection(CliCollection.Name)]
public sealed class StyledRestoreAndWaitTests : IAsyncLifetime
{
    private readonly CliHarness _cli = new();
    private string _zip = string.Empty;

    public async Task InitializeAsync()
    {
        _cli.InitReady();
        await _cli.StartServiceAsync();
        var directory = _cli.Home.PathFor("backups-out");
        Assert.Equal(0, (await _cli.RunAsync(["backup", "--to", directory])).ExitCode);
        _zip = Directory.GetFiles(directory, "*.zip").Single();
    }

    public Task DisposeAsync()
    {
        _cli.Dispose();
        return Task.CompletedTask;
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public async Task Restore_preview_styling_follows_terminal_and_NO_COLOR(bool isTerminal, bool noColor, bool expectEscape)
    {
        var pipe = await _cli.RunAsync(["restore", "--from", _zip]);
        var result = await _cli.RunAsync(["restore", "--from", _zip], stdoutIsTerminal: isTerminal, noColor: noColor);

        Assert.Equal((2, 2), (pipe.ExitCode, result.ExitCode));
        Assert.Contains("--yes", pipe.Stderr);
        Assert.Equal(expectEscape, result.Stdout.Contains(OutputWords.Escape));
        if (!expectEscape)
            Assert.Equal(pipe.Stdout, result.Stdout);
        else
            Assert.Equal(OutputWords.Of(pipe.Stdout), OutputWords.Of(result.Stdout));
    }

    [Theory]
    [InlineData("reindex", false, true, false, false, true)]
    [InlineData("reindex", false, true, true, false, false)]
    [InlineData("restore", false, true, false, false, true)]
    [InlineData("restore", true, false, false, true, false)]
    public async Task Stdout_and_stderr_are_styled_independently_for_reindex_and_restore(
        string command, bool stdoutTty, bool stderrTty, bool noColor, bool expectStdoutEscape, bool expectStderrEscape)
    {
        string[] args = command == "restore" ? ["restore", "--from", _zip, "--yes"] : ["reindex"];

        var result = await _cli.RunAsync(args, stdoutIsTerminal: stdoutTty, stderrIsTerminal: stderrTty, noColor: noColor);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(expectStdoutEscape, result.Stdout.Contains(OutputWords.Escape));
        Assert.Equal(expectStderrEscape, result.Stderr.Contains(OutputWords.Escape));
    }
}

[Collection(CliCollection.Name)]
public sealed class ClientsColumnCliTests : IDisposable
{
    private readonly CliHarness _cli = new();

    public void Dispose() => _cli.Dispose();

    [Fact]
    public async Task Clients_column_sanitizes_control_characters_while_stopped_and_shows_empty_while_running()
    {
        _cli.InitReady();
        File.WriteAllText(
            Path.Combine(_cli.Home.TacitHome, "clients.json"),
            "{\"clients\":[{\"name\":\"probe\\u001b[31m-client\",\"lastSeen\":\"2026-11-02\",\"protocolVersion\":\"2026-07-28\",\"capabilities\":[],\"extensions\":[\"io.example/tasks\"]}]}");

        var stopped = await _cli.RunAsync(["status"]);
        Assert.Equal(4, stopped.ExitCode);
        Assert.Contains("客户端" + Environment.NewLine, stopped.Stdout);
        Assert.Contains("  probe[31m-client：最近连接 2026-11-02，协议 2026-07-28，能力：无，扩展：io.example/tasks", stopped.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain(OutputWords.Escape, stopped.Stdout);

        File.Delete(Path.Combine(_cli.Home.TacitHome, "clients.json"));
        await _cli.StartServiceAsync();
        var running = await _cli.RunAsync(["status"]);
        Assert.Equal(0, running.ExitCode);
        Assert.Contains("客户端" + Environment.NewLine, running.Stdout);
        Assert.Contains("  尚无客户端连接过服务。", running.Stdout);
        Assert.DoesNotContain(OutputWords.Escape, running.Stdout);
    }
}

internal static class OutputWords
{
    // Char rather than string so culture-sensitive string matching does not ignore ESC.
    public const char Escape = '\u001b';

    private static readonly Regex Sequence = new("\u001b\\[[0-9;?]*[A-Za-z]", RegexOptions.CultureInvariant);

    public static string Plain(string text) => Sequence.Replace(text, string.Empty);

    public static string Of(string text) =>
        new(Plain(text).Where(c => !char.IsWhiteSpace(c) && (c < '\u2500' || c > '\u257F')).ToArray());
}
