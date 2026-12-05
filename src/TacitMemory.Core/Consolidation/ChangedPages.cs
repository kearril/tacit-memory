using TacitMemory.Core.Git;
using TacitMemory.Core.Pages;

namespace TacitMemory.Core.Consolidation;

internal static class ChangedPages
{
    public static async Task<IReadOnlyList<PageId>> ReadAsync(ConsolidationContext context, CancellationToken cancellationToken)
    {
        var memory = context.Config.MemoryPath;
        var paths = context.Baseline.Commit is { } commit
            ? await ChangedSinceAsync(context.Git, commit.Hash, cancellationToken)
            : AllPageFiles(memory);

        var pages = new List<PageId>();
        foreach (var path in paths.Distinct().Order(StringComparer.Ordinal))
            if (PageId.TryFromRelativePath(path, out var id) && File.Exists(MemoryLayout.Full(memory, path)))
                pages.Add(id);
        return pages;
    }

    private static async Task<IEnumerable<string>> ChangedSinceAsync(GitCli git, string commit, CancellationToken cancellationToken)
    {
        var tracked = await git.RunAsync(cancellationToken, "diff", "--name-only", "--no-renames", "--relative", commit, "--", MemoryLayout.Pages);
        var untracked = await git.RunAsync(cancellationToken, "ls-files", "--others", "--exclude-standard", "--", MemoryLayout.Pages);
        return Lines(tracked).Concat(Lines(untracked));
    }

    private static IEnumerable<string> AllPageFiles(string memory)
    {
        var folder = MemoryLayout.Full(memory, MemoryLayout.Pages);
        return Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, "*.md", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(memory, file).Replace('\\', '/'))
            : [];
    }

    private static IEnumerable<string> Lines(string output) =>
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(path => path.Replace('\\', '/'));
}
