using System.Globalization;
using System.Text.RegularExpressions;
using TacitMemory.Core.Localization;

namespace TacitMemory.Core.Persona;

internal sealed record CandidateOccurrence(DateOnly Day, string Quote, bool Rejected);

internal sealed record PersonaCandidate(string Text, PersonaSection Section, IReadOnlyList<CandidateOccurrence> Occurrences, PersonaScope Scope);

internal sealed record CandidatesDocument(IReadOnlyList<PersonaCandidate> Candidates, IReadOnlyList<PersonaCandidate> RejectionList)
{
    private static readonly Regex Occurrence = new(
        $@"^- (?<day>\d{{4}}-\d{{2}}-\d{{2}}) (?:(?<rejected>{StructureWords.Rejected}) )?{StructureWords.Quote}「(?<quote>.*)」$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static CandidatesDocument Parse(string text)
    {
        var candidates = new List<PersonaCandidate>();
        var rejectionList = new List<PersonaCandidate>();
        List<PersonaCandidate>? list = null;
        string? title = null;
        PersonaSection? belongsTo = null;
        string? scopeText = null;
        var occurrences = new List<CandidateOccurrence>();

        void EndCandidate()
        {
            if (list is not null && title is { Length: > 0 } && belongsTo is { } section)
                list.Add(new PersonaCandidate(title, section, occurrences, ScopeOfText(scopeText)));
            title = null;
            belongsTo = null;
            scopeText = null;
            occurrences = [];
        }

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                EndCandidate();
                var heading = line[3..].Trim();
                list = IsCandidatesHeading(heading) ? candidates
                    : IsRejectionListHeading(heading) ? rejectionList
                    : null;
            }
            else if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                EndCandidate();
                title = line[4..].Trim();
            }
            else if (title is not null)
            {
                belongsTo ??= BelongsToOf(line);
                scopeText ??= ScopeTextOf(line);
                if (OccurrenceOf(line) is { } occurrence)
                    occurrences.Add(occurrence);
            }
        }

        EndCandidate();
        return new CandidatesDocument(candidates, rejectionList);
    }

    internal static bool IsCandidatesHeading(string heading) => StructureWords.Is(heading, StructureWords.Candidates);

    internal static bool IsRejectionListHeading(string heading) => StructureWords.Is(heading, StructureWords.RejectionList);

    internal static bool IsBelongsToLine(string line) => StructureWords.After(line, StructureWords.BelongsTo) is not null;

    internal static PersonaSection? BelongsToOf(string line)
    {
        return StructureWords.After(line, StructureWords.BelongsTo) is { } section ? PersonaDocument.KindOf(section) : null;
    }

    internal static string? ScopeTextOf(string line)
    {
        return StructureWords.After(line, StructureWords.Scope);
    }

    internal static PersonaScope ScopeOfText(string? text) =>
        text is not null && PersonaScope.TryParse(text, out var scope) ? scope : PersonaScope.Global;

    internal static CandidateOccurrence? OccurrenceOf(string line)
    {
        var match = Occurrence.Match(line);
        return match.Success && DateOnly.TryParseExact(match.Groups["day"].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? new CandidateOccurrence(day, match.Groups["quote"].Value, match.Groups["rejected"].Success)
            : null;
    }
}
