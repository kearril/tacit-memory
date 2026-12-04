using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using TacitMemory.Core.Decisions;
using TacitMemory.Core.Index;
using TacitMemory.Core.Models;

namespace TacitMemory.Core.Consolidation;

// Started judgments always run to completion so their answers still reach the cache even after the budget expires.
internal sealed class JudgmentPool(MemoryIndex index, ChoiceJudge judge, TimeProvider time, int maxConcurrency)
{
    private readonly SemaphoreSlim _slots = new(maxConcurrency, maxConcurrency);
    private readonly Lock _gate = new();
    private readonly List<Task> _running = [];

    public JudgmentSession Begin(CancellationToken cancellationToken)
    {
        judge.SyncPersonaEntries();
        return new(this, time, cancellationToken);
    }

    public Task Completion
    {
        get
        {
            Task[] running;
            lock (_gate)
                running = [.. _running];
            return Task.WhenAll(running.Select(task => task.ContinueWith(_ => { }, TaskScheduler.Default)));
        }
    }

    internal Task<JudgmentOutcome<T>> Start<T>(
        Func<CancellationToken, Task<PreparedChoice<T>>> prepare, Threshold threshold, CancellationToken queue)
    {
        var judgment = RunAsync(prepare, threshold, queue);
        lock (_gate)
            _running.Add(judgment);
        _ = judgment.ContinueWith(finished =>
        {
            lock (_gate)
                _running.Remove(finished);
        }, TaskScheduler.Default);
        return judgment;
    }

    private async Task<JudgmentOutcome<T>> RunAsync<T>(
        Func<CancellationToken, Task<PreparedChoice<T>>> prepare, Threshold threshold, CancellationToken queue)
    {
        try
        {
            await _slots.WaitAsync(queue);
        }
        catch (OperationCanceledException)
        {
            // The budget ran out before this judgment got a slot: it is not started.
            return JudgmentOutcome<T>.Unchecked(UncheckedReason.Budget);
        }

        try
        {
            var prepared = await prepare(CancellationToken.None);
            if (prepared.Unchecked is { } reason)
                return JudgmentOutcome<T>.Unchecked(reason);
            if (prepared.Question is not { } question)
                return JudgmentOutcome<T>.NothingToAsk;
            return await AskAsync(question, threshold, queue);
        }
        finally
        {
            _slots.Release();
        }
    }

    // Never read the cache when the decision model is unconfigured so stale cached answers do not stand in for a removed model.
    private async Task<JudgmentOutcome<T>> AskAsync<T>(ChoiceQuestion<T> question, Threshold threshold, CancellationToken queue)
    {
        var choice = ChoiceJudge.Number(question);
        var cacheKey = CacheKey(choice.State, choice.Instructions, choice.Options);
        if (!judge.Configured)
            return JudgmentOutcome<T>.Unchecked(UncheckedReason.Unconfigured);
        var probabilities = index.CachedJudgment(cacheKey);
        if (probabilities is null)
        {
            if (judge.Health.CoolingDown)
                return JudgmentOutcome<T>.Unchecked(UncheckedReason.ModelUnavailable);
            if (queue.IsCancellationRequested)
                return JudgmentOutcome<T>.Unchecked(UncheckedReason.Budget);
            probabilities = await judge.ProbabilitiesAsync(choice, CancellationToken.None);
            if (probabilities is null)
                return JudgmentOutcome<T>.Unchecked(UncheckedReason.ModelUnavailable);
            index.StoreJudgment(cacheKey, probabilities, time.GetUtcNow());
        }
        return choice.Outcome(probabilities, threshold);
    }

    internal static string CacheKey(string state, string instructions, IReadOnlyDictionary<string, string> options)
    {
        var content = JsonSerializer.Serialize(
            new CacheKeyContent(
                "choice", state, instructions,
                options.OrderBy(option => option.Key, StringComparer.Ordinal).Select(option => new[] { option.Key, option.Value }).ToArray()),
            CoreJson.Default.CacheKeyContent);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content))).ToLowerInvariant();
    }

    internal sealed record CacheKeyContent(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("state")] string State,
        [property: JsonPropertyName("instructions")] string Instructions,
        [property: JsonPropertyName("options")] string[][] Options);
}
