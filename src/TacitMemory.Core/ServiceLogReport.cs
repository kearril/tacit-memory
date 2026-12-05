namespace TacitMemory.Core;

public sealed record ServiceLogDays(DateOnly Today, IReadOnlyList<DateOnly> Dates);

public sealed record ServiceLogDay(DateOnly Date, DateOnly Today, IReadOnlyList<ServiceLogEntry> Entries, int Next);

public sealed record ServiceLogEntry(DateTimeOffset? Time, ServiceLogLevel Level, string Message);

public enum ServiceLogLevel
{
    Information,
    Warning,
    Error,
}
