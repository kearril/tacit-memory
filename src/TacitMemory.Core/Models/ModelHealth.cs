using Microsoft.Extensions.Logging;
using TacitMemory.Core.Localization;
using TacitMemory.Core.Logging;

namespace TacitMemory.Core.Models;

internal sealed class ModelHealth(TimeProvider time, string role, ServiceLog log)
{
    public static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(30);

    private readonly Lock _gate = new();
    private DateTimeOffset? _coolingUntil;

    public bool CoolingDown
    {
        get
        {
            lock (_gate)
                return _coolingUntil is { } until && time.GetUtcNow() < until;
        }
    }

    public TimeSpan? CooldownRemaining
    {
        get
        {
            lock (_gate)
            {
                if (_coolingUntil is not { } until)
                    return null;
                var left = until - time.GetUtcNow();
                return left > TimeSpan.Zero ? left : null;
            }
        }
    }

    public void Succeeded()
    {
        lock (_gate)
            _coolingUntil = null;
    }

    public void Failed()
    {
        lock (_gate)
            _coolingUntil = time.GetUtcNow() + Cooldown;
        log.Record(LogLevel.Warning, LogMessages.ModelFailed, role, (int)Cooldown.TotalSeconds);
    }
}
