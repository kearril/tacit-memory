namespace TacitMemory.Core.Recent;

internal sealed record RecentSummary(IReadOnlyList<RecentFile.Activity> Week)
{
    public const int WindowDays = 7;

    public static RecentSummary Read(string memoryPath, DateOnly today)
    {
        var start = today.AddDays(1 - WindowDays);
        var week = RecentFile.AllActivities(memoryPath)
            .Where(activity => activity.Day >= start && activity.Day <= today)
            .Reverse()
            .OrderByDescending(activity => activity.Day)
            .ToList();

        return new RecentSummary(week);
    }
}
