namespace TacitMemory.Core.Formats;

internal sealed record FormatIssue(string File, string Location, string Kind, string Description, int? Line = null)
{
    public static FormatIssue AtLine(int line, string kind, string description) =>
        new("", $"line {line}", kind, description, line);

    public string ToFinding() => $"- {File}, {Location} ({Kind}): {Description} Fix directly.";
}
