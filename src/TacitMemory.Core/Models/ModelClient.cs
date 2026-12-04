using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TacitMemory.Core.Models;

internal sealed class ModelClient(HttpClient http, TimeProvider time)
{
    private const int MaxAttempts = 5;
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan[] Pauses = [TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)];

    public async Task<T?> SendAsync<T>(
        ModelHealth health,
        Func<HttpRequestMessage> build,
        Func<HttpResponseMessage, CancellationToken, Task<T?>> read,
        CancellationToken cancellationToken) where T : class
    {
        if (health.CoolingDown)
            return null;

        var deadline = time.GetUtcNow() + Budget;
        for (var attempt = 1; ; attempt++)
        {
            var remaining = deadline - time.GetUtcNow();
            if (remaining <= TimeSpan.Zero)
                break;
            var outcome = await AttemptAsync(build, read, Shorter(AttemptTimeout, remaining), cancellationToken);
            if (outcome.Value is { } value)
            {
                health.Succeeded();
                return value;
            }
            if (!outcome.Retry || attempt == MaxAttempts)
                break;

            var pause = outcome.RetryAfter ?? Pauses[attempt - 1];
            if (time.GetUtcNow() + pause >= deadline)
                break;
            await Task.Delay(pause, time, cancellationToken);
        }

        health.Failed();
        return null;
    }

    private async Task<(T? Value, bool Retry, TimeSpan? RetryAfter)> AttemptAsync<T>(
        Func<HttpRequestMessage> build,
        Func<HttpResponseMessage, CancellationToken, Task<T?>> read,
        TimeSpan limit,
        CancellationToken cancellationToken) where T : class
    {
        // The timer cancels this attempt alone; cancellation from the caller reaches the request through cancellationToken.
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var timer = time.CreateTimer(_ => attempt.Cancel(), null, limit, Timeout.InfiniteTimeSpan);
        try
        {
            using var request = build();
            using var response = await http.SendAsync(request, attempt.Token);
            var code = (int)response.StatusCode;
            if (code == 429)
                return (null, true, RetryAfter(response.Headers.RetryAfter));
            if (code >= 500)
                return (null, true, null);
            if (!response.IsSuccessStatusCode)
                return (null, false, null);
            return (await read(response, attempt.Token), false, null);
        }
        catch (HttpRequestException) when (!cancellationToken.IsCancellationRequested)
        {
            return (null, true, null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The attempt timed out.
            return (null, true, null);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException
                                      && !cancellationToken.IsCancellationRequested)
        {
            return (null, false, null);
        }
    }

    private TimeSpan? RetryAfter(RetryConditionHeaderValue? value)
    {
        if (value?.Delta is { } delta)
            return delta;
        if (value?.Date is { } date)
        {
            var wait = date - time.GetUtcNow();
            return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
        }
        return null;
    }

    private static TimeSpan Shorter(TimeSpan a, TimeSpan b) => a <= b ? a : b;
}

internal static class ModelRequest
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { TypeInfoResolver = CoreJson.Default };

    public static HttpRequestMessage Post<T>(ModelConfig config, T body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, config.Url) { Content = JsonContent.Create(body, Json.For<T>()) };
        if (config.ApiKey is { } key)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Value);
        return request;
    }
}

internal sealed record CloudflareEnvelope<T>(
    [property: JsonPropertyName("success")] bool Success,
    [property: JsonPropertyName("result")] T? Result) where T : class
{
    public T? Answer => Success ? Result : null;
}
