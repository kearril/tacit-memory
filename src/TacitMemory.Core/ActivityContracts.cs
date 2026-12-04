namespace TacitMemory.Core;

public sealed record ActivityMonths(IReadOnlyList<string> Months, string Current);

public sealed record ActivityMonthView(
    string Month,
    MemoryFileInfo File,
    IReadOnlyList<ActivityDayView> Days,
    IReadOnlyList<ActivitySummaryView> Summaries);

public sealed record ActivityDayView(string Date, IReadOnlyList<ActivityItemView> Activities);

public sealed record ActivityItemView(
    string Code, string? Workstream, string Text, string? Machine, IReadOnlyList<string> Lines, IReadOnlyList<SourceView> Sources, long Uses);

public sealed record ActivitySummaryView(string Kind, string Label, string First, string Last, string Text);
