using TacitMemory.Core.Decisions;
using TacitMemory.Core.Persona;

namespace TacitMemory.Core.Consolidation;

internal static class ConflictingEntries
{
    public const string NotReadable = "Not checked: persona.md is not valid UTF-8.";

    public static async Task<AwaitAnswers<ConsolidationSection>> StartAsync(
        ConsolidationContext context, ConsolidationServices services, JudgmentSession judgments, CancellationToken cancellationToken)
    {
        var config = context.Config;
        var persona = PersonaDocument.Read(MemoryLayout.Full(config.MemoryPath, MemoryLayout.Persona));
        if (persona is null)
            return () => Task.FromResult(new ConsolidationSection(ConsolidationTitles.ConflictingEntries, [], NotReadable));

        var codes = persona.CodesByLine();
        var entries = persona.KnownEntries()
            .Select(entry => new ConflictingEntry(entry.Scope, entry.Kind, entry.Entry, codes[entry.Entry.Line]))
            .ToList();
        var known = await BaselineCodesAsync(context, cancellationToken);
        var changed = entries.Where(entry => known is null || !known.Contains(entry.Code)).ToList();

        var threshold = config.Decision.RuleConflict ?? Judgment.RuleConflict;
        var submitted = changed
            .Select(entry => (Entry: entry, Job: judgments.Submit(
                token => RuleConflictCheck.PrepareAsync(
                    services.Index, services.Embedding, services.Vectors,
                    entry.Entry.JudgmentText, entry.Section, entry.Scope, persona, entry.Entry.Line, token),
                threshold)))
            .ToList();

        return async () =>
        {
            var pairs = new PairFindings<ConflictingEntry>(entry => entry.Code);
            var reasons = new List<UncheckedReason?>(submitted.Count);
            foreach (var (entry, job) in submitted)
            {
                var outcome = await judgments.CollectAsync(job);
                reasons.Add(outcome.Reason);
                if (outcome.Tier is Tier.Certain or Tier.Uncertain && outcome.Target is { } other)
                    pairs.Add(entry, other, outcome.Tier.Value);
            }

            var lines = pairs.Pairs
                .Select(pair => $"- {(pair.Tier == Tier.Certain ? "Certain" : "Unsure")}: {Describe(pair.First)} and {Describe(pair.Second)}.")
                .ToList();
            var status = Unanswered.Of(reasons).Status(
                count => $"Not checked: the decision or embedding model is unavailable, so whether {count} changed persona entr{(count == 1 ? "y" : "ies")} conflict with others was not checked.",
                count => $"Not checked (not configured): the decision or embedding model is not configured, so whether {count} changed persona entr{(count == 1 ? "y" : "ies")} conflict with others was not checked.",
                count => $"{count} changed persona entr{(count == 1 ? "y" : "ies")} not checked yet, because the consolidation ran out of time. Run the tacit-consolidate skill again to continue.");
            return ConsolidationSection.OfIncrements(ConsolidationTitles.ConflictingEntries, lines, status);
        };
    }

    private static async Task<HashSet<string>?> BaselineCodesAsync(ConsolidationContext context, CancellationToken cancellationToken)
    {
        if (context.Baseline.Commit is not { } commit)
            return null;
        var text = await context.Git.ShowAsync(commit.Hash, MemoryLayout.Persona, cancellationToken);
        return PersonaDocument.Parse(text ?? "").CodesByLine().Values.ToHashSet(StringComparer.Ordinal);
    }

    private static string Describe(ConflictingEntry entry) =>
        $"[{entry.Code}] \"{entry.Entry.JudgmentText.ReplaceLineEndings(" ")}\" in section {PersonaDocument.HeadingOf(entry.Section)}"
        + (entry.Scope.IsGlobal ? "" : $" of {entry.Scope}");
}
