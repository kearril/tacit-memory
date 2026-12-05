using TacitMemory.Core.Models;

namespace TacitMemory.Core.Index;

internal sealed class VectorSync(MemoryIndex index, EmbeddingModel model)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Lock _backgroundGate = new();

    public async Task<bool> FillAsync(CancellationToken cancellationToken)
    {
        if (!model.Configured)
            return true;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            while (true)
            {
                var pending = index.PendingUnits(EmbeddingModel.BatchSize * 4);
                if (pending.Count == 0)
                    return true;
                var vectors = await model.EmbedAsync(pending.Select(unit => unit.Passage).ToList(), cancellationToken);
                if (vectors is null)
                    return false;
                index.StoreVectors(pending.Zip(vectors).ToList());
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task PrepareSearchAsync(int dimension, CancellationToken cancellationToken)
    {
        if (index.Dimension is { } stored && stored != dimension)
            index.ResetVectors();
        if (index.HasPendingVectors())
            await FillAsync(cancellationToken);
    }

    public void FillInBackground()
    {
        lock (_backgroundGate)
        {
            Background = Background.ContinueWith(
                _ => FillSafelyAsync(),
                CancellationToken.None,
                TaskContinuationOptions.None,
                TaskScheduler.Default).Unwrap();
        }
    }

    public Task Background { get; private set; } = Task.CompletedTask;

    private async Task FillSafelyAsync()
    {
        try
        {
            await FillAsync(CancellationToken.None);
        }
        catch (Exception e) when (e is ObjectDisposedException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException or IOException)
        {
            // The service is shutting down, or the index is busy: the units stay pending for the next fill.
        }
    }
}
