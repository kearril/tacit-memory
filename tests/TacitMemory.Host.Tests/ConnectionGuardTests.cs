using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using TacitMemory.Core;

namespace TacitMemory.Host.Tests;

public sealed class ConnectionGuardTests(ReadOnlyHostFixture fixture) : IClassFixture<ReadOnlyHostFixture>
{
    private Uri Url(string path) => fixture.Url(path);

    public static TheoryData<string, string> ProtectedApiRoutes() => new()
    {
        { "GET", "/api/status" }, { "GET", "/api/openapi.json" }, { "GET", "/api/activity" },
        { "GET", "/api/backups" }, { "GET", "/api/bindings" }, { "POST", "/api/bindings" },
        { "DELETE", "/api/bindings/omp" }, { "GET", "/api/config" }, { "PUT", "/api/config" },
        { "GET", "/api/consolidation" }, { "GET", "/api/logs" }, { "GET", "/api/logs/2026-11-02" },
        { "GET", "/api/memory/persona" }, { "GET", "/api/memory/pages" }, { "GET", "/api/memory/pages/ops/rollback" },
        { "GET", "/api/memory/workstreams" }, { "GET", "/api/memory/workstreams/ops" },
        { "GET", "/api/memory/activity" }, { "GET", "/api/memory/activity/2026-10" },
        { "POST", "/api/probe" }, { "GET", "/api/prompts" }, { "PUT", "/api/prompts/skill" },
        { "DELETE", "/api/prompts/skill" }, { "POST", "/api/prompts/skill/check" },
        { "POST", "/api/recall/trace" }, { "POST", "/api/reindex" }, { "POST", "/api/backup" },
        { "POST", "/api/restore" }, { "PUT", "/api/access-password" }, { "DELETE", "/api/access-password" },
        { "GET", "/api/no-such-endpoint" },
    };

    [Theory]
    [MemberData(nameof(ProtectedApiRoutes))]
    public async Task Remote_request_without_session_is_401_with_api_error_body(string method, string path)
    {
        var httpMethod = HttpMethod.Parse(method);
        using var request = new HttpRequestMessage(httpMethod, Url(path));
        if (httpMethod == HttpMethod.Post || httpMethod == HttpMethod.Put)
            request.Content = new StringContent("{}", Encoding.UTF8, "application/json");

        var (status, text) = await RequestJson.SendAsync(fixture.Remote, request);

        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Equal(["error", "message"], JsonDocument.Parse(text).RootElement.EnumerateObject().Select(p => p.Name));
        var error = RequestJson.ReadError(text);
        Assert.Equal(TacitError.ApiUnauthorized, error.Error);
        Assert.False(string.IsNullOrWhiteSpace(error.Message));
    }

    [Fact]
    public async Task Local_connection_reaches_api_and_mcp_without_login()
    {
        var (apiStatus, _) = await RequestJson.SendAsync(fixture.Local, new HttpRequestMessage(HttpMethod.Get, Url("/api/status")));
        var (mcpStatus, _) = await RequestJson.SendAsync(fixture.Local, new HttpRequestMessage(HttpMethod.Get, Url("/mcp")));

        Assert.Equal(HttpStatusCode.OK, apiStatus);
        Assert.NotEqual(HttpStatusCode.Forbidden, mcpStatus);
        Assert.NotEqual(HttpStatusCode.Unauthorized, mcpStatus);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("POST")]
    public async Task Remote_connection_is_refused_at_mcp_with_403(string method)
    {
        var httpMethod = HttpMethod.Parse(method);
        using var request = new HttpRequestMessage(httpMethod, Url("/mcp"));
        if (httpMethod == HttpMethod.Post)
            request.Content = new StringContent("{}", Encoding.UTF8, "application/json");

        var (status, text) = await RequestJson.SendAsync(fixture.Remote, request);

        Assert.Equal(HttpStatusCode.Forbidden, status);
        var error = RequestJson.ReadError(text);
        Assert.Equal(TacitError.McpRemoteRefused, error.Error);
        Assert.False(string.IsNullOrWhiteSpace(error.Message));
    }

    [Fact]
    public async Task Remote_guards_run_before_session_check_and_log_401_once()
    {
        using var foreignHost = new HttpRequestMessage(HttpMethod.Get, Url("/api/status"));
        foreignHost.Headers.Host = "evil.example";
        var (hostStatus, hostText) = await RequestJson.SendAsync(fixture.Remote, foreignHost);
        Assert.Equal(HttpStatusCode.Unauthorized, hostStatus);
        Assert.Equal(TacitError.ApiUnauthorized, RequestJson.ReadError(hostText).Error);

        using var ownOrigin = new HttpRequestMessage(HttpMethod.Get, Url("/api/status"));
        ownOrigin.Headers.TryAddWithoutValidation("Origin", $"http://127.0.0.1:{fixture.Port}");
        Assert.Equal(HttpStatusCode.Unauthorized, (await RequestJson.SendAsync(fixture.Remote, ownOrigin)).Status);

        using var foreignOrigin = new HttpRequestMessage(HttpMethod.Get, Url("/api/status"));
        foreignOrigin.Headers.TryAddWithoutValidation("Origin", "https://evil.example");
        var (originStatus, originText) = await RequestJson.SendAsync(fixture.Remote, foreignOrigin);
        Assert.Equal(HttpStatusCode.Forbidden, originStatus);
        Assert.Equal(TacitError.ApiOriginRefused, RequestJson.ReadError(originText).Error);

        foreach (var (method, path) in new[] { (HttpMethod.Post, "/api/reindex"), (HttpMethod.Put, "/api/status") })
        {
            using var nonJson = new HttpRequestMessage(method, Url(path)) { Content = new StringContent("{}", Encoding.UTF8, "text/plain") };
            var (ctStatus, ctText) = await RequestJson.SendAsync(fixture.Remote, nonJson);
            Assert.Equal(HttpStatusCode.UnsupportedMediaType, ctStatus);
            Assert.Equal(TacitError.ApiContentTypeRefused, RequestJson.ReadError(ctText).Error);
        }

        const string uniquePath = "/api/no-such-logged-endpoint";
        await RequestJson.SendAsync(fixture.Remote, new HttpRequestMessage(HttpMethod.Get, Url(uniquePath)));
        await fixture.Logs.WaitForAsync(entry => entry.Message.Contains(uniquePath, StringComparison.Ordinal));
        var line = Assert.Single(fixture.Logs.Entries, entry => entry.Message.Contains(uniquePath, StringComparison.Ordinal));
        Assert.Contains("401", line.Message, StringComparison.Ordinal);

        var (otherStatus, otherText) = await RequestJson.SendAsync(fixture.Remote, new HttpRequestMessage(HttpMethod.Get, Url("/no-such-path")));
        Assert.Equal(HttpStatusCode.Forbidden, otherStatus);
        Assert.Equal(TacitError.RemotePathRefused, RequestJson.ReadError(otherText).Error);
    }

    [Theory]
    [InlineData("/API/status")]
    [InlineData("/Api/openapi.json")]
    [InlineData("/aPi/status")]
    [InlineData("/MCP")]
    [InlineData("/Mcp")]
    public async Task Remote_connection_is_refused_on_mixed_case_prefixes(string path)
    {
        var (status, _) = await RequestJson.SendAsync(fixture.Remote, new HttpRequestMessage(HttpMethod.Get, Url(path)));
        Assert.True(status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden, $"{path} answered {(int)status}");
    }

    [Fact]
    public async Task Mixed_case_paths_enforce_remote_refusal_and_local_guards()
    {
        using var reindex = new HttpRequestMessage(HttpMethod.Post, Url("/Api/reindex")) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
        var (reindexStatus, _) = await RequestJson.SendAsync(fixture.Remote, reindex);
        Assert.True(reindexStatus is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden, $"answered {(int)reindexStatus}");
        Assert.DoesNotContain(fixture.Logs.Entries, entry => entry.Message.Contains("维护操作结束：reindex", StringComparison.Ordinal));

        using var badOrigin = new HttpRequestMessage(HttpMethod.Get, Url("/API/status"));
        badOrigin.Headers.TryAddWithoutValidation("Origin", "https://evil.example");
        var (oStatus, oText) = await RequestJson.SendAsync(fixture.Local, badOrigin);
        Assert.Equal(HttpStatusCode.Forbidden, oStatus);
        Assert.Equal(TacitError.ApiOriginRefused, RequestJson.ReadError(oText).Error);

        using var badHost = new HttpRequestMessage(HttpMethod.Get, Url("/API/status"));
        badHost.Headers.Host = "evil.example";
        var (hStatus, hText) = await RequestJson.SendAsync(fixture.Local, badHost);
        Assert.Equal(HttpStatusCode.Forbidden, hStatus);
        Assert.Equal(TacitError.ApiHostRefused, RequestJson.ReadError(hText).Error);

        using var badType = new HttpRequestMessage(HttpMethod.Post, Url("/API/backup")) { Content = new StringContent("{}", Encoding.UTF8, "text/plain") };
        var (tStatus, tText) = await RequestJson.SendAsync(fixture.Local, badType);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, tStatus);
        Assert.Equal(TacitError.ApiContentTypeRefused, RequestJson.ReadError(tText).Error);
    }

    [Theory]
    [InlineData("/api/status/")]
    [InlineData("/api//status")]
    [InlineData("//api/status")]
    [InlineData("/%61pi/status")]
    [InlineData("/%41PI/status")]
    [InlineData("/api%2Fstatus")]
    [InlineData("/apix/status")]
    [InlineData("/api/../api/status")]
    [InlineData("/ui/../api/status")]
    [InlineData("/mcp/")]
    [InlineData("/MCP/")]
    [InlineData("/mcpx")]
    [InlineData("/%6Dcp")]
    [InlineData("/no-such-path")]
    public async Task Remote_raw_request_gets_no_answer_from_api_or_mcp_regardless_of_path_spelling(string target)
    {
        // Sent over raw TCP so HttpClient does not normalize dot segments or percent-encoding first.
        var status = await RawStatusAsync(target, PeerClients.RemoteAddress);
        Assert.True(status is 401 or 403 or 404, $"{target} answered {status}");
    }

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("127.0.0.5", true)]
    [InlineData("::1", true)]
    [InlineData("::ffff:127.0.0.1", true)]
    [InlineData("::ffff:127.0.0.5", true)]
    [InlineData("192.0.2.10", false)]
    [InlineData("::ffff:192.0.2.10", false)]
    [InlineData("2001:db8::1", false)]
    public void IsLoopback_classifies_loopback_and_remote_addresses(string address, bool expected) =>
        Assert.Equal(expected, ServiceHost.IsLoopback(IPAddress.Parse(address)));

    private async Task<int> RawStatusAsync(string target, IPAddress from)
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.Bind(new IPEndPoint(from, 0));
        await socket.ConnectAsync(IPAddress.Loopback, fixture.Port);
        await socket.SendAsync(Encoding.ASCII.GetBytes($"GET {target} HTTP/1.1\r\nHost: 127.0.0.1:{fixture.Port}\r\nConnection: close\r\n\r\n"));

        var reply = new StringBuilder();
        var buffer = new byte[1024];
        while (!reply.ToString().Contains("\r\n", StringComparison.Ordinal))
        {
            var read = await socket.ReceiveAsync(buffer);
            if (read == 0)
                break;
            reply.Append(Encoding.ASCII.GetString(buffer, 0, read));
        }
        return int.Parse(reply.ToString().Split(' ')[1]);
    }
}
