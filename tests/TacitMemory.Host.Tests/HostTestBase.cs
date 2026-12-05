using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using TacitMemory.Core;
using TacitMemory.Core.Tests;
using TacitMemory.Host.Api;

namespace TacitMemory.Host.Tests;

internal static class RequestJson
{
    // Reflection resolver lets tests serialize anonymous request objects while responses use the strict API options.
    public static JsonSerializerOptions Options { get; } = new(ManagementApiJson.Options)
    {
        TypeInfoResolver = JsonTypeInfoResolver.Combine(ManagementApiJson.Options.TypeInfoResolver, new DefaultJsonTypeInfoResolver()),
    };

    public static ApiError ReadError(string text) => JsonSerializer.Deserialize<ApiError>(text, ManagementApiJson.Options)!;

    public static async Task<(HttpStatusCode Status, string Text)> SendAsync(HttpClient client, HttpRequestMessage request)
    {
        using var response = await client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }
}

public abstract class HostTestBase : IAsyncLifetime
{
    private readonly List<IDisposable> _disposables = [];
    private MemoryService? _service;
    private ServiceHost? _host;
    private HttpClient? _remote;

    private protected TestHome Home { get; } = new();
    private protected CapturingLoggerFactory Logs { get; } = new();
    private protected ModelDouble? Models { get; private set; }
    protected HttpClient Local { get; } = PeerClients.Local();
    protected HttpClient Remote => _remote ??= Track(PeerClients.Remote());
    protected MemoryService Service => _service!;
    protected ServiceHost Host => _host!;
    protected int Port => Host.Endpoint.Port;

    protected virtual bool AutoStart => true;
    protected virtual bool NarrowLoopback => true;
    protected virtual string ExtraConfig => "";
    private protected virtual ModelDouble? CreateModels() => null;
    protected virtual void ConfigureHome() { }
    protected virtual void AfterInit() { }

    public virtual async Task InitializeAsync()
    {
        Models = CreateModels();
        if (!AutoStart)
            return;
        ConfigureHome();
        Home.InitReady(ExtraConfig, Models);
        AfterInit();
        await OpenAndStartAsync();
    }

    public virtual async Task DisposeAsync()
    {
        await StopHostAsync();
        foreach (var d in _disposables)
            d.Dispose();
        Local.Dispose();
        Models?.Dispose();
        Home.Dispose();
    }

    protected T Track<T>(T disposable) where T : IDisposable
    {
        _disposables.Add(disposable);
        return disposable;
    }

    protected async Task StartAsync(string extraConfig = "", int port = 0, string? accessPassword = null, string? webRoot = null)
    {
        Home.InitReady(extraConfig, Models);
        await OpenAndStartAsync(port, accessPassword, webRoot);
    }

    protected async Task OpenAndStartAsync(int port = 0, string? accessPassword = null, string? webRoot = null)
    {
        _service = Home.Tacit().OpenService(_ => { }, Logs);
        if (accessPassword is not null)
            _service.Access.SetPassword(accessPassword, current: null, local: true, IPAddress.Loopback);
        _host = await ServiceHost.TryStartAsync(
            _service, port, NullLoggerProvider.Instance, NarrowLoopback ? PeerClients.OnlyLoopbackIsLocal : ServiceHost.IsLoopback, webRoot: webRoot)
            ?? throw new InvalidOperationException($"Port {port} is in use.");
    }

    protected async Task StopHostAsync()
    {
        if (_host is not null)
            await _host.DisposeAsync();
        _service?.Dispose();
        _host = null;
        _service = null;
    }

    protected async Task RestartAsync()
    {
        await StopHostAsync();
        await OpenAndStartAsync();
    }

    protected Uri Url(string path = "") => new($"http://127.0.0.1:{Port}{path}");
    protected static JsonContent JsonBody(object body) => JsonContent.Create(body, options: RequestJson.Options);
    protected static StringContent RawJson(string json) => new(json, Encoding.UTF8, "application/json");
    protected static ApiError ReadError(string text) => RequestJson.ReadError(text);
    protected static Task<(HttpStatusCode Status, string Text)> SendAsync(HttpClient client, HttpRequestMessage request) => RequestJson.SendAsync(client, request);

    protected static async Task<T> ReadJsonAsync<T>(HttpResponseMessage response) =>
        JsonSerializer.Deserialize<T>(await response.Content.ReadAsStringAsync(), ManagementApiJson.Options)!;

    protected async Task<T> GetJsonAsync<T>(string path)
    {
        using var response = await Local.GetAsync(Url(path));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJsonAsync<T>(response);
    }

    protected async Task<JsonNode> GetNodeAsync(string path)
    {
        using var response = await Local.GetAsync(Url(path));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
    }

    protected Task<HttpResponseMessage> PostJsonAsync(string path, object body) => Local.PostAsync(Url(path), JsonBody(body));
    protected Task<HttpResponseMessage> PostRawAsync(string path, string json) => Local.PostAsync(Url(path), RawJson(json));
    protected Task<HttpResponseMessage> PutJsonAsync(string path, object body) => Local.PutAsync(Url(path), JsonBody(body));
}

// Strictly read-only shared host fixture for test classes that never mutate files, config, passwords, or clocks.
public sealed class ReadOnlyHostFixture : IAsyncLifetime
{
    private readonly TestHome _home = new();
    private readonly ModelDouble _models = new() { EmbeddingDown = true, RerankDown = true };
    private MemoryService _service = null!;
    private ServiceHost _host = null!;
    private string? _openApiJson;

    internal CapturingLoggerFactory Logs { get; } = new();
    public HttpClient Local { get; } = PeerClients.Local();
    public HttpClient Remote { get; } = PeerClients.Remote();
    public int Port => _host.Endpoint.Port;

    public Uri Url(string path) => new($"http://127.0.0.1:{Port}{path}");
    public async Task<string> GetOpenApiAsync() => _openApiJson ??= await Local.GetStringAsync(Url("/api/openapi.json"));

    public async Task InitializeAsync()
    {
        _home.InitReady(models: _models);
        _service = _home.Tacit().OpenService(_ => { }, Logs);
        _host = await ServiceHost.TryStartAsync(_service, port: 0, NullLoggerProvider.Instance, PeerClients.OnlyLoopbackIsLocal)
            ?? throw new InvalidOperationException("Port 0 is never in use.");
    }

    public async Task DisposeAsync()
    {
        Local.Dispose();
        Remote.Dispose();
        await _host.DisposeAsync();
        _service.Dispose();
        _models.Dispose();
        _home.Dispose();
    }
}
