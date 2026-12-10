using System.Globalization;
using TacitMemory.Core.Documents;

namespace TacitMemory.Core.Writing;

/// <summary>The header of a page as the writers render it, keys in a fixed order.</summary>
internal sealed record PageFields(string Title, string Type, IReadOnlyList<string> Tags, DateOnly Verified, IReadOnlyList<string> Supersedes, bool Deprecated)
{
    public static PageFields Of(PageText page, DateOnly today) =>
        new(page.Title ?? "", page.Type ?? "", page.Tags, page.Verified ?? today, page.Supersedes, page.Deprecated);

    public IEnumerable<string> Render()
    {
        yield return "---";
        yield return "title: " + MarkdownEdit.Scalar(Title);
        yield return "type: " + Type;
        if (Tags.Count > 0)
            yield return "tags: " + MarkdownEdit.FlowList(Tags);
        yield return "verified: " + Verified.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (Supersedes.Count > 0)
            yield return "supersedes: " + MarkdownEdit.FlowList(Supersedes);
        if (Deprecated)
            yield return "deprecated: true";
        yield return "---";
    }
}

internal static class PageEdit
{
    public const string SourcesSection = "Sources";

    public static string Compose(PageFields header, IReadOnlyList<string> body)
    {
        var lines = header.Render().ToList();
        var content = body.ToList();
        while (content.Count > 0 && content[0].Trim().Length == 0)
            content.RemoveAt(0);
        if (content.Count > 0)
            lines.Add("");
        lines.AddRange(content);
        return MarkdownEdit.Join(lines);
    }

    /// <summary>Adds the sources a page does not list yet to its Sources section, which is kept last.</summary>
    public static List<string> AddSources(List<string> body, IReadOnlyList<string> sources)
    {
        if (sources.Count == 0)
            return body;
        var page = PageText.Parse(MarkdownEdit.Join(body));
        var listed = page.Sources.ToList();
        var added = sources.Where(source => !listed.Contains(source, StringComparer.Ordinal)).Distinct(StringComparer.Ordinal).ToList();
        if (added.Count == 0)
            return body;
        var section = page.Sections.FirstOrDefault(found => string.Equals(found.Name, SourcesSection, StringComparison.OrdinalIgnoreCase));
        var items = (section is null ? [] : MarkdownEdit.Lines(section.Body)).Where(line => line.Length > 0).Concat(added.Select(source => "- " + source));
        return MarkdownEdit.SetSection(body, section?.Name ?? SourcesSection, string.Join('\n', items));
    }

    /// <summary>The body without its Sources section, so a new body can replace the rest and keep the sources.</summary>
    public static (List<string> Others, string? Sources) SplitSources(List<string> body)
    {
        var section = Markdown.Sections(body, 0, body.Count, level: 2)
            .FirstOrDefault(found => string.Equals(found.Name, SourcesSection, StringComparison.OrdinalIgnoreCase));
        if (section is null)
            return (body, null);
        var rest = body.Take(section.Line).Concat(body.Skip(section.To)).ToList();
        MarkdownEdit.TrimEnd(rest);
        return (rest, section.Body);
    }
}
