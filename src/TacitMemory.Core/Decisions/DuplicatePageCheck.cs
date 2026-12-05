using System.Text;
using TacitMemory.Core.Index;
using TacitMemory.Core.Models;
using TacitMemory.Core.Pages;

namespace TacitMemory.Core.Decisions;

internal sealed record DuplicateCheck(PageId? Duplicate, string? Note);

internal sealed class DuplicatePageCheck(TacitConfig config, MemoryIndex index, EmbeddingModel embedding, VectorSync vectors, ChoiceJudge judge)
{
    public const int OtherOptions = 9;

    public const string DecisionDown =
        "Note: the decision model is unavailable, so whether this page repeats an existing one was not checked.";

    public const string EmbeddingDown =
        "Note: the embedding model is unavailable, so whether this page repeats an existing one was not checked.";

    public const string Instructions =
        "The state is a new page for a personal memory. Each option is an existing page of the same workstream. "
        + "Choose the option that describes exactly the same issue, bug, decision or subject as the new page. "
        + "If the options only share a product area or component but describe a different matter, choose the none option.";

    public const string NoneText = "None of the existing pages describes the same matter as the new page.";

    private const int OptionLength = 250;

    private const int SectionStartLength = 80;

    public async Task<DuplicateCheck> RunAsync(PageId id, PageHeader header, IReadOnlyList<PageSectionInput> sections, CancellationToken cancellationToken)
    {
        var outcome = await judge.AskAsync(
            Neighbours.Elsewhere,
            token => PrepareAsync(config.MemoryPath, index, embedding, vectors, id, header, sections, token),
            config.Decision.SamePage ?? Judgment.SamePage,
            cancellationToken);
        return new DuplicateCheck(outcome.Certain, outcome.Note(DecisionDown, EmbeddingDown));
    }

    public static async Task<PreparedChoice<PageId>> PrepareAsync(
        string memoryPath,
        MemoryIndex index,
        EmbeddingModel embedding,
        VectorSync vectors,
        PageId id,
        PageHeader header,
        IReadOnlyList<PageSectionInput> sections,
        CancellationToken cancellationToken)
    {
        if (!index.HasOtherPagesInWorkstream(id))
            return PreparedChoice<PageId>.Nothing;
        var vector = await embedding.EmbedAsync([string.Join('\n', [header.Title, .. header.Aliases])], cancellationToken);
        if (vector is null)
            return PreparedChoice<PageId>.EmbeddingUnavailable(embedding.Configured);
        await vectors.PrepareSearchAsync(vector[0].Length, cancellationToken);
        var options = Describe(memoryPath, Nearest(index, id, vector[0]))
            .Select(described => new ChoiceOption<PageId>(described.Text, described.Page))
            .ToList();
        return options.Count == 0
            ? PreparedChoice<PageId>.Nothing
            : new PreparedChoice<PageId>(new ChoiceQuestion<PageId>(State(header, sections), Instructions, NoneText, options), null);
    }

    public static string State(PageHeader header, IReadOnlyList<PageSectionInput> sections)
    {
        var text = new StringBuilder();
        text.Append("Title: ").Append(header.Title).Append('\n');
        text.Append("Aliases: ").Append(string.Join("; ", header.Aliases)).Append('\n');
        foreach (var section in sections)
            text.Append("\n## ").Append(section.Name).Append('\n').Append(section.Body.Trim()).Append('\n');
        return text.ToString();
    }

    public static IReadOnlyList<PageId> Nearest(MemoryIndex index, PageId id, float[] vector) =>
        index.SearchVector(vector, new IndexFilter(id.Workstream, null, null), int.MaxValue)
            .Select(scored => scored.Hit.Source)
            .Where(page => page != id.ToString())
            .Distinct()
            .Take(OtherOptions)
            .Select(page => PageId.TryParse(page, out var parsed, out _) ? parsed : null)
            .OfType<PageId>()
            .ToList();

    public static IReadOnlyList<(PageId Page, string Text)> Describe(string memoryPath, IEnumerable<PageId> pages)
    {
        var described = new List<(PageId Page, string Text)>();
        foreach (var page in pages)
            if (DescribeOne(memoryPath, page) is { } text)
                described.Add((page, text));
        return described;
    }

    private static string? DescribeOne(string memoryPath, PageId page)
    {
        if (PageDocument.TryLoad(memoryPath, page) is not { } document)
            return null;
        var sections = string.Join("; ", document.Sections.Select(section =>
        {
            var body = section.Body.ReplaceLineEndings(" ").Trim();
            return $"{section.Name}: {(body.Length <= SectionStartLength ? body : body[..SectionStartLength])}";
        }));
        var text = $"Title: {document.Header.Title}; Aliases: {string.Join("; ", document.Header.Aliases)}; Sections: {sections}";
        return text.Length <= OptionLength ? text : text[..OptionLength];
    }
}
