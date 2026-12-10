using System.Numerics;
using System.Runtime.InteropServices;
using Dapper;
using Microsoft.Data.Sqlite;
using TacitMemory.Core.Configuration;
using TacitMemory.Core.Documents;
using TacitMemory.Core.Index;
using TacitMemory.Core.Injection;
using TacitMemory.Core.Transcripts;

namespace TacitMemory.Core.Search;

internal static class Layers
{
    public const string Page = "page";
    public const string Raw = "raw";
}

/// <summary>
/// Narrows a search. <see cref="Tag"/> and <see cref="Type"/> apply to pages; <see cref="ActiveOnly"/> leaves deprecated
/// pages out; <see cref="Except"/> leaves one source out, such as the page being written; <see cref="Only"/> keeps one.
/// </summary>
internal sealed record SearchFilter(string? Tag = null, string? Type = null, bool ActiveOnly = false, string? Except = null, string? Only = null);

/// <summary>What the index knows of a page without reading it.</summary>
internal sealed record PageSummary(string Slug, string Title, string? Type, IReadOnlyList<string> Tags, DateOnly? Verified, bool Deprecated);

/// <summary>
/// A chunk found by a search. <see cref="Source"/> is a page slug or a transcript id
/// (&lt;machine&gt;/&lt;client&gt;/&lt;YYYY-MM&gt;/&lt;session&gt;).
/// </summary>
internal sealed record ChunkHit(string Source, int Ordinal, string Text, int? LineFrom, int? LineTo, double Rrf);

internal sealed record PageLink(string From, string To, string Kind);

internal static class LinkKinds
{
    public const string Wikilink = "wikilink";
    public const string Supersedes = "supersedes";
}

/// <summary>
/// The derived index of pages and transcripts at cache/index.db: chunks with FTS5 (CJK bigrams, as in v1) and vectors
/// cached by the hash of the text they embed, plus the page link graph. It can be deleted at any time and is rebuilt
/// from memory/ and raw/.
/// </summary>
internal sealed class SearchIndex : IDisposable
{
    private const string SchemaVersion = "v2-2";
    private const int RrfK = 60;

    private readonly string _memoryPath;
    private readonly string _rawPath;
    private readonly string _databasePath;
    private readonly string? _embeddingModel;
    private readonly Lock _gate = new();
    private SqliteConnection _connection;

    public SearchIndex(string databasePath, string memoryPath, string rawPath, string? embeddingModel)
    {
        _databasePath = databasePath;
        _memoryPath = memoryPath;
        _rawPath = rawPath;
        _embeddingModel = embeddingModel;
        Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
        _connection = OpenCurrent();
        // Vectors of another model are not comparable to the query's. With no model configured they are kept for its return.
        if (embeddingModel is not null && Meta("embedding_model") != embeddingModel)
        {
            _connection.Execute("DELETE FROM vectors");
            SetMeta("embedding_model", embeddingModel);
        }
    }

    public void Dispose()
    {
        lock (_gate)
            _connection.Dispose();
    }

    /// <summary>Brings every page and transcript up to date and drops what is gone from disk. Rebuilds on corruption.</summary>
    public void SyncAll()
    {
        try
        {
            SyncLayer(Layers.Page);
            SyncLayer(Layers.Raw);
        }
        catch (SqliteException e) when (IsCorrupt(e))
        {
            lock (_gate)
                ResetDatabaseLocked();
            SyncLayer(Layers.Page);
            SyncLayer(Layers.Raw);
        }
    }

    /// <summary>
    /// Deletes and recreates cache/index.db from memory/ and raw/, clearing stored vectors so both corruption and an
    /// embedding dimension change recover cleanly. Returns how many pages and transcripts are indexed.
    /// </summary>
    public (int Pages, int Transcripts) Rebuild()
    {
        lock (_gate)
            ResetDatabaseLocked();
        SyncAll();
        lock (_gate)
            return (
                _connection.ExecuteScalar<int>("SELECT count(*) FROM sources WHERE layer = @layer", new { layer = Layers.Page }),
                _connection.ExecuteScalar<int>("SELECT count(*) FROM sources WHERE layer = @layer", new { layer = Layers.Raw }));
    }

    /// <summary>Brings one layer (<see cref="Layers"/>) up to date and drops its sources that are gone from disk.</summary>
    public void SyncLayer(string layer)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pages = Path.Combine(_memoryPath, "pages");
        if (layer == Layers.Page && Directory.Exists(pages))
            foreach (var file in Directory.EnumerateFiles(pages, "*.md"))
                if (SyncPage(Path.GetFileNameWithoutExtension(file)) is { } id)
                    seen.Add(id);
        if (layer == Layers.Raw && Directory.Exists(_rawPath))
            foreach (var file in Directory.EnumerateFiles(_rawPath, "*.jsonl", SearchOption.AllDirectories))
                if (SyncTranscript(Path.GetRelativePath(_rawPath, file)) is { } id)
                    seen.Add(id);

        lock (_gate)
        {
            // A source written while this scan ran is not in seen but is on disk: keep it.
            foreach (var id in _connection.Query<string>("SELECT id FROM sources WHERE layer = @layer", new { layer }).Where(id => !seen.Contains(id)).ToList())
                if (!File.Exists(PathOf(id, layer)))
                    Remove(id, null);
        }
    }

    /// <summary>Indexes pages/&lt;slug&gt;.md again if it changed, or drops it when it is gone. Returns the id when indexed.</summary>
    public string? SyncPage(string slug)
    {
        if (!Markdown.IsSlug(slug))
            return null;
        return Sync(slug, Layers.Page, text =>
        {
            var page = PageText.Parse(text);
            return (new SourceFields(page.Title ?? slug, page.Type, string.Join(',', page.Tags), page.Deprecated ? 1 : 0, page.Verified?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)),
                Chunker.Page(text),
                page.Links.Select(target => new PageLink(slug, target, LinkKinds.Wikilink))
                    .Concat(page.Supersedes.Select(target => new PageLink(slug, target, LinkKinds.Supersedes)))
                    .ToList());
        });
    }

    /// <summary>Indexes a transcript by its path under raw/ again if it changed, or drops it when it is gone.</summary>
    public string? SyncTranscript(string relativePath)
    {
        var relative = relativePath.Replace('\\', '/');
        if (!relative.EndsWith(".jsonl", StringComparison.Ordinal) || relative.Count(c => c == '/') != 3)
            return null;
        var id = relative[..^".jsonl".Length];
        return Sync(id, Layers.Raw, text =>
        {
            var lines = text.Split('\n');
            var meta = lines.Length > 0 ? TranscriptFiles.TryReadMeta(lines[0]) : null;
            var title = meta?.Title ?? "";
            var project = TranscriptFiles.ProjectName(meta?.Cwd);
            var embedPrefix = RawEmbedPrefix(title, project);
            return (new SourceFields(title, null, "", 0, null, embedPrefix), Chunker.Transcript(lines), []);
        });
    }

    private static string? RawEmbedPrefix(string title, string? project)
    {
        if (title.Length > 0 && project is { Length: > 0 } && !title.Contains(project, StringComparison.OrdinalIgnoreCase))
            return $"{title} ({project})";
        return title.Length > 0 ? title : project;
    }

    private string PathOf(string id, string layer) =>
        layer == Layers.Page ? Path.Combine(_memoryPath, "pages", id + ".md") : Path.Combine(_rawPath, id + ".jsonl");

    private sealed record SourceFields(string Title, string? Type, string Tags, int Deprecated, string? Verified, string? EmbedPrefix = null);

    private string? Sync(string id, string layer, Func<string, (SourceFields Source, List<Chunk> Chunks, List<PageLink> Links)> read)
    {
        var path = PathOf(id, layer);
        lock (_gate)
        {
            if (!File.Exists(path))
            {
                Remove(id, null);
                return null;
            }

            var bytes = TextFile.ReadSharedBytes(path);
            var hash = ContentHash.Of(bytes);
            if (_connection.ExecuteScalar<string?>("SELECT hash FROM sources WHERE id = @id", new { id }) == hash)
                return id;
            if (TextFile.Decode(bytes) is not { } decoded)
            {
                Remove(id, null);
                return null;
            }

            var (source, chunks, links) = read(decoded.Text);
            using var transaction = _connection.BeginTransaction();
            Remove(id, transaction);
            _connection.Execute(
                "INSERT INTO sources (id, layer, hash, title, type, tags, deprecated, verified) VALUES (@id, @layer, @hash, @Title, @Type, @Tags, @Deprecated, @Verified)",
                new { id, layer, hash, source.Title, source.Type, source.Tags, source.Deprecated, source.Verified },
                transaction);
            for (var i = 0; i < chunks.Count; i++)
            {
                var chunk = chunks[i];
                var prefix = layer == Layers.Page ? source.Title : source.EmbedPrefix;
                var embed = prefix is { Length: > 0 } ? prefix + "\n" + chunk.Text : chunk.Text;
                var chunkId = _connection.ExecuteScalar<long>(
                    "INSERT INTO chunks (source, ordinal, text, embed, embed_hash, line_from, line_to) VALUES (@id, @i, @text, @embed, @embedHash, @from, @to) RETURNING id",
                    new { id, i, text = chunk.Text, embed, embedHash = ContentHash.Of(embed), from = chunk.LineFrom, to = chunk.LineTo },
                    transaction);
                _connection.Execute("INSERT INTO chunks_fts (rowid, content) VALUES (@chunkId, @content)",
                    new { chunkId, content = IndexText.ForIndex(embed) }, transaction);
            }

            foreach (var link in links.Distinct())
                _connection.Execute("INSERT OR IGNORE INTO links (source, target, kind) VALUES (@From, @To, @Kind)", link, transaction);
            transaction.Commit();
            return id;
        }
    }

    private void Remove(string id, SqliteTransaction? transaction)
    {
        _connection.Execute("DELETE FROM chunks_fts WHERE rowid IN (SELECT id FROM chunks WHERE source = @id)", new { id }, transaction);
        _connection.Execute("DELETE FROM chunks WHERE source = @id", new { id }, transaction);
        _connection.Execute("DELETE FROM links WHERE source = @id", new { id }, transaction);
        _connection.Execute("DELETE FROM sources WHERE id = @id", new { id }, transaction);
    }

    /// <summary>Texts still waiting for a vector, by the hash they are stored under.</summary>
    internal IReadOnlyList<(string Hash, string Text)> PendingEmbeds(int limit)
    {
        lock (_gate)
            return _connection.Query<(string, string)>(
                "SELECT embed_hash, min(embed) FROM chunks WHERE embed_hash NOT IN (SELECT hash FROM vectors) GROUP BY embed_hash LIMIT @limit",
                new { limit }).ToList();
    }

    private void StoreVectors(IReadOnlyList<(string Hash, float[] Vector)> vectors)
    {
        lock (_gate)
        {
            // Vectors of another length come from a reconfigured model and cannot be compared with the stored ones.
            var dimensions = vectors[0].Vector.Length.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (Meta("embedding_dimensions") != dimensions)
            {
                _connection.Execute("DELETE FROM vectors");
                SetMeta("embedding_dimensions", dimensions);
            }

            using var transaction = _connection.BeginTransaction();
            foreach (var (hash, vector) in vectors)
                _connection.Execute("INSERT OR REPLACE INTO vectors (hash, vector) VALUES (@hash, @blob)",
                    new { hash, blob = MemoryMarshal.AsBytes(vector.AsSpan()).ToArray() }, transaction);
            transaction.Commit();
        }
    }

    /// <summary>
    /// Embeds every chunk still without a vector, a batch at a time. Stops at the first batch the model does not answer,
    /// so search keeps working with the vectors already there.
    /// </summary>
    public async Task FillVectorsAsync(Func<IReadOnlyList<string>, CancellationToken, Task<float[][]?>> embed, CancellationToken cancellationToken, int batch = 32)
    {
        while (PendingEmbeds(batch) is { Count: > 0 } pending)
        {
            if (await embed(pending.Select(item => item.Text).ToList(), cancellationToken) is not { } vectors || vectors.Length != pending.Count
                || vectors.Any(vector => vector.Length == 0 || vector.Length != vectors[0].Length))
                return;
            StoreVectors(pending.Select((item, i) => (item.Hash, vectors[i])).ToList());
        }
    }

    /// <summary>
    /// Full-text and vector search over one layer, fused by reciprocal rank (k = 60): each side gives its top
    /// <paramref name="candidates"/>. With no query vector (the embedding model is down), full-text order alone.
    /// </summary>
    public IReadOnlyList<ChunkHit> Search(string layer, string query, float[]? vector, SearchFilter filter, int candidates = 30)
    {
        lock (_gate)
        {
            var fused = new Dictionary<long, double>();
            if (IndexText.ForQuery(query) is { } match)
            {
                var rank = 0;
                foreach (var id in _connection.Query<long>(
                    $"SELECT c.id FROM chunks_fts f JOIN chunks c ON c.id = f.rowid JOIN sources s ON s.id = c.source WHERE chunks_fts MATCH @match AND {Where} ORDER BY bm25(chunks_fts), c.source, c.ordinal LIMIT @candidates",
                    Parameters(layer, filter, new { match, candidates })))
                    fused[id] = fused.GetValueOrDefault(id) + 1.0 / (RrfK + ++rank);
            }

            if (vector is not null)
            {
                var rank = 0;
                foreach (var id in Nearest(layer, filter, vector, candidates))
                    fused[id] = fused.GetValueOrDefault(id) + 1.0 / (RrfK + ++rank);
            }

            if (fused.Count == 0)
                return [];
            var rows = _connection.Query<(long Id, string Source, long Ordinal, string Text, long? LineFrom, long? LineTo)>(
                "SELECT id, source, ordinal, text, line_from, line_to FROM chunks WHERE id IN @ids",
                new { ids = fused.Keys.ToArray() });
            // Ties break by source and position, not by row id, so a rebuilt index answers in the same order.
            return rows
                .Select(row => new ChunkHit(row.Source, (int)row.Ordinal, row.Text, (int?)row.LineFrom, (int?)row.LineTo, fused[row.Id]))
                .OrderByDescending(hit => hit.Rrf)
                .ThenBy(hit => hit.Source, StringComparer.Ordinal)
                .ThenBy(hit => hit.Ordinal)
                .ToList();
        }
    }

    private const string Where =
        "s.layer = @layer AND (@tag IS NULL OR instr(',' || s.tags || ',', ',' || @tag || ',') > 0) AND (@type IS NULL OR s.type = @type) "
        + "AND (@activeOnly = 0 OR s.deprecated = 0) AND (@except IS NULL OR s.id <> @except) AND (@only IS NULL OR s.id = @only)";

    private static DynamicParameters Parameters(string layer, SearchFilter filter, object extra)
    {
        var parameters = new DynamicParameters(extra);
        parameters.Add("layer", layer);
        parameters.Add("tag", filter.Tag);
        parameters.Add("type", filter.Type);
        parameters.Add("activeOnly", filter.ActiveOnly ? 1 : 0);
        parameters.Add("except", filter.Except);
        parameters.Add("only", filter.Only);
        return parameters;
    }

    private IEnumerable<long> Nearest(string layer, SearchFilter filter, float[] query, int count)
    {
        var scored = new List<(long Id, string Source, long Ordinal, double Similarity)>();
        foreach (var (id, source, ordinal, blob) in _connection.Query<(long, string, long, byte[])>(
            $"SELECT c.id, c.source, c.ordinal, v.vector FROM chunks c JOIN sources s ON s.id = c.source JOIN vectors v ON v.hash = c.embed_hash WHERE {Where}",
            Parameters(layer, filter, new { })))
            if (blob.Length == query.Length * sizeof(float))
                scored.Add((id, source, ordinal, Cosine(MemoryMarshal.Cast<byte, float>(blob), query)));
        return scored.OrderByDescending(item => item.Similarity).ThenBy(item => item.Source, StringComparer.Ordinal).ThenBy(item => item.Ordinal)
            .Take(count).Select(item => item.Id);
    }

    /// <summary>Cosine similarity of two vectors of the same length; 0 when either is all zeros.</summary>
    internal static double Cosine(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var length = a.Length;
        var width = Vector<float>.Count;
        var dot = Vector<float>.Zero;
        var normA = Vector<float>.Zero;
        var normB = Vector<float>.Zero;
        var i = 0;
        for (; i <= length - width; i += width)
        {
            var va = new Vector<float>(a.Slice(i, width));
            var vb = new Vector<float>(b.Slice(i, width));
            dot += va * vb;
            normA += va * va;
            normB += vb * vb;
        }

        double d = Vector.Sum(dot), na = Vector.Sum(normA), nb = Vector.Sum(normB);
        for (; i < length; i++)
        {
            d += a[i] * b[i];
            na += a[i] * a[i];
            nb += b[i] * b[i];
        }

        var denominator = Math.Sqrt(na) * Math.Sqrt(nb);
        return denominator > 0 ? d / denominator : 0;
    }

    /// <summary>The length of the stored vectors, or null before any is stored.</summary>
    public int? Dimensions
    {
        get
        {
            lock (_gate)
                return Meta("embedding_dimensions") is { } value ? int.Parse(value, System.Globalization.CultureInfo.InvariantCulture) : null;
        }
    }

    public string? Title(string source)
    {
        lock (_gate)
            return _connection.ExecuteScalar<string?>("SELECT title FROM sources WHERE id = @source", new { source });
    }

    /// <summary>Native titles stored for the given raw transcript ids; transcripts without a title are left out.</summary>
    public Dictionary<string, string> RawTitles(IReadOnlyCollection<string> ids)
    {
        if (ids.Count == 0)
            return [];
        lock (_gate)
            return _connection.Query<(string Id, string Title)>(
                    "SELECT id, title FROM sources WHERE layer = @layer AND id IN @ids AND title <> '' AND title <> id",
                    new { layer = Layers.Raw, ids = ids.ToArray() })
                .ToDictionary(row => row.Id, row => row.Title, StringComparer.Ordinal);
    }

    /// <summary>The indexed pages among <paramref name="slugs"/>, in no particular order.</summary>
    public IReadOnlyList<PageSummary> Pages(IReadOnlyCollection<string> slugs)
    {
        lock (_gate)
            return _connection.Query<(string Id, string Title, string? Type, string Tags, string? Verified, long Deprecated)>(
                    "SELECT id, title, type, tags, verified, deprecated FROM sources WHERE layer = @layer AND id IN @slugs",
                    new { layer = Layers.Page, slugs = slugs.ToArray() })
                .Select(row => new PageSummary(
                    row.Id, row.Title, row.Type, row.Tags.Split(',', StringSplitOptions.RemoveEmptyEntries),
                    row.Verified is { } day ? DateOnly.ParseExact(day, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : null,
                    row.Deprecated != 0))
                .ToList();
    }

    /// <summary>The first chunk of a source, for a page brought in by a link rather than by the query.</summary>
    public ChunkHit? FirstChunk(string source)
    {
        lock (_gate)
            return _connection.Query<(string Source, long Ordinal, string Text, long? LineFrom, long? LineTo)>(
                    "SELECT source, ordinal, text, line_from, line_to FROM chunks WHERE source = @source ORDER BY ordinal LIMIT 1", new { source })
                .Select(row => new ChunkHit(row.Source, (int)row.Ordinal, row.Text, (int?)row.LineFrom, (int?)row.LineTo, 0))
                .FirstOrDefault();
    }

    /// <summary>Links between pages: outgoing ones of the given pages, or incoming ones when <paramref name="incoming"/> is set.</summary>
    public IReadOnlyList<PageLink> Links(IReadOnlyCollection<string> pages, bool incoming = false)
    {
        lock (_gate)
            return _connection.Query<PageLink>(
                $"SELECT source AS \"From\", target AS \"To\", kind AS Kind FROM links WHERE {(incoming ? "target" : "source")} IN @pages ORDER BY rowid",
                new { pages = pages.ToArray() }).ToList();
    }

    private string? Meta(string key) => _connection.ExecuteScalar<string?>("SELECT value FROM meta WHERE key = @key", new { key });

    private void SetMeta(string key, string value) =>
        _connection.Execute("INSERT INTO meta (key, value) VALUES (@key, @value) ON CONFLICT (key) DO UPDATE SET value = excluded.value", new { key, value });

    private static bool IsCorrupt(SqliteException exception) => exception.SqliteErrorCode is 11 or 26;

    private void ResetDatabaseLocked()
    {
        _connection.Dispose();
        _connection = CreateFresh();
        if (_embeddingModel is not null)
            SetMeta("embedding_model", _embeddingModel);
    }

    private SqliteConnection OpenCurrent()
    {
        SqliteConnection? existing = null;
        try
        {
            existing = Connect();
            var hasMeta = existing.ExecuteScalar<long>("SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = 'meta'") > 0;
            if (hasMeta
                && existing.ExecuteScalar<string?>("SELECT value FROM meta WHERE key = 'schema'") == SchemaVersion
                && existing.ExecuteScalar<string?>("PRAGMA quick_check") == "ok")
            {
                // Earlier builds stored raw transcript ids in sources.title; clear them in place without dropping vectors.
                existing.Execute("UPDATE sources SET title = '' WHERE layer = @layer AND title = id", new { layer = Layers.Raw });
                return existing;
            }
        }
        catch (SqliteException)
        {
            // Corrupt or not a database: rebuilt below.
        }

        existing?.Dispose();
        return CreateFresh();
    }

    private SqliteConnection CreateFresh()
    {
        foreach (var suffix in (string[])["", "-wal", "-shm", "-journal"])
            File.Delete(_databasePath + suffix);
        var fresh = Connect();
        fresh.Execute($"""
            CREATE TABLE meta (key TEXT PRIMARY KEY, value TEXT NOT NULL);
            CREATE TABLE sources (id TEXT PRIMARY KEY, layer TEXT NOT NULL, hash TEXT NOT NULL, title TEXT NOT NULL, type TEXT, tags TEXT NOT NULL, deprecated INTEGER NOT NULL, verified TEXT);
            CREATE TABLE chunks (id INTEGER PRIMARY KEY, source TEXT NOT NULL, ordinal INTEGER NOT NULL, text TEXT NOT NULL, embed TEXT NOT NULL, embed_hash TEXT NOT NULL, line_from INTEGER, line_to INTEGER);
            CREATE INDEX chunks_source ON chunks (source);
            CREATE INDEX chunks_embed ON chunks (embed_hash);
            CREATE VIRTUAL TABLE chunks_fts USING fts5 (content, tokenize = 'unicode61');
            CREATE TABLE vectors (hash TEXT PRIMARY KEY, vector BLOB NOT NULL);
            CREATE TABLE links (source TEXT NOT NULL, target TEXT NOT NULL, kind TEXT NOT NULL, PRIMARY KEY (source, target, kind));
            CREATE INDEX links_target ON links (target, kind);
            INSERT INTO meta (key, value) VALUES ('schema', '{SchemaVersion}');
            """);
        return fresh;
    }

    private SqliteConnection Connect()
    {
        // No pooling: a pooled handle would keep the file open after Dispose and block deleting it.
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _databasePath, Pooling = false }.ToString());
        try
        {
            connection.Open();
            connection.Execute("PRAGMA journal_mode = WAL; PRAGMA busy_timeout = 30000;");
            return connection;
        }
        catch
        {
            // An open handle would keep a corrupt file from being deleted and rebuilt.
            connection.Dispose();
            throw;
        }
    }
}
