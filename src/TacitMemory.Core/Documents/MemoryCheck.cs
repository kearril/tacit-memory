using System.Text.RegularExpressions;
using TacitMemory.Core.Formats;
using TacitMemory.Core.Injection;

namespace TacitMemory.Core.Documents;

/// <summary>
/// Reads a memory repository as v2 does and lists everything v2 would warn about or not read: format problems of
/// persona.md, candidates.md, workstreams and pages; links and supersedes to pages that do not exist; and what a v1
/// repository leaves behind (recent/, workstreams.md, nested pages, source comments, v1 section names, Overturned
/// sections, pages without verified). It only reads.
/// </summary>
internal static partial class MemoryCheck
{
    // Hidden entries (.obsidian, .DS_Store) and links are skipped: v2 reads neither, and a link may loop. Only Unix counts
    // a leading dot as hidden; Windows goes by the attribute, so dot names are also skipped by name below.
    private static readonly EnumerationOptions Nested = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
    };

    /// <summary>One line per problem, as <c>path: what</c>, sorted by path; empty when the repository is clean v2.</summary>
    public static IReadOnlyList<string> Run(string memoryPath)
    {
        if (!Directory.Exists(memoryPath))
            return [$"{memoryPath}: " + (File.Exists(memoryPath) ? "a file, not a folder." : "the folder does not exist.")];

        var problems = new List<string>();
        foreach (var leftover in new[] { "recent", "workstreams.md" })
            if (Path.Exists(Path.Combine(memoryPath, leftover)))
                problems.Add($"{leftover}: v1 only; v2 keeps work in workstreams/<name>.md and does not read this.");

        if (Read(memoryPath, "persona.md", problems, PersonaText.Parse, persona => persona.Problems) is { } personaText)
            problems.AddRange(PersonaLeftovers(personaText.Text));
        Read(memoryPath, "candidates.md", problems, CandidateList.Parse, candidates => candidates.Problems);

        foreach (var relative in Documents(memoryPath, "workstreams", "a workstream is workstreams/<name>.md", problems))
            Read(memoryPath, relative, problems, WorkstreamText.Parse, workstream => workstream.Problems);

        var pages = new Dictionary<string, PageText>(StringComparer.Ordinal);
        foreach (var relative in Documents(memoryPath, "pages", "a page is pages/<slug>.md", problems))
        {
            if (Read(memoryPath, relative, problems, PageText.Parse, page => page.Problems) is not { } read)
                continue;
            var page = read.Parsed;
            pages[Path.GetFileNameWithoutExtension(relative)] = page;
            if (page.Verified is null)
                problems.Add($"{relative}: no verified date.");
            if (!page.Deprecated && page.Sections.Any(section => string.Equals(section.Name, "Overturned", StringComparison.OrdinalIgnoreCase)))
                problems.Add($"{relative}: has an Overturned section but no deprecated: true; v2 reads only the header.");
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

    /// <summary>The .md files v2 reads in a folder, as relative paths; nested ones and names that are not slugs are reported instead.</summary>
    private static List<string> Documents(string memoryPath, string folder, string rule, List<string> problems)
    {
        var path = Path.Combine(memoryPath, folder);
        var read = new List<string>();
        if (!Directory.Exists(path))
            return read;
        foreach (var file in Directory.EnumerateFiles(path, "*.md", Nested))
        {
            var relative = Path.GetRelativePath(memoryPath, file).Replace('\\', '/');
            if (relative.Split('/').Any(part => part.StartsWith('.')))
                continue;
            if (Path.GetDirectoryName(file) == path && Markdown.IsSlug(Path.GetFileNameWithoutExtension(file)))
                read.Add(relative);
            else
                problems.Add($"{relative}: not read; {rule}, flat, with a lowercase slug name.");
        }
        return read;
    }

    private static (string Text, T Parsed)? Read<T>(
        string memoryPath, string relative, List<string> problems, Func<string, T> parse, Func<T, IReadOnlyList<FormatIssue>> issues)
    {
        var path = Path.Combine(memoryPath, relative);
        if (!File.Exists(path))
            return null;
        if (TextFile.Read(path) is not { } file)
        {
            problems.Add($"{relative}: not UTF-8.");
            return null;
        }
        var parsed = parse(file.Text);
        foreach (var issue in issues(parsed))
            problems.Add($"{relative}: {issue.Location} ({issue.Kind}): {issue.Description}");
        return (file.Text, parsed);
    }

    /// <summary>What the persona parser accepts but a v1 persona means differently.</summary>
    private static IEnumerable<string> PersonaLeftovers(string text)
    {
        var lines = Markdown.Lines(text);
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.TrimStart().StartsWith("<!--", StringComparison.Ordinal))
                yield return $"persona.md: line {i + 1}: a v1 source comment; v2 would read it as part of the rule above.";
            else if (V1Subsection().Match(line) is { Success: true } heading)
                yield return $"persona.md: line {i + 1}: \"### {heading.Groups[1].Value}\" is a v1 section name; use Must, Defaults, About me or Capabilities.";
            else if (TagLike().IsMatch(line) && ApplyTags.Split(line.TrimStart()[2..].TrimStart()).Tags is null)
                yield return $"persona.md: line {i + 1}: the {{...}} prefix is not a tag list (a-z, 0-9, '-', joined by ',' or '|'), so the rule would apply everywhere.";
        }
    }

    [GeneratedRegex(@"^###\s+(Red lines|Working rules|Preferences|Profile)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex V1Subsection();

    // A brace prefix without quotes or colons: a tag list meant, not a JSON or template example.
    [GeneratedRegex(@"^\s*-\s+\{[^{}""':\s]*\}\s")]
    private static partial Regex TagLike();
}
