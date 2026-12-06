using System.Text.RegularExpressions;
using TacitMemory.Core.Formats;

namespace TacitMemory.Core.Documents;

/// <summary>
/// One line of candidates.md: <c>- [section @domain trigger: when] {tags} text</c>, where domain, trigger and tags are optional.
/// <see cref="Section"/> is the persona section name as persona.md spells it; <see cref="Number"/> counts from 1.
/// </summary>
internal sealed record Candidate(int Number, string Section, string? Domain, string? Trigger, ApplyTags? Tags, string Text, int Line);

internal sealed partial record CandidateList(IReadOnlyList<Candidate> Items, IReadOnlyList<FormatIssue> Problems)
{
    public static CandidateList Parse(string text)
    {
        var lines = Markdown.Lines(text);
        var items = new List<Candidate>();
        var problems = new List<FormatIssue>();
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0)
                continue;

            var match = Item().Match(line);
            var section = match.Success
                ? PersonaText.SectionNames.FirstOrDefault(name => string.Equals(name, match.Groups["section"].Value.Trim(), StringComparison.OrdinalIgnoreCase))
                : null;
            var domain = match.Groups["domain"] is { Success: true } named ? named.Value.ToLowerInvariant() : null;
            if (section is null || (domain is not null && !Markdown.IsSlug(domain)))
            {
                problems.Add(FormatIssue.AtLine(i + 1, "candidate line",
                    "A candidate is one line: - [<section>] text or - [<section> @<domain>] text, where section is must, defaults, about me or capabilities."));
                continue;
            }

            var trigger = match.Groups["trigger"].Value.Trim() is { Length: > 0 } when ? when : null;
            var (tags, rest) = ApplyTags.Split(match.Groups["rest"].Value);
            items.Add(new Candidate(items.Count + 1, section, domain, trigger, tags, rest.Trim(), i));
        }

        return new CandidateList(items, problems);
    }

    [GeneratedRegex(@"^- \[(?<section>[a-z][a-z ]*?)(?:\s+@(?<domain>[^\s\]]+)(?:\s+trigger:\s*(?<trigger>[^\]]*?))?)?\s*\]\s+(?<rest>\S.*)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Item();
}
