using TacitMemory.Core.Decisions;
using TacitMemory.Core.Pages;

namespace TacitMemory.Core.Consolidation;

internal static class DuplicatePages
{
    private const string NotCheckedStatus =
        "Not checked: the decision or embedding model is unavailable, so whether changed pages repeat existing ones was not checked.";

    private const string NotConfiguredStatus =
        "Not checked (not configured): the decision or embedding model is not configured, so whether changed pages repeat existing ones was not checked.";

    public static async Task<AwaitAnswers<ConsolidationSection>> StartAsync(
        ConsolidationContext context, ConsolidationServices services, JudgmentSession judgments, CancellationToken cancellationToken)
    {
        // A manual edit may not have reached the index yet; the nearest pages come from the index, so bring it up to date first.
        services.Index.SyncAll();

        var threshold = context.Config.Decision.SamePage ?? Judgment.SamePage;
        var submitted = (await ChangedPages.ReadAsync(context, cancellationToken))
            .Select(page => (Page: page, Job: judgments.Submit(token => PrepareAsync(context.Config, services, page, token), threshold)))
            .ToList();

        return async () =>
        {
            var pairs = new PairFindings<PageId>(page => page.ToString());
            var reasons = new List<UncheckedReason?>(submitted.Count);
            foreach (var (page, job) in submitted)
            {
                var outcome = await judgments.CollectAsync(job);
                reasons.Add(outcome.Reason);
                if (outcome.Tier is Tier.Certain or Tier.Uncertain && outcome.Target is { } other)
                {
                    // Kept in ordinal order of the page identifiers, so a pair reads the same whichever page was judged first.
                    var (first, second) = string.CompareOrdinal(page.ToString(), other.ToString()) <= 0 ? (page, other) : (other, page);
                    pairs.Add(first, second, outcome.Tier.Value);
                }
            }

            var findings = pairs.Pairs.Select(pair =>
            {
                var phrase = pair.Tier == Tier.Certain ? "certain, the same matter" : "uncertain, possibly the same matter";
                return $"- {Describe(context.Config.MemoryPath, pair.First)} and {Describe(context.Config.MemoryPath, pair.Second)}: {phrase}.";
            }).ToList();

            var status = Unanswered.Of(reasons).Status(
                _ => NotCheckedStatus,
                _ => NotConfiguredStatus,
                count => $"{count} changed page(s) not checked yet, because the consolidation ran out of time. Run the tacit-consolidate skill again to continue.");
            return ConsolidationSection.OfIncrements(ConsolidationTitles.DuplicatePages, findings, status);
        };
    }

    private static Task<PreparedChoice<PageId>> PrepareAsync(TacitConfig config, ConsolidationServices services, PageId page, CancellationToken cancellationToken)
    {
        if (PageDocument.TryLoad(config.MemoryPath, page) is not { } document)
            return Task.FromResult(PreparedChoice<PageId>.Nothing);
        var sections = document.Sections.Select(section => new PageSectionInput(section.Name, section.Body)).ToList();
        return DuplicatePageCheck.PrepareAsync(
            config.MemoryPath, services.Index, services.Embedding, services.Vectors, page, document.Header, sections, cancellationToken);
    }

    private static string Describe(string memory, PageId page) =>
        PageDocument.TryLoad(memory, page) is { } document ? $"{page} \"{document.Header.Title}\"" : page.ToString();
}
