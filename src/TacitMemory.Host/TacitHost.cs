using System.Net;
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

    private TacitHost(WebApplication app, ReleaseCheck releases, Uri endpoint)
    {
        _app = app;
        _releases = releases;
        Endpoint = endpoint;
    }

    /// <summary>The loopback address the CLI calls, such as http://127.0.0.1:18888/.</summary>
    public Uri Endpoint { get; }

    /// <summary>Null when the port is taken.</summary>
    public static Task<TacitHost?> TryStartAsync(
        TacitService service, TacitOptions options, int port, IPAddress? extra, ILoggerProvider logs, CancellationToken cancellationToken = default) =>
        TryStartAsync(service, options, port, extra, logs, IsLoopback, cancellationToken);

    internal static async Task<TacitHost?> TryStartAsync(
        TacitService service, TacitOptions options, int port, IPAddress? extra, ILoggerProvider logs, Func<IPAddress?, bool> isLocal,
        CancellationToken cancellationToken = default)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Logging.AddProvider(logs);
        builder.Logging.AddFilter("Microsoft.Extensions.Hosting", LogLevel.None);
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.Listen(IPAddress.Loopback, port);
            if (extra is not null)
                kestrel.Listen(extra, port);
        });
        TacitApi.AddOpenApi(builder.Services);
        var app = builder.Build();
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("TacitMemory.Api");
        var releases = new ReleaseCheck(options.LatestReleaseAddress, options.Time);
        TacitApi.Map(app, service, options, releases, isLocal, logger);
        try
        {
            await app.StartAsync(cancellationToken);
        }
        catch (Exception e)
        {
            releases.Dispose();
            await app.DisposeAsync();
            if (e is IOException { InnerException: AddressInUseException })
                return null;
            throw;
        }

        if (extra is not null)
            logger.LogWarning("Also listening on {Address}:{Port}, without a login: anyone who can reach that address can read and write this memory.", extra, port);
        var bound = new Uri(app.Urls.First()).Port;
        return new TacitHost(app, releases, new Uri($"http://127.0.0.1:{bound}/"));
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
