using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using TacitMemory.Core;
using TacitMemory.Core.Tests;
using TacitMemory.Host.Api;

namespace TacitMemory.Host.Tests;

public sealed class ManagementApiTests : HostTestBase
{
    protected override bool NarrowLoopback => false;
    private protected override ModelDouble CreateModels() => new() { EmbeddingDown = true, RerankDown = true };

    [Fact]
    public async Task Status_serializes_camel_case_json_with_models_secrets_and_logs()
    {
        using var response = await Local.GetAsync(Url("/api/status"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var text = await response.Content.ReadAsStringAsync();

        foreach (var fragment in new[] { "\"uptimeSeconds\":", "\"state\":\"available\"", "\"warnings\":0", "\"errors\":0", "models.reranker.apiKey" })
            Assert.Contains(fragment, text, StringComparison.Ordinal);
        Assert.DoesNotContain("test-key", text, StringComparison.Ordinal);

        var report = JsonSerializer.Deserialize<StatusReport>(text, ManagementApiJson.Options)!;
        Assert.True(report.Service!.Running);
        Assert.Equal(Host.Endpoint, report.Service.Endpoint);
        Assert.Equal(["embedding", "reranker", "decision"], report.Models!.Items.Select(i => i.Role));
        Assert.NotNull(report.Logs);
        Assert.Null(report.Config);

        var secrets = report.Secrets!;
        Assert.Equal(["models.embedding.apiKey", "models.reranker.apiKey", "models.decision.apiKey"], secrets.Items.Select(i => i.Key));
        Assert.Null(secrets.Items.Single(i => i.Key == "models.embedding.apiKey").Source);
        Assert.Equal(SecretSource.ConfigFile, secrets.Items.Single(i => i.Key == "models.decision.apiKey").Source);
        Assert.Contains(secrets.Lines, l => l.StartsWith("models.embedding.apiKey", StringComparison.Ordinal) && l.Contains("未设置", StringComparison.Ordinal));
        Assert.DoesNotContain(((IStatusColumn)secrets).LineLevels(), level => level is not null);
    }

    [Fact]
    public async Task Status_json_reports_unconfigured_models()
    {
        using var home = new TestHome();
        using var models = new ModelDouble();
        home.InitReady(models: models);
        File.WriteAllText(
            Path.Combine(home.TacitHome, "config.yaml"),
            $"language: zh\nmodels:\n  embedding: {{ url: '{models.EmbeddingUrl}', model: double-embedding }}\n");
        using var service = home.Tacit().OpenService(_ => { }, Logs);
        await using var host = await ServiceHost.TryStartAsync(service, port: 0, NullLoggerProvider.Instance)
            ?? throw new InvalidOperationException("Port 0 is never in use.");

        var text = await Local.GetStringAsync(new Uri($"http://127.0.0.1:{host.Endpoint.Port}/api/status"));
        Assert.Contains("\"unconfigured\"", text, StringComparison.Ordinal);
        var items = JsonSerializer.Deserialize<StatusReport>(text, ManagementApiJson.Options)!.Models!.Items;
        Assert.Equal(ModelState.Available, items.Single(i => i.Role == "embedding").State);
        Assert.Equal(ModelState.Unconfigured, items.Single(i => i.Role == "reranker").State);
        Assert.Equal(ModelState.Unconfigured, items.Single(i => i.Role == "decision").State);
    }

    [Fact]
    public async Task Local_origin_guard_logging_and_mcp_exemption()
    {
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(Local, new HttpRequestMessage(HttpMethod.Get, Url("/api/status")))).Status);

        using var same = new HttpRequestMessage(HttpMethod.Get, Url("/api/status"));
        same.Headers.TryAddWithoutValidation("Origin", $"http://127.0.0.1:{Port}");
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(Local, same)).Status);

        foreach (var bad in new[] { "https://evil.example", $"http://localhost:{Port}", "null" })
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, Url("/api/backups"));
            req.Headers.TryAddWithoutValidation("Origin", bad);
            var (status, text) = await SendAsync(Local, req);
            Assert.Equal(HttpStatusCode.Forbidden, status);
            Assert.Equal(["error", "message"], JsonDocument.Parse(text).RootElement.EnumerateObject().Select(p => p.Name));
            var error = ReadError(text);
            Assert.Equal(TacitError.ApiOriginRefused, error.Error);
            Assert.False(string.IsNullOrWhiteSpace(error.Message));
        }

        await Logs.WaitForAsync(entry => entry.Message.Contains("/api/backups", StringComparison.Ordinal));
        Assert.DoesNotContain(Logs.Entries, entry => entry.Message.Contains("/api/status", StringComparison.Ordinal));
        var logged = Logs.Entries.First(entry => entry.Message.Contains("/api/backups", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Information, logged.Level);
        Assert.Contains("403", logged.Message, StringComparison.Ordinal);

        using var mcp = new HttpRequestMessage(HttpMethod.Get, Url("/mcp"));
        mcp.Headers.TryAddWithoutValidation("Origin", "https://evil.example");
        mcp.Headers.Host = "evil.example";
        var (mcpStatus, _) = await SendAsync(Local, mcp);
        Assert.NotEqual(HttpStatusCode.Forbidden, mcpStatus);
        Assert.NotEqual(HttpStatusCode.UnsupportedMediaType, mcpStatus);
    }

    [Theory]
    [InlineData("evil.example", false)]
    [InlineData("127.0.0.1.evil.example", false)]
    [InlineData("localhost.evil.example", false)]
    [InlineData("127.0.0.2", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("[::2]", false)]
    [InlineData("127.0.0.1", true)]
    [InlineData("127.0.0.1:1", true)]
    [InlineData("localhost", true)]
    [InlineData("LOCALHOST:65535", true)]
    [InlineData("[::1]", true)]
    [InlineData("[::1]:8080", true)]
    public async Task Host_guard_accepts_only_loopback_names_on_local_requests(string host, bool allowed)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Url("/api/status"));
        request.Headers.Host = host;
        var (status, text) = await SendAsync(Local, request);

        if (allowed)
            Assert.Equal(HttpStatusCode.OK, status);
        else
            Assert.Equal((HttpStatusCode.Forbidden, TacitError.ApiHostRefused), (status, ReadError(text).Error));
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    public async Task Non_json_writes_are_415_while_json_post_passes_guard_to_routing(string method)
    {
        using var nonJson = new HttpRequestMessage(HttpMethod.Parse(method), Url("/api/status")) { Content = new StringContent("{}", Encoding.UTF8, "text/plain") };
        var (status, text) = await SendAsync(Local, nonJson);
        Assert.Equal((HttpStatusCode.UnsupportedMediaType, TacitError.ApiContentTypeRefused), (status, ReadError(text).Error));

        // /api/status takes GET only, so passing the guard yields 405 Method Not Allowed.
        using var json = new HttpRequestMessage(HttpMethod.Post, Url("/api/status")) { Content = RawJson("{}") };
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await SendAsync(Local, json)).Status);
    }

    [Fact]
    public async Task Reindex_rebuilds_index_and_returns_json_report()
    {
        var written = await Service.Tools.WritePageAsync(new WritePageRequest
        {
            Op = "create",
            Type = ToolValues.PageTypes.Work,
            Page = "alpha/backup",
            Title = "备份",
            Aliases = ["备份的坑", "备份问题"],
            Sections = [new("要点", "每日自动备份到 zip")],
        });
        Assert.False(written.IsError, written.Text);

        using var response = await PostRawAsync("/api/reindex", "{}");
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("\"skippedFiles\":[]", text);
        Assert.Contains("\"elapsedMilliseconds\":", text);
        var result = JsonSerializer.Deserialize<ReindexResult>(text, ManagementApiJson.Options)!;
        Assert.True(result.Units > 0);
        Assert.True(result.VectorsPending);
        Assert.Contains("向量将在模型恢复后补齐", result.Report);
    }

    [Fact]
    public async Task Backup_writes_default_and_custom_directories_and_rejects_overwrite_or_unconfigured_remote()
    {
        using (var first = await PostRawAsync("/api/backup", """{ "target": "local" }"""))
        {
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            var result = await ReadJsonAsync<BackupResult>(first);
            Assert.Equal(Path.Combine(Home.TacitHome, "backups", "manual-2026-11-02-100000.zip"), result.Location);
            Assert.True(File.Exists(result.Location));
            Assert.Equal(new FileInfo(result.Location).Length, result.Bytes);
        }

        using (var duplicate = await PostRawAsync("/api/backup", """{ "target": "local" }"""))
            Assert.Equal((HttpStatusCode.Conflict, TacitError.BackupExists), (duplicate.StatusCode, (await ReadJsonAsync<ApiError>(duplicate)).Error));

        var directory = Path.Combine(Home.Root, "usb");
        using (var custom = await PostJsonAsync("/api/backup", new BackupBody { Target = BackupTarget.Local, To = directory }))
        {
            Assert.Equal(HttpStatusCode.OK, custom.StatusCode);
            var result = await ReadJsonAsync<BackupResult>(custom);
            Assert.Equal(Path.Combine(directory, "manual-2026-11-02-100000.zip"), result.Location);
            Assert.True(File.Exists(result.Location));
        }

        using var remote = await PostRawAsync("/api/backup", """{ "target": "remote" }""");
        var error = await ReadJsonAsync<ApiError>(remote);
        Assert.Equal((HttpStatusCode.Conflict, TacitError.CloudBackupNotConfigured), (remote.StatusCode, error.Error));
        Assert.Contains("未配置云端备份", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "target": "local", "to": "backups" }""")]
    [InlineData("""{ "target": "elsewhere" }""")]
    [InlineData("""{ }""")]
    public async Task Invalid_backup_request_returns_400_with_error_body(string json)
    {
        using var response = await PostRawAsync("/api/backup", json);
        var error = await ReadJsonAsync<ApiError>(response);
        Assert.Equal((HttpStatusCode.BadRequest, TacitError.RequestInvalid), (response.StatusCode, error.Error));
        Assert.False(string.IsNullOrWhiteSpace(error.Message));
    }

    [Theory]
    [InlineData("2026-07-28")]
    [InlineData("2025-11-25")]
    public async Task Connected_mcp_client_is_recorded_in_status_without_version(string protocolVersion)
    {
        await using var client = await ConnectAsync(Declared(protocolVersion));
        await client.ListToolsAsync();

        var text = await Local.GetStringAsync(Url("/api/status"));
        var recorded = Assert.Single(JsonSerializer.Deserialize<StatusReport>(text, ManagementApiJson.Options)!.Clients!.Items);
        Assert.Equal(("probe-client", protocolVersion), (recorded.Name, recorded.ProtocolVersion));
        Assert.DoesNotContain("\"version\":\"1.2.3\"", text, StringComparison.Ordinal);
        Assert.Equal(["elicitation"], recorded.Capabilities);
        Assert.Equal(["io.example/tasks"], recorded.Extensions);
        Assert.Contains("\"extensions\":[\"io.example/tasks\"]", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Recorded_client_deduplicates_logs_and_survives_restart()
    {
        await using (var first = await ConnectAsync(Declared("2026-07-28")))
        {
            await first.ListToolsAsync();
            await first.ListToolsAsync();
        }
        await using (var again = await ConnectAsync(Declared("2026-07-28")))
            await again.ListToolsAsync();
        Assert.Equal(1, Logs.Entries.Count(entry => entry.Message.Contains("probe-client", StringComparison.Ordinal)));

        var changed = Declared("2026-07-28");
        changed.Capabilities!.Experimental = new Dictionary<string, object> { ["io.example/experiment"] = EmptyObject() };
        await using (var third = await ConnectAsync(changed))
            await third.ListToolsAsync();
        Assert.Equal(2, Logs.Entries.Count(entry => entry.Message.Contains("probe-client", StringComparison.Ordinal)));

        await RestartAsync();
        Assert.Equal("probe-client", Assert.Single((await GetJsonAsync<StatusReport>("/api/status")).Clients!.Items).Name);
    }

    private static McpClientOptions Declared(string protocolVersion) => new()
    {
        ProtocolVersion = protocolVersion,
        ClientInfo = new Implementation { Name = "probe-client", Version = "1.2.3" },
        Capabilities = new ClientCapabilities
        {
            Elicitation = new ElicitationCapability(),
            Extensions = new Dictionary<string, object> { ["io.example/tasks"] = EmptyObject() },
        },
    };

    private static JsonElement EmptyObject() => JsonDocument.Parse("{}").RootElement.Clone();

    private Task<McpClient> ConnectAsync(McpClientOptions options) => McpClient.CreateAsync(
        new HttpClientTransport(new HttpClientTransportOptions { Endpoint = Host.Endpoint, TransportMode = HttpTransportMode.StreamableHttp }),
        options);
}

public sealed class ManagementErrorTests : HostTestBase
{
    protected override bool NarrowLoopback => false;
    private protected override ModelDouble CreateModels() => new();

    [Fact]
    public async Task Errors_return_json_bodies_without_internal_exception_names()
    {
        var blocker = Path.Combine(Home.Root, "not-a-directory");
        File.WriteAllText(blocker, "occupied");
        using var fsResp = await PostJsonAsync("/api/backup", new { target = "local", to = blocker });
        Assert.Equal(HttpStatusCode.InternalServerError, fsResp.StatusCode);
        Assert.Equal("application/json; charset=utf-8", fsResp.Content.Headers.ContentType?.ToString());
        var fsError = await ReadJsonAsync<ApiError>(fsResp);
        Assert.Equal(TacitError.FileSystemFailed, fsError.Error);
        Assert.Contains(blocker, fsError.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("IOException", fsError.Message, StringComparison.Ordinal);

        var missing = Path.Combine(Home.Root, "missing.zip");
        using var missingResp = await PostJsonAsync("/api/restore", new { path = missing, config = false, preview = true });
        var missingError = await ReadJsonAsync<ApiError>(missingResp);
        Assert.Equal((HttpStatusCode.BadRequest, TacitError.RequestInvalid), (missingResp.StatusCode, missingError.Error));
        Assert.Contains(missing, missingError.Message, StringComparison.Ordinal);

        using var badJsonResp = await PostRawAsync("/api/backup", "{\"target\": 5}");
        var badJsonError = await ReadJsonAsync<ApiError>(badJsonResp);
        Assert.Equal((HttpStatusCode.BadRequest, TacitError.RequestInvalid), (badJsonResp.StatusCode, badJsonError.Error));
        Assert.Contains("target", badJsonError.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("JsonException", badJsonError.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("System.", badJsonError.Message, StringComparison.Ordinal);
    }
}
