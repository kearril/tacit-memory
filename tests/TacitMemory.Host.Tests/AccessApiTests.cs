using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using TacitMemory.Core;
using TacitMemory.Core.Tests;
using TacitMemory.Host.Api;

namespace TacitMemory.Host.Tests;

public sealed class AccessApiTests : HostTestBase
{
    private const string Password = "correct horse";
    private const string Changed = "second password";
    private const string CookieName = "tacit_session";
    private static readonly object Body = new { password = Password };

    private protected override ModelDouble CreateModels() => new() { EmbeddingDown = true, RerankDown = true };

    private string StateFile => Path.Combine(Home.TacitHome, "access.json");

    private sealed record Reply(HttpStatusCode Status, string Text, HttpResponseHeaders Headers)
    {
        public ApiError Error => ReadError(Text);
        public SessionStatus Session => JsonSerializer.Deserialize<SessionStatus>(Text, ManagementApiJson.Options)!;
        public string? SetCookieLine => Headers.TryGetValues("Set-Cookie", out var v) ? v.FirstOrDefault(l => l.StartsWith(CookieName + "=", StringComparison.Ordinal)) : null;
        public string? SetCookieValue => SetCookieLine is { } line ? line[(CookieName.Length + 1)..].Split(';')[0] : null;
        public string? RetryAfter => Headers.TryGetValues("Retry-After", out var values) ? values.Single() : null;
    }

    private async Task<Reply> Send(HttpClient client, HttpMethod method, string path, object? body = null, string? cookie = null, string? origin = null)
    {
        using var request = new HttpRequestMessage(method, Url(path));
        if (body is not null)
            request.Content = new StringContent(JsonSerializer.Serialize(body, RequestJson.Options), Encoding.UTF8, "application/json");
        if (cookie is not null)
            request.Headers.TryAddWithoutValidation("Cookie", $"{CookieName}={cookie}");
        if (origin is not null)
            request.Headers.TryAddWithoutValidation("Origin", origin);
        using var response = await client.SendAsync(request);
        return new Reply(response.StatusCode, await response.Content.ReadAsStringAsync(), response.Headers);
    }

    private Task<Reply> CallRemote(HttpMethod method, string path, object? body = null, string? cookie = null) => Send(Remote, method, path, body, cookie);
    private Task<Reply> CallLocal(HttpMethod method, string path, object? body = null) => Send(Local, method, path, body);

    private async Task SetPasswordLocally(string password = Password) =>
        Assert.Equal(HttpStatusCode.OK, (await CallLocal(HttpMethod.Put, "/api/access-password", new { password })).Status);

    private async Task<string> LoginFromRemote(string password = Password)
    {
        var reply = await CallRemote(HttpMethod.Post, "/api/session", new { password });
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        return Assert.IsType<string>(reply.SetCookieValue);
    }

    [Fact]
    public async Task Session_endpoint_reports_remote_and_local_state_with_expected_json_shape()
    {
        var remoteReply = await CallRemote(HttpMethod.Get, "/api/session");
        Assert.Equal(HttpStatusCode.OK, remoteReply.Status);
        Assert.Equal(
            ["language", "local", "loggedIn", "machineDescription", "machineName", "passwordSet", "version"],
            JsonDocument.Parse(remoteReply.Text).RootElement.EnumerateObject().Select(p => p.Name).Order());
        var rs = remoteReply.Session;
        Assert.Equal((false, false, false, MemoryLanguage.Zh), (rs.Local, rs.LoggedIn, rs.PasswordSet, rs.Language));
        Assert.False(string.IsNullOrWhiteSpace(rs.Version));
        Assert.Null(rs.MachineName);
        Assert.Null(rs.MachineDescription);

        await SetPasswordLocally();
        var ls = (await CallLocal(HttpMethod.Get, "/api/session")).Session;
        Assert.Equal((true, true, false), (ls.Local, ls.PasswordSet, ls.LoggedIn));
        Assert.False(string.IsNullOrWhiteSpace(ls.MachineName));
    }

    [Fact]
    public async Task Login_sets_cookie_attributes_and_opens_api_without_opening_mcp_or_bypassing_guards()
    {
        await SetPasswordLocally();

        var reply = await CallRemote(HttpMethod.Post, "/api/session", Body);
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        Assert.True(reply.Session.LoggedIn);
        Assert.False(string.IsNullOrWhiteSpace(reply.Session.MachineName));

        var attributes = Assert.IsType<string>(reply.SetCookieLine).Split(';').Select(p => p.Trim().ToLowerInvariant()).ToArray();
        Assert.Contains("httponly", attributes);
        Assert.Contains("samesite=strict", attributes);
        Assert.Contains("path=/api", attributes);
        Assert.Contains(attributes, a => a.StartsWith("expires=", StringComparison.Ordinal));
        Assert.DoesNotContain("secure", attributes);

        var cookie = Assert.IsType<string>(reply.SetCookieValue);
        Assert.Equal(HttpStatusCode.OK, (await CallRemote(HttpMethod.Get, "/api/status", cookie: cookie)).Status);
        Assert.Equal(HttpStatusCode.OK, (await CallRemote(HttpMethod.Get, "/api/openapi.json", cookie: cookie)).Status);
        Assert.Equal(HttpStatusCode.OK, (await CallRemote(HttpMethod.Post, "/api/reindex", new { }, cookie: cookie)).Status);

        var mcp = await CallRemote(HttpMethod.Post, "/mcp", new { }, cookie: cookie);
        Assert.Equal((HttpStatusCode.Forbidden, TacitError.McpRemoteRefused), (mcp.Status, mcp.Error.Error));

        var badOrigin = await Send(Remote, HttpMethod.Get, "/api/status", cookie: cookie, origin: "https://evil.example");
        Assert.Equal((HttpStatusCode.Forbidden, TacitError.ApiOriginRefused), (badOrigin.Status, badOrigin.Error.Error));
    }

    [Fact]
    public async Task Login_refuses_missing_body_unset_password_and_wrong_password_without_setting_cookie()
    {
        var missing = await CallRemote(HttpMethod.Post, "/api/session", new { });
        Assert.Equal((HttpStatusCode.BadRequest, TacitError.RequestInvalid), (missing.Status, missing.Error.Error));

        var unset = await CallRemote(HttpMethod.Post, "/api/session", Body);
        Assert.Equal((HttpStatusCode.Unauthorized, TacitError.PasswordWrong), (unset.Status, unset.Error.Error));
        Assert.Null(unset.SetCookieValue);

        await SetPasswordLocally();
        var wrong = await CallRemote(HttpMethod.Post, "/api/session", new { password = "correct horsf" });
        Assert.Equal((HttpStatusCode.Unauthorized, TacitError.PasswordWrong), (wrong.Status, wrong.Error.Error));
        Assert.False(string.IsNullOrWhiteSpace(wrong.Error.Message));
        Assert.Null(wrong.SetCookieValue);
    }

    [Fact]
    public async Task Rate_limit_returns_429_with_retry_after_per_peer_for_login_and_remote_password_change()
    {
        await SetPasswordLocally();
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await CallRemote(HttpMethod.Post, "/api/session", new { password = "wrong wrong" })).Status);

        var paused = await CallRemote(HttpMethod.Post, "/api/session", Body);
        Assert.Equal(((HttpStatusCode)429, TacitError.LoginLimited, "60"), (paused.Status, paused.Error.Error, paused.RetryAfter));
        Assert.Null(paused.SetCookieValue);
        // Rate limit is scoped per peer address, so local login is unaffected.
        Assert.Equal(HttpStatusCode.OK, (await CallLocal(HttpMethod.Post, "/api/session", Body)).Status);

        Home.Clock.Advance(TimeSpan.FromSeconds(20));
        Assert.Equal("40", (await CallRemote(HttpMethod.Post, "/api/session", Body)).RetryAfter);
        Home.Clock.Advance(TimeSpan.FromSeconds(40));
        var cookie = await LoginFromRemote();

        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await CallRemote(HttpMethod.Put, "/api/access-password", new { password = Changed, current = "wrong wrong" }, cookie)).Status);
        var changePaused = await CallRemote(HttpMethod.Put, "/api/access-password", new { password = Changed, current = Password }, cookie);
        Assert.Equal(((HttpStatusCode)429, TacitError.LoginLimited, "60"), (changePaused.Status, changePaused.Error.Error, changePaused.RetryAfter));
        Assert.Null(changePaused.SetCookieValue);

        Home.Clock.Advance(TimeSpan.FromSeconds(60));
        Assert.Equal(HttpStatusCode.OK, (await CallRemote(HttpMethod.Put, "/api/access-password", new { password = Changed, current = Password }, cookie)).Status);
    }

    [Fact]
    public async Task Logout_expires_cookie_and_tampered_or_expired_cookies_are_401()
    {
        Assert.Equal(HttpStatusCode.OK, (await CallRemote(HttpMethod.Delete, "/api/session")).Status);

        await SetPasswordLocally();
        var cookie = await LoginFromRemote();

        var logout = await CallRemote(HttpMethod.Delete, "/api/session", cookie: cookie);
        Assert.Equal(HttpStatusCode.OK, logout.Status);
        Assert.False(logout.Session.LoggedIn);
        Assert.Contains("expires=", logout.SetCookieLine ?? "", StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.Unauthorized, (await CallRemote(HttpMethod.Get, "/api/status")).Status);
        // Logout is stateless: a copied cookie stays valid until expiry or password change.
        Assert.Equal(HttpStatusCode.OK, (await CallRemote(HttpMethod.Get, "/api/status", cookie: cookie)).Status);

        var dot = cookie.IndexOf('.', StringComparison.Ordinal);
        var later = $"{long.Parse(cookie[..dot]) + 3600}{cookie[dot..]}";
        var flipped = cookie[..^1] + (cookie[^1] == 'A' ? 'B' : 'A');
        foreach (var bad in new[] { later, flipped, "garbage" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await CallRemote(HttpMethod.Get, "/api/status", cookie: bad)).Status);

        Home.Clock.Advance(TimeSpan.FromDays(30) - TimeSpan.FromMinutes(1));
        Assert.Equal(HttpStatusCode.OK, (await CallRemote(HttpMethod.Get, "/api/status", cookie: cookie)).Status);
        Home.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(HttpStatusCode.Unauthorized, (await CallRemote(HttpMethod.Get, "/api/status", cookie: cookie)).Status);
    }

    [Fact]
    public async Task Session_survives_host_restart()
    {
        await SetPasswordLocally();
        var cookie = await LoginFromRemote();

        await RestartAsync();

        Assert.Equal(HttpStatusCode.OK, (await CallRemote(HttpMethod.Get, "/api/status", cookie: cookie)).Status);
    }

    [Fact]
    public async Task Password_set_change_and_clear_enforce_local_and_remote_rules_and_revoke_old_sessions()
    {
        var tooShort = await CallLocal(HttpMethod.Put, "/api/access-password", new { password = "1234567" });
        Assert.Equal((HttpStatusCode.BadRequest, TacitError.PasswordTooShort), (tooShort.Status, tooShort.Error.Error));
        Assert.False(File.Exists(StateFile));

        var set = await CallLocal(HttpMethod.Put, "/api/access-password", Body);
        Assert.Equal(HttpStatusCode.OK, set.Status);
        Assert.True(set.Session.PasswordSet);
        Assert.True(File.Exists(StateFile));

        var first = await LoginFromRemote();
        var second = await LoginFromRemote();

        Assert.Equal(TacitError.PasswordWrong, (await CallRemote(HttpMethod.Put, "/api/access-password", new { password = Changed }, first)).Error.Error);
        Assert.Equal(TacitError.PasswordWrong, (await CallRemote(HttpMethod.Put, "/api/access-password", new { password = Changed, current = "wrong" }, first)).Error.Error);

        var remoteClear = await CallRemote(HttpMethod.Delete, "/api/access-password", cookie: first);
        Assert.Equal((HttpStatusCode.Forbidden, TacitError.PasswordClearRemoteRefused), (remoteClear.Status, remoteClear.Error.Error));
        Assert.Equal(HttpStatusCode.OK, (await CallRemote(HttpMethod.Get, "/api/status", cookie: first)).Status);

        var remoteChange = await CallRemote(HttpMethod.Put, "/api/access-password", new { password = Changed, current = Password }, first);
        Assert.Equal(HttpStatusCode.OK, remoteChange.Status);
        var fresh = Assert.IsType<string>(remoteChange.SetCookieValue);
        Assert.NotEqual(first, fresh);
        Assert.Equal(HttpStatusCode.OK, (await CallRemote(HttpMethod.Get, "/api/status", cookie: fresh)).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await CallRemote(HttpMethod.Get, "/api/status", cookie: first)).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await CallRemote(HttpMethod.Get, "/api/status", cookie: second)).Status);

        Assert.Equal(HttpStatusCode.OK, (await CallLocal(HttpMethod.Put, "/api/access-password", Body)).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await CallRemote(HttpMethod.Get, "/api/status", cookie: fresh)).Status);
        var afterLocalChange = await LoginFromRemote(Password);

        var cleared = await CallLocal(HttpMethod.Delete, "/api/access-password");
        Assert.Equal(HttpStatusCode.OK, cleared.Status);
        Assert.False(cleared.Session.PasswordSet);
        Assert.False(File.Exists(StateFile));
        Assert.Equal(TacitError.PasswordWrong, (await CallRemote(HttpMethod.Post, "/api/session", Body)).Error.Error);

        await SetPasswordLocally(Password);
        Assert.Equal(HttpStatusCode.Unauthorized, (await CallRemote(HttpMethod.Get, "/api/status", cookie: afterLocalChange)).Status);
    }

    [Fact]
    public async Task Passwords_and_cookies_never_appear_in_logs()
    {
        await SetPasswordLocally();
        await CallRemote(HttpMethod.Post, "/api/session", new { password = "wrong one here" });
        var cookie = await LoginFromRemote();
        await CallRemote(HttpMethod.Put, "/api/access-password", new { password = Changed, current = Password }, cookie);
        await Logs.WaitForAsync(entry => entry.Message.Contains("/api/access-password", StringComparison.Ordinal));

        var text = Logs.AllText;
        foreach (var secret in new[] { Password, Changed, "wrong one here", cookie })
            Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
    }
}
