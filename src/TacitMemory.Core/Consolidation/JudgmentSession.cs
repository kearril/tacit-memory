using TacitMemory.Core.Decisions;

namespace TacitMemory.Core.Consolidation;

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
