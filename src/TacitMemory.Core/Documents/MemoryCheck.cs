using TacitMemory.Core.Injection;

namespace TacitMemory.Core.Documents;

/// <summary>
/// Reads a memory repository as v2 does and lists everything v2 would warn about or not read: format problems of
/// persona.md, candidates.md, workstreams and pages; links and supersedes to pages that do not exist; and what v1 left
/// behind (recent/, workstreams.md, pages in subfolders). It only reads.
/// </summary>
internal static class MemoryCheck
{
    /// <summary>One line per problem, as <c>path: what</c>, sorted by path; empty when the repository is clean v2.</summary>
    public static IReadOnlyList<string> Run(string memoryPath)
    {
        if (!Directory.Exists(memoryPath))
            return [$"{memoryPath}: the folder does not exist."];

        var problems = new List<string>();
        foreach (var leftover in new[] { "recent", "workstreams.md" })
            if (Path.Exists(Path.Combine(memoryPath, leftover)))
                problems.Add($"{leftover}: v1 only; v2 keeps work in workstreams/<name>.md and does not read this.");

        Check(memoryPath, "persona.md", problems, text => PersonaText.Parse(text).Problems);
        Check(memoryPath, "candidates.md", problems, text => CandidateList.Parse(text).Problems);

        var workstreams = Path.Combine(memoryPath, "workstreams");
        if (Directory.Exists(workstreams))
        {
            foreach (var file in Directory.EnumerateFiles(workstreams, "*", SearchOption.AllDirectories))
            {
                var relative = Relative(memoryPath, file);
                if (Path.GetDirectoryName(file) != workstreams || Path.GetExtension(file) != ".md" || !Markdown.IsSlug(Path.GetFileNameWithoutExtension(file)))
                    problems.Add($"{relative}: not read; a workstream is workstreams/<name>.md with a lowercase slug name.");
                else
                    Check(memoryPath, relative, problems, text => WorkstreamText.Parse(text).Problems);
            }
        }

        var pagesPath = Path.Combine(memoryPath, "pages");
        var pages = new Dictionary<string, PageText>(StringComparer.Ordinal);
        if (Directory.Exists(pagesPath))
        {
            foreach (var file in Directory.EnumerateFiles(pagesPath, "*", SearchOption.AllDirectories))
            {
                var relative = Relative(memoryPath, file);
                if (Path.GetDirectoryName(file) != pagesPath || Path.GetExtension(file) != ".md" || !Markdown.IsSlug(Path.GetFileNameWithoutExtension(file)))
                {
                    problems.Add($"{relative}: not read; a page is pages/<slug>.md, flat, with a lowercase slug name.");
                    continue;
                }
                Check(memoryPath, relative, problems, text =>
                {
                    var page = PageText.Parse(text);
                    pages[Path.GetFileNameWithoutExtension(file)] = page;
                    return page.Problems;
                });
            }
        }

        foreach (var (slug, page) in pages)
        {
            foreach (var link in page.Links.Where(link => !pages.ContainsKey(link)).Distinct())
                problems.Add($"pages/{slug}.md: links to [[{link}]], which is not a page.");
            foreach (var old in page.Supersedes.Where(old => !pages.ContainsKey(old)))
                problems.Add($"pages/{slug}.md: supersedes {old}, which is not a page.");
        }

        return problems.Order(StringComparer.Ordinal).ToList();
    }

    private static void Check(string memoryPath, string relative, List<string> problems, Func<string, IReadOnlyList<Formats.FormatIssue>> parse)
    {
        var path = Path.Combine(memoryPath, relative);
        if (!File.Exists(path))
            return;
        if (TextFile.Read(path) is not { } read)
        {
            problems.Add($"{relative}: not UTF-8.");
            return;
        }
        foreach (var issue in parse(read.Text))
            problems.Add($"{relative}: {issue.Location} ({issue.Kind}): {issue.Description}");
    }

    private static string Relative(string root, string file) => Path.GetRelativePath(root, file).Replace('\\', '/');
}
