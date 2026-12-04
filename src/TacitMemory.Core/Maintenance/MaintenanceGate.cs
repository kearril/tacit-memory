namespace TacitMemory.Core.Maintenance;

// 3-mode gate: reads share with reads/writes, writes serialize against writes, maintenance is exclusive (blocks new arrivals to prevent starvation).
internal sealed class MaintenanceGate : IDisposable
{
    private readonly Lock _gate = new();
    private readonly List<Waiter> _reads = [];
    private readonly List<Waiter> _writes = [];
    private readonly List<Waiter> _maintenances = [];

    private int _shared;

    private bool _writing;

    private bool _maintaining;

    private bool _disposed;

    public Task<Hold> ReadAsync(CancellationToken cancellationToken) => AcquireAsync(Kind.Read, cancellationToken);

    public Task<Hold> WriteAsync(CancellationToken cancellationToken) => AcquireAsync(Kind.Write, cancellationToken);

    public Task<Hold> MaintenanceAsync(CancellationToken cancellationToken) => AcquireAsync(Kind.Maintenance, cancellationToken);

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            foreach (var waiter in _reads.Concat(_writes).Concat(_maintenances))
                waiter.Source.TrySetException(new ObjectDisposedException(nameof(MaintenanceGate)));
            _reads.Clear();
            _writes.Clear();
            _maintenances.Clear();
        }
    }

    private async Task<Hold> AcquireAsync(Kind kind, CancellationToken cancellationToken)
    {
        var waiter = new Waiter(kind);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            QueueOf(kind).Add(waiter);
            Grant();
        }

        using var registration = cancellationToken.Register(() => Abandon(waiter, cancellationToken));
        return await waiter.Source.Task;
    }

    private void Abandon(Waiter waiter, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (QueueOf(waiter.Kind).Remove(waiter))
                Grant();
        }

        waiter.Source.TrySetCanceled(cancellationToken);
    }

    private void Grant()
    {
        if (_disposed || _maintaining)
            return;

        if (_maintenances.Count > 0)
        {
            // A maintenance waiting keeps new reads and writes out; it starts when the holders already inside have let go.
            if (_shared > 0)
                return;
            _maintaining = true;
            Complete(_maintenances);
            return;
        }

        foreach (var read in _reads)
        {
            _shared++;
            read.Source.TrySetResult(new Hold(() => Release(Kind.Read)));
        }
        _reads.Clear();

        if (!_writing && _writes.Count > 0)
        {
            _writing = true;
            _shared++;
            Complete(_writes);
        }
    }

    private void Complete(List<Waiter> queue)
    {
        var first = queue[0];
        queue.RemoveAt(0);
        first.Source.TrySetResult(new Hold(() => Release(first.Kind)));
    }

    private void Release(Kind kind)
    {
        lock (_gate)
        {
            switch (kind)
            {
                case Kind.Read:
                    _shared--;
                    break;
                case Kind.Write:
                    _writing = false;
                    _shared--;
                    break;
                case Kind.Maintenance:
                    _maintaining = false;
                    break;
            }

            Grant();
        }
    }

    private List<Waiter> QueueOf(Kind kind) => kind switch
    {
        Kind.Read => _reads,
        Kind.Write => _writes,
        _ => _maintenances,
    };

    private enum Kind
    {
        Read,
        Write,
        Maintenance,
    }

    private sealed class Waiter(Kind kind)
    {
        public Kind Kind { get; } = kind;

        public TaskCompletionSource<Hold> Source { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}

internal sealed class Hold(Action release) : IDisposable
{
    private Action? _release = release;

    public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
}
