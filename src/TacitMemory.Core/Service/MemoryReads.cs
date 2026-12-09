using System.Text.Json;
using TacitMemory.Core.Documents;
using TacitMemory.Core.Git;
using TacitMemory.Core.Injection;

namespace TacitMemory.Core.Service;

internal sealed record PageItem(string Slug, string Title, string? Type, IReadOnlyList<string> Tags, DateOnly? Verified, bool Deprecated, IReadOnlyList<string> Supersedes);

internal sealed record PageDocument(string Slug, string Text);

internal sealed record WorkstreamItem(string Name, string Status, string Summary);

internal sealed record WorkstreamDocument(string Name, string Text);

internal sealed record DomainItem(string Domain, string? Trigger);

internal sealed record RuleGroup(string Section, IReadOnlyList<string> Rules);

internal sealed record DomainRules(string Domain, string? Trigger, IReadOnlyList<RuleGroup> Sections);

internal sealed record CandidateItem(int Number, string Section, string? Domain, string? Trigger, string? Tags, string Text);

/// <summary>A transcript in the list: where it was kept, when it started, its line count and its first user turn (cut short).</summary>
internal sealed record RawItem(string Id, string Machine, string Client, string? Started, int Entries, string? First);

internal sealed record RawLines(string Id, int From, int To, int Total, IReadOnlyList<string> Lines);

/// <summary>
/// What the CLI and the API read from memory/ and raw/: straight from the files, which are the source of truth, so a
/// read never waits for a write.
/// </summary>
internal sealed partial class MemoryReads(string memoryPath, string rawPath, string machine, IReadOnlyCollection<string> clients)
{
    public const int DefaultRawLimit = 50;

    public IReadOnlyList<PageItem> Pages(string? tag, string? type, bool deprecated)
    {
        var folder = Path.Combine(memoryPath, "pages");
        if (!Directory.Exists(folder))
            return [];
        return Directory.EnumerateFiles(folder, "*.md")
            .Select(path => (Slug: Path.GetFileNameWithoutExtension(path), Text: Load(path)))
            .Where(file => Markdown.IsSlug(file.Slug))
            .SelectMany(file => file.Text is { } text ? [(file.Slug, Page: PageText.Parse(text))] : Array.Empty<(string Slug, PageText Page)>())
            .Where(file => (deprecated || !file.Page.Deprecated)
                && (tag is null || file.Page.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
                && (type is null || file.Page.Type == type))
            .Select(file => new PageItem(file.Slug, file.Page.Title ?? file.Slug, file.Page.Type, file.Page.Tags, file.Page.Verified, file.Page.Deprecated, file.Page.Supersedes))
            .OrderBy(page => page.Slug, StringComparer.Ordinal)
            .ToList();
    }

    public PageDocument? Page(string slug) =>
        Markdown.IsSlug(slug) && Load(Path.Combine(memoryPath, "pages", slug + ".md")) is { } text ? new PageDocument(slug, text) : null;

    /// <summary>The page's git history with patches, newest first; null when the page never existed.</summary>
    public async Task<string?> PageHistoryAsync(string slug, int limit, CancellationToken cancellationToken)
    {
        if (!Markdown.IsSlug(slug))
            return null;
        var history = await new GitCli(memoryPath)
            .RunAsync(cancellationToken, "log", "-p", $"--max-count={Math.Max(1, limit)}", "--format=commit %h%nDate: %ad%n%n    %s%n", "--date=short", "--", $"pages/{slug}.md");
        return history.Trim().Length == 0 ? null : history;
    }

    public IReadOnlyList<WorkstreamItem> Workstreams(string? status)
    {
        var folder = Path.Combine(memoryPath, "workstreams");
        if (!Directory.Exists(folder))
            return [];
        return Directory.EnumerateFiles(folder, "*.md")
            .Select(path => (Name: Path.GetFileNameWithoutExtension(path), Text: Load(path)))
            .Where(file => Markdown.IsSlug(file.Name))
            .SelectMany(file => file.Text is { } text ? [(file.Name, Workstream: WorkstreamText.Parse(text))] : Array.Empty<(string Name, WorkstreamText Workstream)>())
            .Select(file => new WorkstreamItem(file.Name, file.Workstream.Status ?? "active", file.Workstream.Summary))
            .Where(item => status is null || item.Status == status)
            .OrderBy(item => item.Name, StringComparer.Ordinal)
            .ToList();
    }

    public WorkstreamDocument? Workstream(string name) =>
        Markdown.IsSlug(name) && Load(Path.Combine(memoryPath, "workstreams", name + ".md")) is { } text ? new WorkstreamDocument(name, text) : null;

    public string? Persona() => Load(Path.Combine(memoryPath, "persona.md"));

    public IReadOnlyList<DomainItem> Domains() =>
        Persona() is { } text ? PersonaText.Parse(text).Domains.Select(domain => new DomainItem(domain.Slug, domain.Trigger)).ToList() : [];

    /// <summary>
    /// The rules of a domain as they apply here. With a client, a rule applies when its tags name this machine or that
    /// client, and is shown without them. Without one, rules for other machines are dropped and rules that name a client
    /// are kept as written, tags and all; rules for this machine alone are shown without their tags. <paramref name="all"/> shows every rule as written.
    /// </summary>
    public DomainRules? Rules(string domain, string? client, bool all)
    {
        if (Persona() is not { } text || PersonaText.Parse(text).Domain(domain) is not { } found)
            return null;
        string? Shown(PersonaRule rule)
        {
            if (all)
                return rule.Tags is null ? rule.Text : $"{rule.Tags} {rule.Text}";
            if (rule.Tags is null)
                return rule.Text;
            if (client is not null)
                return rule.Tags.Matches(machine, client) ? rule.Text : null;
            bool Here(string tag) => tag.Equals(machine, StringComparison.OrdinalIgnoreCase);
            if (rule.Tags.Clauses.All(clause => clause.Any(Here)))
                return rule.Text;
            return rule.Tags.Clauses.All(clause => clause.Any(tag => Here(tag) || IsClient(tag))) ? $"{rule.Tags} {rule.Text}" : null;
        }

        var sections = found.Sections
            .Select(section => new RuleGroup(section.Name, section.Rules.Select(Shown).OfType<string>().ToList()))
            .Where(section => section.Rules.Count > 0)
            .ToList();
        return new DomainRules(found.Slug, found.Trigger, sections);
    }

    public IReadOnlyList<CandidateItem>? Candidates()
    {
        var path = Path.Combine(memoryPath, "candidates.md");
        if (!File.Exists(path))
            return [];
        return TextFile.Read(path)?.Text is { } text
            ? CandidateList.Parse(text).Items.Select(item => new CandidateItem(item.Number, item.Section, item.Domain, item.Trigger, item.Tags?.ToString(), item.Text)).ToList()
            : null;
    }

    public IReadOnlyList<RawItem> RawSessions(string? machineName, string? client, string? month)
    {
        if (!Directory.Exists(rawPath))
            return [];
        return Directory.EnumerateFiles(rawPath, "*.jsonl", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(rawPath, path).Replace('\\', '/'))
            .Where(relative => !relative.StartsWith(".git/", StringComparison.Ordinal) && relative.Count(c => c == '/') == 3)
            .Select(relative => (Id: relative[..^".jsonl".Length], Parts: relative.Split('/')))
            .Where(file => (machineName is null || file.Parts[0] == machineName) && (client is null || file.Parts[1] == client) && (month is null || file.Parts[2] == month))
            .Select(file => Summary(file.Id, file.Parts[0], file.Parts[1]))
            .OrderBy(item => item.Id, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Lines of a transcript, 1-based. The id may carry "raw:" and a "#L&lt;from&gt;-&lt;to&gt;" suffix, which stands for
    /// from and limit. Null when there is no such transcript.
    /// </summary>
    public RawLines? Raw(string id, int? from, int? limit)
    {
        var bare = id.StartsWith("raw:", StringComparison.Ordinal) ? id[4..] : id;
        var hash = bare.IndexOf("#L", StringComparison.Ordinal);
        if (hash >= 0)
        {
            var range = bare[(hash + 2)..].Split('-');
            bare = bare[..hash];
            if (int.TryParse(range[0], out var start))
            {
                from = start;
                limit = range.Length > 1 && int.TryParse(range[1], out var end) && end >= start ? end - start + 1 : 1;
            }
        }

        // Four plain names: no drive, separator or dot segment can lead outside raw/.
        if (bare.Split('/') is not { Length: 4 } parts || !parts.All(part => RawName().IsMatch(part)))
            return null;
        if (ReadLines(bare) is not { } lines)
            return null;
        var first = Math.Max(1, from ?? 1);
        var count = Math.Max(0, limit ?? DefaultRawLimit);
        var shown = lines.Skip(first - 1).Take(count).ToList();
        return new RawLines(bare, first, first + shown.Count - 1, lines.Length, shown);
    }

    private static readonly string[] KnownClients = [Transcripts.SessionFormats.Claude, Transcripts.SessionFormats.Omp, Transcripts.SessionFormats.Antigravity, "agy"];

    private bool IsClient(string tag) =>
        KnownClients.Contains(tag, StringComparer.OrdinalIgnoreCase) || clients.Contains(tag, StringComparer.OrdinalIgnoreCase);

    // Counted as the file streams by, so a list of long transcripts does not hold them in memory; lines are parsed only
    // until the first user turn is found.
    private RawItem Summary(string id, string machineName, string client)
    {
        using var reader = new StreamReader(new FileStream(Path.Combine(rawPath, id + ".jsonl"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        string? started = null;
        string? first = null;
        var count = 0;
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0)
                continue;
            if (count == 0)
                started = Started(line);
            first ??= UserText(line);
            count++;
        }
        return new RawItem(id, machineName, client, started, count, first is null ? null : ActivityReads.Cut(first));
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9._-]*$")]
    private static partial System.Text.RegularExpressions.Regex RawName();

    // Null when the file is missing or not valid UTF-8: a read shows what it can.
    private static string? Load(string path) => File.Exists(path) ? TextFile.Read(path)?.Text : null;

    private string[]? ReadLines(string id) =>
        Load(Path.Combine(rawPath, id + ".jsonl")) is { } text ? text.Split('\n', StringSplitOptions.RemoveEmptyEntries) : null;

    private static string? Started(string line) => Field(line, root => root.TryGetProperty("ts", out var ts) && ts.ValueKind == JsonValueKind.String ? ts.GetString() : null);

    private static string? UserText(string line) =>
        Field(line, root => root.TryGetProperty("role", out var role) && role.ValueEquals("user")
            && root.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String ? text.GetString() : null);

    // A line that is not a JSON object, or not valid JSON, has no fields.
    private static string? Field(string line, Func<JsonElement, string?> read)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            return document.RootElement.ValueKind == JsonValueKind.Object ? read(document.RootElement) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
