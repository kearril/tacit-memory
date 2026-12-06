using TacitMemory.Core.Documents;

namespace TacitMemory.Core.Tests;

public sealed class MemoryCheckTests : IDisposable
{
    private readonly TestHome _home = new();

    private string Memory => _home.PathFor("memory");

    public void Dispose() => _home.Dispose();

    [Fact]
    public void A_clean_v2_repository_has_no_problems()
    {
        Write("persona.md", "## Must\n- Answer briefly.\n");
        Write("workstreams/my-app.md", "---\nstatus: active\n---\n\n## Background\nA web app.\n");
        Write("pages/cache-choice.md", Page("reference", "See [[old-cache]]."));
        Write("pages/old-cache.md", Page("decision", "Superseded."));

        Assert.Empty(MemoryCheck.Run(Memory));
    }

    [Fact]
    public void The_benchmark_corpus_is_clean_v2()
    {
        var corpus = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "benchmarks", "corpus");

        Assert.Empty(MemoryCheck.Run(corpus));
    }

    [Fact]
    public void V1_leftovers_misplaced_files_bad_text_and_dangling_links_are_each_reported()
    {
        Write("recent/2026-11-01.md", "- did things\n");
        Write("workstreams.md", "# Workstreams\n");
        Write("workstreams/My App.md", "## Background\n");
        Write("pages/work/deploy.md", Page("reference", "Nested."));
        Write("pages/notes.md", Page("reference", "See [[missing-page]] and [[missing-page]]."));
        Write("pages/broken.md", "no front matter\n");
        File.WriteAllBytes(Path.Combine(Memory, "candidates.md"), [0x2D, 0x20, 0xFF, 0xFE, 0x0A]);

        var problems = MemoryCheck.Run(Memory);

        Assert.Equal(
            [
                "candidates.md: not UTF-8.",
                "pages/notes.md: links to [[missing-page]], which is not a page.",
                "pages/work/deploy.md: not read; a page is pages/<slug>.md, flat, with a lowercase slug name.",
                "recent: v1 only; v2 keeps work in workstreams/<name>.md and does not read this.",
                "workstreams.md: v1 only; v2 keeps work in workstreams/<name>.md and does not read this.",
                "workstreams/My App.md: not read; a workstream is workstreams/<name>.md with a lowercase slug name.",
            ],
            problems.Where(problem => !problem.StartsWith("pages/broken.md:", StringComparison.Ordinal)));
        Assert.Contains(problems, problem => problem.StartsWith("pages/broken.md:", StringComparison.Ordinal));
    }

    [Fact]
    public void A_missing_folder_is_one_problem()
    {
        Assert.Equal([$"{Memory}: the folder does not exist."], MemoryCheck.Run(Memory));
    }

    private static string Page(string type, string body) => $"---\ntitle: A page\ntype: {type}\nverified: 2026-11-01\n---\n\n{body}\n";

    private void Write(string relative, string text)
    {
        var path = Path.Combine(Memory, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
