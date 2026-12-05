using TacitMemory.Core.Decisions;
using TacitMemory.Core.Index;
using TacitMemory.Core.Models;

namespace TacitMemory.Core.Persona;

internal sealed record ConflictingEntry(PersonaScope Scope, PersonaSection Section, PersonaEntry Entry, string Code);

internal sealed record RuleConflictVerdict(ConflictingEntry? Conflict, string? Note);

internal sealed class RuleConflictCheck(TacitConfig config, MemoryIndex index, EmbeddingModel embedding, VectorSync vectors, ChoiceJudge judge)
{
    public const int OtherOptions = 9;

    public const string DecisionDown =
        "Note: the decision model is unavailable, so whether the new entry conflicts with an existing persona entry was not checked.";

    public const string EmbeddingDown =
        "Note: the embedding model is unavailable, so whether the new entry conflicts with an existing persona entry was not checked.";

    internal const string Instructions =
        "The state is a new entry for the user's persona file, with its section in brackets. "
        + "Each option is an existing persona entry from any of the four sections, with its section in brackets. "
        + "Entries are kept as written, in whatever language they are in. "
        + "Choose the option if the new entry conflicts with it, duplicates it, or supersedes it: both cannot hold as written, "
        + "they say the same thing, or the new entry replaces the old one. Entries that are related but can both hold are not a match. "
        + "If no option conflicts with, duplicates or supersedes the new entry, choose the none option. Answer with the option key only.";

    internal const string NoneText = "None of the existing entries conflicts with, duplicates or supersedes the new entry.";

    private const int OptionLength = 250;

    public async Task<RuleConflictVerdict> RunAsync(
        string text, PersonaSection section, PersonaScope scope, PersonaDocument persona, PersonaEntry? replaced, CancellationToken cancellationToken)
    {
        var outcome = await judge.AskAsync(
            Neighbours.PersonaEntries,
            token => PrepareAsync(index, embedding, vectors, text, section, scope, persona, replaced?.Line, token),
            config.Decision.RuleConflict ?? Judgment.RuleConflict,
            cancellationToken);
        return new RuleConflictVerdict(outcome.Certain, outcome.Note(DecisionDown, EmbeddingDown));
    }

    internal static async Task<PreparedChoice<ConflictingEntry>> PrepareAsync(
        MemoryIndex index,
        EmbeddingModel embedding,
        VectorSync vectors,
        string text,
        PersonaSection section,
        PersonaScope scope,
        PersonaDocument persona,
        int? excludedLine,
        CancellationToken cancellationToken)
    {
        if (!persona.KnownEntries().Any(entry => JudgedAgainst(entry.Scope, scope) && entry.Entry.Line != excludedLine))
            return PreparedChoice<ConflictingEntry>.Nothing;
        var vector = await embedding.EmbedAsync([text], cancellationToken);
        if (vector is null)
            return PreparedChoice<ConflictingEntry>.EmbeddingUnavailable(embedding.Configured);
        await vectors.PrepareSearchAsync(vector[0].Length, cancellationToken);
        // One more than OtherOptions: the excluded entry may be among the nearest and is skipped by Nearest.
        var hits = index.SearchJudgments(vector[0], [SourceKinds.Persona], OtherOptions + 1, scopes: ScopesJudged(scope));
        var options = Nearest(hits, persona, excludedLine)
            .Select(entry => new ChoiceOption<ConflictingEntry>(OptionText(entry.Section, entry.Entry.JudgmentText), entry))
            .ToList();
        return options.Count == 0
            ? PreparedChoice<ConflictingEntry>.Nothing
            : new PreparedChoice<ConflictingEntry>(new ChoiceQuestion<ConflictingEntry>(StateOf(text, section), Instructions, NoneText, options), null);
    }

    internal static string StateOf(string text, PersonaSection section) =>
        $"[{PersonaDocument.HeadingOf(section)}] {text}";

    internal static string OptionText(PersonaSection section, string text)
    {
        var description = $"[{PersonaDocument.HeadingOf(section)}] {text.ReplaceLineEndings(" ")}";
        return description.Length > OptionLength ? description[..OptionLength] : description;
    }

    internal static IReadOnlyList<PersonaScope> ScopesJudged(PersonaScope scope) => scope.IsGlobal ? [PersonaScope.Global] : [PersonaScope.Global, scope];

    internal static bool JudgedAgainst(PersonaScope entryScope, PersonaScope scope) => entryScope.IsGlobal || entryScope == scope;

    internal static IReadOnlyList<ConflictingEntry> Nearest(IReadOnlyList<JudgmentHit> hits, PersonaDocument persona, int? excludedLine)
    {
        var codes = persona.CodesByLine();
        var entries = persona.KnownEntries();
        var taken = new HashSet<int>();
        if (excludedLine is { } line)
            taken.Add(line);
        var nearest = new List<ConflictingEntry>();
        foreach (var hit in hits)
        {
            if (hit.Section is not { } kind)
                continue;
            var found = entries.FirstOrDefault(entry =>
                entry.Scope == hit.Scope && entry.Kind == kind && entry.Entry.JudgmentText == hit.Text && !taken.Contains(entry.Entry.Line));
            if (found is null)
                continue;
            taken.Add(found.Entry.Line);
            nearest.Add(new ConflictingEntry(found.Scope, kind, found.Entry, codes[found.Entry.Line]));
            if (nearest.Count == OtherOptions)
                break;
        }

        return nearest;
    }
}
