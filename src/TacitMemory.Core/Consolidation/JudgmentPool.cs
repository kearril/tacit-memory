using System.Text.Json;
using System.Text.Json.Serialization;
using TacitMemory.Core.Configuration;
using TacitMemory.Core.Decisions;
using TacitMemory.Core.Index;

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
            // TryReady rejects unconfigured decision models before AskAsync reads the cache so stale answers do not stand in for a removed model.
            if (!judge.TryReady(prepared, out var question, out var shortcut))
                return shortcut;
            return await AskAsync(question, threshold, queue);
        }
        finally
        {
            _slots.Release();
        }
    }

    private async Task<JudgmentOutcome<T>> AskAsync<T>(ChoiceQuestion<T> question, Threshold threshold, CancellationToken queue)
    {
        var choice = ChoiceJudge.Number(question);
        var cacheKey = CacheKey(choice.State, choice.Instructions, choice.Options);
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
        return ContentHash.Of(content);
    }

    internal sealed record CacheKeyContent(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("state")] string State,
        [property: JsonPropertyName("instructions")] string Instructions,
        [property: JsonPropertyName("options")] string[][] Options);
}

internal sealed class JudgmentSession(JudgmentPool pool, TimeProvider time, CancellationToken cancellationToken) : IDisposable
{
    private readonly CancellationToken _request = cancellationToken;

    private readonly CancellationTokenSource _queue = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

    private readonly CancellationTokenSource _ended = new();

    private Task? _expired;

    public bool BudgetRanOut { get; private set; }

    public bool ModelUnavailable { get; private set; }

    public Task<JudgmentOutcome<T>> Submit<T>(Func<CancellationToken, Task<PreparedChoice<T>>> prepare, Threshold threshold) =>
        pool.Start(prepare, threshold, _queue.Token);

    public void StartBudget(TimeSpan budget)
    {
        if (_expired is not null)
            throw new InvalidOperationException("The budget of a consolidation is started once.");
        _expired = Task.Delay(budget, time, _ended.Token).ContinueWith(_ => _queue.Cancel(), TaskScheduler.Default);
    }

    public async Task<JudgmentOutcome<T>> CollectAsync<T>(Task<JudgmentOutcome<T>> judgment)
    {
        var expired = _expired ?? throw new InvalidOperationException("The budget of a consolidation starts before its judgments are collected.");
        _request.ThrowIfCancellationRequested();
        if (!judgment.IsCompleted)
            await Task.WhenAny(judgment, expired);
        _request.ThrowIfCancellationRequested();
        if (judgment.IsCompleted)
        {
            var outcome = await judgment;
            if (outcome.Reason == UncheckedReason.ModelUnavailable)
                ModelUnavailable = true;
            return outcome;
        }
        BudgetRanOut = true;
        return JudgmentOutcome<T>.Unchecked(UncheckedReason.Budget);
    }

    public void Dispose()
    {
        _ended.Cancel();
        _queue.Cancel();
    }
}
