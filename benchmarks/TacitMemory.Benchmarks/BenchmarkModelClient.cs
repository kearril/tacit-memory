using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using TacitMemory.Core;

namespace TacitMemory.Benchmarks;

internal sealed record RerankBatchResult(double[] Scores, double UpstreamMs, bool FromCache);

internal sealed record DecisionBatchResult(
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>> Answers,
    double UpstreamMs,
    int InputTokens,
    int OutputTokens,
    bool FromCache);

/// <summary>
/// Direct cached client for embedding, reranker and decision (System One) endpoints used by v2 retrieval benchmarks.
/// Shares <c>benchmarks/.cache/model-cache.db</c> with <see cref="CachingModelProxy"/> and records uncached upstream
/// latency and token usage alongside cached answers so threshold sweeps incur zero extra API calls.
/// </summary>
internal sealed class BenchmarkModelClient : IDisposable
{
    private readonly ModelEndpoint? _embedding;
    private readonly ModelEndpoint? _reranker;
    private readonly ModelEndpoint? _decision;
    private readonly bool _noCache;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(3) };
    private readonly SqliteConnection? _db;
    private readonly Lock _dbGate = new();

    public int EmbeddingHits { get; private set; }
    public int EmbeddingMisses { get; private set; }
    public int RerankHits { get; private set; }
    public int RerankMisses { get; private set; }
    public int DecisionHits { get; private set; }
    public int DecisionMisses { get; private set; }
    public long DecisionInputTokens { get; private set; }
    public long DecisionOutputTokens { get; private set; }

    public BenchmarkModelClient(
        ModelEndpoint? embedding,
        ModelEndpoint? reranker,
        ModelEndpoint? decision,
        string cacheDir,
        bool noCache)
    {
        _embedding = embedding;
        _reranker = reranker;
        _decision = decision;
        _noCache = noCache;

        if (!noCache)
        {
            Directory.CreateDirectory(cacheDir);
            var dbPath = Path.Combine(cacheDir, "model-cache.db");
            _db = new SqliteConnection($"Data Source={dbPath};Pooling=False");
            _db.Open();
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS embedding_cache (
                    cache_key TEXT PRIMARY KEY,
                    vector BLOB NOT NULL
                );
                CREATE TABLE IF NOT EXISTS rerank_cache (
                    cache_key TEXT PRIMARY KEY,
                    score REAL NOT NULL
                );
                CREATE TABLE IF NOT EXISTS rerank_latency_cache (
                    cache_key TEXT PRIMARY KEY,
                    upstream_ms REAL NOT NULL
                );
                CREATE TABLE IF NOT EXISTS decision_cache (
                    cache_key TEXT PRIMARY KEY,
                    answers_json TEXT NOT NULL,
                    upstream_ms REAL NOT NULL,
                    input_tokens INTEGER NOT NULL,
                    output_tokens INTEGER NOT NULL
                );
                """;
            cmd.ExecuteNonQuery();
        }
    }

    public bool HasEmbedding => _embedding is not null;
    public bool HasReranker => _reranker is not null;
    public bool HasDecision => _decision is not null;

    public void Dispose()
    {
        _http.Dispose();
        lock (_dbGate)
            _db?.Dispose();
    }

    public async Task<float[][]> EmbedAllAsync(
        IReadOnlyList<string> texts,
        CancellationToken cancellationToken,
        Action<int, int>? progress = null)
    {
        if (_embedding is null)
            throw new InvalidOperationException("Embedding endpoint is not configured.");

        var vectors = new float[texts.Count][];
        var missedTexts = new List<string>();
        var missedIndexByText = new Dictionary<string, int>(StringComparer.Ordinal);

        for (var i = 0; i < texts.Count; i++)
        {
            var key = CacheKey(_embedding.Model, texts[i]);
            if (!_noCache && TryGetEmbedding(key) is { } cached)
            {
                vectors[i] = cached;
                EmbeddingHits++;
            }
            else if (missedIndexByText.TryAdd(texts[i], missedTexts.Count))
            {
                missedTexts.Add(texts[i]);
            }
        }

        if (missedTexts.Count > 0)
        {
            const int batchSize = 128;
            var fetched = new float[missedTexts.Count][];
            for (var start = 0; start < missedTexts.Count; start += batchSize)
            {
                var count = Math.Min(batchSize, missedTexts.Count - start);
                var slice = missedTexts.GetRange(start, count);
                var batchVectors = await FetchEmbeddingsAsync(_embedding, slice, cancellationToken);
                var toStore = new List<(string Key, float[] Vector)>(count);
                for (var i = 0; i < count; i++)
                {
                    fetched[start + i] = batchVectors[i];
                    toStore.Add((CacheKey(_embedding.Model, slice[i]), batchVectors[i]));
                }

                if (!_noCache)
                    StoreEmbeddings(toStore);

                EmbeddingMisses += count;
                progress?.Invoke(start + count, missedTexts.Count);
            }

            for (var i = 0; i < texts.Count; i++)
            {
                if (vectors[i] is null)
                    vectors[i] = fetched[missedIndexByText[texts[i]]];
            }
        }

        return vectors;
    }

    public async Task<RerankBatchResult> RerankAsync(
        string query,
        IReadOnlyList<string> documents,
        CancellationToken cancellationToken)
    {
        if (_reranker is null)
            throw new InvalidOperationException("Reranker endpoint is not configured.");
        if (documents.Count == 0)
            return new RerankBatchResult([], 0, FromCache: true);

        var batchKey = CacheKey([_reranker.Model, "batch", query, .. documents]);
        var scores = new double?[documents.Count];
        var missedDocs = new List<string>();
        var missedIndexByDoc = new Dictionary<string, int>(StringComparer.Ordinal);

        for (var i = 0; i < documents.Count; i++)
        {
            var key = CacheKey(_reranker.Model, query, documents[i]);
            if (!_noCache && TryGetRerankScore(key) is { } cached)
            {
                scores[i] = cached;
                RerankHits++;
            }
            else if (missedIndexByDoc.TryAdd(documents[i], missedDocs.Count))
            {
                missedDocs.Add(documents[i]);
            }
        }

        if (missedDocs.Count == 0)
        {
            var cachedMs = !_noCache ? TryGetRerankLatency(batchKey) : null;
            if (cachedMs is { } ms)
                return new RerankBatchResult(scores.Select(s => s!.Value).ToArray(), ms, FromCache: true);

            // Scores came from a previous run before latency tracking existed; measure once for accurate latency reporting.
            var (_, measuredMs) = await FetchRerankAsync(_reranker, query, documents, cancellationToken);
            if (!_noCache)
                StoreRerankLatency(batchKey, measuredMs);
            return new RerankBatchResult(scores.Select(s => s!.Value).ToArray(), measuredMs, FromCache: true);
        }

        RerankMisses += missedDocs.Count;
        var (fetched, elapsedMs) = await FetchRerankAsync(_reranker, query, missedDocs, cancellationToken);
        if (!_noCache)
        {
            var toStore = new List<(string Key, double Score)>(missedDocs.Count);
            for (var i = 0; i < missedDocs.Count; i++)
                toStore.Add((CacheKey(_reranker.Model, query, missedDocs[i]), fetched[i]));
            StoreRerankScores(toStore);
            if (missedDocs.Count == documents.Count)
                StoreRerankLatency(batchKey, elapsedMs);
        }

        for (var i = 0; i < documents.Count; i++)
        {
            if (scores[i] is null)
                scores[i] = fetched[missedIndexByDoc[documents[i]]];
        }

        return new RerankBatchResult(scores.Select(s => s!.Value).ToArray(), elapsedMs, FromCache: false);
    }

    public async Task<DecisionBatchResult> AskDecisionAsync(
        string state,
        IReadOnlyDictionary<string, (string Instructions, IReadOnlyDictionary<string, string> Criteria)> questions,
        CancellationToken cancellationToken)
    {
        if (_decision is null)
            throw new InvalidOperationException("Decision endpoint is not configured.");

        var questionsNode = new JsonObject();
        foreach (var (qid, (instructions, criteria)) in questions)
        {
            var criteriaNode = new JsonObject();
            foreach (var (optKey, text) in criteria)
                criteriaNode[optKey] = text;
            questionsNode[qid] = new JsonObject
            {
                ["type"] = "choice",
                ["instructions"] = instructions,
                ["criteria"] = criteriaNode,
            };
        }

        var payload = new JsonObject
        {
            ["model"] = _decision.Model,
            ["state"] = state,
            ["questions"] = questionsNode,
        };
        var serialized = payload.ToJsonString(JsonSerializerOptions.Default);
        var key = CacheKey(_decision.Model, _decision.Url.ToString(), serialized);

        if (!_noCache && TryGetDecision(key) is { } cached)
        {
            DecisionHits++;
            return cached;
        }

        DecisionMisses++;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        using var response = await SendWithRetryAsync(_decision, serialized, cancellationToken);
        var bodyText = await response.Content.ReadAsStringAsync(cancellationToken);
        sw.Stop();

        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"Decision API HTTP {(int)response.StatusCode}: {bodyText[..Math.Min(bodyText.Length, 400)]}");

        var root = JsonNode.Parse(bodyText)?.AsObject()
            ?? throw new InvalidOperationException("Decision API returned invalid JSON.");
        var payloadRoot = _decision.Provider == ModelProvider.Cloudflare
            ? root["result"]?.AsObject() ?? root
            : root;
        var answersObj = payloadRoot["answers"]?.AsObject()
            ?? throw new InvalidOperationException($"Decision API response missing 'answers': {bodyText[..Math.Min(bodyText.Length, 400)]}");

        var parsed = ParseDecisionAnswers(answersObj, questions);
        var inputTokens = payloadRoot["usage"]?["input_tokens"]?.GetValue<int>() ?? 0;
        var outputTokens = payloadRoot["usage"]?["output_tokens"]?.GetValue<int>() ?? 0;
        DecisionInputTokens += inputTokens;
        DecisionOutputTokens += outputTokens;

        var upstreamMs = sw.Elapsed.TotalMilliseconds;
        if (!_noCache)
            StoreDecision(key, JsonSerializer.Serialize(parsed), upstreamMs, inputTokens, outputTokens);

        return new DecisionBatchResult(parsed, upstreamMs, inputTokens, outputTokens, FromCache: false);
    }

    private static Dictionary<string, IReadOnlyDictionary<string, double>> ParseDecisionAnswers(
        JsonObject answersObj,
        IReadOnlyDictionary<string, (string Instructions, IReadOnlyDictionary<string, string> Criteria)> questions)
    {
        var result = new Dictionary<string, IReadOnlyDictionary<string, double>>(StringComparer.Ordinal);
        foreach (var (qid, (_, criteria)) in questions)
        {
            if (answersObj[qid]?["probabilities"] is not JsonObject probsObj)
                throw new InvalidOperationException($"Decision API answer '{qid}' missing probabilities.");
            var probs = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var optionKey in criteria.Keys)
            {
                if (probsObj[optionKey] is not JsonValue val || !val.TryGetValue<double>(out var prob))
                    throw new InvalidOperationException($"Decision API answer '{qid}' missing option '{optionKey}'.");
                probs[optionKey] = prob;
            }
            result[qid] = probs;
        }
        return result;
    }

    private async Task<float[][]> FetchEmbeddingsAsync(
        ModelEndpoint upstream,
        IReadOnlyList<string> texts,
        CancellationToken cancellationToken)
    {
        var payload = new JsonObject
        {
            ["model"] = upstream.Model,
            ["input"] = new JsonArray(texts.Select(t => JsonValue.Create(t)).ToArray()),
        };
        using var response = await SendWithRetryAsync(upstream, payload.ToJsonString(JsonSerializerOptions.Default), cancellationToken);
        var bodyText = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"Embedding API HTTP {(int)response.StatusCode}: {bodyText[..Math.Min(bodyText.Length, 400)]}");

        var root = JsonNode.Parse(bodyText)?.AsObject();
        var data = root?["data"]?.AsArray()
            ?? throw new InvalidOperationException("Embedding API response missing data.");
        if (data.Count != texts.Count)
            throw new InvalidOperationException($"Embedding count mismatch: expected {texts.Count}, got {data.Count}.");

        var result = new float[texts.Count][];
        foreach (var item in data)
        {
            var index = item?["index"]?.GetValue<int>() ?? -1;
            var values = item?["embedding"]?.AsArray()
                ?? throw new InvalidOperationException("Embedding item missing vector.");
            var vector = new float[values.Count];
            for (var i = 0; i < values.Count; i++)
                vector[i] = values[i]!.GetValue<float>();
            result[index] = vector;
        }
        return result;
    }

    private async Task<(double[] Scores, double ElapsedMs)> FetchRerankAsync(
        ModelEndpoint upstream,
        string query,
        IReadOnlyList<string> documents,
        CancellationToken cancellationToken)
    {
        JsonObject payload = upstream.Provider == ModelProvider.Cloudflare
            ? new JsonObject
            {
                ["query"] = query,
                ["contexts"] = new JsonArray(documents.Select(doc => (JsonNode)new JsonObject { ["text"] = doc }).ToArray()),
            }
            : new JsonObject
            {
                ["model"] = upstream.Model,
                ["query"] = query,
                ["documents"] = new JsonArray(documents.Select(doc => JsonValue.Create(doc)).ToArray()),
            };

        var sw = System.Diagnostics.Stopwatch.StartNew();
        using var response = await SendWithRetryAsync(upstream, payload.ToJsonString(JsonSerializerOptions.Default), cancellationToken);
        var bodyText = await response.Content.ReadAsStringAsync(cancellationToken);
        sw.Stop();
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"Reranker API HTTP {(int)response.StatusCode}: {bodyText[..Math.Min(bodyText.Length, 400)]}");

        var root = JsonNode.Parse(bodyText)?.AsObject();
        var (items, indexKey, scoreKey) = upstream.Provider == ModelProvider.Cloudflare
            ? (root?["result"]?["response"]?.AsArray(), "id", "score")
            : (root?["results"]?.AsArray(), "index", "relevance_score");
        if (items is null)
            throw new InvalidOperationException("Reranker API response missing results.");

        var scores = new double[documents.Count];
        foreach (var item in items)
        {
            var index = item?[indexKey]?.GetValue<int>() ?? -1;
            var score = item?[scoreKey]?.GetValue<double>()
                ?? throw new InvalidOperationException("Reranker item missing score.");
            if (index >= 0 && index < documents.Count)
                scores[index] = score;
        }
        return (scores, sw.Elapsed.TotalMilliseconds);
    }

    private async Task<HttpResponseMessage> SendWithRetryAsync(
        ModelEndpoint upstream,
        string serializedJson,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, upstream.Url)
            {
                Content = new StringContent(serializedJson, new UTF8Encoding(false), "application/json"),
            };
            if (!string.IsNullOrEmpty(upstream.ApiKey))
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", upstream.ApiKey);

            try
            {
                var response = await _http.SendAsync(message, cancellationToken);
                if ((int)response.StatusCode is 429 or >= 500 && attempt < 3)
                {
                    response.Dispose();
                    await Task.Delay(TimeSpan.FromMilliseconds(500 * (attempt + 1)), cancellationToken);
                    continue;
                }
                return response;
            }
            catch (HttpRequestException) when (attempt < 3)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(500 * (attempt + 1)), cancellationToken);
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested && attempt < 3)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(500 * (attempt + 1)), cancellationToken);
            }
        }

        throw new InvalidOperationException($"Request to {upstream.Url} failed after retries.");
    }

    private float[]? TryGetEmbedding(string key)
    {
        lock (_dbGate)
        {
            if (_db is null) return null;
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT vector FROM embedding_cache WHERE cache_key = $key";
            cmd.Parameters.AddWithValue("$key", key);
            return cmd.ExecuteScalar() is byte[] bytes ? MemoryMarshal.Cast<byte, float>(bytes.AsSpan()).ToArray() : null;
        }
    }

    private void StoreEmbeddings(IReadOnlyList<(string Key, float[] Vector)> items)
    {
        lock (_dbGate)
        {
            if (_db is null) return;
            using var tx = _db.BeginTransaction();
            using var cmd = _db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO embedding_cache (cache_key, vector) VALUES ($key, $val) ON CONFLICT(cache_key) DO UPDATE SET vector = excluded.vector";
            var keyParam = cmd.Parameters.Add("$key", SqliteType.Text);
            var valParam = cmd.Parameters.Add("$val", SqliteType.Blob);
            foreach (var (key, vector) in items)
            {
                keyParam.Value = key;
                valParam.Value = MemoryMarshal.AsBytes(vector.AsSpan()).ToArray();
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    private double? TryGetRerankScore(string key)
    {
        lock (_dbGate)
        {
            if (_db is null) return null;
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT score FROM rerank_cache WHERE cache_key = $key";
            cmd.Parameters.AddWithValue("$key", key);
            return cmd.ExecuteScalar() is double score ? score : null;
        }
    }

    private void StoreRerankScores(IReadOnlyList<(string Key, double Score)> items)
    {
        lock (_dbGate)
        {
            if (_db is null) return;
            using var tx = _db.BeginTransaction();
            using var cmd = _db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO rerank_cache (cache_key, score) VALUES ($key, $val) ON CONFLICT(cache_key) DO UPDATE SET score = excluded.score";
            var keyParam = cmd.Parameters.Add("$key", SqliteType.Text);
            var valParam = cmd.Parameters.Add("$val", SqliteType.Real);
            foreach (var (key, score) in items)
            {
                keyParam.Value = key;
                valParam.Value = score;
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    private double? TryGetRerankLatency(string key)
    {
        lock (_dbGate)
        {
            if (_db is null) return null;
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT upstream_ms FROM rerank_latency_cache WHERE cache_key = $key";
            cmd.Parameters.AddWithValue("$key", key);
            return cmd.ExecuteScalar() is double ms ? ms : null;
        }
    }

    private void StoreRerankLatency(string key, double upstreamMs)
    {
        lock (_dbGate)
        {
            if (_db is null) return;
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "INSERT INTO rerank_latency_cache (cache_key, upstream_ms) VALUES ($key, $ms) ON CONFLICT(cache_key) DO UPDATE SET upstream_ms = excluded.upstream_ms";
            cmd.Parameters.AddWithValue("$key", key);
            cmd.Parameters.AddWithValue("$ms", upstreamMs);
            cmd.ExecuteNonQuery();
        }
    }

    private DecisionBatchResult? TryGetDecision(string key)
    {
        lock (_dbGate)
        {
            if (_db is null) return null;
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT answers_json, upstream_ms, input_tokens, output_tokens FROM decision_cache WHERE cache_key = $key";
            cmd.Parameters.AddWithValue("$key", key);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;
            var json = reader.GetString(0);
            var ms = reader.GetDouble(1);
            var inTok = reader.GetInt32(2);
            var outTok = reader.GetInt32(3);
            var raw = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, double>>>(json);
            if (raw is null) return null;
            var answers = raw.ToDictionary(
                kv => kv.Key,
                kv => (IReadOnlyDictionary<string, double>)kv.Value,
                StringComparer.Ordinal);
            return new DecisionBatchResult(answers, ms, inTok, outTok, FromCache: true);
        }
    }

    private void StoreDecision(string key, string answersJson, double upstreamMs, int inputTokens, int outputTokens)
    {
        lock (_dbGate)
        {
            if (_db is null) return;
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                INSERT INTO decision_cache (cache_key, answers_json, upstream_ms, input_tokens, output_tokens)
                VALUES ($key, $json, $ms, $inTok, $outTok)
                ON CONFLICT(cache_key) DO UPDATE SET
                    answers_json = excluded.answers_json,
                    upstream_ms = excluded.upstream_ms,
                    input_tokens = excluded.input_tokens,
                    output_tokens = excluded.output_tokens
                """;
            cmd.Parameters.AddWithValue("$key", key);
            cmd.Parameters.AddWithValue("$json", answersJson);
            cmd.Parameters.AddWithValue("$ms", upstreamMs);
            cmd.Parameters.AddWithValue("$inTok", inputTokens);
            cmd.Parameters.AddWithValue("$outTok", outputTokens);
            cmd.ExecuteNonQuery();
        }
    }

    private static string CacheKey(params string[] parts)
    {
        var joined = string.Join('\0', parts);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(joined)));
    }
}
