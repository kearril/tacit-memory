using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using TacitMemory.Core;
using TacitMemory.Core.Tests;
using TacitMemory.Host;
using TacitMemory.Host.Api;

namespace TacitMemory.Cli.Tests;

internal sealed class CliHarness : IDisposable
{
    private const string BrokenConfig = "models:\n  embedding: { endpoint: 'http://127.0.0.1:38417/v1' }\n";
    private const string Language = "language: zh\n";

    private readonly CapturedText _stdout = new();
    private readonly CapturedText _stderr = new();
    private ServiceHost? _host;
    private MemoryService? _service;
    private WebApplication? _foreign;

    public TestHome Home { get; } = new();
    public int Port { get; } = FreePort();
    public string Stdout => _stdout.Text;
    public string Stderr => _stderr.Text;
    public string ConfigPath => Path.Combine(Home.TacitHome, "config.yaml");

    private string ServerSection => $"server:\n  port: {Port}\n";

    public void InitReady(ModelDouble? models = null) => Home.InitReady(extraConfig: ServerSection, models: models);

    public void SetAccessPassword(string password = "correct horse") =>
        Home.Tacit().OpenAccess(NullLoggerFactory.Instance).SetPassword(password, current: null, local: true, IPAddress.Loopback);

    public string[] OmpConnectArgs()
    {
        Directory.CreateDirectory(Path.Combine(Home.UserHome, ".omp", "agent", "skills"));
        return ["connect", "--client", "omp", "--context", Path.Combine(Home.UserHome, ".omp", "agent", "AGENTS.md"), "--skills", Path.Combine(Home.UserHome, ".omp", "agent", "skills")];
    }

    public void BreakConfig() => File.WriteAllText(ConfigPath, Language + BrokenConfig + ServerSection);

    public void RemoveDecisionKey() =>
        File.WriteAllText(ConfigPath, (Language + ModelDouble.Quiet.ModelsYaml(decisionKey: string.Empty) + ServerSection).ReplaceLineEndings("\n"));

    public void RemoveModels() => File.WriteAllText(ConfigPath, Language + ServerSection);

    public async Task<CliResult> RunAsync(
        string[] args,
        string stdin = "",
        bool stdinIsTerminal = false,
        bool stdoutIsTerminal = false,
        bool stderrIsTerminal = false,
        bool noColor = false,
        CancellationToken cancellationToken = default)
    {
        _stdout.Clear();
        _stderr.Clear();
        var console = new CliConsole(_stdout, _stderr, new StringReader(stdin), stdoutIsTerminal, stderrIsTerminal, stdinIsTerminal, noColor);
        var exitCode = await CommandLine.RunAsync(args, Home.Options(), console, cancellationToken);
        return new CliResult(exitCode, _stdout.Text, _stderr.Text);
    }

    public async Task StartServiceAsync()
    {
        _service = Home.Tacit().OpenService(_ => { }, NullLoggerFactory.Instance);
        _host = await ServiceHost.TryStartAsync(_service, Port, NullLoggerProvider.Instance)
            ?? throw new InvalidOperationException($"Port {Port} is already in use.");
    }

    public Task StartForeignListenerAsync() => ListenAsync(() => Results.Text("hello from another program"));

    public Task StartRefusingServiceAsync(TacitError error, string message) =>
        ListenAsync(() => Results.Json(new ApiError(error, message), statusCode: StatusCodes.Status503ServiceUnavailable));

    private async Task ListenAsync(Func<IResult> reply)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, Port));
        _foreign = builder.Build();
        _foreign.MapFallback(reply);
        await _foreign.StartAsync();
    }

    public static TcpListener Occupy(int port)
    {
        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        return listener;
    }

    public static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    public void Dispose()
    {
        _host?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _service?.Dispose();
        _foreign?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        Home.Dispose();
    }
}

internal sealed record CliResult(int ExitCode, string Stdout, string Stderr);

internal sealed class CapturedText : TextWriter
{
    private readonly StringBuilder _text = new();

    public override Encoding Encoding => Encoding.UTF8;

    public string Text { get { lock (_text) return _text.ToString(); } }

    public override void Write(char value) { lock (_text) _text.Append(value); }

    public override void Write(string? value) { lock (_text) _text.Append(value); }

    public void Clear() { lock (_text) _text.Clear(); }
}

// ConsoleAppFramework stores help/error writers in static state, so all CLI tests must run serially in this collection.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class CliCollection
{
    public const string Name = "CLI";
}
