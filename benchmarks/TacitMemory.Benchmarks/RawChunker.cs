using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using TacitMemory.Core.Index;

namespace TacitMemory.Benchmarks;

internal sealed record RawChunk(
    string SessionId,
    int ChunkIndex,
    string? Date,
    string Text,
    string EmbedText);

internal sealed record ChunkSearchHit(RawChunk Chunk, double Rrf, int? FullTextRank, int? VectorRank);

/// <summary>
/// Splits Layer 0 raw conversation logs and LongMemEval sessions into ~1200-char turn-window chunks without dropping
/// long turns, and runs FTS5 + SIMD vector RRF retrieval matching <see cref="IndexText"/> tokenization.
/// </summary>
internal static class RawChunker
{
    public const int TargetWindowChars = 1200;

    public static List<RawChunk> LoadRawDirectory(string rawRoot)
    {
        var chunks = new List<RawChunk>();
        if (!Directory.Exists(rawRoot))
            return chunks;

        foreach (var file in Directory.EnumerateFiles(rawRoot, "*.jsonl", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var rel = Path.GetRelativePath(rawRoot, file).Replace('\\', '/');
            var sessionId = rel.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase) ? rel[..^6] : rel;
            var lines = new List<string>();
            string? firstDate = null;

            foreach (var rawLine in File.ReadLines(file))
            {
                if (string.IsNullOrWhiteSpace(rawLine))
                    continue;
                using var doc = JsonDocument.Parse(rawLine);
                var root = doc.RootElement;
                if (firstDate is null && root.TryGetProperty("ts", out var tsEl) && tsEl.GetString() is { Length: >= 10 } ts)
                    firstDate = ts[..10];
                var role = root.TryGetProperty("role", out var roleEl) ? roleEl.GetString() ?? "unknown" : "unknown";
                if (role == "tool" && root.TryGetProperty("summary", out var sumEl) && sumEl.GetString() is { Length: > 0 } summary)
                    lines.Add($"[tool] {summary}");
                else if (root.TryGetProperty("text", out var textEl) && textEl.GetString() is { Length: > 0 } text)
                    lines.Add($"{role}: {text.Trim()}");
            }

            chunks.AddRange(ChunkLines(sessionId, firstDate, lines));
        }

        return chunks;
    }

    public static List<RawChunk> ChunkLines(string sessionId, string? date, IReadOnlyList<string> lines, int maxChars = TargetWindowChars)
    {
        var expanded = new List<string>(lines.Count);
        foreach (var line in lines)
        {
            if (line.Length <= maxChars)
            {
                expanded.Add(line);
                continue;
            }

            for (var start = 0; start < line.Length;)
            {
                var remaining = line.Length - start;
                if (remaining <= maxChars)
                {
                    expanded.Add(line[start..]);
                    break;
                }

                var cut = line.LastIndexOf('\n', start + maxChars, Math.Min(300, maxChars));
                if (cut <= start)
                    cut = line.LastIndexOf(' ', start + maxChars, Math.Min(200, maxChars));
                if (cut <= start)
                    cut = start + maxChars;
                expanded.Add(line[start..cut].Trim());
                start = cut;
                while (start < line.Length && char.IsWhiteSpace(line[start]))
                    start++;
            }
        }

        var result = new List<RawChunk>();
        var current = new List<string>();
        var currentLen = 0;

        void Flush()
        {
            if (current.Count == 0)
                return;
            var body = string.Join('\n', current);
            var display = string.IsNullOrWhiteSpace(date) ? body : $"[Date: {date}]\n{body}";
            result.Add(new RawChunk(sessionId, result.Count, date, display, body));
        }

        foreach (var piece in expanded)
        {
            if (current.Count > 0 && currentLen + piece.Length + 1 > maxChars)
            {
                Flush();
                // Keep 1 short trailing turn as overlap when moving to the next window.
                var carry = current[^1].Length <= 300 ? current[^1] : null;
                current.Clear();
                currentLen = 0;
                if (carry is not null)
                {
                    current.Add(carry);
                    currentLen = carry.Length;
                }
            }

            current.Add(piece);
            currentLen += piece.Length + 1;
        }

        Flush();
        return result;
    }
}

/// <summary>In-memory SQLite FTS5 + SIMD vector RRF retriever over <see cref="RawChunk"/> items.</summary>
internal sealed class ChunkHybridIndex : IDisposable
{
    private const int RrfK = 60;
    private readonly SqliteConnection _db;
    private readonly IReadOnlyList<RawChunk> _chunks;
    private readonly float[][] _vectors;

    public ChunkHybridIndex(IReadOnlyList<RawChunk> chunks, float[][] vectors)
    {
        _chunks = chunks;
        _vectors = vectors;
        _db = new SqliteConnection("Data Source=:memory:");
        _db.Open();

        using var cmd = _db.CreateCommand();
        cmd.CommandText = "CREATE VIRTUAL TABLE chunks_fts USING fts5(content, tokenize='unicode61');";
        cmd.ExecuteNonQuery();

        using var tx = _db.BeginTransaction();
        using var insert = _db.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = "INSERT INTO chunks_fts(rowid, content) VALUES ($id, $content);";
        var idParam = insert.Parameters.Add("$id", SqliteType.Integer);
        var contentParam = insert.Parameters.Add("$content", SqliteType.Text);
        for (var i = 0; i < chunks.Count; i++)
        {
            idParam.Value = i + 1;
            contentParam.Value = IndexText.ForIndex(chunks[i].Text);
            insert.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public void Dispose() => _db.Dispose();

    public List<ChunkSearchHit> Search(string query, float[] queryVector, int candidates = 30)
    {
        var ftRanks = new Dictionary<int, int>();
        if (IndexText.ForQuery(query) is { } matchQuery)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT rowid FROM chunks_fts WHERE chunks_fts MATCH $q ORDER BY bm25(chunks_fts) LIMIT $limit;";
            cmd.Parameters.AddWithValue("$q", matchQuery);
            cmd.Parameters.AddWithValue("$limit", candidates);
            using var reader = cmd.ExecuteReader();
            var rank = 0;
            while (reader.Read())
                ftRanks[(int)reader.GetInt64(0) - 1] = ++rank;
        }

        var vecScores = new (int Index, float Sim)[_chunks.Count];
        for (var i = 0; i < _chunks.Count; i++)
            vecScores[i] = (i, CosineSimilarity(queryVector, _vectors[i]));
        Array.Sort(vecScores, (a, b) => b.Sim.CompareTo(a.Sim));

        var vecRanks = new Dictionary<int, int>(Math.Min(candidates, vecScores.Length));
        for (var i = 0; i < Math.Min(candidates, vecScores.Length); i++)
            vecRanks[vecScores[i].Index] = i + 1;

        var fused = new Dictionary<int, (double Rrf, int? Ft, int? Vec)>();
        foreach (var (idx, rank) in ftRanks)
            fused[idx] = (1.0 / (RrfK + rank), rank, null);
        foreach (var (idx, rank) in vecRanks)
        {
            var cur = fused.GetValueOrDefault(idx);
            fused[idx] = (cur.Rrf + 1.0 / (RrfK + rank), cur.Ft, rank);
        }

        return fused
            .OrderByDescending(kv => kv.Value.Rrf)
            .Take(candidates)
            .Select(kv => new ChunkSearchHit(_chunks[kv.Key], kv.Value.Rrf, kv.Value.Ft, kv.Value.Vec))
            .ToList();
    }

    public static string Clip(string text, int maxChars)
    {
        if (text.Length <= maxChars)
            return text;
        return string.Create(CultureInfo.InvariantCulture, $"{text[..(maxChars - 1)].TrimEnd()}…");
    }

    private static float CosineSimilarity(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var len = Math.Min(a.Length, b.Length);
        var width = Vector<float>.Count;
        var dotV = Vector<float>.Zero;
        var normAV = Vector<float>.Zero;
        var normBV = Vector<float>.Zero;
        var i = 0;
        for (; i <= len - width; i += width)
        {
            var va = new Vector<float>(a.Slice(i, width));
            var vb = new Vector<float>(b.Slice(i, width));
            dotV += va * vb;
            normAV += va * va;
            normBV += vb * vb;
        }
        float dot = Vector.Sum(dotV), normA = Vector.Sum(normAV), normB = Vector.Sum(normBV);
        for (; i < len; i++)
        {
            dot += a[i] * b[i];
            normA += a[i] * a[i];
            normB += b[i] * b[i];
        }
        var denom = MathF.Sqrt(normA) * MathF.Sqrt(normB);
        return denom > 0f ? dot / denom : 0f;
    }
}
