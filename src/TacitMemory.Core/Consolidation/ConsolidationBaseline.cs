using System.Globalization;
using TacitMemory.Core.Git;

namespace TacitMemory.Core.Consolidation;

internal sealed record ConsolidationBaseline(BaselineKind Kind, ConsolidationCommit? Commit)
{
    public static async Task<ConsolidationBaseline> ReadAsync(GitCli git, CancellationToken cancellationToken)
    {
        var commits = await HistoryAsync(git, cancellationToken);

        // git log lists the newest commit first, so the first match is the latest one.
        if (commits.FirstOrDefault(IsConsolidation) is { } consolidation)
            return new ConsolidationBaseline(BaselineKind.Consolidation, consolidation);
        if (commits.FirstOrDefault(commit => commit.Subject.StartsWith("init:", StringComparison.Ordinal)) is { } init)
            return new ConsolidationBaseline(BaselineKind.Init, init);
        return new ConsolidationBaseline(BaselineKind.None, null);
    }

    public static async Task<IReadOnlyList<ConsolidationCommit>> HistoryAsync(GitCli git, CancellationToken cancellationToken)
    {
        var log = await git.RunAsync(cancellationToken, "log", "--format=%h%x09%as%x09%s");
        return log.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('\t', 3))
            .Where(parts => parts.Length == 3)
            .Select(parts => new ConsolidationCommit(parts[0], DateOnly.ParseExact(parts[1], "yyyy-MM-dd", CultureInfo.InvariantCulture), parts[2]))
            .ToList();
    }

    public static bool IsConsolidation(ConsolidationCommit commit) =>
        commit.Subject.StartsWith("consolidate:", StringComparison.Ordinal);
}

internal sealed record ConsolidationCommit(string Hash, DateOnly Day, string Subject);

internal enum BaselineKind
{
    Consolidation,
    Init,
    None,
}
