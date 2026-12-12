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
        Write("persona.md", "## Must\n- Answer briefly.\n- {\"foo\": \"bar\"} starts the config example.\n- {workstation,claude|omp} Use pwsh.\n");
        Write("workstreams/my-app.md", "---\nstatus: active\n---\n\n## Background\nA web app.\n");
        Write("pages/cache-choice.md", Page("reference", "See [[old-cache]]."));
        Write("pages/old-cache.md", Page("decision", "Superseded."));
        Write("pages/.obsidian/workspace.md", "editor state");
        Write("pages/.DS_Store", "finder");
        Write("candidates.md", "- [defaults] leftover candidate\n");

        Assert.Empty(MemoryCheck.Run(Memory));
    }

    [Fact]
    public void Leftover_candidates_file_is_ignored_even_when_corrupt()
    {
        Write("persona.md", "## Must\n- Answer briefly.\n");
        File.WriteAllBytes(Path.Combine(Memory, "candidates.md"), [0x2D, 0x20, 0xFF, 0xFE, 0x0A]);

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
        Write("persona.md", "## Must\n- {dev_box} Use tmux.\n  <!-- 2026-10-25 quote「用 tmux」 -->\n\n## Domain: network\nTrigger: Editing proxies\n### Working rules\n- Verify TLS.\n");
        Write("pages/old.md", "---\ntitle: Old\ntype: decision\n---\n\n## Overturned\nNo longer true.\n");

        var problems = MemoryCheck.Run(Memory);

        Assert.Equal(
            [
                "pages/notes.md: links to [[missing-page]], which is not a page.",
                "pages/old.md: has an Overturned section but no deprecated: true; v2 reads only the header.",
                "pages/old.md: no verified date.",
                "pages/work/deploy.md: not read; a page is pages/<slug>.md, flat, with a lowercase slug name.",
                "persona.md: line 2: the {...} prefix is not a tag list (a-z, 0-9, '-', joined by ',' or '|'), so the rule would apply everywhere.",
                "persona.md: line 3: a v1 source comment; v2 would read it as part of the rule above.",
                "persona.md: line 7: \"### Working rules\" is a v1 section name; use Must, Defaults, About me or Capabilities.",
                "recent: v1 only; v2 keeps work in workstreams/<name>.md and does not read this.",
                "workstreams.md: v1 only; v2 keeps work in workstreams/<name>.md and does not read this.",
                "workstreams/My App.md: not read; a workstream is workstreams/<name>.md, flat, with a lowercase slug name.",
            ],
            problems.Where(problem => !problem.StartsWith("pages/broken.md:", StringComparison.Ordinal)));
        Assert.Contains(problems, problem => problem.StartsWith("pages/broken.md:", StringComparison.Ordinal));
    }

    [Fact]
    public void A_missing_folder_or_a_file_is_one_problem()
    {
        var file = _home.PathFor("memory.txt");
        File.WriteAllText(file, "");

        Assert.Equal([$"{Memory}: the folder does not exist."], MemoryCheck.Run(Memory));
        Assert.Equal([$"{file}: a file, not a folder."], MemoryCheck.Run(file));
    }

    private static string Page(string type, string body) => $"---\ntitle: A page\ntype: {type}\nverified: 2026-11-01\n---\n\n{body}\n";

    private void Write(string relative, string text)
    {
        var path = Path.Combine(Memory, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
