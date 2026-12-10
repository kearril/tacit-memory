using System.Text.Json;
using TacitMemory.Core.Documents;

namespace TacitMemory.Core.Search;

/// <summary>A piece of a page or transcript as it is searched and returned. Lines are 1-based JSONL lines of a transcript.</summary>
internal sealed record Chunk(string Text, int? LineFrom = null, int? LineTo = null);

/// <summary>
/// Cuts pages and transcripts into the pieces search returns whole. A short page is one piece; a long one is cut at its
/// sections, and a long section at paragraph or line boundaries. A transcript is cut into windows of whole turns with
/// one short turn of overlap; a long turn is cut at natural boundaries, so nothing is dropped.
/// </summary>
internal static class Chunker
{
    private const int WholePage = 2000;
    private const int MaxPiece = 1500;
    private const int TranscriptWindow = 1200;
    private const int OverlapTurn = 300;

    public static List<Chunk> Page(string text)
    {
        var lines = Markdown.Lines(text);
        var start = Markdown.ReadFrontMatter(lines).BodyStart;
        var body = Markdown.Join(lines, start, lines.Length).Trim();
        if (body.Length == 0)
            return [];
        if (body.Length <= WholePage)
            return [new Chunk(body)];

        var sections = Markdown.Sections(lines, start, lines.Length, level: 2);
        var segments = new List<string>();
        var preamble = Markdown.Join(lines, start, sections.Count > 0 ? sections[0].Line : lines.Length).Trim();
        if (preamble.Length > 0)
            segments.Add(preamble);
        segments.AddRange(sections.Select(section => Markdown.Join(lines, section.Line, section.To).Trim()));
        return segments.SelectMany(segment => Split(segment, MaxPiece)).Select(piece => new Chunk(piece)).ToList();
    }

    public static List<Chunk> Transcript(IReadOnlyList<string> jsonl)
    {
        var turns = new List<(string Text, int Line)>();
        for (var i = 0; i < jsonl.Count; i++)
        {
            if (Turn(jsonl[i]) is not { } turn)
                continue;
            turns.AddRange(Split(turn, TranscriptWindow).Select(piece => (piece, i + 1)));
        }

        var chunks = new List<Chunk>();
        var window = new List<(string Text, int Line)>();
        var length = 0;

        void Flush()
        {
            if (window.Count > 0)
                chunks.Add(new Chunk(string.Join('\n', window.Select(turn => turn.Text)), window[0].Line, window[^1].Line));
        }

        foreach (var turn in turns)
        {
            if (window.Count > 0 && length + turn.Text.Length + 1 > TranscriptWindow)
            {
                Flush();
                var carry = window[^1];
                window.Clear();
                length = 0;
                if (carry.Text.Length <= OverlapTurn && carry.Text.Length + 1 + turn.Text.Length <= MaxPiece)
                {
                    window.Add(carry);
                    length = carry.Text.Length + 1;
                }
            }

            window.Add(turn);
            length += turn.Text.Length + 1;
        }

        Flush();
        return chunks;
    }

    private static string? Turn(string line)
    {
        if (line.Trim().Length == 0)
            return null;
        try
        {
            using var document = JsonDocument.Parse(line);
            var record = document.RootElement;
            var role = record.TryGetProperty("role", out var r) ? r.GetString() : null;
            if (role == "meta")
                return null;
            if (role == "tool")
                return record.TryGetProperty("summary", out var summary) && summary.GetString() is { Length: > 0 } text ? "[tool] " + text : null;
            return record.TryGetProperty("text", out var said) && said.GetString() is { Length: > 0 } words ? $"{role}: {words}" : null;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Packs paragraphs, then lines, into pieces of at most <paramref name="max"/> characters; cuts a longer line.</summary>
    private static IEnumerable<string> Split(string text, int max)
    {
        if (text.Length <= max)
        {
            yield return text;
            yield break;
        }

        var current = new List<string>();
        var length = 0;
        foreach (var unit in Units(text, max))
        {
            var separator = current.Count == 0 ? 0 : unit.Separator.Length;
            if (current.Count > 0 && length + separator + unit.Text.Length > max)
            {
                yield return string.Concat(current).Trim();
                current.Clear();
                length = 0;
                separator = 0;
            }

            current.Add(current.Count == 0 ? unit.Text : unit.Separator + unit.Text);
            length += separator + unit.Text.Length;
        }

        if (current.Count > 0)
            yield return string.Concat(current).Trim();
    }

    private static IEnumerable<(string Text, string Separator)> Units(string text, int max)
    {
        foreach (var paragraph in text.Split("\n\n"))
        {
            if (paragraph.Length <= max)
            {
                yield return (paragraph, "\n\n");
                continue;
            }

            var first = true;
            foreach (var line in paragraph.Split('\n'))
            {
                foreach (var piece in Cut(line, max))
                {
                    yield return (piece, first ? "\n\n" : "\n");
                    first = false;
                }
            }
        }
    }

    // A line longer than a piece is cut into near-equal parts, so no tiny tail is left alone: each cut goes at the last
    // space before its target, or at the target, moved back off a surrogate pair.
    private static IEnumerable<string> Cut(string line, int max)
    {
        var start = 0;
        while (line.Length - start > max)
        {
            var remaining = line.Length - start;
            var target = start + (int)Math.Ceiling(remaining / Math.Ceiling(remaining / (double)max));
            var space = line.LastIndexOf(' ', target - 1, Math.Min(max / 4, target - start));
            var end = space > start ? space : target;
            if (char.IsHighSurrogate(line[end - 1]))
                end--;
            yield return line[start..end];
            start = end;
            while (start < line.Length && line[start] == ' ')
                start++;
        }

        if (start < line.Length)
            yield return line[start..];
    }
}
