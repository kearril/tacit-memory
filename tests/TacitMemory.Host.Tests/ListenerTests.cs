using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging;
using TacitMemory.Core;
using TacitMemory.Core.Tests;

namespace TacitMemory.Host.Tests;

public sealed class ListenerTests : HostTestBase
{
    private const string Password = "correct horse";

    protected override bool AutoStart => false;
    private protected override ModelDouble CreateModels() => new() { EmbeddingDown = true, RerankDown = true };

    private Task StartListenerAsync(string extraConfig = "", int port = 0) =>
        StartAsync(extraConfig, port, accessPassword: extraConfig.Length > 0 ? Password : null);

    private async Task<ServiceStatus> ServiceStatusAsync(MemoryService? service = null, Uri? endpoint = null) =>
        Assert.IsType<ServiceStatus>((await (service ?? Service).Reports.StatusAsync(endpoint ?? Host.Endpoint)).Service);

    private static async Task<HttpStatusCode> StatusOf(int port, IPAddress address, HttpClient? client = null)
    {
        using var owned = client is null ? new HttpClient() : null;
        using var response = await (client ?? owned!).GetAsync(new Uri($"http://{address}:{port}/api/status"));
        return response.StatusCode;
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    [Fact]
    public async Task Without_server_host_the_service_answers_on_loopback_only_with_no_password()
    {
        await StartListenerAsync();

        Assert.Equal(HttpStatusCode.OK, await StatusOf(Port, IPAddress.Loopback));
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => StatusOf(Port, PeerClients.RemoteAddress));
    }

    [Fact]
    public async Task With_server_host_the_service_answers_on_loopback_and_extra_address()
    {
        await StartListenerAsync("server:\n  host: 127.0.0.2\n");

        Assert.Equal(HttpStatusCode.OK, await StatusOf(Port, IPAddress.Loopback));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusOf(Port, PeerClients.RemoteAddress, Remote));
        Assert.Equal($"额外监听：http://127.0.0.2:{Port}/", (await ServiceStatusAsync()).Lines[^1]);
    }

    [Fact]
    public async Task Wildcard_and_loopback_server_host_report_expected_listener_status()
    {
        await StartListenerAsync("server:\n  host: 0.0.0.0\n");
        Assert.Equal(HttpStatusCode.OK, await StatusOf(Port, IPAddress.Loopback));
        var wildcard = await ServiceStatusAsync();
        Assert.Equal($"额外监听：所有网络接口，端口 {Port}", wildcard.Lines[^1]);
        Assert.Null(wildcard.ExtraListener!.FailureReason);

        await StopHostAsync();
        await StartListenerAsync("server:\n  host: 127.0.0.1\n");
        var loopback = await ServiceStatusAsync();
        Assert.Null(loopback.ExtraListener);
        Assert.DoesNotContain(loopback.Lines, line => line.StartsWith("额外监听", StringComparison.Ordinal));
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => StatusOf(Port, PeerClients.RemoteAddress));
    }

    [Fact]
    public async Task Unbindable_server_host_leaves_service_on_loopback_with_warning_and_reason()
    {
        // RFC 5737 documentation address not assigned to this host.
        await StartListenerAsync("server:\n  host: 192.0.2.1\n");

        Assert.Equal(HttpStatusCode.OK, await StatusOf(Port, IPAddress.Loopback));
        var column = await ServiceStatusAsync();
        Assert.True(column.Running);
        Assert.Equal($"额外监听失败：http://192.0.2.1:{Port}/，192.0.2.1 不是本机的地址", column.Lines[^1]);
        Assert.Equal(StatusLevel.Problem, column.LineLevels()[^1]);
        var warning = Assert.Single(Logs.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains("192.0.2.1", warning.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Extra_address_with_taken_port_leaves_service_on_loopback_even_after_probe_race(bool fakeFreeProbe)
    {
        var port = FreePort();
        using var taken = new TcpListener(PeerClients.RemoteAddress, port);
        taken.Start();
        Home.InitReady("server:\n  host: 127.0.0.2\n", models: Models);
        using var service = Home.Tacit().OpenService(_ => { }, Logs);
        service.Access.SetPassword(Password, current: null, local: true, IPAddress.Loopback);

        await using var host = await ServiceHost.TryStartAsync(
            service, port, NullLoggerProvider.Instance, PeerClients.OnlyLoopbackIsLocal,
            probe: fakeFreeProbe ? (_, _) => null : null)
            ?? throw new InvalidOperationException($"Port {port} is in use on loopback too.");

        Assert.Equal(HttpStatusCode.OK, await StatusOf(port, IPAddress.Loopback));
        Assert.Equal($"额外监听失败：http://127.0.0.2:{port}/，端口 {port} 已被占用", (await ServiceStatusAsync(service, host.Endpoint)).Lines[^1]);
    }

    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("127.0.0.2")]
    public async Task Taken_loopback_port_refuses_to_start_even_with_extra_host(string hostAddress)
    {
        var port = FreePort();
        using var taken = new TcpListener(IPAddress.Loopback, port);
        taken.Start();
        Home.InitReady($"server:\n  host: {hostAddress}\n", models: Models);
        using var service = Home.Tacit().OpenService(_ => { }, Logs);
        service.Access.SetPassword(Password, current: null, local: true, IPAddress.Loopback);

        Assert.Null(await ServiceHost.TryStartAsync(service, port, NullLoggerProvider.Instance, PeerClients.OnlyLoopbackIsLocal));
    }

    [Theory]
    [InlineData("127.0.0.2")]
    [InlineData("0.0.0.0")]
    public async Task Non_loopback_server_host_without_password_refuses_to_start(string hostAddress)
    {
        Home.InitReady($"server:\n  host: {hostAddress}\n", models: Models);
        using var service = Home.Tacit().OpenService(_ => { }, Logs);

        var refusal = await Assert.ThrowsAsync<TacitException>(
            () => ServiceHost.TryStartAsync(service, 0, NullLoggerProvider.Instance, PeerClients.OnlyLoopbackIsLocal));

        Assert.Equal(TacitError.ConfigInvalid, refusal.Error);
        Assert.Contains("server.host", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Clearing_password_is_409_locally_and_403_remotely_while_server_host_is_set()
    {
        await StartListenerAsync("server:\n  host: 127.0.0.2\n");

        using var localDelete = await Local.DeleteAsync(Url("/api/access-password"));
        Assert.Equal(HttpStatusCode.Conflict, localDelete.StatusCode);
        Assert.Contains(nameof(TacitError.PasswordClearRefused), await localDelete.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        using var login = await Remote.PostAsync(
            new Uri($"http://127.0.0.2:{Port}/api/session"),
            new StringContent($"{{\"password\":\"{Password}\"}}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var cookie = login.Headers.GetValues("Set-Cookie").Single().Split(';')[0];

        using var request = new HttpRequestMessage(HttpMethod.Delete, new Uri($"http://127.0.0.2:{Port}/api/access-password"));
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        using var remoteDelete = await Remote.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, remoteDelete.StatusCode);
        Assert.Contains(nameof(TacitError.PasswordClearRemoteRefused), await remoteDelete.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }
}
