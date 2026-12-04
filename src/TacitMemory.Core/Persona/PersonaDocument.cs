using TacitMemory.Core.Injection;
using TacitMemory.Core.Localization;
using TacitMemory.Core.Pages;

namespace TacitMemory.Core.Persona;

public enum PersonaSection
{
    RedLines,
    WorkingRules,
    Preferences,
    Profile,
}

internal sealed record PersonaEntry(string Text, IReadOnlyList<string> Continuation, bool IsListItem, int Line)
{
    public IEnumerable<string> ContinuationWithoutComments => Continuation.Where(line => !IsComment(line));

    public string JudgmentText => Text + string.Concat(ContinuationWithoutComments.Select(line => "\n" + line));

    public static bool IsComment(string line) =>
        line.TrimStart().StartsWith("<!--", StringComparison.Ordinal) && line.TrimEnd().EndsWith("-->", StringComparison.Ordinal);
}

internal sealed record PersonaPart(PersonaSection? Kind, string? Heading, IReadOnlyList<PersonaEntry> Items);

internal sealed record PersonaBlock(
    PersonaScope Scope,
    string Heading,
    int HeadingLine,
    string? Trigger,
    int? TriggerLine,
    IReadOnlyList<PersonaPart> Parts)
{
    public IReadOnlyList<PersonaEntry> Entries => Parts.Where(part => part.Kind is not null).SelectMany(part => part.Items).Where(item => item.IsListItem).ToList();

    public IReadOnlyList<PersonaEntry> EntriesOf(PersonaSection kind) =>
        Parts.Where(part => part.Kind == kind).SelectMany(part => part.Items).Where(item => item.IsListItem).ToList();
}

internal sealed record ScopedEntry(PersonaScope Scope, PersonaSection Kind, PersonaEntry Entry);

internal sealed record PersonaDocument(IReadOnlyList<PersonaPart> Parts, IReadOnlyList<PersonaBlock> Blocks)
{
    private static readonly (PersonaSection Kind, string Word)[] Headings =
    [
        (PersonaSection.RedLines, StructureWords.RedLines),
        (PersonaSection.WorkingRules, StructureWords.WorkingRules),
        (PersonaSection.Preferences, StructureWords.Preferences),
        (PersonaSection.Profile, StructureWords.Profile),
    ];

    public static PersonaDocument? Read(string path) => TextFile.Read(path) is var (text, _) ? Parse(text) : null;

    public static PersonaDocument Parse(string text)
    {
        var lines = text.Split('\n');
        var chunks = TopLevelChunks(lines);
        var parts = new List<PersonaPart>();
        var blocks = new List<PersonaBlock>();

        foreach (var chunk in chunks)
        {
            if (chunk.Heading is not null && PersonaScope.OfHeading(chunk.Heading) is { } scope)
            {
                blocks.Add(ParseBlock(lines, chunk, scope));
                continue;
            }

            var items = ItemsOf(lines, chunk.From, chunk.To, skip: null);
            if (chunk.Heading is not null || items.Count > 0)
                parts.Add(new PersonaPart(chunk.Heading is null ? null : KindOf(chunk.Heading), chunk.Heading, items));
        }

        return new PersonaDocument(parts, blocks);
    }

    internal static PersonaSection? KindOf(string heading)
    {
        foreach (var (kind, word) in Headings)
        {
            if (StructureWords.Is(heading, word))
                return kind;
        }

        return null;
    }

    internal static string HeadingOf(PersonaSection kind) => Headings.Single(entry => entry.Kind == kind).Word;

    public IReadOnlyList<PersonaEntry> Entries(PersonaSection kind) =>
        Parts.Where(part => part.Kind == kind).SelectMany(part => part.Items).Where(item => item.IsListItem).ToList();

    public PersonaBlock? BlockOf(PersonaScope scope) => Blocks.FirstOrDefault(block => block.Scope == scope);

    public IReadOnlyList<PersonaEntry> EntriesIn(PersonaScope scope, PersonaSection kind) =>
        scope.IsGlobal ? Entries(kind) : BlockOf(scope)?.EntriesOf(kind) ?? [];

    public IReadOnlyList<ScopedEntry> KnownEntries()
    {
        var global = Parts.Where(part => part.Kind is not null)
            .SelectMany(part => part.Items.Where(item => item.IsListItem).Select(item => new ScopedEntry(PersonaScope.Global, part.Kind!.Value, item)));
        var scoped = Blocks.SelectMany(block => block.Parts.Where(part => part.Kind is not null)
            .SelectMany(part => part.Items.Where(item => item.IsListItem).Select(item => new ScopedEntry(block.Scope, part.Kind!.Value, item))));
        return global.Concat(scoped).OrderBy(entry => entry.Entry.Line).ToList();
    }

    public Dictionary<int, string> CodesByLine()
    {
        var items = Parts.SelectMany(part => part.Items)
            .Concat(Blocks.SelectMany(block => block.Parts.SelectMany(part => part.Items)))
            .Where(item => item.IsListItem)
            .OrderBy(item => item.Line)
            .ToList();
        var codes = ShortCode.For(items.Select(TextOf));
        return items.Select((item, index) => (Line: item.Line, Code: codes[index])).ToDictionary(entry => entry.Line, entry => entry.Code);
    }

    private static string TextOf(PersonaEntry item) =>
        ShortCode.Normalize(string.Join("\n", new[] { item.Text }.Concat(item.ContinuationWithoutComments.Select(line => line.Trim()))));

    private sealed record Chunk(string? Heading, int HeadingLine, int From, int To);

    private static List<Chunk> TopLevelChunks(string[] lines)
    {
        var chunks = new List<Chunk>();
        string? heading = null;
        var headingLine = -1;
        var from = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd();
            if (!line.StartsWith("## ", StringComparison.Ordinal))
                continue;
            chunks.Add(new Chunk(heading, headingLine, from, i));
            heading = line[3..].Trim();
            headingLine = i;
            from = i + 1;
        }

        chunks.Add(new Chunk(heading, headingLine, from, lines.Length));
        return chunks;
    }

    private static PersonaBlock ParseBlock(string[] lines, Chunk chunk, PersonaScope scope)
    {
        var subs = SubChunks(lines, chunk);
        var preamble = subs[0];
        string? trigger = null;
        int? triggerLine = null;
        for (var i = preamble.From; i < preamble.To; i++)
        {
            var line = lines[i].TrimEnd();
            if (line.Length == 0)
                continue;
            if (line[0] is not (' ' or '\t') && StructureWords.After(line, StructureWords.Trigger) is { } rest)
            {
                trigger = rest;
                triggerLine = i;
            }

            break;
        }

        var parts = new List<PersonaPart>();
        var items = ItemsOf(lines, preamble.From, preamble.To, triggerLine);
        if (items.Count > 0)
            parts.Add(new PersonaPart(null, null, items));
        foreach (var sub in subs.Skip(1))
            parts.Add(new PersonaPart(KindOf(sub.Heading!), sub.Heading, ItemsOf(lines, sub.From, sub.To, skip: null)));

        return new PersonaBlock(scope, lines[chunk.HeadingLine][3..].Trim(), chunk.HeadingLine, trigger, triggerLine, parts);
    }

    private static List<Chunk> SubChunks(string[] lines, Chunk block)
    {
        var chunks = new List<Chunk>();
        string? heading = null;
        var headingLine = -1;
        var from = block.From;
        for (var i = block.From; i < block.To; i++)
        {
            var line = lines[i].TrimEnd();
            if (!line.StartsWith("### ", StringComparison.Ordinal))
                continue;
            chunks.Add(new Chunk(heading, headingLine, from, i));
            heading = line[4..].Trim();
            headingLine = i;
            from = i + 1;
        }

        chunks.Add(new Chunk(heading, headingLine, from, block.To));
        return chunks;
    }

    private static List<PersonaEntry> ItemsOf(string[] lines, int from, int to, int? skip)
    {
        var items = new List<PersonaEntry>();
        PersonaEntry? item = null;
        var continuation = new List<string>();

        void EndItem()
        {
            if (item is not null)
                items.Add(item with { Continuation = continuation });
            item = null;
        }

        for (var i = from; i < to; i++)
        {
            var line = lines[i].TrimEnd();
            if (i == skip)
            {
                EndItem();
                continue;
            }

            if (line.StartsWith("- ", StringComparison.Ordinal))
            {
                EndItem();
                item = new PersonaEntry(line[2..].Trim(), [], IsListItem: true, Line: i);
                continuation = [];
            }
            else if (line.Length > 0 && char.IsWhiteSpace(line[0]) && item is not null)
            {
                continuation.Add(line);
            }
            else if (line.Length > 0 && !PersonaEntry.IsComment(line))
            {
                EndItem();
                item = new PersonaEntry(line, [], IsListItem: false, Line: i);
                continuation = [];
            }
            else
            {
                EndItem();
            }
        }

        EndItem();
        return items;
    }
}
