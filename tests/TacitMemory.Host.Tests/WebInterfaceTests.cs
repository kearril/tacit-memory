using System.Net;
using System.Text;
using TacitMemory.Core;
using TacitMemory.Core.Tests;

namespace TacitMemory.Host.Tests;

public sealed class BuiltWebHostFixture : IAsyncLifetime
{
    public const string EntryPage = "<!doctype html><title>entry</title>";

    private readonly TestHome _home = new();
    private readonly ModelDouble _models = new() { EmbeddingDown = true, RerankDown = true };
    private readonly string _sandbox = Path.Combine(Path.GetTempPath(), "tacit-web-" + Guid.NewGuid().ToString("N"));
    private MemoryService _service = null!;
    private ServiceHost _host = null!;

    public HttpClient Local { get; } = PeerClients.Local();
    public HttpClient NoRedirect { get; } = PeerClients.Local(followRedirects: false);
    public Uri Url(string path) => new($"http://127.0.0.1:{_host.Endpoint.Port}{path}");

    public async Task InitializeAsync()
    {
        var webRoot = Path.Combine(_sandbox, "web");
        Directory.CreateDirectory(Path.Combine(webRoot, "assets"));
        File.WriteAllText(Path.Combine(webRoot, "index.html"), EntryPage, Encoding.UTF8);
        File.WriteAllText(Path.Combine(webRoot, "assets", "app-4f3c2b.js"), "console.log('app');", Encoding.UTF8);
        File.WriteAllText(Path.Combine(webRoot, "favicon.txt"), "icon", Encoding.UTF8);

        // Files outside webRoot (including a prefix-matching sibling dir) used by traversal tests.
        File.WriteAllText(Path.Combine(_sandbox, "secret.txt"), "TOP SECRET");
        Directory.CreateDirectory(Path.Combine(_sandbox, "web-sibling"));
        File.WriteAllText(Path.Combine(_sandbox, "web-sibling", "leak.txt"), "TOP SECRET");

        _home.InitReady(models: _models);
        _service = _home.Tacit().OpenService(_ => { }, NullLoggerFactory.Instance);
        _host = await ServiceHost.TryStartAsync(_service, port: 0, NullLoggerProvider.Instance, PeerClients.OnlyLoopbackIsLocal, webRoot: webRoot)
            ?? throw new InvalidOperationException("Port 0 is never in use.");
    }

    public async Task DisposeAsync()
    {
        Local.Dispose();
        NoRedirect.Dispose();
        await _host.DisposeAsync();
        _service.Dispose();
        _models.Dispose();
        _home.Dispose();
        if (Directory.Exists(_sandbox))
            Directory.Delete(_sandbox, recursive: true);
    }
}

public sealed class WebInterfaceTests(BuiltWebHostFixture fixture) : IClassFixture<BuiltWebHostFixture>
{
    [Fact]
    public async Task Serves_assets_spa_fallback_root_redirect_and_cache_headers()
    {
        using var asset = await fixture.Local.GetAsync(fixture.Url("/ui/assets/app-4f3c2b.js"));
        Assert.Equal(HttpStatusCode.OK, asset.StatusCode);
        Assert.Equal("console.log('app');", await asset.Content.ReadAsStringAsync());
        Assert.Equal("text/javascript", asset.Content.Headers.ContentType?.MediaType);
        Assert.True(asset.Headers.CacheControl?.Public);
        Assert.Equal(TimeSpan.FromDays(365), asset.Headers.CacheControl?.MaxAge);

        foreach (var path in new[] { "/ui", "/ui/", "/ui/index.html", "/ui/settings", "/ui/settings/access" })
        {
            using var entry = await fixture.Local.GetAsync(fixture.Url(path));
            Assert.True(entry.StatusCode == HttpStatusCode.OK, $"{path} answered {(int)entry.StatusCode}");
            Assert.Equal(BuiltWebHostFixture.EntryPage, await entry.Content.ReadAsStringAsync());
            Assert.Equal("text/html", entry.Content.Headers.ContentType?.MediaType);
            Assert.True(entry.Headers.CacheControl?.NoStore == true, $"{path} must say no-store");
        }

        using var missing = await fixture.Local.GetAsync(fixture.Url("/ui/assets/missing-0000.js"));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.DoesNotContain("entry", await missing.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        using var root = await fixture.NoRedirect.GetAsync(fixture.Url("/"));
        Assert.Equal(HttpStatusCode.Found, root.StatusCode);
        Assert.Equal("/ui/", root.Headers.Location?.ToString());
    }

    [Theory]
    [InlineData("/ui/..%2Fsecret.txt")]
    [InlineData("/ui/assets/..%2F..%2Fsecret.txt")]
    [InlineData("/ui/..%5Csecret.txt")]
    [InlineData("/ui/..%2Fweb-sibling%2Fleak.txt")]
    [InlineData("/ui/..%2Fweb%2F..%2Fsecret.txt")]
    public async Task Paths_outside_the_web_directory_are_never_read(string path)
    {
        using var response = await fixture.Local.GetAsync(fixture.Url(path));
        var body = await response.Content.ReadAsStringAsync();

        Assert.DoesNotContain("TOP SECRET", body, StringComparison.Ordinal);
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Ui_prefix_is_case_insensitive_and_asset_case_follows_filesystem()
    {
        using var entry = await fixture.Local.GetAsync(fixture.Url("/UI/"));
        using var asset = await fixture.Local.GetAsync(fixture.Url("/Ui/assets/app-4f3c2b.js"));
        Assert.Equal(BuiltWebHostFixture.EntryPage, await entry.Content.ReadAsStringAsync());
        Assert.Equal((HttpStatusCode.OK, TimeSpan.FromDays(365)), (asset.StatusCode, asset.Headers.CacheControl?.MaxAge));

        using var mixedDir = await fixture.Local.GetAsync(fixture.Url("/ui/ASSETS/app-4f3c2b.js"));
        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
            Assert.Equal((HttpStatusCode.OK, TimeSpan.FromDays(365)), (mixedDir.StatusCode, mixedDir.Headers.CacheControl?.MaxAge));
        else
            Assert.Equal(HttpStatusCode.NotFound, mixedDir.StatusCode);
    }
}

public sealed class WebInterfaceConfigTests : HostTestBase
{
    private readonly string _sandbox = Path.Combine(Path.GetTempPath(), "tacit-web-" + Guid.NewGuid().ToString("N"));

    protected override bool AutoStart => false;
    private protected override ModelDouble CreateModels() => new() { EmbeddingDown = true, RerankDown = true };

    public override async Task DisposeAsync()
    {
        await base.DisposeAsync();
        if (Directory.Exists(_sandbox))
            Directory.Delete(_sandbox, recursive: true);
    }

    [Fact]
    public async Task Without_a_built_directory_every_ui_path_is_404_while_api_still_works()
    {
        await StartAsync(webRoot: Path.Combine(_sandbox, "web"));

        foreach (var path in new[] { "/ui", "/ui/", "/ui/settings", "/ui/app.js" })
        {
            using var response = await Local.GetAsync(Url(path));
            Assert.Equal((HttpStatusCode.NotFound, "text/plain", "Web 界面未构建"), (response.StatusCode, response.Content.Headers.ContentType?.MediaType, await response.Content.ReadAsStringAsync()));
        }
        using var status = await Local.GetAsync(Url("/api/status"));
        Assert.Equal(HttpStatusCode.OK, status.StatusCode);
    }

    [Fact]
    public async Task Remote_connection_opens_web_interface_and_root_without_logging_in()
    {
        var webRoot = Path.Combine(_sandbox, "web");
        Directory.CreateDirectory(webRoot);
        File.WriteAllText(Path.Combine(webRoot, "index.html"), BuiltWebHostFixture.EntryPage, Encoding.UTF8);

        await StartAsync("server:\n  host: 127.0.0.2\n", accessPassword: "correct horse", webRoot: webRoot);
        using var remote = PeerClients.Remote(followRedirects: false);

        using var entry = await remote.GetAsync(new Uri($"http://127.0.0.2:{Port}/ui"));
        using var root = await remote.GetAsync(new Uri($"http://127.0.0.2:{Port}/"));
        Assert.Equal((HttpStatusCode.OK, BuiltWebHostFixture.EntryPage), (entry.StatusCode, await entry.Content.ReadAsStringAsync()));
        Assert.Equal(HttpStatusCode.Found, root.StatusCode);
    }
}
