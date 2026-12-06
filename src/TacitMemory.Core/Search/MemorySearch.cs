using System.Globalization;
using System.Text;

namespace TacitMemory.Core.Search;

internal enum SearchScope
{
    All,
    Pages,
    Raw,
}

/// <summary>A search as the main session asks it. A tag or type narrows the search to pages.</summary>
internal sealed record SearchRequest(string Query, SearchScope Scope = SearchScope.All, string? Tag = null, string? Type = null, int TopK = 5);

/// <summary>
/// A returned chunk with what the answer shows about its source: the page facts, the active pages that replace a
/// deprecated page, the pages it links to, and the decision model's probability when it ranked the chunk.
/// </summary>
internal sealed record SearchItem(ChunkHit Chunk, PageSummary? Page, IReadOnlyList<string> ReplacedBy, IReadOnlyList<string> Links, double? Probability)
{
    public string Label => Page is null ? $"[raw {Chunk.Source}]" : Page.Deprecated ? $"[page {Page.Slug} (deprecated)]" : $"[page {Page.Slug}]";
}

internal sealed record SearchAnswer(IReadOnlyList<SearchItem> Items, IReadOnlyList<string> Notes)
{
    public string Render()
    {
        var text = new StringBuilder();
        if (Items.Count == 0)
            text.Append(MemorySearch.NoMemory).Append('\n');
        foreach (var item in Items)
        {
            if (text.Length > 0)
                text.Append('\n');
            if (item.Page is { } page)
            {
                var verified = page.Verified is { } day ? ", verified " + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "";
                text.Append(CultureInfo.InvariantCulture, $"{item.Label} {page.Title} ({page.Type}{verified})\n");
                if (page.Deprecated && item.ReplacedBy.Count > 0)
                    text.Append(CultureInfo.InvariantCulture, $"Deprecated; replaced by {string.Join(", ", item.ReplacedBy)}.\n");
                if (item.Links.Count > 0)
                    text.Append(CultureInfo.InvariantCulture, $"Links: {string.Join(", ", item.Links)}\n");
            }
            else
            {
                var month = item.Chunk.Source.Split('/')[2];
                text.Append(CultureInfo.InvariantCulture, $"[raw transcript, {month}] raw:{item.Chunk.Source}#L{item.Chunk.LineFrom}-{item.Chunk.LineTo}\n");
            }

            text.Append(item.Chunk.Text.TrimEnd()).Append('\n');
        }

        if (Notes.Count > 0)
            text.Append('\n').Append(string.Join('\n', Notes)).Append('\n');
        return text.ToString();
    }
}

/// <summary>
/// The v2 search: pages and transcripts are searched apart, page hits are expanded along supersedes and wikilinks, the
/// best eight of each layer form one pool of up to sixteen, and the decision model picks from it in one choice question
/// with "none". Without the embedding model it searches full text only; without the decision model it returns the pool
/// order unranked.
/// </summary>
internal sealed class MemorySearch(SearchIndex index, Embed embed, Decide decide, double abstainThreshold = MemorySearch.DefaultAbstain)
{
    public const double DefaultAbstain = 0.75;
    public const double MinOption = 0.01;
    public const int LayerQuota = 8;
    public const int PoolSize = 16;
    private const int Candidates = 30;
    private const int NeighboursPerSeed = 2;

    public const string NoMemory = "No relevant memory.";
    public const string Unranked = "Note: unranked (decision model unavailable).";
    public const string FullTextOnly = "Note: full-text only (embedding model unavailable).";

    public const string Instructions =
        "The state is a question to a personal memory. Each option is a stored excerpt. Choose the excerpt that best helps "
        + "answer the question. If no excerpt helps, choose none.";

    public const string NoneText = "None of the excerpts helps answer the question.";

    public async Task<SearchAnswer> SearchAsync(SearchRequest request, CancellationToken cancellationToken)
    {
        var notes = new List<string>();
        var vector = await embed([request.Query], cancellationToken) is [{ Length: > 0 } first] ? first : null;
        if (vector is null)
            notes.Add(FullTextOnly);

        var pagesOnly = request.Tag is not null || request.Type is not null;
        var filter = new SearchFilter(request.Tag, request.Type);
        var pages = request.Scope == SearchScope.Raw ? [] : Expand(BestPerSource(index.Search(Layers.Page, request.Query, vector, filter, Candidates)), request.Query, vector, filter);
        var raws = request.Scope == SearchScope.Pages || pagesOnly ? [] : BestPerSource(index.Search(Layers.Raw, request.Query, vector, filter, Candidates));
        var pool = Pool(pages, raws);
        if (pool.Count == 0)
            return new SearchAnswer([], notes);

        var items = Describe(pool);
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < items.Count; i++)
            options[Key(i)] = Option(items[i]);
        options["none"] = NoneText;

        if (await decide(request.Query, Instructions, options, cancellationToken) is not { } probabilities)
        {
            notes.Add(Unranked);
            return new SearchAnswer(items.Take(request.TopK).ToList(), notes);
        }

        if (probabilities.GetValueOrDefault("none") >= abstainThreshold)
            return new SearchAnswer([], notes);
        var kept = items
            .Select((item, i) => item with { Probability = probabilities.GetValueOrDefault(Key(i)) })
            .Where(item => item.Probability >= MinOption)
            .OrderByDescending(item => item.Probability)
            .Take(request.TopK)
            .ToList();
        return new SearchAnswer(kept, notes);
    }

    private static string Key(int i) => "o" + (i + 1).ToString(CultureInfo.InvariantCulture);

    private static string Option(SearchItem item) =>
        item.Page is { } page ? $"{item.Label} {page.Title}\n{item.Chunk.Text}" : $"{item.Label}\n{item.Chunk.Text}";

    // Hits come best first; a source keeps its best chunk.
    private static List<ChunkHit> BestPerSource(IReadOnlyList<ChunkHit> hits)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return hits.Where(hit => seen.Add(hit.Source)).ToList();
    }

    /// <summary>
    /// Puts the active pages that supersede a deprecated hit before it (whatever the filter) and up to two linked pages
    /// that pass the filter after each hit; a page already listed is not repeated.
    /// </summary>
    private List<ChunkHit> Expand(List<ChunkHit> seeds, string query, float[]? vector, SearchFilter filter)
    {
        var listed = new HashSet<string>(StringComparer.Ordinal);
        var expanded = new List<ChunkHit>();

        void Add(string slug, ChunkHit? hit)
        {
            if (listed.Contains(slug))
                return;
            if ((hit ?? BestChunk(slug, query, vector)) is { } chunk)
            {
                listed.Add(slug);
                expanded.Add(chunk);
            }
        }

        var deprecated = index.Pages(seeds.Select(seed => seed.Source).ToList()).Where(page => page.Deprecated).Select(page => page.Slug).ToHashSet();
        foreach (var seed in seeds)
        {
            if (deprecated.Contains(seed.Source))
                foreach (var replacement in Replacements(seed.Source))
                    Add(replacement, null);
            Add(seed.Source, seed);

            var linked = index.Links([seed.Source]).Where(link => link.Kind == LinkKinds.Wikilink).Select(link => link.To).Distinct().ToList();
            var neighbours = index.Pages(linked)
                .Where(page => (filter.Tag is null || page.Tags.Contains(filter.Tag)) && (filter.Type is null || page.Type == filter.Type))
                .Select(page => page.Slug)
                .ToHashSet();
            foreach (var neighbour in linked.Where(neighbours.Contains).Where(slug => !listed.Contains(slug)).Take(NeighboursPerSeed))
                Add(neighbour, null);
        }

        return expanded;
    }

    private ChunkHit? BestChunk(string slug, string query, float[]? vector) =>
        index.Search(Layers.Page, query, vector, new SearchFilter(Only: slug), Candidates).FirstOrDefault() ?? index.FirstChunk(slug);

    private List<string> Replacements(string slug)
    {
        var replacing = index.Links([slug], incoming: true).Where(link => link.Kind == LinkKinds.Supersedes).Select(link => link.From).Distinct().ToList();
        var active = index.Pages(replacing).Where(page => !page.Deprecated).Select(page => page.Slug).ToHashSet();
        return replacing.Where(active.Contains).ToList();
    }

    // Eight of each layer; a layer with fewer leaves its places to the other. Pages come first.
    private static List<ChunkHit> Pool(List<ChunkHit> pages, List<ChunkHit> raws)
    {
        if (pages.Count == 0 || raws.Count == 0)
            return [.. pages.Take(PoolSize), .. raws.Take(PoolSize)];
        var pageCount = Math.Min(pages.Count, Math.Max(LayerQuota, PoolSize - raws.Count));
        var rawCount = Math.Min(raws.Count, PoolSize - pageCount);
        return [.. pages.Take(pageCount), .. raws.Take(rawCount)];
    }

    private List<SearchItem> Describe(List<ChunkHit> pool)
    {
        var pages = index.Pages(pool.Select(hit => hit.Source).ToList()).ToDictionary(page => page.Slug, StringComparer.Ordinal);
        return pool.Select(hit =>
        {
            if (!pages.TryGetValue(hit.Source, out var page))
                return new SearchItem(hit, null, [], [], null);
            var links = index.Links([page.Slug]).Where(link => link.Kind == LinkKinds.Wikilink).Select(link => link.To).Distinct().ToList();
            return new SearchItem(hit, page, page.Deprecated ? Replacements(page.Slug) : [], links, null);
        }).ToList();
    }
}
