using TacitMemory.Core.Git;
using TacitMemory.Core.Injection;
using TacitMemory.Core.Persona;
using TacitMemory.Core.Recent;
using TacitMemory.Core.Workstreams;

namespace TacitMemory.Core.Consolidation;

internal sealed record ConsolidationSummary(
    ConsolidationBaseline Baseline,
    int? DaysSince,
    bool CandidatesReadable,
    int Candidates,
    int NewCandidates,
    int Problems,
    bool WorkstreamEmpty,
    int UnsummarizedWeeks)
{
    public static async Task<ConsolidationSummary> ReadAsync(TacitConfig config, DateOnly today, CancellationToken cancellationToken)
    {
        var git = new GitCli(config.MemoryPath, config.Language);
        var baseline = await ConsolidationBaseline.ReadAsync(git, cancellationToken);
        var context = new ConsolidationContext(config, today, git, baseline);
        // Candidates are counted without a model: every candidate in the file counts, and the ones with an occurrence after
        // the last consolidation count as new, so candidates a consolidation left to keep observing do not bring it back.
        var candidates = TextFile.Read(MemoryLayout.Full(config.MemoryPath, MemoryLayout.Candidates));
        var parsed = candidates is { } read ? CandidatesDocument.Parse(read.Text).Candidates : [];
        var newCandidates = baseline.Kind == BaselineKind.Consolidation
            ? parsed.Count(candidate => candidate.Occurrences.Any(occurrence => !occurrence.Rejected && occurrence.Day > baseline.Commit!.Day))
            : parsed.Count;
        var problems = FormatViolations.Issues(context).Count;
        var workstreamEmpty = WorkstreamFile.Established(config.MemoryPath).Count == 0;
        var unsummarizedWeeks = SummaryCalendar.Unsummarized(config.MemoryPath, today).Count(period => period.Kind == SummaryKind.Week);

        var days = baseline.Commit is { } commit ? today.DayNumber - commit.Day.DayNumber : (int?)null;
        return new ConsolidationSummary(baseline, days, candidates is not null, parsed.Count, newCandidates, problems, workstreamEmpty, unsummarizedWeeks);
    }

    public bool IsDue(ConsolidationConfig config) =>
        DaysSince is null || DaysSince >= config.RemindAfterDays
        || UnsummarizedWeeks > 0
        || (NewCandidates > 0 && NewCandidates >= config.RemindCandidates)
        || WorkstreamEmpty;
}
