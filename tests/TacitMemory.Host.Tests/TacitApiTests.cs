using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using TacitMemory.Core;
using TacitMemory.Core.Service;
using TacitMemory.Core.Settings;
using TacitMemory.Core.Tests;
using TacitMemory.Core.Writing;
using TacitMemory.Host.Api;

namespace TacitMemory.Host.Tests;

public abstract class TacitApiTestBase : IAsyncLifetime
{
    private const string Config = """
        machine:
          name: workstation
        models:
          embedding:
            url: http://localhost:9/v1
            model: stub
            apiKey: embed-secret
          decision:
            url: http://localhost:9/v1
            model: stub
        clients:
          - name: claude
            contextFile: ~/CLAUDE.md
          - name: agy
            contextFile: ~/.gemini/config/AGENTS.md
        """;

    private protected readonly TestHome _home = new();
    private protected readonly HttpClient _local = PeerClients.Local();
    private protected readonly HttpClient _remote = PeerClients.Remote();
    private protected readonly ReleaseDouble _releases = new();
    private protected TacitService _service = null!;
    private protected TacitHost _host = null!;

    private protected TacitOptions Options => new() { TacitHome = _home.TacitHome, UserHome = _home.UserHome, HostName = "workstation", Time = _home.Clock, LatestReleaseAddress = _releases.Address, WebRoot = WebRoot };

    /// <summary>The built web interface the host serves; empty until a test writes files into it.</summary>
    private protected string WebRoot => Path.Combine(_home.TacitHome, "web-dist");

    private string Memory => Path.Combine(_home.TacitHome, "memory");

    private string Raw => Path.Combine(_home.TacitHome, "raw");

    public async Task InitializeAsync()
    {
        foreach (var repo in new[] { Memory, Raw })
        {
            Directory.CreateDirectory(repo);
            TestHome.Git(repo, "init", "-q", "-b", "main");
        }
        File.WriteAllText(Path.Combine(Memory, "persona.md"), "## Must\n- Answer in English.\n\n## Domain: linux\nTrigger: when working on Linux boxes\n\n### Must\n- {workstation} Use apt.\n- {server-box} Use dnf.\n- {omp} Keep output short.\n- {agy} Use the browser.\n");
        var session = Path.Combine(Raw, "workstation", "claude", "2026-10", "s1.jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(session)!);
        File.WriteAllText(session, string.Join('\n', Enumerable.Range(1, 60).Select(n => $$"""{"ts":"2026-10-30T09:{{n % 60:00}}:00Z","role":"user","text":"line {{n}}"}""")) + "\n");
        foreach (var repo in new[] { Memory, Raw })
        {
            TestHome.Git(repo, "add", ".");
            TestHome.Git(repo, "-c", "user.name=t", "-c", "user.email=t@example.com", "commit", "-q", "-m", "init");
        }
        File.WriteAllText(Path.Combine(_home.TacitHome, "config.yaml"), Config);

        var settings = SettingsLoader.Load(Options);
        _service = new TacitService(settings, _home.Clock, NullLogger.Instance,
            (_, _) => Task.FromResult<float[][]?>(null), (_, _, _, _) => Task.FromResult<IReadOnlyDictionary<string, double>?>(null));
        _service.Start(watch: false);
        _host = await TacitHost.TryStartAsync(_service, Options, 0, null, NullLoggerProvider.Instance, PeerClients.OnlyLoopbackIsLocal)
            ?? throw new InvalidOperationException("Port 0 is never in use.");
    }

    public async Task DisposeAsync()
    {
        await _host.DisposeAsync();
        await _service.DisposeAsync();
        _local.Dispose();
        _remote.Dispose();
        _releases.Dispose();
        _home.Dispose();
    }

    private protected Uri Url(string path) => new(_host.Endpoint, path);

    private protected static StringContent Json(object body) =>
        new(JsonSerializer.Serialize(body, new JsonSerializerOptions(JsonSerializerDefaults.Web)), Encoding.UTF8, "application/json");

    private protected static async Task<JsonNode> Node(HttpResponseMessage response) => JsonNode.Parse(await response.Content.ReadAsStringAsync())!;

    private protected async Task<JsonNode> GetAsync(string path)
    {
        using var response = await _local.GetAsync(Url(path));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await Node(response);
    }

    private protected async Task<(HttpStatusCode Status, JsonNode Body)> SendAsync(HttpMethod method, string path, object body, HttpClient? client = null)
    {
        using var request = new HttpRequestMessage(method, Url(path)) { Content = Json(body) };
        using var response = await (client ?? _local).SendAsync(request);
        return (response.StatusCode, await Node(response));
    }
}

public sealed class TacitApiTests : TacitApiTestBase
{
    [Fact]
    public async Task Status_answers_without_a_login_from_another_device()
    {
        using var response = await _remote.GetAsync(Url("/api/status"));
        var status = await Node(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("workstation", status["machine"]!.GetValue<string>());
        Assert.Equal(["memory", "raw"], status["repos"]!.AsArray().Select(repo => repo!["repo"]!.GetValue<string>()));
        Assert.Equal("configFile", status["embedding"]!["key"]!.GetValue<string>());
        Assert.True(status["clients"]![0]!["injected"]!.GetValue<bool>());
        Assert.DoesNotContain("embed-secret", status.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Guards_refuse_other_origins_foreign_hosts_and_non_json_writes()
    {
        using var origin = new HttpRequestMessage(HttpMethod.Get, Url("/api/status"));
        origin.Headers.TryAddWithoutValidation("Origin", "https://evil.example");
        using var refusedOrigin = await _local.SendAsync(origin);
        Assert.Equal(HttpStatusCode.Forbidden, refusedOrigin.StatusCode);

        using var host = new HttpRequestMessage(HttpMethod.Get, Url("/api/status"));
        host.Headers.Host = "evil.example";
        using var refusedHost = await _local.SendAsync(host);
        Assert.Equal(HttpStatusCode.Forbidden, refusedHost.StatusCode);

        using var text = await _local.PostAsync(Url("/api/pages"), new StringContent("{}", Encoding.UTF8, "text/plain"));
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, text.StatusCode);
    }

    [Fact]
    public async Task Removed_routes_are_not_found()
    {
        foreach (var path in new[] { "/mcp", "/api/session", "/api/backup", "/api/bindings" })
        {
            using var response = await _local.GetAsync(Url(path));
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    [Fact]
    public async Task Pages_are_written_read_updated_corroborated_and_listed()
    {
        var created = await SendAsync(HttpMethod.Post, "/api/pages", new { slug = "test-dec", type = "decision", title = "Test", tags = new[] { "app" }, body = "Use Valkey.", force = true });
        Assert.Equal(HttpStatusCode.OK, created.Status);
        Assert.Equal("written", created.Body["status"]!.GetValue<string>());

        var appended = await SendAsync(HttpMethod.Put, "/api/pages/test-dec", new { body = "Extra note.", append = true });
        Assert.Equal(HttpStatusCode.OK, appended.Status);
        var corroborated = await SendAsync(HttpMethod.Post, "/api/pages/test-dec/corroborate", new { sources = new[] { "raw:box/omp/2026-12/s1" } });
        Assert.Equal(HttpStatusCode.OK, corroborated.Status);

        var page = (await GetAsync("/api/pages/test-dec"))["text"]!.GetValue<string>();
        Assert.Contains("Use Valkey.", page, StringComparison.Ordinal);
        Assert.Contains("Extra note.", page, StringComparison.Ordinal);
        Assert.Contains("raw:box/omp/2026-12/s1", page, StringComparison.Ordinal);
        Assert.Contains("page: new test-dec", (await GetAsync("/api/pages/test-dec/history"))["text"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("test-dec", (await GetAsync("/api/pages?tag=app"))["pages"]![0]!["slug"]!.GetValue<string>());

        var again = await SendAsync(HttpMethod.Post, "/api/pages", new { slug = "test-dec", type = "decision", title = "Test", body = "Again." });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, again.Status);
        Assert.Equal("refused", again.Body["status"]!.GetValue<string>());

        using var missing = await _local.GetAsync(Url("/api/pages/missing"));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Workstreams_are_logged_shown_and_closed()
    {
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Post, "/api/workstreams/app/log", new { body = "done X" })).Status);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Put, "/api/workstreams/app/status", new { status = "done" })).Status);

        Assert.Contains("(workstation): done X", (await GetAsync("/api/workstreams/app"))["text"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("done", (await GetAsync("/api/workstreams?status=done"))["workstreams"]![0]!["status"]!.GetValue<string>());
        Assert.Empty((await GetAsync("/api/workstreams?status=active"))["workstreams"]!.AsArray());
    }

    [Fact]
    public async Task Rules_go_through_review_and_show_by_machine_and_client()
    {
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Post, "/api/rules", new { section = "defaults", body = "always use X", force = true })).Status);
        var candidates = (await GetAsync("/api/candidates"))["candidates"]!.AsArray();
        Assert.Equal(1, candidates.Single()!["number"]!.GetValue<int>());
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Post, "/api/candidates/approve", new { numbers = new[] { 1 } })).Status);
        Assert.Contains("always use X", (await GetAsync("/api/persona"))["text"]!.GetValue<string>(), StringComparison.Ordinal);

        static string[] Rules(JsonNode view) => view["sections"]![0]!["rules"]!.AsArray().Select(rule => rule!.GetValue<string>()).ToArray();
        Assert.Equal(["Use apt.", "{omp} Keep output short.", "{agy} Use the browser."], Rules(await GetAsync("/api/rules/linux")));
        Assert.Equal(["Use apt.", "Keep output short."], Rules(await GetAsync("/api/rules/linux?client=omp")));
        Assert.Equal(["Use apt."], Rules(await GetAsync("/api/rules/linux?client=claude")));
        Assert.Equal(4, Rules(await GetAsync("/api/rules/linux?all=true")).Length);
        Assert.Equal("linux", (await GetAsync("/api/rules"))["domains"]![0]!["domain"]!.GetValue<string>());
    }

    [Fact]
    public async Task Transcripts_are_listed_and_read_in_pages()
    {
        var session = (await GetAsync("/api/raw?client=claude"))["sessions"]![0]!;
        Assert.Equal(("workstation/claude/2026-10/s1", 60), (session["id"]!.GetValue<string>(), session["entries"]!.GetValue<int>()));

        var first = await GetAsync("/api/raw/lines?id=workstation/claude/2026-10/s1&limit=10");
        Assert.Equal(10, first["lines"]!.AsArray().Count);
        var range = await GetAsync("/api/raw/lines?id=" + Uri.EscapeDataString("raw:workstation/claude/2026-10/s1#L40-52"));
        Assert.Equal((40, 52), (range["from"]!.GetValue<int>(), range["to"]!.GetValue<int>()));
        Assert.Contains("line 40", range["lines"]![0]!.GetValue<string>(), StringComparison.Ordinal);

        using var missing = await _local.GetAsync(Url("/api/raw/lines?id=workstation/claude/2026-10/none"));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Search_answers_with_text_and_items()
    {
        await SendAsync(HttpMethod.Post, "/api/pages", new { slug = "cache", type = "decision", title = "Cache", body = "Use Valkey for the cache.", force = true });

        var (status, answer) = await SendAsync(HttpMethod.Post, "/api/search", new { query = "Valkey cache" });

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("cache", answer["items"]![0]!["source"]!.GetValue<string>());
        Assert.Contains("[page cache]", answer["text"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(HttpMethod.Post, "/api/search", new { query = " " })).Status);
    }

    [Fact]
    public async Task Config_hides_keys_keeps_them_on_save_and_is_changed_from_this_machine_only()
    {
        var config = await GetAsync("/api/config");
        var text = config["text"]!.GetValue<string>();
        Assert.DoesNotContain("embed-secret", text, StringComparison.Ordinal);
        Assert.Contains(ConfigText.Mask, text, StringComparison.Ordinal);

        var edited = text.Replace("name: workstation", "name: workstation\n  description: Main box", StringComparison.Ordinal);
        var remote = await SendAsync(HttpMethod.Put, "/api/config", new { hash = config["hash"]!.GetValue<string>(), text = edited }, _remote);
        Assert.Equal(HttpStatusCode.Forbidden, remote.Status);

        var saved = await SendAsync(HttpMethod.Put, "/api/config", new { hash = config["hash"]!.GetValue<string>(), text = edited });
        Assert.Equal(HttpStatusCode.OK, saved.Status);
        Assert.Contains("Restart", saved.Body["message"]!.GetValue<string>(), StringComparison.Ordinal);
        var file = File.ReadAllText(Path.Combine(_home.TacitHome, "config.yaml"));
        Assert.Contains("apiKey: embed-secret", file, StringComparison.Ordinal);
        Assert.Contains("description: Main box", file, StringComparison.Ordinal);

        var stale = await SendAsync(HttpMethod.Put, "/api/config", new { hash = config["hash"]!.GetValue<string>(), text = edited });
        Assert.Equal(HttpStatusCode.Conflict, stale.Status);
        var invalid = await SendAsync(HttpMethod.Put, "/api/config", new { hash = saved.Body["hash"]!.GetValue<string>(), text = edited + "\nbackup:\n  keep: 3\n" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.Status);
    }

    [Fact]
    public async Task Sync_scan_and_reindex_answer()
    {
        var sync = await SendAsync(HttpMethod.Post, "/api/sync", new { repo = "memory" });
        Assert.Equal("local", sync.Body["repos"]![0]!["state"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Post, "/api/raw/scan", new { dryRun = true })).Status);
        var reindex = await SendAsync(HttpMethod.Post, "/api/reindex", new { });
        Assert.Equal(1, reindex.Body["transcripts"]!.GetValue<int>());
    }


    [Fact]
    public async Task A_page_rebinding_its_name_to_this_address_is_refused_from_another_device()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Url("/api/status"));
        request.Headers.Host = "evil.example:" + _host.Endpoint.Port;
        request.Headers.TryAddWithoutValidation("Origin", "http://evil.example:" + _host.Endpoint.Port);
        using var response = await _remote.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Allowed_hosts_accept_configured_names_from_another_device_and_still_refuse_others()
    {
        await using var host = await TacitHost.TryStartAsync(
            _service, Options, 0, null, NullLoggerProvider.Instance, PeerClients.OnlyLoopbackIsLocal, ["dev-box", "dev-box.tailnet.ts.net"]);
        var port = host!.Endpoint.Port;

        using var allowed = new HttpRequestMessage(HttpMethod.Get, new Uri(host.Endpoint, "/api/status"));
        allowed.Headers.Host = $"DEV-BOX:{port}";
        allowed.Headers.TryAddWithoutValidation("Origin", $"http://DEV-BOX:{port}");
        using var allowedResponse = await _remote.SendAsync(allowed);

        using var unknown = new HttpRequestMessage(HttpMethod.Get, new Uri(host.Endpoint, "/api/status"));
        unknown.Headers.Host = $"evil.example:{port}";
        unknown.Headers.TryAddWithoutValidation("Origin", $"http://evil.example:{port}");
        using var unknownResponse = await _remote.SendAsync(unknown);

        Assert.Equal(HttpStatusCode.OK, allowedResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, unknownResponse.StatusCode);
    }

    [Fact]
    public async Task A_body_without_a_required_field_is_a_bad_request()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(HttpMethod.Post, "/api/search", new { })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(HttpMethod.Post, "/api/workstreams/app/log", new { })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(HttpMethod.Post, "/api/candidates/approve", new { })).Status);
    }

    [Fact]
    public async Task Supersede_deprecates_the_old_page_and_reject_drops_a_candidate()
    {
        await SendAsync(HttpMethod.Post, "/api/pages", new { slug = "old", type = "decision", title = "Old", body = "Use Redis.", force = true });

        var superseded = await SendAsync(HttpMethod.Post, "/api/pages/old/supersede", new { slug = "new", type = "decision", title = "New", body = "Use Valkey." });

        Assert.Equal(HttpStatusCode.OK, superseded.Status);
        Assert.Equal(["new"], (await GetAsync("/api/pages"))["pages"]!.AsArray().Select(page => page!["slug"]!.GetValue<string>()));
        Assert.Equal(2, (await GetAsync("/api/pages?deprecated=true"))["pages"]!.AsArray().Count);

        await SendAsync(HttpMethod.Post, "/api/rules", new { section = "must", body = "never push to main", force = true });
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Post, "/api/candidates/reject", new { numbers = new[] { 1 } })).Status);
        Assert.Empty((await GetAsync("/api/candidates"))["candidates"]!.AsArray());
    }

    [Fact]
    public async Task Update_check_answers_with_the_latest_release()
    {
        _releases.Latest("v9.1.0");

        Assert.Equal("9.1.0", (await GetAsync("/api/update-check"))["latestVersion"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("../../etc/x/y")]
    [InlineData("a/b/c/..")]
    [InlineData("a\\..\\../b/c/d")]
    [InlineData("C:\\Users/u/.claude/s")]
    public async Task Transcript_ids_cannot_leave_raw(string id)
    {
        using var response = await _local.GetAsync(Url("/api/raw/lines?id=" + Uri.EscapeDataString(id)));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Logs_list_the_days_and_read_a_day_from_an_entry_on()
    {
        var logs = Path.Combine(_home.TacitHome, "logs");
        Directory.CreateDirectory(logs);
        File.WriteAllText(Path.Combine(logs, "tacit-20261101.log"), "2026-11-01 09:15:02.031 +08:00 INF started\n2026-11-01 09:16:00.000 +08:00 WRN listener failed\n");

        var days = await GetAsync("/api/logs");
        var tail = await GetAsync("/api/logs/2026-11-01?after=1");
        using var missing = await _local.GetAsync(Url("/api/logs/2026-10-01"));

        Assert.Equal("2026-11-02", days["today"]!.GetValue<string>());
        Assert.Equal(["2026-11-01"], days["dates"]!.AsArray().Select(day => day!.GetValue<string>()));
        Assert.Equal(["listener failed"], tail["entries"]!.AsArray().Select(entry => entry!["message"]!.GetValue<string>()));
        Assert.Equal("warning", tail["entries"]![0]!["level"]!.GetValue<string>());
        Assert.Equal(2, tail["next"]!.GetValue<int>());
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task An_extra_address_is_served_beside_loopback()
    {
        if (!OperatingSystem.IsLinux())
            return; // Only Linux routes all of 127.0.0.0/8 to loopback.
        await using var host = await TacitHost.TryStartAsync(_service, Options, 0, IPAddress.Parse("127.0.0.2"), NullLoggerProvider.Instance, PeerClients.OnlyLoopbackIsLocal);
        var port = host!.Endpoint.Port;
        using var http = new HttpClient();

        using var loopback = await http.GetAsync($"http://127.0.0.1:{port}/api/status");
        // A loopback peer must name a loopback host, whichever address it connected to.
        using var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.2:{port}/api/status");
        request.Headers.Host = $"127.0.0.1:{port}";
        using var extra = await http.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, loopback.StatusCode);
        Assert.Equal(HttpStatusCode.OK, extra.StatusCode);
        Assert.Null(_service.ListenerProblem);
    }

    [Fact]
    public async Task An_extra_address_that_cannot_be_listened_on_leaves_loopback_serving()
    {
        await using var host = await TacitHost.TryStartAsync(_service, Options, 0, IPAddress.Parse("192.0.2.123"), NullLoggerProvider.Instance, PeerClients.OnlyLoopbackIsLocal);

        Assert.NotNull(host);
        using var response = await _local.GetAsync(new Uri(host.Endpoint, "/api/status"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("192.0.2.123", (await Node(response))["listener"]!.GetValue<string>(), StringComparison.Ordinal);
    }
}

public sealed class OpenApiTests : TacitApiTestBase
{
    private const string UpdateVariable = "TACIT_UPDATE_OPENAPI";

    [Fact]
    public async Task The_document_matches_the_snapshot_and_has_no_v1_routes()
    {
        var json = await _local.GetStringAsync(Url("/api/openapi.json"));
        var document = JsonNode.Parse(json)!;
        var paths = document["paths"]!.AsObject().Select(path => path.Key).ToList();

        Assert.Contains("/api/update-check", paths);
        Assert.Contains("/api/pages/{slug}/supersede", paths);
        foreach (var removed in new[] { "/api/session", "/api/access-password", "/api/backup", "/api/restore", "/api/consolidation", "/api/prompts", "/api/recall/trace", "/api/bindings", "/api/sync/preview", "/api/sync/side" })
            Assert.DoesNotContain(paths, path => path.StartsWith(removed, StringComparison.Ordinal));
        Assert.DoesNotContain("\"401\"", json, StringComparison.Ordinal);

        var canonical = document.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }).ReplaceLineEndings("\n");
        var snapshot = Path.Combine(RepositoryRoot(), "web", "openapi.json");
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(UpdateVariable)))
        {
            File.WriteAllText(snapshot, canonical + "\n");
            return;
        }
        Assert.True(
            JsonNode.Parse(File.ReadAllText(snapshot))!.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }).ReplaceLineEndings("\n") == canonical,
            $"The API document no longer matches {snapshot}. If the change is intended, run this test with {UpdateVariable}=1.");
    }

    private static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "TacitMemory.slnx")))
                return dir.FullName;
        }
        throw new InvalidOperationException("The solution folder was not found above the test assembly.");
    }
}
