using System.Buffers;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;
using SQLitePCL;
using TacitMemory.Core.Injection;
using TacitMemory.Core.Pages;
using TacitMemory.Core.Persona;
using TacitMemory.Core.Recent;

namespace TacitMemory.Core.Index;

internal sealed record IndexHit(long Id, string Source, string Kind, string? Section, string Text, string Workstream, string? Date, string? Code, string Passage);

internal sealed record JudgmentHit(string Kind, PersonaSection? Section, string Text, PersonaScope Scope);

internal sealed record IndexFilter(string? Workstream, DateOnly? From, DateOnly? To, bool? Activities = null);

internal sealed record ScoredHit(IndexHit Hit, double? Score);

public enum FullTextMethod
{
    Phrase,

    None,
}

internal sealed record FullTextSearch(FullTextMethod Method, IReadOnlyList<ScoredHit> Hits);

internal sealed record PendingUnit(long Id, string Passage);

internal sealed record IndexCounts(int Files, int Units, int Vectors);

internal sealed record PageUsageRow(string Page, long Count, string? Last);

internal static class PageLinkKinds
{
    public const string Related = "related";
    public const string Supersedes = "supersedes";
}

internal sealed record PageGraphInfo(string Page, string? PageType, bool HasOverturned, IReadOnlyList<string> SupersededBy)
{
    public bool Overturned => HasOverturned || SupersededBy.Count > 0;
}

internal enum PageLinkDirection
{
    SupersededBy,
    Supersedes,
    Related,
}

internal sealed record PageNeighbor(string Page, PageLinkDirection Direction, string? PageType, bool Overturned);

internal static class SourceKinds
{
    public const string Page = "page";

    public const string ActivityRecord = "activity";

    public const string Persona = "persona";

    public const string Candidates = "candidates";
}

internal static class UnitKinds
{
    public const string Section = "section";

    public const string Clue = "clue";

    public const string Activity = "activity";

    public const string Summary = "summary";

    public const string PersonaEntry = "persona";

    public const string Candidate = "candidate";

    public const string RejectedCandidate = "rejected";
}

internal sealed class MemoryIndex : IDisposable
{
    // Bump on schema changes; mismatches trigger automatic delete-and-rebuild.
    private const string SchemaVersion = "13";

    // Persona units serve judgments only: no search returns them.
    private const string Filters = $"""
        (@workstream IS NULL OR u.workstream = @workstream)
        AND (@from IS NULL OR (u.last IS NOT NULL AND u.last >= @from))
        AND (@to IS NULL OR (u.first IS NOT NULL AND u.first <= @to))
        AND (@activities IS NULL OR (u.kind IN ('{UnitKinds.Activity}', '{UnitKinds.Summary}')) = @activities)
        AND u.kind NOT IN ('{UnitKinds.PersonaEntry}', '{UnitKinds.Candidate}', '{UnitKinds.RejectedCandidate}')
        """;

    private static readonly string[] JudgmentKinds = [UnitKinds.PersonaEntry, UnitKinds.Candidate, UnitKinds.RejectedCandidate];

    private const string HitColumns = "u.id AS Id, u.source_id AS Source, u.kind AS Kind, u.section AS Section, u.raw AS Text, u.workstream AS Workstream, u.first AS Date, u.code AS Code, u.passage AS Passage";

    private readonly string _memoryPath;
    private readonly string _databasePath;
    private readonly string? _embeddingModel;
    private readonly Lock _gate = new();

    private volatile bool _possiblyStale;

    private bool _possiblyPendingVectors = true;
    private readonly HashSet<string> _skipped = new(StringComparer.Ordinal);
    private readonly Func<DateOnly> _today;
    private readonly Func<IReadOnlyDictionary<string, DateOnly>> _commitDays;
    private IReadOnlyDictionary<string, DateOnly>? _commitDayCache;

    private bool _fullBuild;
    private SqliteConnection _connection;

    public MemoryIndex(
        string memoryPath, string? embeddingModel,
        Func<DateOnly> today, Func<IReadOnlyDictionary<string, DateOnly>> commitDays)
    {
        _memoryPath = memoryPath;
        _databasePath = MemoryLayout.Full(memoryPath, MemoryLayout.IndexDatabase);
        _embeddingModel = embeddingModel;
        _today = today;
        _commitDays = commitDays;
        Directory.CreateDirectory(Path.GetDirectoryName(_databasePath)!);
        _connection = OpenCurrent();
        if (embeddingModel is not null && Meta("embedding_model") != embeddingModel)
        {
            DropVectors();
            SetMeta("embedding_model", embeddingModel);
        }
    }

    public IReadOnlyList<string> SkippedFiles
    {
        get
        {
            lock (_gate)
                return _skipped.Order(StringComparer.Ordinal).ToList();
        }
    }

    public int? Dimension
    {
        get
        {
            lock (_gate)
                return int.TryParse(Meta("dimension"), CultureInfo.InvariantCulture, out var dimension) ? dimension : null;
        }
    }

    public void SyncAll()
    {
        lock (_gate)
        {
            var pages = PageFiles().ToDictionary(file => file.Id.RelativePath);
            var months = RecentFile.MonthFiles(_memoryPath).ToDictionary(file => file.RelativePath, file => file.FullPath);
            var known = _connection.Query<(string Path, string Hash)>("SELECT path, hash FROM sources").ToDictionary(row => row.Path, row => row.Hash);
            var nextSkipped = new HashSet<string>(_skipped, StringComparer.Ordinal);
            using (var batch = new LazyBatchTransaction(_connection))
            {
                foreach (var path in known.Keys.Where(path => !pages.ContainsKey(path) && !months.ContainsKey(path) && !IsJudgmentFile(path)))
                    RemoveRows(path, batch.Ensure());
                foreach (var (path, file) in pages)
                    Sync(file.Id, file.FullPath, known.GetValueOrDefault(path), nextSkipped, batch);
                foreach (var (path, fullPath) in months)
                    SyncActivity(path, fullPath, known.GetValueOrDefault(path), nextSkipped, batch);
                SyncJudgment(MemoryLayout.Persona, SourceKinds.Persona, known.GetValueOrDefault(MemoryLayout.Persona), PersonaUnits, nextSkipped, batch);
                SyncJudgment(MemoryLayout.Candidates, SourceKinds.Candidates, known.GetValueOrDefault(MemoryLayout.Candidates), CandidateUnits, nextSkipped, batch);
                batch.Commit();
            }

            nextSkipped.RemoveWhere(path => !pages.ContainsKey(path) && !months.ContainsKey(path) && !IsJudgmentFile(path));
            _skipped.Clear();
            _skipped.UnionWith(nextSkipped);
            _fullBuild = false;
            _commitDayCache = null;
            // Cleared only once every file is in step: a sync that meets a held file leaves the mark for the next search.
            _possiblyStale = false;
        }
    }

    public void MarkPossiblyStale() => _possiblyStale = true;

    public void SyncAllIfStale()
    {
        if (!_possiblyStale)
            return;
        try
        {
            SyncAll();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The give-up was reported already; the search reads what the index holds, and the next one tries again.
        }
    }

    public void SyncJudgments()
    {
        lock (_gate)
        {
            SyncJudgment(MemoryLayout.Persona, SourceKinds.Persona, KnownHash(MemoryLayout.Persona), PersonaUnits);
            SyncJudgment(MemoryLayout.Candidates, SourceKinds.Candidates, KnownHash(MemoryLayout.Candidates), CandidateUnits);
        }
    }

    public void SyncActivities()
    {
        lock (_gate)
        {
            var months = RecentFile.MonthFiles(_memoryPath).ToDictionary(file => file.RelativePath, file => file.FullPath);
            var known = _connection.Query<(string Path, string Hash)>("SELECT path, hash FROM sources WHERE kind = @kind", new { kind = SourceKinds.ActivityRecord })
                .ToDictionary(row => row.Path, row => row.Hash);
            foreach (var path in known.Keys.Where(path => !months.ContainsKey(path)))
                Remove(path);
            foreach (var (path, fullPath) in months)
                SyncActivity(path, fullPath, known.GetValueOrDefault(path));
            _skipped.RemoveWhere(path => MemoryLayout.IsIn(path, MemoryLayout.Recent) && !months.ContainsKey(path));
        }
    }

    public void SyncPage(PageId id)
    {
        lock (_gate)
        {
            var fullPath = MemoryLayout.Full(_memoryPath, id.RelativePath);
            var known = _connection.QuerySingleOrDefault<string>("SELECT hash FROM sources WHERE path = @path", new { path = id.RelativePath });
            if (File.Exists(fullPath))
                Sync(id, fullPath, known);
            else
            {
                Remove(id.RelativePath);
                _skipped.Remove(id.RelativePath);
            }
        }
    }

    public IReadOnlyList<string> SupersededBy(string page)
    {
        lock (_gate)
            return _connection.Query<string>(
                "SELECT l.from_page FROM page_links l JOIN sources s ON s.id = l.from_page "
                + "WHERE l.to_page = @page AND l.kind = @kind AND s.kind = @sourceKind ORDER BY l.from_page",
                new { page, kind = PageLinkKinds.Supersedes, sourceKind = SourceKinds.Page }).ToList();
    }

    public HashSet<string> SupersededPages()
    {
        lock (_gate)
            return _connection.Query<string>(
                "SELECT DISTINCT l.to_page FROM page_links l JOIN sources s ON s.id = l.from_page "
                + "WHERE l.kind = @kind AND s.kind = @sourceKind",
                new { kind = PageLinkKinds.Supersedes, sourceKind = SourceKinds.Page })
                .ToHashSet(StringComparer.Ordinal);
    }

    public IReadOnlyDictionary<string, PageGraphInfo> PageInfos(IReadOnlyCollection<string> pages)
    {
        if (pages.Count == 0)
            return new Dictionary<string, PageGraphInfo>(StringComparer.Ordinal);
        lock (_gate)
        {
            var list = pages.Distinct(StringComparer.Ordinal).ToList();
            var rows = QueryInChunks<(string Id, string? PageType, long HasOverturned)>(
                list,
                chunk => _connection.Query<(string Id, string? PageType, long HasOverturned)>(
                    "SELECT id AS Id, page_type AS PageType, has_overturned AS HasOverturned FROM sources WHERE kind = @sourceKind AND id IN @ids",
                    new { sourceKind = SourceKinds.Page, ids = chunk }));
            var incoming = QueryInChunks<(string ToPage, string FromPage)>(
                list,
                chunk => _connection.Query<(string ToPage, string FromPage)>(
                    "SELECT l.to_page AS ToPage, l.from_page AS FromPage FROM page_links l JOIN sources s ON s.id = l.from_page "
                    + "WHERE l.kind = @kind AND s.kind = @sourceKind AND l.to_page IN @ids ORDER BY l.from_page",
                    new { kind = PageLinkKinds.Supersedes, sourceKind = SourceKinds.Page, ids = chunk }))
                .GroupBy(row => row.ToPage, StringComparer.Ordinal)
                .ToDictionary(
                    group => group.Key,
                    group => (IReadOnlyList<string>)group.Select(row => row.FromPage).Order(StringComparer.Ordinal).ToList(),
                    StringComparer.Ordinal);

            var result = new Dictionary<string, PageGraphInfo>(rows.Count, StringComparer.Ordinal);
            foreach (var row in rows)
                result[row.Id] = new PageGraphInfo(row.Id, row.PageType, row.HasOverturned != 0, incoming.GetValueOrDefault(row.Id) ?? []);
            return result;
        }
    }

    public IReadOnlyDictionary<string, IReadOnlyList<string>> ActiveReplacementsOf(IReadOnlyCollection<string> pages)
    {
        if (pages.Count == 0)
            return new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        lock (_gate)
        {
            var hasOverturned = _connection.Query<string>(
                "SELECT id FROM sources WHERE kind = @sourceKind AND has_overturned <> 0",
                new { sourceKind = SourceKinds.Page }).ToHashSet(StringComparer.Ordinal);
            var edges = _connection.Query<(string FromPage, string ToPage)>(
                "SELECT l.from_page AS FromPage, l.to_page AS ToPage FROM page_links l "
                + "JOIN sources sf ON sf.id = l.from_page AND sf.kind = @sourceKind "
                + "JOIN sources st ON st.id = l.to_page AND st.kind = @sourceKind "
                + "WHERE l.kind = @kind ORDER BY l.from_page",
                new { sourceKind = SourceKinds.Page, kind = PageLinkKinds.Supersedes }).ToList();
            if (edges.Count == 0)
                return new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

            var incoming = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var (from, to) in edges)
            {
                if (!incoming.TryGetValue(to, out var list))
                    incoming[to] = list = [];
                list.Add(from);
            }

            var result = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
            foreach (var page in pages.Distinct(StringComparer.Ordinal))
            {
                if (!incoming.ContainsKey(page))
                    continue;
                var visited = new HashSet<string>(StringComparer.Ordinal) { page };
                var queue = new Queue<string>();
                queue.Enqueue(page);
                var active = new List<string>();
                while (queue.Count > 0)
                {
                    var current = queue.Dequeue();
                    if (!incoming.TryGetValue(current, out var replacers))
                        continue;
                    foreach (var next in replacers)
                    {
                        if (!visited.Add(next))
                            continue;
                        var nextIsOverturned = hasOverturned.Contains(next) || incoming.ContainsKey(next);
                        if (!nextIsOverturned)
                            active.Add(next);
                        else
                            queue.Enqueue(next);
                    }
                }

                if (active.Count > 0)
                {
                    active.Sort(StringComparer.Ordinal);
                    result[page] = active;
                }
            }

            return result;
        }
    }

    public IReadOnlyList<string> RelatedNeighborsOf(IReadOnlyCollection<string> seedPages)
    {
        if (seedPages.Count == 0)
            return [];
        lock (_gate)
        {
            var seeds = seedPages.Distinct(StringComparer.Ordinal).ToList();
            var seedSet = seeds.ToHashSet(StringComparer.Ordinal);
            var edges = QueryInChunks<(string FromPage, string ToPage)>(
                seeds,
                chunk => _connection.Query<(string FromPage, string ToPage)>(
                    "SELECT l.from_page AS FromPage, l.to_page AS ToPage FROM page_links l "
                    + "JOIN sources sf ON sf.id = l.from_page AND sf.kind = @sourceKind "
                    + "JOIN sources st ON st.id = l.to_page AND st.kind = @sourceKind "
                    + "WHERE l.kind = @kind AND (l.from_page IN @seeds OR l.to_page IN @seeds)",
                    new { sourceKind = SourceKinds.Page, kind = PageLinkKinds.Related, seeds = chunk }));
            if (edges.Count == 0)
                return [];

            var adjacent = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            void Add(string a, string b)
            {
                if (!adjacent.TryGetValue(a, out var list))
                    adjacent[a] = list = [];
                list.Add(b);
            }

            foreach (var (from, to) in edges)
            {
                Add(from, to);
                Add(to, from);
            }

            var ordered = new List<string>();
            var seen = new HashSet<string>(seedSet, StringComparer.Ordinal);
            foreach (var seed in seeds)
            {
                if (!adjacent.TryGetValue(seed, out var neighbors))
                    continue;
                neighbors.Sort(StringComparer.Ordinal);
                foreach (var neighbor in neighbors)
                {
                    if (seen.Add(neighbor))
                        ordered.Add(neighbor);
                }
            }

            return ordered;
        }
    }

    public IReadOnlyDictionary<string, IReadOnlyList<PageNeighbor>> DirectLinksOf(IReadOnlyCollection<string> pages)
    {
        if (pages.Count == 0)
            return new Dictionary<string, IReadOnlyList<PageNeighbor>>(StringComparer.Ordinal);
        lock (_gate)
        {
            var list = pages.Distinct(StringComparer.Ordinal).ToList();
            var edges = QueryInChunks<(string FromPage, string ToPage, string Kind)>(
                list,
                chunk => _connection.Query<(string FromPage, string ToPage, string Kind)>(
                    "SELECT l.from_page AS FromPage, l.to_page AS ToPage, l.kind AS Kind FROM page_links l "
                    + "JOIN sources sf ON sf.id = l.from_page AND sf.kind = @sourceKind "
                    + "JOIN sources st ON st.id = l.to_page AND st.kind = @sourceKind "
                    + "WHERE l.from_page IN @ids OR l.to_page IN @ids",
                    new { sourceKind = SourceKinds.Page, ids = chunk }));
            if (edges.Count == 0)
                return new Dictionary<string, IReadOnlyList<PageNeighbor>>(StringComparer.Ordinal);

            var pageSet = list.ToHashSet(StringComparer.Ordinal);
            var perPage = new Dictionary<string, (List<string> SupersededBy, List<string> Supersedes, List<string> Related)>(StringComparer.Ordinal);
            (List<string> SupersededBy, List<string> Supersedes, List<string> Related) Bucket(string page)
            {
                if (!perPage.TryGetValue(page, out var bucket))
                    perPage[page] = bucket = ([], [], []);
                return bucket;
            }

            var neighborIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (from, to, kind) in edges)
            {
                if (kind == PageLinkKinds.Supersedes)
                {
                    if (pageSet.Contains(to))
                    {
                        Bucket(to).SupersededBy.Add(from);
                        neighborIds.Add(from);
                    }

                    if (pageSet.Contains(from))
                    {
                        Bucket(from).Supersedes.Add(to);
                        neighborIds.Add(to);
                    }
                }
                else if (kind == PageLinkKinds.Related)
                {
                    if (pageSet.Contains(from))
                    {
                        Bucket(from).Related.Add(to);
                        neighborIds.Add(to);
                    }

                    if (pageSet.Contains(to))
                    {
                        Bucket(to).Related.Add(from);
                        neighborIds.Add(from);
                    }
                }
            }

            var meta = PageInfos(neighborIds);
            var result = new Dictionary<string, IReadOnlyList<PageNeighbor>>(perPage.Count, StringComparer.Ordinal);
            foreach (var (page, bucket) in perPage)
            {
                bucket.SupersededBy.Sort(StringComparer.Ordinal);
                bucket.Supersedes.Sort(StringComparer.Ordinal);
                bucket.Related.Sort(StringComparer.Ordinal);

                var neighbors = new List<PageNeighbor>();
                var seen = new HashSet<string>(StringComparer.Ordinal) { page };
                void Append(List<string> targets, PageLinkDirection direction)
                {
                    foreach (var target in targets)
                    {
                        if (!seen.Add(target))
                            continue;
                        var info = meta.GetValueOrDefault(target);
                        neighbors.Add(new PageNeighbor(target, direction, info?.PageType, info?.Overturned ?? false));
                    }
                }

                Append(bucket.SupersededBy, PageLinkDirection.SupersededBy);
                Append(bucket.Supersedes, PageLinkDirection.Supersedes);
                Append(bucket.Related, PageLinkDirection.Related);
                if (neighbors.Count > 0)
                    result[page] = neighbors;
            }

            return result;
        }
    }

    public IReadOnlyList<IndexHit> UnitsForPages(IReadOnlyCollection<string> pages, IndexFilter filter)
    {
        if (pages.Count == 0)
            return [];
        lock (_gate)
        {
            var distinct = pages.Distinct(StringComparer.Ordinal).ToList();
            var rows = QueryInChunks<ScoredRow>(
                distinct,
                chunk => _connection.Query<ScoredRow>($"""
                    SELECT {HitColumns}, 0.0 AS Score
                    FROM units u
                    WHERE u.source_id IN @pages AND {Filters}
                    ORDER BY u.source_id, u.ordinal
                    """, Parameters(filter, 0, new { pages = chunk })));
            return rows.Select(row => row.ToHit().Hit).ToList();
        }
    }

    // Chunk IN-clauses to stay below SQLite's parameter limit even when a query binds the chunk twice.
    private static List<TRow> QueryInChunks<TRow>(List<string> keys, Func<IReadOnlyList<string>, IEnumerable<TRow>> query)
    {
        const int chunkSize = 400;
        if (keys.Count <= chunkSize)
            return query(keys).ToList();

        var results = new List<TRow>();
        for (var offset = 0; offset < keys.Count; offset += chunkSize)
        {
            var count = Math.Min(chunkSize, keys.Count - offset);
            results.AddRange(query(keys.GetRange(offset, count)));
        }

        return results;
    }

    public bool HasOtherPagesInWorkstream(PageId except)
    {
        lock (_gate)
            return _connection.ExecuteScalar<long>(
                "SELECT count(*) FROM sources s WHERE s.kind = @kind AND s.id <> @id AND EXISTS (SELECT 1 FROM units u WHERE u.source_id = s.id AND u.workstream = @workstream)",
                new { kind = SourceKinds.Page, workstream = except.Workstream, id = except.ToString() }) > 0;
    }

    public FullTextSearch Search(string query, IndexFilter filter, int limit)
    {
        if (IndexText.ForQuery(query) is not { } match)
            return new FullTextSearch(FullTextMethod.None, []);
        lock (_gate)
        {
            var rows = _connection.Query<ScoredRow>($"""
                SELECT {HitColumns}, bm25(units_fts) AS Score
                FROM units_fts JOIN units u ON u.id = units_fts.rowid
                WHERE units_fts MATCH @match AND {Filters}
                ORDER BY bm25(units_fts) LIMIT @limit
                """, Parameters(filter, limit, new { match }));
            return new FullTextSearch(FullTextMethod.Phrase, rows.Select(row => row.ToHit()).ToList());
        }
    }

    public IReadOnlyList<ScoredHit> SearchVector(float[] vector, IndexFilter filter, int limit)
    {
        if (limit <= 0)
            return [];
        lock (_gate)
        {
            if (Meta("dimension") != vector.Length.ToString(CultureInfo.InvariantCulture))
                return [];
            var sql = $"""
                SELECT v.id, v.embedding
                FROM units_vectors v JOIN units u ON u.id = v.id
                WHERE {Filters}
                ORDER BY u.id
                """;
            var top = NearestIds(sql, stmt => BindFilterParameters(stmt, filter), vector, limit);
            if (top.Length == 0)
                return [];

            var ids = new long[top.Length];
            for (var i = 0; i < top.Length; i++)
                ids[i] = top[i].Id;
            var byId = HydrateById<ScoredRow>($"SELECT {HitColumns} FROM units u WHERE u.id IN @ids", ids, row => row.Id);
            var hits = new List<ScoredHit>(top.Length);
            foreach (var (id, distance) in top)
            {
                if (byId.TryGetValue(id, out var row))
                    hits.Add(row.ToHit() with { Score = distance });
            }

            return hits;
        }
    }

    public IReadOnlyList<JudgmentHit> SearchJudgments(
        float[] vector,
        IReadOnlyCollection<string> sourceKinds,
        int limit,
        IReadOnlyCollection<string>? unitKinds = null,
        IReadOnlyCollection<PersonaScope>? scopes = null)
    {
        var effectiveUnitKinds = unitKinds ?? JudgmentKinds;
        if (limit <= 0 || sourceKinds.Count == 0 || effectiveUnitKinds.Count == 0 || scopes?.Count == 0)
            return [];
        lock (_gate)
        {
            if (Meta("dimension") != vector.Length.ToString(CultureInfo.InvariantCulture))
                return [];
            var scopeValues = scopes?.Select(scope => scope.ToString()).ToList();
            var sourceClause = InPlaceholders("sk", sourceKinds.Count);
            var unitClause = InPlaceholders("uk", effectiveUnitKinds.Count);
            var scopeClause = scopeValues is null ? "" : $"AND u.scope IN ({InPlaceholders("sc", scopeValues.Count)})";
            var sql = $"""
                SELECT v.id, v.embedding
                FROM units_vectors v JOIN units u ON u.id = v.id JOIN sources s ON s.id = u.source_id
                WHERE s.kind IN ({sourceClause}) AND u.kind IN ({unitClause}) {scopeClause}
                ORDER BY u.id
                """;
            var top = NearestIds(
                sql,
                stmt =>
                {
                    BindInValues(stmt, "sk", sourceKinds);
                    BindInValues(stmt, "uk", effectiveUnitKinds);
                    if (scopeValues is not null)
                        BindInValues(stmt, "sc", scopeValues);
                },
                vector,
                limit);
            if (top.Length == 0)
                return [];

            var ids = new long[top.Length];
            for (var i = 0; i < top.Length; i++)
                ids[i] = top[i].Id;
            var byId = HydrateById<JudgmentRow>(
                "SELECT u.id AS Id, u.kind AS Kind, u.section AS Section, u.raw AS Text, u.scope AS Scope FROM units u WHERE u.id IN @ids",
                ids,
                row => row.Id);
            var hits = new List<JudgmentHit>(top.Length);
            foreach (var (id, _) in top)
            {
                if (byId.TryGetValue(id, out var row))
                    hits.Add(new JudgmentHit(row.Kind, PersonaSectionNamed(row.Section), row.Text, PersonaScope.Stored(row.Scope ?? "global")));
            }

            return hits;
        }
    }

    private sealed record JudgmentRow(long Id, string Kind, string? Section, string Text, string? Scope);

    private (long Id, double Distance)[] NearestIds(string sql, Action<sqlite3_stmt> bind, float[] query, int limit)
    {
        var db = _connection.Handle ?? throw new InvalidOperationException("Index database connection is not open.");
        var rc = raw.sqlite3_prepare_v2(db, sql, out var stmt);
        SqliteException.ThrowExceptionForRC(rc, db);
        using (stmt)
        {
            bind(stmt);

            double queryNormSq = 0;
            for (var i = 0; i < query.Length; i++)
                queryNormSq += (double)query[i] * query[i];

            if (queryNormSq == 0 || !double.IsFinite(queryNormSq))
            {
                var equidistant = new List<(long Id, double Distance)>(Math.Min(limit, 64));
                while (equidistant.Count < limit)
                {
                    rc = raw.sqlite3_step(stmt);
                    if (rc == raw.SQLITE_ROW)
                        equidistant.Add((raw.sqlite3_column_int64(stmt, 0), 1.0));
                    else if (rc == raw.SQLITE_DONE)
                        break;
                    else
                        SqliteException.ThrowExceptionForRC(rc, db);
                }

                return equidistant.ToArray();
            }

            var invQueryNorm = 1.0 / Math.Sqrt(queryNormSq);
            var queryUnitBuffer = ArrayPool<float>.Shared.Rent(query.Length);
            try
            {
                var queryUnit = queryUnitBuffer.AsSpan(0, query.Length);
                for (var i = 0; i < query.Length; i++)
                    queryUnit[i] = (float)(query[i] * invQueryNorm);

                var heap = new PriorityQueue<(long Id, double Distance), (double Distance, long Id)>(
                    Math.Min(limit, 1024),
                    WorstFirstComparer.Instance);
                while (true)
                {
                    rc = raw.sqlite3_step(stmt);
                    if (rc == raw.SQLITE_DONE)
                        break;
                    if (rc != raw.SQLITE_ROW)
                        SqliteException.ThrowExceptionForRC(rc, db);

                    var id = raw.sqlite3_column_int64(stmt, 0);
                    var blob = raw.sqlite3_column_blob(stmt, 1);
                    var stored = MemoryMarshal.Cast<byte, float>(blob[..(blob.Length & ~3)]);
                    var distance = CosineDistanceWithUnitQuery(stored, queryUnit);
                    if (heap.Count < limit)
                    {
                        heap.Enqueue((id, distance), (distance, id));
                    }
                    else
                    {
                        var worst = heap.Peek();
                        if (distance < worst.Distance || (distance == worst.Distance && id < worst.Id))
                            heap.EnqueueDequeue((id, distance), (distance, id));
                    }
                }

                var top = new (long Id, double Distance)[heap.Count];
                for (var i = top.Length - 1; i >= 0; i--)
                    top[i] = heap.Dequeue();
                return top;
            }
            finally
            {
                ArrayPool<float>.Shared.Return(queryUnitBuffer);
            }
        }
    }

    // Max-distance-first comparator so a min-heap keeps the worst retained hit at the root.
    private sealed class WorstFirstComparer : IComparer<(double Distance, long Id)>
    {
        public static readonly WorstFirstComparer Instance = new();

        public int Compare((double Distance, long Id) x, (double Distance, long Id) y)
        {
            var byDistance = y.Distance.CompareTo(x.Distance);
            return byDistance != 0 ? byDistance : y.Id.CompareTo(x.Id);
        }
    }

    private static double CosineDistanceWithUnitQuery(ReadOnlySpan<float> stored, ReadOnlySpan<float> queryUnit)
    {
        var length = Math.Min(stored.Length, queryUnit.Length);
        var i = 0;
        double dot = 0, storedNormSq = 0;
        if (Vector.IsHardwareAccelerated && length >= Vector<float>.Count)
        {
            var width = Vector<float>.Count;
            var vDot = Vector<float>.Zero;
            var vNorm = Vector<float>.Zero;
            var simdLimit = length - width;
            for (; i <= simdLimit; i += width)
            {
                var s = new Vector<float>(stored.Slice(i, width));
                var q = new Vector<float>(queryUnit.Slice(i, width));
                vDot += s * q;
                vNorm += s * s;
            }

            dot = Vector.Sum(vDot);
            storedNormSq = Vector.Sum(vNorm);
        }

        for (; i < length; i++)
        {
            var s = (double)stored[i];
            dot += s * queryUnit[i];
            storedNormSq += s * s;
        }

        // Also fall back to double precision on float32 squaring underflow so tiny non-zero vectors keep exact distance.
        if (!double.IsFinite(storedNormSq) || !double.IsFinite(dot) || (storedNormSq < 1e-30 && (storedNormSq > 0 || dot != 0)))
            return CosineDistanceScalarDouble(stored[..length], queryUnit[..length]);
        return storedNormSq == 0 ? 1 : 1 - dot / Math.Sqrt(storedNormSq);
    }

    private static double CosineDistanceScalarDouble(ReadOnlySpan<float> stored, ReadOnlySpan<float> queryUnit)
    {
        double dot = 0, storedNormSq = 0;
        for (var i = 0; i < stored.Length; i++)
        {
            var s = (double)stored[i];
            dot += s * queryUnit[i];
            storedNormSq += s * s;
        }

        return storedNormSq == 0 || !double.IsFinite(storedNormSq) || !double.IsFinite(dot)
            ? 1
            : 1 - dot / Math.Sqrt(storedNormSq);
    }

    // Chunk ID lookups to stay below SQLite's parameter limit.
    private Dictionary<long, TRow> HydrateById<TRow>(string sql, long[] ids, Func<TRow, long> idOf)
    {
        const int chunkSize = 500;
        var byId = new Dictionary<long, TRow>(ids.Length);
        for (var offset = 0; offset < ids.Length; offset += chunkSize)
        {
            var count = Math.Min(chunkSize, ids.Length - offset);
            var chunk = offset == 0 && count == ids.Length ? ids : ids.AsSpan(offset, count).ToArray();
            foreach (var row in _connection.Query<TRow>(sql, new { ids = chunk }))
                byId[idOf(row)] = row;
        }

        return byId;
    }

    private void BindFilterParameters(sqlite3_stmt stmt, IndexFilter filter)
    {
        BindTextOrNull(stmt, "@workstream", filter.Workstream);
        BindTextOrNull(stmt, "@from", filter.From?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        BindTextOrNull(stmt, "@to", filter.To?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        BindBoolOrNull(stmt, "@activities", filter.Activities);
    }

    private void BindTextOrNull(sqlite3_stmt stmt, string name, string? value)
    {
        var index = raw.sqlite3_bind_parameter_index(stmt, name);
        if (index == 0)
            throw new InvalidOperationException($"SQL parameter '{name}' was not found in prepared statement.");
        var rc = value is null ? raw.sqlite3_bind_null(stmt, index) : raw.sqlite3_bind_text(stmt, index, value);
        SqliteException.ThrowExceptionForRC(rc, _connection.Handle);
    }

    private void BindBoolOrNull(sqlite3_stmt stmt, string name, bool? value)
    {
        var index = raw.sqlite3_bind_parameter_index(stmt, name);
        if (index == 0)
            throw new InvalidOperationException($"SQL parameter '{name}' was not found in prepared statement.");
        var rc = value is { } flag ? raw.sqlite3_bind_int(stmt, index, flag ? 1 : 0) : raw.sqlite3_bind_null(stmt, index);
        SqliteException.ThrowExceptionForRC(rc, _connection.Handle);
    }

    private static string InPlaceholders(string prefix, int count) =>
        string.Join(", ", Enumerable.Range(0, count).Select(i => $"@{prefix}{i}"));

    private void BindInValues(sqlite3_stmt stmt, string prefix, IEnumerable<string> values)
    {
        var index = 0;
        foreach (var value in values)
            BindTextOrNull(stmt, $"@{prefix}{index++}", value);
    }

    private static PersonaSection? PersonaSectionNamed(string? name) => Enum.TryParse<PersonaSection>(name, out var section) ? section : null;

    public bool HasJudgments(IReadOnlyCollection<string> sourceKinds)
    {
        lock (_gate)
            return _connection.ExecuteScalar<long>(
                "SELECT EXISTS (SELECT 1 FROM units u JOIN sources s ON s.id = u.source_id WHERE s.kind IN @sourceKinds)",
                new { sourceKinds = sourceKinds.ToList() }) > 0;
    }

    public IReadOnlyDictionary<string, double>? CachedJudgment(string cacheKey)
    {
        lock (_gate)
        {
            var stored = _connection.QuerySingleOrDefault<string>("SELECT probabilities FROM judgment_cache WHERE cache_key = @cacheKey", new { cacheKey });
            return stored is null ? null : JsonSerializer.Deserialize(stored, CoreJson.Default.DictionaryStringDouble);
        }
    }

    public void StoreJudgment(string cacheKey, IReadOnlyDictionary<string, double> probabilities, DateTimeOffset writtenAt)
    {
        lock (_gate)
            _connection.Execute(
                "INSERT INTO judgment_cache (cache_key, probabilities, written) VALUES (@cacheKey, @probabilities, @written) "
                + "ON CONFLICT (cache_key) DO UPDATE SET probabilities = excluded.probabilities, written = excluded.written",
                new { cacheKey, probabilities = JsonSerializer.Serialize(probabilities.ToDictionary(), CoreJson.Default.DictionaryStringDouble), written = writtenAt.ToString("O", CultureInfo.InvariantCulture) });
    }

    public bool HasPendingVectors()
    {
        lock (_gate)
        {
            if (!_possiblyPendingVectors)
                return false;
            var hasPending = _connection.ExecuteScalar<long>(
                "SELECT EXISTS (SELECT 1 FROM units u WHERE NOT EXISTS (SELECT 1 FROM units_vectors v WHERE v.id = u.id))") > 0;
            if (!hasPending)
                _possiblyPendingVectors = false;
            return hasPending;
        }
    }

    public IReadOnlyList<PendingUnit> PendingUnits(int limit)
    {
        lock (_gate)
        {
            var pending = _connection.Query<PendingUnit>(
                "SELECT u.id AS Id, u.passage AS Passage FROM units u WHERE NOT EXISTS (SELECT 1 FROM units_vectors v WHERE v.id = u.id) ORDER BY u.id LIMIT @limit",
                new { limit }).ToList();
            if (pending.Count == 0 && limit > 0)
                _possiblyPendingVectors = false;
            return pending;
        }
    }

    public void StoreVectors(IReadOnlyList<(PendingUnit Unit, float[] Vector)> vectors)
    {
        if (vectors.Count == 0)
            return;
        lock (_gate)
        {
            var dimension = vectors[0].Vector.Length;
            if (Meta("dimension") != dimension.ToString(CultureInfo.InvariantCulture))
            {
                DropVectors();
                SetMeta("dimension", dimension.ToString(CultureInfo.InvariantCulture));
            }

            using var transaction = _connection.BeginTransaction();
            foreach (var (unit, vector) in vectors)
            {
                var current = _connection.QuerySingleOrDefault<string>("SELECT passage FROM units WHERE id = @Id", unit, transaction);
                if (current != unit.Passage)
                    continue;
                _connection.Execute(
                    "INSERT INTO units_vectors (id, embedding) VALUES (@id, @vector) ON CONFLICT (id) DO UPDATE SET embedding = excluded.embedding",
                    new { id = unit.Id, vector = Blob(vector) }, transaction);
            }

            transaction.Commit();
        }
    }

    public void ResetVectors()
    {
        lock (_gate)
            DropVectors();
    }

    public void Rebuild()
    {
        lock (_gate)
        {
            _connection.Dispose();
            _skipped.Clear();
            _connection = Create();
            if (_embeddingModel is not null)
                SetMeta("embedding_model", _embeddingModel);
        }
    }

    public IReadOnlyDictionary<string, DateOnly> SectionChanges(PageId id)
    {
        lock (_gate)
        {
            var dates = new Dictionary<string, DateOnly>(StringComparer.Ordinal);
            foreach (var row in _connection.Query<(string Section, string Changed)>(
                "SELECT section AS Section, changed AS Changed FROM units WHERE source_id = @source AND kind = @kind AND changed IS NOT NULL",
                new { source = id.ToString(), kind = UnitKinds.Section }))
                dates[row.Section] = DateOnly.ParseExact(row.Changed, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            return dates;
        }
    }

    public IReadOnlyDictionary<string, long> SectionReturns(PageId id)
    {
        lock (_gate)
            return _connection.Query<(string Section, long Returns)>(
                "SELECT section AS Section, returns AS Returns FROM units WHERE source_id = @source AND kind = @kind",
                new { source = id.ToString(), kind = UnitKinds.Section })
                .GroupBy(row => row.Section, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Sum(row => row.Returns), StringComparer.Ordinal);
    }

    public void RecordReturns(IReadOnlyCollection<long> unitIds)
    {
        if (unitIds.Count == 0)
            return;
        lock (_gate)
            _connection.Execute(
                "UPDATE units SET returns = returns + 1, returned = MAX(COALESCE(returned, ''), @day) WHERE id IN @ids",
                new { day = DateText(_today()), ids = unitIds.ToList() });
    }

    public void RecordPageRead(PageId id)
    {
        lock (_gate)
            _connection.Execute(
                "UPDATE units SET returns = returns + 1, returned = MAX(COALESCE(returned, ''), @day) WHERE source_id = @source AND kind = @kind",
                new { day = DateText(_today()), source = id.ToString(), kind = UnitKinds.Section });
    }

    public void RecordPagesListed(IReadOnlyCollection<PageId> pages)
    {
        if (pages.Count == 0)
            return;
        lock (_gate)
            _connection.Execute(
                "UPDATE units SET returns = returns + 1, returned = MAX(COALESCE(returned, ''), @day) WHERE source_id IN @sources AND kind = @kind",
                new { day = DateText(_today()), sources = pages.Select(page => page.ToString()).ToList(), kind = UnitKinds.Clue });
    }

    public IReadOnlyList<PageUsageRow> PageUsages()
    {
        lock (_gate)
            return _connection.Query<(string Page, long Count, string? Last)>(
                "SELECT s.id AS Page, SUM(u.returns) AS Count, MAX(u.returned) AS Last FROM sources s JOIN units u ON u.source_id = s.id "
                + "WHERE s.kind = @kind GROUP BY s.id ORDER BY s.id",
                new { kind = SourceKinds.Page })
                .Select(row => new PageUsageRow(row.Page, row.Count, row.Last)).ToList();
    }

    public IReadOnlyDictionary<string, long> ActivityUsages()
    {
        lock (_gate)
            return _connection.Query<(string Code, long Count)>(
                "SELECT code AS Code, SUM(returns) AS Count FROM units WHERE kind = @kind AND code IS NOT NULL GROUP BY code",
                new { kind = UnitKinds.Activity })
                .ToDictionary(row => row.Code, row => row.Count, StringComparer.Ordinal);
    }

    public IndexCounts Counts()
    {
        lock (_gate)
        {
            return new IndexCounts(
                (int)_connection.ExecuteScalar<long>("SELECT count(*) FROM sources"),
                (int)_connection.ExecuteScalar<long>("SELECT count(*) FROM units"),
                (int)_connection.ExecuteScalar<long>("SELECT count(*) FROM units_vectors"));
        }
    }

    public void Dispose()
    {
        lock (_gate)
            _connection.Dispose();
    }

    private static object Parameters(IndexFilter filter, int limit, object extra)
    {
        var parameters = new DynamicParameters(extra);
        parameters.Add("workstream", filter.Workstream);
        parameters.Add("from", filter.From?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        parameters.Add("to", filter.To?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        parameters.Add("activities", filter.Activities);
        parameters.Add("limit", limit);
        return parameters;
    }

    private static byte[] Blob(float[] vector) => MemoryMarshal.AsBytes(vector.AsSpan()).ToArray();

    private void Sync(PageId id, string fullPath, string? knownHash, HashSet<string>? skipped = null, LazyBatchTransaction? batch = null)
    {
        var bytes = TextFile.ReadSharedBytes(fullPath);
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (hash == knownHash)
            return;

        var skippedSet = skipped ?? _skipped;
        if (TextFile.Decode(bytes) is not { } read)
        {
            if (knownHash is not null)
            {
                if (batch is not null)
                    RemoveRows(id.RelativePath, batch.Ensure());
                else
                    Remove(id.RelativePath);
            }

            skippedSet.Add(id.RelativePath);
            return;
        }

        skippedSet.Remove(id.RelativePath);
        var document = PageDocument.Parse(read.Text, read.HasBom, id.Slug);
        var source = id.ToString();
        var previous = SectionStates(source, batch?.Current);
        var carried = UsageStates(source, batch?.Current);
        // A section a full build meets first is dated by its file's last commit; any other new or changed section is today's.
        var firstSeen = _today();
        if (_fullBuild && knownHash is null)
        {
            _commitDayCache ??= _commitDays();
            firstSeen = _commitDayCache.GetValueOrDefault(id.RelativePath, firstSeen);
        }

        var own = batch is null ? _connection.BeginTransaction() : null;
        try
        {
            var transaction = own ?? batch!.Ensure();
            RemoveRows(id.RelativePath, transaction);
            var header = document.Header;
            var pageType = PageDocument.IsPageType(header.Type) ? header.Type : null;
            var hasOverturned = document.HasOverturnedSection ? 1 : 0;
            _connection.Execute(
                "INSERT INTO sources (id, kind, path, hash, page_type, has_overturned) VALUES (@id, @kind, @path, @hash, @pageType, @hasOverturned)",
                new { id = source, kind = SourceKinds.Page, path = id.RelativePath, hash, pageType, hasOverturned },
                transaction);
            AddPageLinks(source, id, header.Related, PageLinkKinds.Related, transaction);
            AddPageLinks(source, id, header.Supersedes, PageLinkKinds.Supersedes, transaction);
            var scope = new UnitScope(id.Workstream, DateText(header.First), DateText(header.Last));
            AddUnit(source, UnitKinds.Clue, null, 0, string.Join('\n', [header.Title, .. header.Aliases]), scope, transaction, carried: carried);
            for (var i = 0; i < document.Sections.Count; i++)
            {
                var section = document.Sections[i];
                var raw = section.Name + "\n" + section.Body;
                // Trailing whitespace is not content, so a newline at the end of a file does not make its last section changed.
                var contentHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(raw.TrimEnd())));
                var unchanged = previous.TryGetValue(section.Name, out var before) && before.Hash == contentHash && before.Changed is not null;
                var changed = unchanged ? before!.Changed! : DateText(firstSeen)!;
                AddUnit(source, UnitKinds.Section, section.Name, i + 1, raw, scope, transaction, hash: contentHash, changed: changed, carried: carried,
                    passage: header.Title + "\n" + raw);
            }

            own?.Commit();
        }
        finally
        {
            own?.Dispose();
        }
    }

    private Dictionary<string, (string Hash, string? Changed)> SectionStates(string source, SqliteTransaction? transaction = null)
    {
        var states = new Dictionary<string, (string Hash, string? Changed)>(StringComparer.Ordinal);
        foreach (var row in _connection.Query<(string Section, string Hash, string? Changed)>(
            "SELECT section AS Section, hash AS Hash, changed AS Changed FROM units WHERE source_id = @source AND kind = @kind",
            new { source, kind = UnitKinds.Section },
            transaction))
            states[row.Section] = (row.Hash, row.Changed);
        return states;
    }

    private Dictionary<string, UsageState> UsageStates(string source, SqliteTransaction? transaction = null)
    {
        var states = new Dictionary<string, UsageState>(StringComparer.Ordinal);
        foreach (var row in _connection.Query<UsageRow>(
            "SELECT kind AS Kind, section AS Section, code AS Code, first AS First, last AS Last, returns AS Returns, returned AS Returned "
            + "FROM units WHERE source_id = @source AND (returns > 0 OR returned IS NOT NULL)",
            new { source },
            transaction))
            states[UsageKey(row.Kind, row.Section, row.Code, row.First, row.Last)] = new UsageState(row.Returns, row.Returned);
        return states;
    }

    private static string UsageKey(string kind, string? section, string? code, string? first, string? last) => kind switch
    {
        UnitKinds.Activity => $"{kind}|{code}",
        UnitKinds.Summary => $"{kind}|{section}|{first}|{last}",
        UnitKinds.Section => $"{kind}|{section}",
        _ => kind,
    };

    // Property-mapped because SQLite reports no column type for computed expressions on empty results.
    private sealed class ScoredRow
    {
        public long Id { get; init; }
        public string Source { get; init; } = "";
        public string Kind { get; init; } = "";
        public string? Section { get; init; }
        public string Text { get; init; } = "";
        public string Workstream { get; init; } = "";
        public string? Date { get; init; }
        public string? Code { get; init; }
        public string Passage { get; init; } = "";
        public double Score { get; init; }

        public ScoredHit ToHit() => new(new IndexHit(Id, Source, Kind, Section, Text, Workstream, Date, Code, Passage), Score);
    }

    private sealed class LazyBatchTransaction(SqliteConnection connection) : IDisposable
    {
        public SqliteTransaction? Current { get; private set; }

        public SqliteTransaction Ensure() => Current ??= connection.BeginTransaction();

        public void Commit() => Current?.Commit();

        public void Dispose() => Current?.Dispose();
    }

    private sealed record UsageState(long Returns, string? Returned);

    private sealed record UsageRow(string Kind, string? Section, string? Code, string? First, string? Last, long Returns, string? Returned);

    private void SyncActivity(string relativePath, string fullPath, string? knownHash, HashSet<string>? skipped = null, LazyBatchTransaction? batch = null)
    {
        var bytes = TextFile.ReadSharedBytes(fullPath);
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (hash == knownHash)
            return;

        var skippedSet = skipped ?? _skipped;
        if (TextFile.Decode(bytes) is not { } read)
        {
            if (knownHash is not null)
            {
                if (batch is not null)
                    RemoveRows(relativePath, batch.Ensure());
                else
                    Remove(relativePath);
            }

            skippedSet.Add(relativePath);
            return;
        }

        skippedSet.Remove(relativePath);
        var carried = UsageStates(relativePath, batch?.Current);
        var own = batch is null ? _connection.BeginTransaction() : null;
        try
        {
            var transaction = own ?? batch!.Ensure();
            RemoveRows(relativePath, transaction);
            _connection.Execute(
                "INSERT INTO sources (id, kind, path, hash) VALUES (@id, @kind, @path, @hash)",
                new { id = relativePath, kind = SourceKinds.ActivityRecord, path = relativePath, hash },
                transaction);
            foreach (var activity in RecentFile.Activities(read.Text))
            {
                // An activity has no section; the column holds the machine it was written on, so recall can show it.
                var day = DateText(activity.Day);
                AddUnit(relativePath, UnitKinds.Activity, activity.Machine, activity.Line, activity.Labeled, new UnitScope(activity.Workstream ?? "", day, day), transaction, activity.Code, carried: carried);
            }

            foreach (var summary in SummaryLines.All(read.Text))
            {
                var kind = summary.Kind == SummaryKind.Week ? "week" : "month";
                AddUnit(relativePath, UnitKinds.Summary, kind, summary.Line, summary.Text, new UnitScope("", DateText(summary.First), DateText(summary.Last)), transaction, carried: carried);
            }

            own?.Commit();
        }
        finally
        {
            own?.Dispose();
        }
    }

    private void SyncJudgment(
        string relativePath,
        string sourceKind,
        string? knownHash,
        Func<string, IReadOnlyList<JudgmentUnit>> unitsOf,
        HashSet<string>? skipped = null,
        LazyBatchTransaction? batch = null)
    {
        var skippedSet = skipped ?? _skipped;
        var fullPath = MemoryLayout.Full(_memoryPath, relativePath);
        if (!File.Exists(fullPath))
        {
            if (knownHash is not null)
            {
                if (batch is not null)
                    RemoveRows(relativePath, batch.Ensure());
                else
                    Remove(relativePath);
            }

            skippedSet.Remove(relativePath);
            return;
        }

        var bytes = TextFile.ReadSharedBytes(fullPath);
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (hash == knownHash)
            return;

        if (TextFile.Decode(bytes) is not { } read)
        {
            if (knownHash is not null)
            {
                if (batch is not null)
                    RemoveRows(relativePath, batch.Ensure());
                else
                    Remove(relativePath);
            }

            skippedSet.Add(relativePath);
            return;
        }

        skippedSet.Remove(relativePath);
        var units = unitsOf(read.Text);
        var own = batch is null ? _connection.BeginTransaction() : null;
        try
        {
            var transaction = own ?? batch!.Ensure();
            RemoveRows(relativePath, transaction);
            _connection.Execute(
                "INSERT INTO sources (id, kind, path, hash) VALUES (@id, @kind, @path, @hash)",
                new { id = relativePath, kind = sourceKind, path = relativePath, hash },
                transaction);
            var scope = new UnitScope("", null, null);
            for (var i = 0; i < units.Count; i++)
                AddUnit(relativePath, units[i].Kind, units[i].Section.ToString(), i + 1, units[i].Text, scope, transaction, judgmentScope: units[i].Scope.ToString());
            own?.Commit();
        }
        finally
        {
            own?.Dispose();
        }
    }

    private static IReadOnlyList<JudgmentUnit> PersonaUnits(string text) =>
        PersonaDocument.Parse(text).KnownEntries()
            .Where(entry => entry.Entry.IsListItem && entry.Entry.Text.Length > 0)
            .Select(entry => new JudgmentUnit(UnitKinds.PersonaEntry, entry.Kind, entry.Entry.JudgmentText, entry.Scope))
            .ToList();

    private static IReadOnlyList<JudgmentUnit> CandidateUnits(string text)
    {
        var document = CandidatesDocument.Parse(text);
        return
        [
            .. document.Candidates.Select(candidate => new JudgmentUnit(UnitKinds.Candidate, candidate.Section, candidate.Text, candidate.Scope)),
            .. document.RejectionList.Select(candidate => new JudgmentUnit(UnitKinds.RejectedCandidate, candidate.Section, candidate.Text, candidate.Scope)),
        ];
    }

    private static bool IsJudgmentFile(string path) => path is MemoryLayout.Persona or MemoryLayout.Candidates;

    private sealed record JudgmentUnit(string Kind, PersonaSection Section, string Text, PersonaScope Scope);

    private sealed record UnitScope(string Workstream, string? First, string? Last);

    private void AddUnit(
        string source, string kind, string? section, int ordinal, string raw, UnitScope scope, SqliteTransaction transaction,
        string? code = null, string? hash = null, string? changed = null, string? judgmentScope = null,
        Dictionary<string, UsageState>? carried = null, string? passage = null)
    {
        var usage = carried is not null && carried.Remove(UsageKey(kind, section, code, scope.First, scope.Last), out var state) ? state : null;
        var unit = _connection.ExecuteScalar<long>(
            "INSERT INTO units (source_id, kind, section, ordinal, workstream, first, last, raw, passage, code, hash, changed, scope, returns, returned) "
            + "VALUES (@source, @kind, @section, @ordinal, @workstream, @first, @last, @raw, @passage, @code, @hash, @changed, @judgmentScope, @returns, @returned) RETURNING id",
            new
            {
                source, kind, section, ordinal, workstream = scope.Workstream, first = scope.First, last = scope.Last, raw, passage = passage ?? raw,
                code, hash, changed, judgmentScope,
                returns = usage?.Returns ?? 0,
                returned = usage?.Returned,
            },
            transaction);
        _connection.Execute("INSERT INTO units_fts (rowid, text) VALUES (@unit, @text)", new { unit, text = IndexText.ForIndex(raw) }, transaction);
        _possiblyPendingVectors = true;
    }

    private static string? DateText(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private void Remove(string relativePath)
    {
        using var transaction = _connection.BeginTransaction();
        RemoveRows(relativePath, transaction);
        transaction.Commit();
    }

    private void AddPageLinks(string source, PageId self, IReadOnlyList<string> targets, string kind, SqliteTransaction transaction)
    {
        foreach (var entry in targets)
        {
            if (PageId.TryParse(entry, out var target, out _) && target != self)
            {
                _connection.Execute(
                    "INSERT OR IGNORE INTO page_links (from_page, to_page, kind) VALUES (@from, @to, @kind)",
                    new { from = source, to = target.ToString(), kind },
                    transaction);
            }
        }
    }

    private void RemoveRows(string relativePath, SqliteTransaction transaction)
    {
        var source = _connection.QuerySingleOrDefault<string>("SELECT id FROM sources WHERE path = @relativePath", new { relativePath }, transaction);
        if (source is null)
            return;
        _connection.Execute("DELETE FROM units_fts WHERE rowid IN (SELECT id FROM units WHERE source_id = @source)", new { source }, transaction);
        _connection.Execute("DELETE FROM units_vectors WHERE id IN (SELECT id FROM units WHERE source_id = @source)", new { source }, transaction);
        _connection.Execute("DELETE FROM units WHERE source_id = @source", new { source }, transaction);
        _connection.Execute("DELETE FROM page_links WHERE from_page = @source", new { source }, transaction);
        _connection.Execute("DELETE FROM sources WHERE id = @source", new { source }, transaction);
    }

    private string? KnownHash(string relativePath) =>
        _connection.QuerySingleOrDefault<string>("SELECT hash FROM sources WHERE path = @relativePath", new { relativePath });

    private void DropVectors()
    {
        _connection.Execute("DELETE FROM units_vectors; DELETE FROM meta WHERE key = 'dimension';");
        _possiblyPendingVectors = true;
    }

    private string? Meta(string key) => _connection.QuerySingleOrDefault<string?>("SELECT value FROM meta WHERE key = @key", new { key });

    private void SetMeta(string key, string value) =>
        _connection.Execute("INSERT INTO meta (key, value) VALUES (@key, @value) ON CONFLICT (key) DO UPDATE SET value = excluded.value", new { key, value });

    private IEnumerable<(PageId Id, string FullPath)> PageFiles()
    {
        var pages = MemoryLayout.Full(_memoryPath, MemoryLayout.Pages);
        if (!Directory.Exists(pages))
            yield break;
        foreach (var file in Directory.EnumerateFiles(pages, "*.md", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(_memoryPath, file).Replace('\\', '/');
            var parts = relative.Split('/');
            if (parts.Length == 3 && PageId.TryParse($"{parts[1]}/{Path.GetFileNameWithoutExtension(parts[2])}", out var id, out _)
                && id.RelativePath == relative)
                yield return (id, file);
        }
    }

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
        return Create();
    }

    private SqliteConnection Create()
    {
        _fullBuild = true;
        _possiblyPendingVectors = true;
        foreach (var suffix in (string[])["", "-wal", "-shm", "-journal"])
            File.Delete(_databasePath + suffix);
        var fresh = Connect();
        fresh.Execute($"""
            CREATE TABLE meta (key TEXT PRIMARY KEY, value TEXT NOT NULL);
            CREATE TABLE sources (id TEXT PRIMARY KEY, kind TEXT NOT NULL, path TEXT NOT NULL UNIQUE, hash TEXT NOT NULL, page_type TEXT, has_overturned INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE page_links (from_page TEXT NOT NULL, to_page TEXT NOT NULL, kind TEXT NOT NULL, PRIMARY KEY (from_page, to_page, kind));
            CREATE INDEX page_links_to ON page_links (to_page, kind);
            CREATE TABLE units (id INTEGER PRIMARY KEY, source_id TEXT NOT NULL, kind TEXT NOT NULL, section TEXT, ordinal INTEGER NOT NULL, workstream TEXT NOT NULL, first TEXT, last TEXT, raw TEXT NOT NULL, passage TEXT NOT NULL, code TEXT, hash TEXT, changed TEXT, returns INTEGER NOT NULL DEFAULT 0, returned TEXT, scope TEXT);
            CREATE INDEX units_source ON units (source_id);
            CREATE VIRTUAL TABLE units_fts USING fts5 (text, tokenize = 'unicode61');
            CREATE TABLE units_vectors (id INTEGER PRIMARY KEY, embedding BLOB NOT NULL);
            CREATE TABLE judgment_cache (cache_key TEXT PRIMARY KEY, probabilities TEXT NOT NULL, written TEXT NOT NULL);
            INSERT INTO meta (key, value) VALUES ('schema', '{SchemaVersion}');
            """);
        return fresh;
    }

    private SqliteConnection Connect()
    {
        // No pooling: a pooled handle would keep the file open after Dispose and block deleting it.
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _databasePath, Pooling = false }.ToString());
        connection.Open();
        try
        {
            connection.Execute("PRAGMA journal_mode = WAL; PRAGMA busy_timeout = 30000;");
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }
}
