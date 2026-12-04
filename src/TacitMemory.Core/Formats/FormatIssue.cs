using TacitMemory.Core.Consolidation;

namespace TacitMemory.Core.Formats;

internal sealed record FormatIssue(string File, string Location, string Kind, string Description, int? Line = null)
{
    public static FormatIssue AtLine(int line, string kind, string description) =>
        new("", $"line {line}", kind, description, line);

    public string ToFinding() => $"- {File}, {Location} ({Kind}): {Description} Fix directly.";
}

internal static class MemoryFileReport
{
    public static MemoryFileInfo Of(TacitConfig config, string relative)
    {
        var path = Path.GetFullPath(MemoryLayout.Full(config.MemoryPath, relative));
        var problems = File.Exists(path)
            ? FormatViolations.FileIssues(config, relative)
                .Select(issue => new FileProblem(issue.Line, issue.Location, issue.Kind, issue.Description))
                .ToList()
            : [];
        return new MemoryFileInfo(path, problems);
    }
}
