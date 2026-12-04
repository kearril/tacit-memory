using TacitMemory.Core.Formats;
using TacitMemory.Core.Injection;
using TacitMemory.Core.Localization;
using TacitMemory.Core.Pages;

namespace TacitMemory.Core.Workstreams;

internal sealed record WorkstreamEntry(string Name, string Background, string? Recent);

internal sealed record WorkstreamParse(IReadOnlyList<WorkstreamEntry> Entries, IReadOnlyList<FormatIssue> Problems, IReadOnlyList<string> Names);

internal static class WorkstreamFile
{
    public static WorkstreamParse Read(string memoryPath) =>
        Parse(TextFile.Read(MemoryLayout.Full(memoryPath, MemoryLayout.Workstreams))?.Text ?? "");

    public static IReadOnlyList<WorkstreamEntry> Established(string memoryPath) => Read(memoryPath).Entries;

    public static WorkstreamParse Parse(string text)
    {
        var entries = new List<Candidate>();
        var problems = new List<FormatIssue>();
        Candidate? current = null;
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index].Trim();
            var at = $"line {index + 1}";
            if (line.Length == 0)
                continue;

            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                current = null;
                if (!IsSectionHeading(line[3..].Trim()))
                    problems.Add(Unrecognized(at, line));
                continue;
            }

            if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                current = new Candidate(line[4..].Trim(), index + 1);
                entries.Add(current);
                continue;
            }

            if (current is not null && StructureWords.After(line, StructureWords.Background) is { } background && current.Background is null)
            {
                current.Background = background;
                continue;
            }

            if (current is not null && StructureWords.After(line, StructureWords.Recent) is { } recent && current.Recent is null)
            {
                current.Recent = recent;
                continue;
            }

            problems.Add(Unrecognized(at, line));
        }

        var counts = entries.GroupBy(entry => entry.Name, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
        var established = new List<WorkstreamEntry>();
        foreach (var entry in entries)
        {
            var at = $"line {entry.Line}";
            var nameValid = PageId.IsWorkstreamName(entry.Name);
            if (!nameValid)
                problems.Add(new FormatIssue("", at, "Workstream name",
                    $"The workstream name \"{entry.Name}\" is not valid: use a-z, 0-9, '.', '_' and '-', and do not start with '.' or '_'.", FormatHandling.FixDirectly));
            if (counts[entry.Name] > 1)
                problems.Add(new FormatIssue("", at, "Duplicate workstream",
                    $"The workstream name \"{entry.Name}\" has {counts[entry.Name]} entries; keep one.", FormatHandling.FixDirectly));
            if (string.IsNullOrWhiteSpace(entry.Background))
                problems.Add(new FormatIssue("", at, "Missing background",
                    $"The workstream \"{entry.Name}\" has no background line (\"{StructureWords.Background}:\").", FormatHandling.FixDirectly));

            if (nameValid && counts[entry.Name] == 1 && !string.IsNullOrWhiteSpace(entry.Background))
                established.Add(new WorkstreamEntry(entry.Name, entry.Background!, string.IsNullOrWhiteSpace(entry.Recent) ? null : entry.Recent));
        }

        return new WorkstreamParse(established, problems, entries.Select(entry => entry.Name).ToList());
    }

    private static bool IsSectionHeading(string heading) => StructureWords.Is(heading, StructureWords.Workstream);

    private static FormatIssue Unrecognized(string at, string line) =>
        new("", at, "Unrecognized line", $"The line \"{line}\" is neither a workstream heading, a workstream name, nor a background or recent line.", FormatHandling.FixDirectly);

    private sealed class Candidate(string name, int line)
    {
        public string Name { get; } = name;

        public int Line { get; } = line;

        public string? Background { get; set; }

        public string? Recent { get; set; }
    }
}
