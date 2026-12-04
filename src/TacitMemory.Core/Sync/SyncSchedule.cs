using Microsoft.Extensions.Logging;
using TacitMemory.Core.Localization;
using TacitMemory.Core.Logging;
using TacitMemory.Core.Maintenance;

namespace TacitMemory.Core.Sync;

internal sealed class SyncSchedule : IDisposable
{
    private readonly MemorySync _sync;
    private readonly MaintenanceGate _gate;
    private readonly ServiceLog _log;
    private readonly ITimer? _timer;
    private readonly TimeSpan _period;
    private readonly Lock _lock = new();
    private Task _completion = Task.CompletedTask;
    private bool _waiting;

    public SyncSchedule(MemorySync sync, MaintenanceGate gate, ServiceLog log, TimeProvider time, SyncConfig config)
    {
        _sync = sync;
        _gate = gate;
        _log = log;
        _period = TimeSpan.FromMinutes(config.PullMinutes);
        // A one-shot timer armed again on each tick, so ticks never pile up behind a sync that is slow to finish.
        if (sync.Enabled && config.PullMinutes > 0)
            _timer = time.CreateTimer(_ => OnTick(), null, _period, Timeout.InfiniteTimeSpan);
    }

    private void OnTick()
    {
        Schedule(SyncTrigger.Timer);
        try
        {
            _timer?.Change(_period, Timeout.InfiniteTimeSpan);
        }
        catch (ObjectDisposedException)
        {
            // The runtime closed meanwhile.
        }
    }

    public Task Completion
    {
        get
        {
            lock (_lock)
                return _completion;
        }
    }

    public void Schedule(SyncTrigger trigger)
    {
        if (!_sync.Enabled)
            return;
        lock (_lock)
        {
            if (_waiting)
                return;
            _waiting = true;
            _completion = _completion.ContinueWith(_ => RunAsync(trigger), TaskScheduler.Default).Unwrap();
        }
    }

    // Never let exceptions escape; nobody awaits this background run except tests.
    private async Task RunAsync(SyncTrigger trigger)
    {
        try
        {
            using var hold = await _gate.WriteAsync(CancellationToken.None);
            lock (_lock)
                _waiting = false;
            await _sync.RunAsync(trigger, CancellationToken.None);
        }
        catch (ObjectDisposedException)
        {
            // The service is shutting down; the sync waits for the next start.
        }
        catch (Exception e)
        {
            _log.Record(LogLevel.Warning, LogMessages.SyncNotDone, MemorySync.TriggerName(trigger), e.Message);
        }
        finally
        {
            lock (_lock)
                _waiting = false;
        }
    }

    public void Dispose() => _timer?.Dispose();
}
