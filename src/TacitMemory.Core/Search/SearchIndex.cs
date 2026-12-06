using System.Numerics;
using System.Runtime.InteropServices;
using Dapper;
using Microsoft.Data.Sqlite;
using TacitMemory.Core.Configuration;
using TacitMemory.Core.Documents;
using TacitMemory.Core.Index;
using TacitMemory.Core.Injection;

namespace TacitMemory.Core.Search;

internal static class Layers
{
    public const string Page = "page";
    public const string Raw = "raw";
}

/// <summary>
/// Narrows a search. <see cref="Tags"/> and <see cref="Type"/> apply to pages; <see cref="ActiveOnly"/> leaves deprecated
/// pages out; <see cref="Except"/> leaves one source out, such as the page being written.
/// </summary>
internal sealed record SearchFilter(string? Tag = null, string? Type = null, bool ActiveOnly = false, string? Except = null);

/// <summary>
/// A chunk found by a search. <see cref="Source"/> is a page slug or a transcript id
/// (&lt;machine&gt;/&lt;client&gt;/&lt;YYYY-MM&gt;/&lt;session&gt;).
/// </summary>
internal sealed record ChunkHit(long Id, string Layer, string Source, string Text, int? LineFrom, int? LineTo, double Rrf);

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
    private const string SchemaVersion = "v2-1";
    private const int RrfK = 60;

    private readonly string _memoryPath;
    private readonly string _rawPath;
    private readonly string _databasePath;
    private readonly Lock _gate = new();
    private SqliteConnection _connection;

    public SearchIndex(string databasePath, string memoryPath, string rawPath, string embeddingModel)
    {
        _databasePath = databasePath;
        _memoryPath = memoryPath;
        _rawPath = rawPath;
        Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
        _connection = OpenCurrent();
        // Vectors of another model are not comparable to the query's.
        if (Meta("embedding_model") != embeddingModel)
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

    /// <summary>Brings every page and transcript up to date and drops what is gone from disk.</summary>
    public void SyncAll()
    {
        var pages = Path.Combine(_memoryPath, "pages");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (Directory.Exists(pages))
            foreach (var file in Directory.EnumerateFiles(pages, "*.md"))
                if (SyncPage(Path.GetFileNameWithoutExtension(file)) is { } id)
                    seen.Add(id);
        if (Directory.Exists(_rawPath))
            foreach (var file in Directory.EnumerateFiles(_rawPath, "*.jsonl", SearchOption.AllDirectories))
                if (SyncTranscript(Path.GetRelativePath(_rawPath, file)) is { } id)
                    seen.Add(id);

        lock (_gate)
        {
            foreach (var gone in _connection.Query<string>("SELECT id FROM sources").Where(id => !seen.Contains(id)).ToList())
                Remove(gone, null);
        }
    }

    /// <summary>Indexes pages/&lt;slug&gt;.md again if it changed, or drops it when it is gone. Returns the id when indexed.</summary>
    public string? SyncPage(string slug)
    {
        if (!Markdown.IsSlug(slug))
            return null;
        var path = Path.Combine(_memoryPath, "pages", slug + ".md");
        return Sync(slug, Layers.Page, path, text =>
        {
            var page = PageText.Parse(text);
            return (new SourceRow(slug, Layers.Page, "", page.Title ?? slug, page.Type, string.Join(',', page.Tags), page.Deprecated ? 1 : 0),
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
        return Sync(id, Layers.Raw, Path.Combine(_rawPath, relative), text =>
            (new SourceRow(id, Layers.Raw, "", id, null, "", 0), Chunker.Transcript(text.Split('\n')), []));
    }

    private sealed record SourceRow(string Id, string Layer, string Hash, string Title, string? Type, string Tags, int Deprecated);

    private string? Sync(string id, string layer, string path, Func<string, (SourceRow Source, List<Chunk> Chunks, List<PageLink> Links)> read)
    {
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
                "INSERT INTO sources (id, layer, hash, title, type, tags, deprecated) VALUES (@Id, @Layer, @Hash, @Title, @Type, @Tags, @Deprecated)",
                source with { Hash = hash },
                transaction);
            for (var i = 0; i < chunks.Count; i++)
            {
                var chunk = chunks[i];
                var embed = layer == Layers.Page ? source.Title + "\n" + chunk.Text : chunk.Text;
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
    public IReadOnlyList<(string Hash, string Text)> PendingEmbeds(int limit)
    {
        lock (_gate)
            return _connection.Query<(string, string)>(
                "SELECT embed_hash, min(embed) FROM chunks WHERE embed_hash NOT IN (SELECT hash FROM vectors) GROUP BY embed_hash LIMIT @limit",
                new { limit }).ToList();
    }

    public void StoreVectors(IReadOnlyList<(string Hash, float[] Vector)> vectors)
    {
        lock (_gate)
        {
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
            if (await embed(pending.Select(item => item.Text).ToList(), cancellationToken) is not { } vectors || vectors.Length != pending.Count)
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
                    $"SELECT c.id FROM chunks_fts f JOIN chunks c ON c.id = f.rowid JOIN sources s ON s.id = c.source WHERE chunks_fts MATCH @match AND {Where} ORDER BY bm25(chunks_fts) LIMIT @candidates",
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
            var rows = _connection.Query<(long Id, string Layer, string Source, string Text, long? LineFrom, long? LineTo)>(
                "SELECT c.id, s.layer, c.source, c.text, c.line_from, c.line_to FROM chunks c JOIN sources s ON s.id = c.source WHERE c.id IN @ids",
                new { ids = fused.Keys.ToArray() });
            return rows
                .Select(row => new ChunkHit(row.Id, row.Layer, row.Source, row.Text, (int?)row.LineFrom, (int?)row.LineTo, fused[row.Id]))
                .OrderByDescending(hit => hit.Rrf)
                .ThenBy(hit => hit.Id)
                .ToList();
        }
    }

    private const string Where =
        "s.layer = @layer AND (@tag IS NULL OR (',' || s.tags || ',') LIKE ('%,' || @tag || ',%')) AND (@type IS NULL OR s.type = @type) "
        + "AND (@activeOnly = 0 OR s.deprecated = 0) AND (@except IS NULL OR s.id <> @except)";

    private static DynamicParameters Parameters(string layer, SearchFilter filter, object extra)
    {
        var parameters = new DynamicParameters(extra);
        parameters.Add("layer", layer);
        parameters.Add("tag", filter.Tag);
        parameters.Add("type", filter.Type);
        parameters.Add("activeOnly", filter.ActiveOnly ? 1 : 0);
        parameters.Add("except", filter.Except);
        return parameters;
    }

    private IEnumerable<long> Nearest(string layer, SearchFilter filter, float[] query, int count)
    {
        var scored = new List<(long Id, double Similarity)>();
        foreach (var (id, blob) in _connection.Query<(long, byte[])>(
            $"SELECT c.id, v.vector FROM chunks c JOIN sources s ON s.id = c.source JOIN vectors v ON v.hash = c.embed_hash WHERE {Where}",
            Parameters(layer, filter, new { })))
            scored.Add((id, Cosine(MemoryMarshal.Cast<byte, float>(blob), query)));
        return scored.OrderByDescending(item => item.Similarity).ThenBy(item => item.Id).Take(count).Select(item => item.Id);
    }

    private static double Cosine(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var length = Math.Min(a.Length, b.Length);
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

    private SqliteConnection OpenCurrent()
    {
        SqliteConnection? existing = null;
        try
        {
            existing = Connect();
            var hasMeta = existing.ExecuteScalar<long>("SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = 'meta'") > 0;
            if (hasMeta && existing.ExecuteScalar<string?>("SELECT value FROM meta WHERE key = 'schema'") == SchemaVersion)
                return existing;
        }
        catch (SqliteException)
        {
            // Not a database: rebuilt below.
        }

        existing?.Dispose();
        foreach (var suffix in (string[])["", "-wal", "-shm", "-journal"])
            File.Delete(_databasePath + suffix);
        var fresh = Connect();
        fresh.Execute($"""
            CREATE TABLE meta (key TEXT PRIMARY KEY, value TEXT NOT NULL);
            CREATE TABLE sources (id TEXT PRIMARY KEY, layer TEXT NOT NULL, hash TEXT NOT NULL, title TEXT NOT NULL, type TEXT, tags TEXT NOT NULL, deprecated INTEGER NOT NULL);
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
        connection.Open();
        connection.Execute("PRAGMA journal_mode = WAL; PRAGMA busy_timeout = 30000;");
        return connection;
    }
}
