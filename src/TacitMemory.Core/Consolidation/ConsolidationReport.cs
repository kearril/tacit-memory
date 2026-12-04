using System.Globalization;
using System.Text;
using TacitMemory.Core.Git;
using TacitMemory.Core.Index;
using TacitMemory.Core.Injection;
using TacitMemory.Core.Localization;
using TacitMemory.Core.Models;
using TacitMemory.Core.Persona;
using TacitMemory.Core.Recent;

namespace TacitMemory.Core.Consolidation;

internal sealed record ConsolidationContext(TacitConfig Config, DateOnly Today, GitCli Git, ConsolidationBaseline Baseline)
{
    private Task<IReadOnlyList<(RecentFile.Activity Activity, string? Comment)>>? _newActivities;

    public Task<IReadOnlyList<(RecentFile.Activity Activity, string? Comment)>> NewActivitiesAsync(CancellationToken cancellationToken) =>
        _newActivities ??= NewActivities.ReadAsync(this, cancellationToken);
}

internal sealed record ConsolidationServices(MemoryIndex Index, EmbeddingModel Embedding, VectorSync Vectors, JudgmentPool Judgments);

internal sealed record ConsolidationSection(
    string Title, IReadOnlyList<string> Findings, string? Status = null, IReadOnlyList<string>? Increments = null)
{
    public static ConsolidationSection OfIncrements(string title, IReadOnlyList<string> increments, string? status = null) =>
        new(title, [], status, increments);

    public bool CutShort => Findings.Count > ConsolidationReport.MaxFindingsPerCategory;
}

internal delegate Task<T> AwaitAnswers<T>();

internal sealed record ConsolidationReport(
    ConsolidationBaseline Baseline,
    int BudgetSeconds,
    bool BudgetRanOut,
    bool ModelUnavailable,
    IReadOnlyList<ConsolidationSection> Automatic,
    IReadOnlyList<ConsolidationSection> Proposals)
{
    public const int MaxFindingsPerCategory = 20;

    // Start the budget only after all categories have submitted judgments so repository reads are not counted against it.
    public static async Task<ConsolidationReport> BuildAsync(
        TacitConfig config, ConsolidationServices services, DateOnly today, SyncRecord? lastSync, CancellationToken cancellationToken)
    {
        var git = new GitCli(config.MemoryPath, config.Language);
        var context = new ConsolidationContext(config, today, git, await ConsolidationBaseline.ReadAsync(git, cancellationToken));
        using var judgments = services.Judgments.Begin(cancellationToken);

        var duplicatePages = await DuplicatePages.StartAsync(context, services, judgments, cancellationToken);
        var conflicts = await ConflictingEntries.StartAsync(context, services, judgments, cancellationToken);
        var candidates = await CandidateReview.StartAsync(context, services, judgments);
        judgments.StartBudget(TimeSpan.FromSeconds(config.Consolidation.BudgetSeconds));

        var duplicateSection = await duplicatePages();
        var conflictSection = await conflicts();
        var review = await candidates();
        var (lessons, changed) = ChangedPageFindings.Produce(context, services, await ChangedPages.ReadAsync(context, cancellationToken));
        var evidence = await PersonaEvidence.ProduceAsync(context, review, cancellationToken);
        var issues = FormatViolations.Issues(context);
        var workstream = await SummaryMaterial.WorkstreamAsync(context, cancellationToken);
        var workstreams = await WorkstreamProposals.ProduceAsync(context, cancellationToken);
        var automatic = new[]
        {
            await SyncConflicts.ProduceAsync(context, lastSync, cancellationToken),
            FormatViolations.Automatic(issues),
            RedundantCandidates.Produce(config, review),
            SummaryMaterial.Weeks(context),
            SummaryMaterial.Months(context),
            workstream,
        };
        var proposals = new[]
        {
            workstreams,
            evidence,
            lessons,
            changed,
            duplicateSection,
            conflictSection,
            new ConsolidationSection(ConsolidationTitles.DomainHygiene, DomainHygiene.Findings(config)),
            await LengthHints.ProduceAsync(context, cancellationToken),
        };
        return new ConsolidationReport(
            context.Baseline, config.Consolidation.BudgetSeconds, judgments.BudgetRanOut, judgments.ModelUnavailable, automatic, proposals);
    }

    // Unconfigured models do not mark the report incomplete, or users without models could never advance the baseline.
    public bool Complete => !BudgetRanOut && !ModelUnavailable && !Automatic.Concat(Proposals).Any(section => section.CutShort);

    public string Render()
    {
        var text = new StringBuilder();
        text.Append(CompletenessLine()).Append('\n');
        text.Append(BaselineLine(Baseline)).Append('\n');
        text.Append(BudgetLine()).Append("\n\n");
        RenderPart(text, ConsolidationTitles.AutomaticPart, Automatic);
        RenderPart(text, ConsolidationTitles.ProposalPart, Proposals);
        return text.ToString();
    }

    private static void RenderPart(StringBuilder text, string title, IReadOnlyList<ConsolidationSection> sections)
    {
        text.Append("## ").Append(title).Append("\n\n");
        foreach (var section in sections)
        {
            var increments = section.Increments ?? [];
            text.Append("### ").Append(section.Title).Append('\n');
            if (section.Status is { } status)
                text.Append(status).Append('\n');
            if (section.Findings.Count == 0 && increments.Count == 0 && section.Status is null)
                text.Append("None.\n");
            foreach (var finding in section.Findings.Take(MaxFindingsPerCategory))
                text.Append(finding).Append('\n');
            if (section.CutShort)
                text.Append(section.Findings.Count - MaxFindingsPerCategory)
                    .Append(" more not listed. Run the tacit-consolidate skill again after handling these.\n");
            foreach (var increment in increments)
                text.Append(increment).Append('\n');
            text.Append('\n');
        }
    }

    private string CompletenessLine()
    {
        if (Complete)
            return "Complete: yes. Every judgment finished in time and every category is listed in full; a pass that handles the whole report ends with a consolidate: commit.";

        var reasons = new List<string>();
        if (BudgetRanOut)
            reasons.Add("the budget ran out before every judgment finished");
        if (ModelUnavailable)
            reasons.Add("a model was unavailable, so some judgments were not made");
        var cut = Automatic.Concat(Proposals).Where(section => section.CutShort).Select(section => section.Title).ToList();
        if (cut.Count > 0)
            reasons.Add($"{string.Join(", ", cut)} list{(cut.Count == 1 ? "s" : "")} only {MaxFindingsPerCategory} findings");
        return $"Complete: no; {string.Join("; ", reasons)}. A pass over this report ends with a consolidate(partial): commit, which leaves the baseline in place.";
    }

    private string BudgetLine() => BudgetRanOut
        ? $"Budget: {BudgetSeconds} seconds for the model judgments; they ran out before all of them finished, and the categories say what is not checked yet."
        : $"Budget: {BudgetSeconds} seconds for the model judgments; all of them finished in time.";

    private static string BaselineLine(ConsolidationBaseline baseline) => baseline.Kind switch
    {
        BaselineKind.Consolidation => $"Last consolidate: commit {baseline.Commit!.Hash}, dated {baseline.Commit.Day:yyyy-MM-dd}.",
        BaselineKind.Init => $"Last consolidate: none yet. Counting from the init commit {baseline.Commit!.Hash}, dated {baseline.Commit.Day:yyyy-MM-dd}.",
        _ => "Last consolidate: never. The repository has no consolidate: or init: commit.",
    };
}

internal static class ConsolidationResource
{
    public static async Task<string> RenderAsync(TacitOptions options, TacitConfig config, ConsolidationServices services, CancellationToken cancellationToken)
    {
        var path = config.MemoryPath;
        var report = await ConsolidationReport.BuildAsync(config, services, options.Today, Sync.MemorySync.TryReadLast(options), cancellationToken);

        var text = new StringBuilder();
        text.Append("# TacitMemory consolidation report\n\n");
        text.Append("Today is ").Append(options.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append(".\n");
        text.Append("The memory repository is at ").Append(path).Append(". Edit its files by that absolute path, and run git in that directory (git -C \"")
            .Append(path).Append("\" ...), whatever the current directory is.\n\n");
        text.Append(report.Render());
        return text.ToString();
    }
}

internal static class DomainHygiene
{
    public static IReadOnlyList<string> Findings(TacitConfig config)
    {
        var persona = PersonaDocument.Read(MemoryLayout.Full(config.MemoryPath, MemoryLayout.Persona));
        if (persona is null)
            return [];
        return persona.Blocks
            .Where(block => block.Scope.Kind == PersonaScopeKind.Domain && block.Entries.Count == 1)
            .Select(block => $"- {block.Scope} has only 1 entry.")
            .ToList();
    }
}

internal static class NewActivities
{
    public static async Task<IReadOnlyList<(RecentFile.Activity Activity, string? Comment)>> ReadAsync(ConsolidationContext context, CancellationToken cancellationToken)
    {
        var result = new List<(RecentFile.Activity Activity, string? Comment)>();
        foreach (var (relative, full) in RecentFile.MonthFiles(context.Config.MemoryPath))
        {
            if (TextFile.Read(full) is not { } read)
                continue;
            var before = context.Baseline.Commit is { } commit ? await context.Git.ShowAsync(commit.Hash, relative, cancellationToken) : null;
            var known = before is null
                ? new HashSet<string>(StringComparer.Ordinal)
                : RecentFile.Activities(before).Select(activity => activity.Code).ToHashSet(StringComparer.Ordinal);

            var lines = read.Text.Split('\n');
            foreach (var activity in RecentFile.Activities(read.Text))
            {
                if (known.Contains(activity.Code))
                    continue;
                var quote = RecentFile.CommentAt(lines, activity.Line + 1)?.Quote;
                result.Add((activity, quote is null ? null : $"{StructureWords.Quote}「{quote}」"));
            }
        }

        return result;
    }
}
