using System.Globalization;
using TacitMemory.Core.Formats;

namespace TacitMemory.Core.Documents;

/// <summary>
/// pages/&lt;slug&gt;.md. Links are the wikilink targets of the body outside code; sources are the items of its Sources
/// section. Only <see cref="Deprecated"/> marks a page as overturned.
/// </summary>
internal sealed record PageText(
    string? Title,
    string? Type,
    IReadOnlyList<string> Tags,
    DateOnly? Verified,
    IReadOnlyList<string> Supersedes,
    bool Deprecated,
    IReadOnlyList<MarkdownSection> Sections,
    IReadOnlyList<string> Links,
    IReadOnlyList<string> Sources,
    IReadOnlyList<FormatIssue> Problems)
{
    public static readonly IReadOnlyList<string> Types = ["decision", "lesson", "reference"];
    private static readonly IReadOnlyList<string> HeaderKeys = ["title", "type", "tags", "verified", "supersedes", "deprecated"];

    public static PageText Parse(string text)
    {
        var lines = Markdown.Lines(text);
        var header = Markdown.ReadFrontMatter(lines);
        var problems = HeaderProblems.Of(header, HeaderKeys);
        var known = header.Root is not null;

        var title = header.Scalar("title")?.Trim();
        if (known && string.IsNullOrEmpty(title))
            problems.Add(Issue("title", "The page has no title."));

        var type = header.Scalar("type")?.Trim();
        if (known && string.IsNullOrEmpty(type))
            problems.Add(Issue("type", $"The page has no type; it must be one of: {string.Join(", ", Types)}."));
        else if (known && !Types.Contains(type))
            problems.Add(Issue("type", $"Type \"{type}\" is not one of: {string.Join(", ", Types)}."));

        DateOnly? verified = null;
        if (header.Scalar("verified") is { } day)
        {
            if (DateOnly.TryParseExact(day.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                verified = parsed;
            else
                problems.Add(Issue("verified", $"Verified date \"{day}\" must be YYYY-MM-DD."));
        }

        var supersedes = header.List("supersedes");
        foreach (var slug in supersedes.Where(slug => !Markdown.IsSlug(slug)))
            problems.Add(Issue("supersedes", $"\"{slug}\" in supersedes is not a page slug."));

        var deprecated = false;
        if (header.Scalar("deprecated") is { } flag && !bool.TryParse(flag.Trim(), out deprecated))
            problems.Add(Issue("deprecated", $"Deprecated must be true or false, not \"{flag}\"."));

        var sections = Markdown.Sections(lines, header.BodyStart, lines.Length, level: 2);
        var sources = sections.FirstOrDefault(section => string.Equals(section.Name, "Sources", StringComparison.OrdinalIgnoreCase)) is { } listed
            ? Markdown.OutsideFences(lines, listed.From, listed.To)
                .Select(i => lines[i].TrimEnd())
                .Where(line => line.StartsWith("- ", StringComparison.Ordinal))
                .Select(line => line[2..].Trim())
                .ToList()
            : [];

        return new PageText(title, type, header.List("tags"), verified, supersedes, deprecated, sections,
            Markdown.WikilinkTargets(lines, header.BodyStart, lines.Length), sources, problems);
    }

    private static FormatIssue Issue(string key, string description) => new("", "YAML header", key, description);
}
