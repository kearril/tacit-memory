namespace TacitMemory.Core;

public sealed record ActivityReport(
    DateOnly From,
    DateOnly To,
    IReadOnlyList<ActivityDay> Days,
    IReadOnlyList<DateOnly> ConsolidationDays,
    IReadOnlyList<string> SkippedFiles,
    bool HistoryUnreadable);

public sealed record ActivityDay(DateOnly Day, IReadOnlyList<WorkstreamCount> Workstreams, int Unlabeled);

public sealed record WorkstreamCount(string Workstream, int Count);
