using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using TacitMemory.Core;
using TacitMemory.Host.Api;
using TacitMemory.Host.Localization;
using TacitMemory.Host.Mcp;
using TacitMemory.Host.Web;

namespace TacitMemory.Host;

public sealed class ServiceHost : IAsyncDisposable
{
    private readonly WebApplication _app;

    private ServiceHost(WebApplication app, Uri endpoint)
    {
        _app = app;
        Endpoint = endpoint;
    }

    public Uri Endpoint { get; }

    public static Task<ServiceHost?> TryStartAsync(MemoryService service, int port, ILoggerProvider logs, CancellationToken cancellationToken = default) =>
        TryStartAsync(service, port, logs, IsLoopback, webRoot: null, cancellationToken: cancellationToken);

    internal static async Task<ServiceHost?> TryStartAsync(
        MemoryService service, int port, ILoggerProvider logs, Func<IPAddress?, bool> isLocal, string? webRoot = null,
        Func<IPAddress, int, Exception?>? probe = null, CancellationToken cancellationToken = default)
    {
        service.CheckExtraListenerAllowed();
        probe ??= Probe;
        var directory = webRoot ?? Path.Combine(AppContext.BaseDirectory, "web");
        var extra = service.Config.ExtraAddress;
        // Both listeners share one port, so a port 0 is picked here, before either is bound.
        if (extra is not null && port == 0)
            port = FreePort();
        // Loopback is always listened on, so its port must be free before anything is bound. A wildcard address does not show
        // that: on Windows it binds even while another program holds 127.0.0.1 on the same port.
        if (port != 0 && probe(IPAddress.Loopback, port) is SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse })
            return null;

        Exception? extraFailure = extra is null ? null : probe(extra, port);
        var listenOnExtra = extra is not null && extraFailure is null;
        // Elsewhere 0.0.0.0 covers loopback and cannot share its port with 127.0.0.1, so it stands alone. Windows allows both.
        var listenOnLoopback = !(listenOnExtra && extra!.Equals(IPAddress.Any) && !OperatingSystem.IsWindows());
        ServiceHost host;
        try
        {
            host = await StartOn(service, logs, isLocal, directory, port, listenOnLoopback, listenOnExtra ? extra : null, cancellationToken);
        }
        catch (IOException e) when (IsAddressInUse(e))
        {
            if (!listenOnExtra)
                return null;
            // The extra address was taken after it was probed. The service runs on loopback alone, and the status report says why.
            extraFailure = e.InnerException?.InnerException ?? e;
            try
            {
                host = await StartOn(service, logs, isLocal, directory, port, loopback: true, extra: null, cancellationToken);
            }
            catch (IOException again) when (IsAddressInUse(again))
            {
                return null;
            }
        }

        if (extra is not null)
            service.RecordExtraListener(
                extra, port, extraFailure is null ? null : HostMessages.ExtraListenerFailure(extraFailure, extra, port, service.Language));
        return host;
    }

    private static async Task<ServiceHost> StartOn(
        MemoryService service, ILoggerProvider logs, Func<IPAddress?, bool> isLocal, string webRoot, int port,
        bool loopback, IPAddress? extra, CancellationToken cancellationToken)
    {
        var app = Build(service, logs, isLocal, webRoot, port, loopback, extra);
        try
        {
            await app.StartAsync(cancellationToken);
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
        var bound = new Uri(app.Urls.First()).Port;
        return new ServiceHost(app, new Uri($"http://127.0.0.1:{bound}/mcp"));
    }

    private static bool IsAddressInUse(IOException e) => e.InnerException is AddressInUseException;

    private static WebApplication Build(
        MemoryService service, ILoggerProvider logs, Func<IPAddress?, bool> isLocal, string webRoot, int port,
        bool loopback, IPAddress? extra)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Logging.AddProvider(logs);
        // A taken port is reported to the user in their language; the host's own error log would only repeat it.
        builder.Logging.AddFilter("Microsoft.Extensions.Hosting", LogLevel.None);
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            if (loopback)
                kestrel.Listen(IPAddress.Loopback, port);
            if (extra is not null)
                kestrel.Listen(extra, port);
        });
        builder.Services.AddSingleton(service);
        // MCP reaches the memory tools only; the resources are built by the container from this facet.
        builder.Services.AddSingleton(service.Tools);
        ManagementApi.AddOpenApi(builder.Services);
        builder.Services.AddMcpServer(options =>
            {
                options.ServerInfo = new() { Name = "tacit", Version = service.Version };
                options.Filters.Message.IncomingFilters.Add(RecordClients(service));
            })
            .WithHttpTransport(options =>
            {
                options.SessionMode = HttpServerSessionMode.Stateless;
                // Stateless mode calls this for every request; clients only take the instructions from initialize,
                // and the service caches them, so handing them out every time costs nothing.
                options.ConfigureSessionOptions = async (_, session, cancellationToken) =>
                {
                    session.ServerInstructions = await service.Tools.ServerInstructionsAsync(cancellationToken);
                };
            })
            // The tools are built with the limits this service loaded at start, so the descriptions name the values it enforces.
            .WithTools(ToolCatalog.Tools(new MemoryTools(service.Tools), service.Config.Limits))
            .WithResources<MemoryResources>()
            // TacitMemory offers no prompts, but some clients ask for the list regardless of the advertised capabilities and
            // drop the server when that request fails, so the list must always answer, with nothing in it.
            .WithListPromptsHandler((_, _) => ValueTask.FromResult(new ListPromptsResult()))
            .WithGetPromptHandler((request, _) =>
                throw new McpProtocolException($"Unknown prompt '{request.Params?.Name}'.", McpErrorCode.InvalidParams));

        var app = builder.Build();
        // A connection from another device may reach only the root, the web interface and the management API, and MCP not at
        // all. Every other path is refused here, before any endpoint can answer it. The paths are matched the way the routes
        // match them, without regard to letter case.
        app.Use(async (context, next) =>
        {
            if (!isLocal(context.Connection.RemoteIpAddress) && !RemoteMayReach(context.Request.Path))
            {
                var error = context.Request.Path.StartsWithSegments(McpPath, StringComparison.OrdinalIgnoreCase)
                    ? TacitError.McpRemoteRefused
                    : TacitError.RemotePathRefused;
                await ManagementApi.Json(new ApiError(error, HostMessages.Refusal(error, service.Language)), StatusCodes.Status403Forbidden)
                    .ExecuteAsync(context);
                return;
            }
            await next(context);
        });
        ManagementApi.Map(app, service, isLocal);
        WebInterface.Map(app, service, webRoot);
        app.MapMcp(McpPath);
        return app;
    }

    private static Exception? Probe(IPAddress address, int port)
    {
        try
        {
            using var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            // Off Windows a port left in TIME_WAIT by an earlier run is bound again, not reported as taken. On Windows the option
            // would let the probe bind a port that another socket holds, so it is not set there.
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

    private const string McpPath = "/mcp";

    private static bool RemoteMayReach(PathString path) =>
        path == "/" || path.StartsWithSegments("/ui", StringComparison.OrdinalIgnoreCase) || path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase);

    internal static bool IsLoopback(IPAddress? peer) =>
        peer is not null && IPAddress.IsLoopback(peer.IsIPv4MappedToIPv6 ? peer.MapToIPv4() : peer);

    // 2026-07-28 revision sends client info in every request context; older revisions send it only on initialize.
    private static McpMessageFilter RecordClients(MemoryService service) => next => async (context, cancellationToken) =>
    {
        if (context.JsonRpcMessage is JsonRpcRequest request)
            RecordRequest(service, request);
        await next(context, cancellationToken);
    };

    private static void RecordRequest(MemoryService service, JsonRpcRequest request)
    {
        if (request.Method == RequestMethods.Initialize)
        {
            var initialize = request.Params is { } parameters
                ? JsonSerializer.Deserialize(parameters.ToJsonString(), McpJsonUtilities.DefaultOptions.For<InitializeRequestParams>())
                : null;
            if (initialize?.ClientInfo is { } info)
                service.RecordClient(Observation(info, initialize.ProtocolVersion, initialize.Capabilities));
            return;
        }

        var envelope = request.Context;
        if (envelope?.ClientInfo is { } client)
            service.RecordClient(Observation(client, envelope.ProtocolVersion, envelope.ClientCapabilities));
    }

    private static ClientObservation Observation(Implementation client, string? protocolVersion, ClientCapabilities? declared)
    {
        var capabilities = new List<string>();
        if (declared?.Elicitation is not null)
            capabilities.Add("elicitation");
        // Sampling and roots are deprecated for the 2026-07-28 revision, but clients still declare them, and the record
        // reports what a client declares on the wire. Reading the field here does not use the feature.
#pragma warning disable MCP9005
        if (declared?.Sampling is not null)
            capabilities.Add("sampling");
        if (declared?.Roots is not null)
            capabilities.Add("roots");
#pragma warning restore MCP9005
        capabilities.AddRange(declared?.Experimental?.Keys ?? []);
        var extensions = declared?.Extensions?.Keys ?? [];
        return new ClientObservation(client.Name, client.Version, protocolVersion ?? "", capabilities, extensions.ToList());
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}
