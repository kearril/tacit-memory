using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TacitMemory.Core;
using TacitMemory.Core.Service;
using TacitMemory.Core.Updates;
using TacitMemory.Host.Api;

namespace TacitMemory.Host;

/// <summary>
/// Serves the v2 API of a started <see cref="TacitService"/> on 127.0.0.1, and on the extra address config.yaml names
/// (such as a Tailscale address), which has no login.
/// </summary>
internal sealed class TacitHost : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly ReleaseCheck _releases;
    private readonly ILogger _logger;

    private TacitHost(WebApplication app, ReleaseCheck releases, ILogger logger, Uri endpoint)
    {
        _app = app;
        _releases = releases;
        _logger = logger;
        Endpoint = endpoint;
    }

    /// <summary>The loopback address the CLI calls, such as http://127.0.0.1:18888/.</summary>
    public Uri Endpoint { get; }

    /// <summary>Null when the port is taken.</summary>
    public static Task<TacitHost?> TryStartAsync(
        TacitService service, TacitOptions options, int port, IPAddress? extra, ILoggerProvider logs,
        IReadOnlyList<string>? allowedHosts = null, CancellationToken cancellationToken = default) =>
        TryStartAsync(service, options, port, extra, logs, IsLoopback, allowedHosts, cancellationToken);

    internal static async Task<TacitHost?> TryStartAsync(
        TacitService service, TacitOptions options, int port, IPAddress? extra, ILoggerProvider logs, Func<IPAddress?, bool> isLocal,
        IReadOnlyList<string>? allowedHosts = null, CancellationToken cancellationToken = default)
    {
        // Both listeners share one port, so a port 0 is picked here, before either is bound.
        if (extra is not null && port == 0)
            port = FreePort();
        // Loopback is always listened on: a port taken there means another service runs.
        if (port != 0 && PortTaken(port))
            return null;

        // Elsewhere 0.0.0.0 covers loopback and cannot share its port with 127.0.0.1, so it stands alone. Windows allows both.
        var loopback = !(extra is not null && extra.Equals(IPAddress.Any) && !OperatingSystem.IsWindows());
        try
        {
            return await StartOnAsync(service, options, port, loopback, extra, logs, isLocal, allowedHosts ?? [], cancellationToken);
        }
        catch (Exception e) when (extra is not null && e is IOException or SocketException)
        {
            // The extra address is down (Tailscale not up yet) or taken: the service still runs on loopback, and says why.
            service.ListenerProblem = $"Could not listen on {extra}:{port} ({(e.InnerException ?? e).Message}); serving on 127.0.0.1 only.";
        }
        catch (IOException e) when (e.InnerException is AddressInUseException)
        {
            return null;
        }

        try
        {
            var host = await StartOnAsync(service, options, port, loopback: true, extra: null, logs, isLocal, allowedHosts ?? [], cancellationToken);
            host._logger.LogWarning("{Problem}", service.ListenerProblem);
            return host;
        }
        catch (IOException e) when (e.InnerException is AddressInUseException)
        {
            return null;
        }
    }

    private static async Task<TacitHost> StartOnAsync(
        TacitService service, TacitOptions options, int port, bool loopback, IPAddress? extra, ILoggerProvider logs, Func<IPAddress?, bool> isLocal,
        IReadOnlyList<string> allowedHosts, CancellationToken cancellationToken)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Logging.AddProvider(logs);
        builder.Logging.AddFilter("Microsoft.Extensions.Hosting", LogLevel.None);
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            if (loopback)
                kestrel.Listen(IPAddress.Loopback, port);
            if (extra is not null)
                kestrel.Listen(extra, port);
        });
        TacitApi.AddOpenApi(builder.Services);
        var app = builder.Build();
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("TacitMemory.Api");
        var releases = new ReleaseCheck(options.LatestReleaseAddress, options.Time);
        WebInterface.Map(app, options.WebRoot, isLocal, allowedHosts);
        TacitApi.Map(app, service, options, releases, isLocal, allowedHosts, logger);
        try
        {
            await app.StartAsync(cancellationToken);
        }
        catch
        {
            releases.Dispose();
            await app.DisposeAsync();
            throw;
        }

        if (extra is not null)
            logger.LogWarning("Also listening on {Address}:{Port}, without a login: anyone who can reach that address can read and write this memory.", extra, port);
        var bound = new Uri(app.Urls.First()).Port;
        return new TacitHost(app, releases, logger, new Uri($"http://127.0.0.1:{bound}/"));
    }

    /// <summary>Whether another program listens on the loopback port; checked again when the host starts.</summary>
    public static bool PortTaken(int port) => Bind(IPAddress.Loopback, port) is SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse };

    private static SocketException? Bind(IPAddress address, int port)
    {
        try
        {
            using var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            // Off Windows a port left in TIME_WAIT by an earlier run is bound again, not reported as taken.
            if (!OperatingSystem.IsWindows())
                socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            socket.Bind(new IPEndPoint(address, port));
            return null;
        }
        catch (SocketException e)
        {
            return e;
        }
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }
    }

    internal static bool IsLoopback(IPAddress? peer) =>
        peer is not null && IPAddress.IsLoopback(peer.IsIPv4MappedToIPv6 ? peer.MapToIPv4() : peer);

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        _releases.Dispose();
    }
}
