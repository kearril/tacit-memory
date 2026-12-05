using TacitMemory.Core.Localization;
using TacitMemory.Core.Persona;
using TacitMemory.Core.Recent;
using TacitMemory.Core.Workstreams;

namespace TacitMemory.Core.Injection;

internal sealed record ResidentContent(
    string MachineName,
    string? MachineDescription,
    PersonaDocument Persona,
    IReadOnlyList<string> SituationalRules,
    IReadOnlyList<string> Workstreams)
{
    public const int ActiveDays = 28;

    public static ResidentContent Read(TacitConfig config, DateOnly today, PersonaDocument persona)
    {
        var domains = persona.Blocks
            .Where(block => block.Scope.Kind == PersonaScopeKind.Domain)
            .Select(DomainRow)
            .ToList();
        return new ResidentContent(config.Machine.Name, config.Machine.Description, persona, domains, WorkstreamRows(config, today));
    }

    public static IReadOnlyList<string> WorkstreamRows(TacitConfig config, DateOnly today)
    {
        var established = WorkstreamFile.Established(config.MemoryPath);
        if (established.Count == 0)
            return [];

        var latest = LatestActivityDays(config.MemoryPath, today);
        var windowStart = today.AddDays(1 - ActiveDays);
        var active = established
            .Where(entry => latest.TryGetValue(entry.Name, out var day) && day >= windowStart && day <= today)
            .OrderByDescending(entry => latest[entry.Name])
            .ThenBy(entry => entry.Name, StringComparer.Ordinal)
            .ToList();
        var quiet = established
            .Where(entry => !active.Contains(entry))
            .OrderBy(entry => entry.Name, StringComparer.Ordinal)
            .ToList();

        return active.Select(ActiveRow)
            .Concat(quiet.Select(entry => WorkstreamRow(entry.Name, entry.Background)))
            .ToList();
    }

    // Ignore future-dated entries so a typo does not hide real activity or skew ordering.
    private static Dictionary<string, DateOnly> LatestActivityDays(string memoryPath, DateOnly today)
    {
        var latest = new Dictionary<string, DateOnly>(StringComparer.Ordinal);
        foreach (var activity in RecentFile.AllActivities(memoryPath))
        {
            if (activity.Workstream is not { } name || activity.Day > today)
                continue;
            if (!latest.TryGetValue(name, out var day) || activity.Day > day)
                latest[name] = activity.Day;
        }

        return latest;
    }

    private static string ActiveRow(WorkstreamEntry entry) =>
        entry.Recent is null
            ? WorkstreamRow(entry.Name, entry.Background)
            : $"{WorkstreamRow(entry.Name, entry.Background)} {StructureWords.Field(StructureWords.Recent, entry.Recent)}";

    private static string WorkstreamRow(string name, string background) => $"- {name}: {background}";

    private static string DomainRow(PersonaBlock block)
    {
        var entries = block.Entries.Count == 1 ? "1 entry" : $"{block.Entries.Count} entries";
        return string.IsNullOrWhiteSpace(block.Trigger)
            ? $"- {block.Scope.Name} ({entries})"
            : $"- {block.Scope.Name}: {block.Trigger} ({entries})";
    }
}
