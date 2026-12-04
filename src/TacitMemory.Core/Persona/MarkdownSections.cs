namespace TacitMemory.Core.Persona;

internal static class MarkdownSections
{
    public static int LastHeading(IReadOnlyList<string> lines, Func<string, bool> isHeading)
    {
        for (var i = lines.Count - 1; i >= 0; i--)
        {
            if (lines[i].StartsWith("## ", StringComparison.Ordinal) && isHeading(lines[i][3..].Trim()))
                return i;
        }

        return -1;
    }

    public static int EndOfSection(IReadOnlyList<string> lines, int heading)
    {
        var subsection = lines[heading].StartsWith("### ", StringComparison.Ordinal);
        var end = heading + 1;
        while (end < lines.Count && !(lines[end].StartsWith("## ", StringComparison.Ordinal)
            || subsection && lines[end].StartsWith("### ", StringComparison.Ordinal)))
            end++;

        var at = heading + 1;
        for (var i = heading + 1; i < end; i++)
        {
            if (lines[i].Trim().Length > 0)
                at = i + 1;
        }

        return at;
    }
}
