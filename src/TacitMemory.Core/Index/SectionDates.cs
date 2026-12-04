using System.Globalization;

namespace TacitMemory.Core.Index;

internal static class SectionDates
{
    public static string Note(IReadOnlyDictionary<string, DateOnly> changed, string section) =>
        changed.TryGetValue(section, out var date)
            ? $" (last changed {date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)})"
            : "";
}
