using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using TacitMemory.Core.Formats;
using TacitMemory.Core.Localization;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace TacitMemory.Core.Pages;

internal sealed record PageHeader(
    string Title, IReadOnlyList<string> Aliases, DateOnly? First, DateOnly? Last, IReadOnlyList<string> Related, string? Type, IReadOnlyList<string> Supersedes);

internal sealed record PageSection(string Name, string Body, string Code, int HeadingLine, int EndLine);

internal sealed partial class PageDocument
{
    private const string Fence = "---";
    private static readonly string DateFormat = "yyyy-MM-dd";

    private PageDocument(IReadOnlyList<string> lines, string newline, bool hasBom, PageHeader header, bool headerBroken,
        int headerEndLine, IReadOnlyList<PageSection> sections, bool endsWithNewline)
    {
        Lines = lines;
        Newline = newline;
        HasBom = hasBom;
        Header = header;
        HeaderBroken = headerBroken;
        HeaderEndLine = headerEndLine;
        Sections = sections;
        EndsWithNewline = endsWithNewline;
    }

    public IReadOnlyList<string> Lines { get; }

    public string Newline { get; }

    public bool HasBom { get; }

    public PageHeader Header { get; }

    public bool HeaderBroken { get; }

    public int HeaderEndLine { get; }

    public IReadOnlyList<PageSection> Sections { get; }

    public bool EndsWithNewline { get; }

    public string Text => JoinLines(Lines);

    public IReadOnlyList<FormatIssue> Problems(PageLimits limits)
    {
        var problems = new List<FormatIssue>();
        if (HeaderBroken)
        {
            problems.Add(new FormatIssue("", "YAML header", "yaml header", "The YAML header between the --- lines is missing or cannot be parsed."));
        }
        else
        {
            if (Header.Aliases.Count < limits.MinAliases)
                problems.Add(HeaderIssue("aliases", "alias count", $"The page has {Header.Aliases.Count} aliases; at least {limits.MinAliases} are needed."));

            if (!HasHeaderKey("type"))
                problems.Add(new FormatIssue("", "YAML header", "page type", $"The page has no type; it must be one of: {PageTypeList}."));
            else if (!IsPageType(Header.Type))
                problems.Add(HeaderIssue("type", "page type", $"Type \"{Header.Type}\" is not one of: {PageTypeList}."));
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var section in Sections)
            if (!names.Add(section.Name))
                problems.Add(FormatIssue.AtLine(section.HeadingLine + 1, "duplicate section", $"Section \"{section.Name}\" appears more than once on this page."));
        return problems;
    }

    public int? LineOf(string key)
    {
        for (var i = 1; i < HeaderEndLine - 1; i++)
            if (BlockKey().Match(Lines[i]) is { Success: true } match && match.Groups[1].Value == key)
                return i + 1;
        return null;
    }

    public FormatIssue HeaderIssue(string key, string kind, string description) =>
        LineOf(key) is { } line
            ? FormatIssue.AtLine(line, kind, description)
            : new("", "YAML header", kind, description);

    public bool HasHeaderKey(string key) => LineOf(key) is not null;

    public static string PageTypeList => string.Join(", ", ToolValues.PageTypes.All);

    public static bool IsPageType(string? type) => PageTypeOf(type) is not null;

    public static PageType? PageTypeOf(string? type) => type switch
    {
        ToolValues.PageTypes.Incident => PageType.Incident,
        ToolValues.PageTypes.Decision => PageType.Decision,
        ToolValues.PageTypes.Entity => PageType.Entity,
        ToolValues.PageTypes.Work => PageType.Work,
        _ => null,
    };

    public static (PageType? Type, string? Written) BrowseTypeOf(string? type) =>
        PageTypeOf(type) is { } known ? (known, null) : (null, type);

    public PageSection? Leftovers => SectionNamed(RecognizedSection.Leftovers);

    public PageSection? Overturned => SectionNamed(RecognizedSection.Overturned);

    public bool HasOverturnedSection => Overturned is { } section && section.Body.Split('\n').Any(line => line.Trim().Length > 0);

    public PageSection? Lesson => SectionNamed(RecognizedSection.Lesson);

    private PageSection? SectionNamed(RecognizedSection recognized) => Sections.FirstOrDefault(section => RecognizedOf(section.Name) == recognized);

    public static RecognizedSection? RecognizedOf(string name) =>
        StructureWords.Is(name, StructureWords.Lesson) ? RecognizedSection.Lesson
        : StructureWords.Is(name, StructureWords.Overturned) ? RecognizedSection.Overturned
        : StructureWords.Is(name, StructureWords.Leftovers) ? RecognizedSection.Leftovers
        : null;

    public static PageDocument? TryLoad(string memoryPath, PageId id)
    {
        var path = MemoryLayout.Full(memoryPath, id.RelativePath);
        if (!File.Exists(path) || Injection.TextFile.Read(path) is not { } read)
            return null;
        return Parse(read.Text, read.HasBom, id.Slug);
    }

    public static PageDocument Parse(string text, bool hasBom, string fallbackTitle)
    {
        var newline = Injection.TextFile.NewlineOf(text);
        var lines = text.ReplaceLineEndings("\n").Split('\n').ToList();
        var endsWithNewline = lines.Count > 0 && lines[^1].Length == 0;
        if (endsWithNewline)
            lines.RemoveAt(lines.Count - 1);

        var headerEnd = 0;
        PageHeader? header = null;
        if (lines.Count > 0 && lines[0].TrimEnd() == Fence)
        {
            var close = lines.FindIndex(1, line => line.TrimEnd() is Fence or "...");
            if (close > 0)
            {
                headerEnd = close + 1;
                header = ReadHeader(string.Join('\n', lines.Skip(1).Take(close - 1)), fallbackTitle);
            }
        }

        var sections = ReadSections(lines, headerEnd);
        return new PageDocument(lines, newline, hasBom, header ?? new PageHeader(fallbackTitle, [], null, null, [], null, []),
            header is null, headerEnd, sections, endsWithNewline);
    }

    public static string Render(PageHeader header, IEnumerable<PageSectionInput> sections)
    {
        var text = new StringBuilder();
        text.Append(RenderHeader(header));
        foreach (var section in sections)
            text.Append('\n').Append("## ").Append(section.Name.Trim()).Append('\n').Append(ShortCode.Normalize(section.Body)).Append('\n');
        return text.ToString();
    }

    public static string RenderHeader(PageHeader header)
    {
        var lines = new List<string> { Fence };
        lines.AddRange(TitleBlock(header.Title));
        lines.AddRange(AliasBlock(header.Aliases));
        if (header.First is { } first && header.Last is { } last)
            lines.AddRange(DatesBlock(first, last));
        if (RelatedBlock(header.Related) is { } related)
            lines.AddRange(related);
        if (SupersedesBlock(header.Supersedes) is { } supersedes)
            lines.AddRange(supersedes);
        if (header.Type is { } type)
            lines.AddRange(TypeBlock(type));
        lines.Add(Fence);
        return string.Concat(lines.Select(line => line + "\n"));
    }

    public static IReadOnlyList<string> TitleBlock(string title) => ["title: " + Scalar(title, inFlow: false)];

    public static IReadOnlyList<string> AliasBlock(IEnumerable<string> aliases) => ["aliases: " + FlowList(aliases)];

    public static IReadOnlyList<string> DatesBlock(DateOnly first, DateOnly last) =>
        [$"dates: {{ first: {Day(first)}, last: {Day(last)} }}"];

    public static IReadOnlyList<string> TypeBlock(string type) => ["type: " + Scalar(type, inFlow: false)];

    public static IReadOnlyList<string>? RelatedBlock(IReadOnlyList<string> related) =>
        related.Count == 0 ? null : ["related: " + FlowList(related)];

    public static IReadOnlyList<string>? SupersedesBlock(IReadOnlyList<string> supersedes) =>
        supersedes.Count == 0 ? null : ["supersedes: " + FlowList(supersedes)];

    public static bool CreatesSupersedesCycle(string memoryPath, PageId from, PageId target)
    {
        if (from == target)
            return true;
        var visited = new HashSet<PageId> { target };
        var queue = new Queue<PageId>();
        queue.Enqueue(target);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (TryLoad(memoryPath, current) is not { } document)
                continue;
            foreach (var entry in document.Header.Supersedes)
            {
                if (!PageId.TryParse(entry, out var next, out _))
                    continue;
                if (next == from)
                    return true;
                if (visited.Add(next))
                    queue.Enqueue(next);
            }
        }

        return false;
    }

    private static string Day(DateOnly day) => day.ToString(DateFormat, CultureInfo.InvariantCulture);

    public static bool BreaksStructure(string body)
    {
        var lines = body.ReplaceLineEndings("\n").Split('\n');
        return OutsideFences(lines, 0).Any(i => TopHeading().IsMatch(lines[i]));
    }

    public PageDocument WithSection(PageSection? existing, string name, string body)
    {
        var section = new List<string> { "## " + name };
        section.AddRange(ShortCode.Normalize(body).Split('\n'));
        var result = Lines.ToList();
        if (existing is null)
        {
            if (result.Count > 0 && result[^1].Length > 0)
                result.Add("");
            result.AddRange(section);
        }
        else
        {
            // The blank line that separates a section from the next one stays where it is.
            var end = existing.EndLine;
            if (end - 1 > existing.HeadingLine && Lines[end - 1].Length == 0)
                end--;
            result.RemoveRange(existing.HeadingLine, end - existing.HeadingLine);
            result.InsertRange(existing.HeadingLine, section);
        }
        return Compose(result);
    }

    public PageDocument WithoutSection(PageSection section)
    {
        var result = Lines.ToList();
        result.RemoveRange(section.HeadingLine, section.EndLine - section.HeadingLine);
        if (section.EndLine == Lines.Count && section.HeadingLine > 0 && Lines[section.HeadingLine - 1].Length == 0)
            result.RemoveAt(section.HeadingLine - 1);
        return Compose(result);
    }

    public PageDocument WithHeaderBlocks(IReadOnlyList<(string Key, IReadOnlyList<string>? Block)> changes)
    {
        if (changes.Count == 0)
            return this;
        var replacements = changes.ToDictionary(change => change.Key, change => change.Block, StringComparer.Ordinal);
        var replaced = new HashSet<string>(StringComparer.Ordinal);
        var close = HeaderEndLine - 1;
        var result = new List<string> { Lines[0] };
        var skipping = false;
        for (var i = 1; i < close; i++)
        {
            var line = Lines[i];
            var key = BlockKey().Match(line);
            if (!key.Success)
            {
                if (line.StartsWith('#'))
                    skipping = false;
                // Indented continuation lines of a replaced block go with it; blank lines and top-level comments stay.
                if (!skipping || line.Trim().Length == 0)
                    result.Add(line);
                continue;
            }

            var name = key.Groups[1].Value;
            skipping = replacements.TryGetValue(name, out var block);
            if (!skipping)
            {
                result.Add(line);
                continue;
            }
            replaced.Add(name);
            if (block is not null)
                result.AddRange(block);
        }
        foreach (var change in changes)
            if (change.Block is not null && !replaced.Contains(change.Key))
                result.AddRange(change.Block);
        result.Add(Lines[close]);
        result.AddRange(Lines.Skip(HeaderEndLine));
        return Compose(result);
    }

    private PageDocument Compose(IReadOnlyList<string> lines) => Parse(JoinLines(lines), HasBom, Header.Title);

    private string JoinLines(IReadOnlyList<string> lines) =>
        string.Join(Newline, lines) + (EndsWithNewline && lines.Count > 0 ? Newline : "");

    private static PageHeader? ReadHeader(string yaml, string fallbackTitle)
    {
        YamlMappingNode root;
        try
        {
            var stream = new YamlStream();
            stream.Load(new StringReader(yaml));
            if (stream.Documents.Count != 1 || stream.Documents[0].RootNode is not YamlMappingNode mapping)
                return null;
            root = mapping;
        }
        catch (Exception exception) when (exception is YamlException or InvalidOperationException)
        {
            // The scanner reports some broken flow sequences as InvalidOperationException rather than YamlException.
            return null;
        }

        var title = ScalarOf(root, "title");
        var dates = Child(root, "dates") as YamlMappingNode;
        return new PageHeader(
            string.IsNullOrWhiteSpace(title) ? fallbackTitle : title,
            List(root, "aliases"),
            dates is null ? null : Date(dates, "first"),
            dates is null ? null : Date(dates, "last"),
            List(root, "related"),
            ScalarOf(root, "type"),
            List(root, "supersedes"));
    }

    private static IEnumerable<int> OutsideFences(IReadOnlyList<string> lines, int start)
    {
        string? fence = null;
        for (var i = start; i < lines.Count; i++)
        {
            var match = FenceLine().Match(lines[i]);
            if (match.Success)
            {
                var marker = match.Groups[1].Value;
                if (fence is null)
                    fence = marker;
                else if (marker[0] == fence[0] && marker.Length >= fence.Length)
                    fence = null;
                continue;
            }

            if (fence is null)
                yield return i;
        }
    }

    private static List<PageSection> ReadSections(IReadOnlyList<string> lines, int start)
    {
        var headings = new List<(int Line, string Name)>();
        foreach (var i in OutsideFences(lines, start))
        {
            var heading = SectionHeading().Match(lines[i]);
            if (heading.Success)
                headings.Add((i, heading.Groups[1].Value.Trim()));
        }

        var sections = new List<PageSection>();
        for (var k = 0; k < headings.Count; k++)
        {
            var end = k + 1 < headings.Count ? headings[k + 1].Line : lines.Count;
            var body = ShortCode.Normalize(string.Join('\n', lines.Skip(headings[k].Line + 1).Take(end - headings[k].Line - 1)));
            sections.Add(new PageSection(headings[k].Name, body, "", headings[k].Line, end));
        }

        var codes = ShortCode.For(sections.Select(section => ShortCode.SectionText(section.Name, section.Body)));
        return sections.Select((section, k) => section with { Code = codes[k] }).ToList();
    }

    private static YamlNode? Child(YamlMappingNode mapping, string key) =>
        mapping.Children.TryGetValue(new YamlScalarNode(key), out var node) ? node : null;

    private static string? ScalarOf(YamlMappingNode mapping, string key) => (Child(mapping, key) as YamlScalarNode)?.Value;

    private static List<string> List(YamlMappingNode mapping, string key) => Child(mapping, key) switch
    {
        YamlSequenceNode sequence => sequence.Children.OfType<YamlScalarNode>()
            .Select(item => item.Value ?? "").Where(item => item.Length > 0).ToList(),
        YamlScalarNode { Value: { Length: > 0 } single } => [single],
        _ => [],
    };

    private static DateOnly? Date(YamlMappingNode mapping, string key) =>
        DateOnly.TryParseExact(ScalarOf(mapping, key), DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;

    private static string FlowList(IEnumerable<string> items) => "[" + string.Join(", ", items.Select(item => Scalar(item, inFlow: true))) + "]";

    private static string Scalar(string value, bool inFlow) =>
        PlainScalar().IsMatch(value) && (!inFlow || value.IndexOfAny([',', '[', ']', '{', '}']) < 0)
            ? value
            : System.Text.Json.JsonSerializer.Serialize(value, JsonOptions.For<string>());

    private static readonly System.Text.Json.JsonSerializerOptions JsonOptions = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        TypeInfoResolver = CoreJson.Default,
    };

    [GeneratedRegex(@"^## (.+)$")]
    private static partial Regex SectionHeading();

    [GeneratedRegex(@"^#{1,2}(\s|$)")]
    private static partial Regex TopHeading();

    [GeneratedRegex(@"^([A-Za-z_][\w-]*):(\s|$)")]
    private static partial Regex BlockKey();

    [GeneratedRegex(@"^ {0,3}(`{3,}|~{3,})")]
    private static partial Regex FenceLine();

    [GeneratedRegex(@"^(?![-?:,\[\]{}#&*!|>'""%@`\s])(?!.*(: |\s#|:$))[^""'\r\n\t]*(?<!\s)$")]
    private static partial Regex PlainScalar();
}
