using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TacitMemory.Core;
using TacitMemory.Host.Api;

namespace TacitMemory.Cli;

/// <summary>An answer of the running service: its JSON as sent, and the HTTP status.</summary>
internal sealed record ServiceReply(HttpStatusCode Status, string Json)
{
    public T Read<T>() => ServiceClient.Parse<T>(Json) ?? throw new ServiceException($"The service answered with JSON this tacit does not read: {Json}");
}

/// <summary>Calls the v2 API of `tacit serve` on 127.0.0.1.</summary>
internal sealed class ServiceClient(int port) : IDisposable
{
    // A closed port fails at once; the connect limit bounds a port that takes connections and never answers them.
    private readonly HttpClient _http = new(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(5) })
    {
        BaseAddress = new Uri($"http://127.0.0.1:{port}/api/"),
        // Writes wait for the decision model and syncs for the remote; they answer when done.
        Timeout = Timeout.InfiniteTimeSpan,
    };

    public Task<ServiceReply> GetAsync(string path, CancellationToken cancellationToken) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Get, path), cancellationToken);

    public Task<ServiceReply> SendAsync<T>(HttpMethod method, string path, T body, CancellationToken cancellationToken) =>
        SendAsync(new HttpRequestMessage(method, path)
        {
            Content = new StringContent(JsonSerializer.Serialize(body, TacitApi.Json.For<T>()), Encoding.UTF8, "application/json"),
        }, cancellationToken);

    /// <summary>A POST that sends nothing: the API still takes only JSON.</summary>
    public Task<ServiceReply> PostAsync(string path, CancellationToken cancellationToken) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent("{}", Encoding.UTF8, "application/json") }, cancellationToken);

    /// <summary>
    /// The service's answer. An <see cref="ApiFailure"/> is thrown as a <see cref="ServiceException"/>; a write's own
    /// result, written or not, is returned whatever its status.
    /// </summary>
    private async Task<ServiceReply> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using (request)
        {
            string text;
            HttpStatusCode status;
            try
            {
                using var response = await _http.SendAsync(request, cancellationToken);
                status = response.StatusCode;
                text = await response.Content.ReadAsStringAsync(cancellationToken);
            }
            catch (HttpRequestException)
            {
                throw new ServiceException($"tacit serve is not running on 127.0.0.1:{port}. Start it with `tacit serve`.");
            }

            var json = TryNode(text) as JsonObject;
            if (json?["error"] is not null && Parse<ApiFailure>(text) is { } failure)
                throw new ServiceException(failure.Message);
            if (json is null || (!IsSuccess(status) && json["status"] is null))
                throw new ServiceException($"Port {port} answered, but not as tacit serve (HTTP {(int)status}).");
            return new ServiceReply(status, text);
        }
    }

    private static bool IsSuccess(HttpStatusCode status) => (int)status is >= 200 and < 300;

    private static JsonNode? TryNode(string text)
    {
        try
        {
            return JsonNode.Parse(text);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static T? Parse<T>(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, TacitApi.Json.For<T>());
        }
        catch (JsonException)
        {
            return default;
        }
    }

    public void Dispose() => _http.Dispose();
}

/// <summary>The service is not there, or refused the call; the message says which, for the user.</summary>
internal sealed class ServiceException(string message) : Exception(message);
