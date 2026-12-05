using System.Text;
using System.Text.Json;
using TacitMemory.Core;
using TacitMemory.Host.Api;

namespace TacitMemory.Cli;

internal sealed class ManagementApiClient(int port, MemoryLanguage language, Tacit tacit) : IDisposable
{
    private readonly HttpClient _http = new()
    {
        BaseAddress = new Uri($"http://127.0.0.1:{port}/"),
        Timeout = Timeout.InfiniteTimeSpan,
    };

    public async Task<T> GetAsync<T>(string route, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        where T : class
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"api/{route}");
        return await SendAsync<T>(request, timeout, cancellationToken);
    }

    // No timeout: maintenance operations reply only once finished.
    public async Task<T> PostAsync<T>(string route, object? body = null, CancellationToken cancellationToken = default)
        where T : class
    {
        var json = body is null ? "{}" : JsonSerializer.Serialize(body, ManagementApiJson.Options.GetTypeInfo(body.GetType()));
        using var request = new HttpRequestMessage(HttpMethod.Post, $"api/{route}")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        return await SendAsync<T>(request, timeout: null, cancellationToken);
    }

    private ServiceNotRunningException NotRunning() => new(tacit.ServiceNotRunningMessage(language, port, portAnsweredByOther: false));

    private ForeignServiceException Foreign() => new(tacit.ServiceNotRunningMessage(language, port, portAnsweredByOther: true));

    private async Task<T> SendAsync<T>(HttpRequestMessage request, TimeSpan? timeout, CancellationToken cancellationToken)
        where T : class
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (timeout is { } limit)
            deadline.CancelAfter(limit);

        try
        {
            using var response = await _http.SendAsync(request, deadline.Token);
            var text = await response.Content.ReadAsStringAsync(deadline.Token);
            if (!response.IsSuccessStatusCode)
            {
                if (TryRead<ApiError>(text) is { } error)
                    throw new ServiceRefusedException(error.Error, error.Message);
                throw Foreign();
            }

            return TryRead<T>(text) ?? throw Foreign();
        }
        catch (HttpRequestException)
        {
            throw NotRunning();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The deadline passed: the port is not answering in time, which counts as not running.
            throw NotRunning();
        }
    }

    public void Dispose() => _http.Dispose();

    private static T? TryRead<T>(string text) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize(text, ManagementApiJson.Options.For<T>());
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

internal sealed class ServiceNotRunningException(string message) : Exception(message);

internal sealed class ForeignServiceException(string message) : Exception(message);

internal sealed class ServiceRefusedException(TacitError error, string message) : Exception(message)
{
    public TacitError Error { get; } = error;
}
