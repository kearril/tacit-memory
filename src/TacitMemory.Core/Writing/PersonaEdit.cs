using TacitMemory.Core.Documents;

namespace TacitMemory.Core.Writing;

/// <summary>A rule to add: its persona section, optional domain (with the trigger a new domain needs) and tags.</summary>
internal sealed record RuleInput(string Section, string? Domain, string? Trigger, ApplyTags? Tags, string Text)
{
    public string Line => "- " + (Tags is null ? "" : Tags + " ") + Text;

    public string CandidateLine
    {
        get
        {
            var head = Section.ToLowerInvariant() + (Domain is null ? "" : " @" + Domain) + (Trigger is null ? "" : " trigger: " + Trigger);
            return $"- [{head}] " + (Tags is null ? "" : Tags + " ") + Text;
        }
    }

    public static RuleInput Of(Candidate candidate) => new(candidate.Section, candidate.Domain, candidate.Trigger, candidate.Tags, candidate.Text);
}

internal static class PersonaEdit
{
    /// <summary>
    /// Adds a rule at the end of its section, creating the section, or the domain with its trigger line, when missing.
    /// Returns null when the rule names a new domain without a trigger.
    /// </summary>
    public static string? AddRule(string text, RuleInput rule)
    {
        var lines = Markdown.Lines(text).ToList();
        MarkdownEdit.TrimEnd(lines);
        var persona = PersonaText.Parse(text);
        if (rule.Domain is null)
        {
            if (persona.Section(rule.Section) is { } section)
                return Insert(lines, EndOf(lines, section.Line), rule.Line);
            // A new global section goes before the domains, which follow the global sections.
            var at = persona.Domains.Count > 0 ? persona.Domains.Min(domain => domain.Line) : lines.Count;
            return Insert(lines, at, ["## " + rule.Section, rule.Line, ""], blankBefore: true);
        }

        if (persona.Domain(rule.Domain) is not { } domain)
        {
            if (string.IsNullOrWhiteSpace(rule.Trigger))
                return null;
            return Insert(lines, lines.Count, ["## Domain: " + rule.Domain, "Trigger: " + rule.Trigger, "### " + rule.Section, rule.Line], blankBefore: true);
        }

        var domainEnd = DomainEnd(lines, domain.Line);
        if (domain.Sections.FirstOrDefault(sub => sub.Name.Length > 0 && string.Equals(sub.Name, rule.Section, StringComparison.OrdinalIgnoreCase)) is { } existing)
            return Insert(lines, EndOf(lines, existing.Line, domainEnd), rule.Line);
        return Insert(lines, domainEnd, ["### " + rule.Section, rule.Line]);
    }

    /// <summary>Candidates.md without the lines of the given candidates.</summary>
    public static string RemoveCandidates(string text, IEnumerable<Candidate> removed)
    {
        var drop = removed.Select(candidate => candidate.Line).ToHashSet();
        var lines = Markdown.Lines(text).Where((_, i) => !drop.Contains(i)).ToList();
        MarkdownEdit.TrimEnd(lines);
        return lines.Count == 0 ? "" : MarkdownEdit.Join(lines);
    }

    public static string AddCandidate(string text, RuleInput rule)
    {
        var lines = Markdown.Lines(text).ToList();
        MarkdownEdit.TrimEnd(lines);
        lines.Add(rule.CandidateLine);
        return MarkdownEdit.Join(lines);
    }

    // The end of a section: the next heading, without the blank lines before it.
    private static int EndOf(List<string> lines, int heading, int? limit = null)
    {
        var end = heading + 1;
        var stop = limit ?? lines.Count;
        var code = InCode(lines);
        while (end < stop && (code.Contains(end) || (!lines[end].StartsWith("## ", StringComparison.Ordinal) && !lines[end].StartsWith("### ", StringComparison.Ordinal))))
            end++;
        while (end > heading + 1 && lines[end - 1].Trim().Length == 0)
            end--;
        return end;
    }

    private static int DomainEnd(List<string> lines, int heading)
    {
        var end = heading + 1;
        var code = InCode(lines);
        while (end < lines.Count && (code.Contains(end) || !lines[end].StartsWith("## ", StringComparison.Ordinal)))
            end++;
        while (end > heading + 1 && lines[end - 1].Trim().Length == 0)
            end--;
        return end;
    }

    // A heading inside a fenced block belongs to the rule or note around it, not to the outline.
    private static HashSet<int> InCode(List<string> lines) =>
        Markdown.CodeFlags(lines, 0, lines.Count).Where(line => line.InCode).Select(line => line.Index).ToHashSet();

    private static string Insert(List<string> lines, int at, string line) => Insert(lines, at, [line]);

    private static string Insert(List<string> lines, int at, string[] added, bool blankBefore = false)
    {
        var block = added.ToList();
        if (blankBefore && at > 0 && lines[at - 1].Trim().Length > 0)
            block.Insert(0, "");
        lines.InsertRange(at, block);
        var result = lines.ToList();
        MarkdownEdit.TrimEnd(result);
        return MarkdownEdit.Join(result);
    }
}
