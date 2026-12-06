using TacitMemory.Core.Formats;

namespace TacitMemory.Core.Documents;

internal static class HeaderProblems
{
    public static List<FormatIssue> Of(FrontMatter header, IReadOnlyList<string> allowed)
    {
        if (header.Root is null)
            return [new FormatIssue("", "YAML header", "yaml header", "The YAML header between the --- lines is missing or cannot be parsed.")];
        return header.Keys.Where(key => !allowed.Contains(key))
            .Select(key => new FormatIssue("", "YAML header", "unknown key", $"\"{key}\" is not a header key; allowed: {string.Join(", ", allowed)}."))
            .ToList();
    }
}
