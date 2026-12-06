using System.Net;
using System.Text;
using System.Text.Json;

namespace TacitMemory.Core.Models;

internal sealed class ModelProbe
{
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    public const int BodyLimit = 500;

    private const string Replacement = "***";

    private readonly HttpClient _http;
    private readonly TimeProvider _time;
    private readonly IReadOnlyList<string> _secrets;

    private ModelProbe(HttpClient http, TimeProvider time, IReadOnlyList<string> secrets)
    {
        _http = http;
        _time = time;
        _secrets = secrets;
    }

    public static async Task<IReadOnlyList<ProbeResult>> RunAsync(
        TacitConfig config, IReadOnlyList<ModelRole> roles, TimeProvider time, CancellationToken cancellationToken)
    {
        using var httpClient = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        var probe = new ModelProbe(httpClient, time, Secrets(config));
        var results = new List<ProbeResult>(roles.Count);
        foreach (var role in roles)
            results.Add(await probe.ProbeOneAsync(role, config, cancellationToken));
        return results;
    }

    /// <summary>Probes the v2 models: the embedding model and the decision model, as config.yaml names them.</summary>
    public static async Task<IReadOnlyList<ProbeResult>> RunAsync(
        Settings.TacitSettings settings, IReadOnlyList<ModelRole> roles, TimeProvider time, CancellationToken cancellationToken)
    {
        using var httpClient = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        var probe = new ModelProbe(httpClient, time,
            new[] { settings.Embedding.ApiKey, settings.Decision.ApiKey }.OfType<SecretValue>().Select(secret => secret.Value).ToList());
        var results = new List<ProbeResult>(roles.Count);
        foreach (var role in roles)
            results.Add(role switch
            {
                ModelRole.Embedding => await EmbeddingModel.ProbeAsync(probe, settings.Embedding, cancellationToken),
                ModelRole.Decision => await SystemOneDecisionModel.ProbeAsync(probe, settings.Decision, cancellationToken),
                _ => new ProbeResult(role, ProbeOutcome.Unconfigured, null, null, null, TimeSpan.Zero),
            });
        return results;
    }

    public async Task<ProbeResult> SendAsync<T>(
        ModelRole role,
        Func<HttpRequestMessage> build,
        Func<HttpResponseMessage, CancellationToken, Task<T?>> read,
        CancellationToken cancellationToken) where T : class
    {
        var started = _time.GetUtcNow();
        // The timer ends this attempt alone; cancellation from the caller reaches the request through cancellationToken.
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var timer = _time.CreateTimer(_ => attempt.Cancel(), null, Limit, Timeout.InfiniteTimeSpan);
        try
        {
            using var request = build();
            using var response = await _http.SendAsync(request, attempt.Token);
            var status = (int)response.StatusCode;
            var body = await response.Content.ReadAsStringAsync(attempt.Token);
            if (!response.IsSuccessStatusCode)
                return Failed(role, ProbeFailure.HttpStatus, status, body, started);

            var answer = await ReadAnswerAsync(read, response.StatusCode, body, attempt.Token);
            return answer is null
                ? Failed(role, ProbeFailure.WrongFormat, status, body, started)
                : new ProbeResult(role, ProbeOutcome.Succeeded, null, status, null, Elapsed(started));
        }
        catch (HttpRequestException) when (!cancellationToken.IsCancellationRequested)
        {
            return new ProbeResult(role, ProbeOutcome.Failed, ProbeFailure.Network, null, null, Elapsed(started));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The timer ended the attempt; the caller's own cancellation is not a result.
            return new ProbeResult(role, ProbeOutcome.Failed, ProbeFailure.Timeout, null, null, Elapsed(started));
        }
    }

    private Task<ProbeResult> ProbeOneAsync(ModelRole role, TacitConfig config, CancellationToken cancellationToken) => role switch
    {
        ModelRole.Embedding when config.Models.Embedding is { } settings => EmbeddingModel.ProbeAsync(this, settings, cancellationToken),
        ModelRole.Reranker when config.Models.Reranker is { } settings => RerankerModel.ProbeAsync(this, settings, cancellationToken),
        ModelRole.Decision when config.Models.Decision is { } settings => SystemOneDecisionModel.ProbeAsync(this, settings, cancellationToken),
        _ => Task.FromResult(new ProbeResult(role, ProbeOutcome.Unconfigured, null, null, null, TimeSpan.Zero)),
    };

    private static async Task<T?> ReadAnswerAsync<T>(
        Func<HttpResponseMessage, CancellationToken, Task<T?>> read, HttpStatusCode status, string body, CancellationToken cancellationToken)
        where T : class
    {
        using var reply = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        try
        {
            return await read(reply, cancellationToken);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private ProbeResult Failed(ModelRole role, ProbeFailure failure, int status, string body, DateTimeOffset started) =>
        new(role, ProbeOutcome.Failed, failure, status, Preview(body), Elapsed(started));

    private string Preview(string body)
    {
        foreach (var secret in _secrets)
            body = body.Replace(secret, Replacement, StringComparison.Ordinal);
        return string.Concat(body.EnumerateRunes().Take(BodyLimit).Select(rune => rune.ToString()));
    }

    private TimeSpan Elapsed(DateTimeOffset started) => _time.GetUtcNow() - started;

    private static IReadOnlyList<string> Secrets(TacitConfig config)
    {
        SecretValue?[] secrets = [config.Models.Embedding?.ApiKey, config.Models.Reranker?.ApiKey, config.Models.Decision?.ApiKey, config.Backup.WebDav?.Password];
        return secrets.OfType<SecretValue>().Select(secret => secret.Value).ToList();
    }
}

internal static class ProbeInputs
{
    public const string Sentence = "This is a connection check for the embedding model.";

    public const string RerankQuery = "How do I reset my password?";

    public static readonly IReadOnlyList<string> RerankDocuments =
    [
        "Reset your password from the account settings page.",
        "The office kitchen is cleaned every Friday.",
    ];

    public const string DecisionState = "Statement: the sky is blue on a clear day.";

    public const string DecisionInstructions = "Choose the option that says whether the statement is true.";

    public static readonly IReadOnlyDictionary<string, string> DecisionOptions = new Dictionary<string, string>
    {
        ["yes"] = "The statement is true.",
        ["no"] = "The statement is false.",
    };
}
