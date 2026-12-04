using TacitMemory.Core.Localization;

namespace TacitMemory.Core.Injection;

// When appending to a file without a trailing newline, omit the trailing newline after the block too so removal restores the exact original ending.
internal static class ContextFile
{
    public static bool Put(string path, string block, MemoryLanguage language)
    {
        var (text, hasBom) = ReadOrRefuse(path, language);
        var newline = TextFile.NewlineOf(text);
        var rendered = block.Replace("\n", newline, StringComparison.Ordinal);

        string updated;
        if (FindBlock(path, text, language) is var (start, end))
            updated = string.Concat(text.AsSpan(0, start), rendered, text.AsSpan(end));
        else if (text.Length == 0)
            updated = rendered + newline;
        else if (text.EndsWith('\n'))
            updated = text + newline + rendered + newline;
        else
            updated = text + newline + newline + rendered;

        if (updated == text)
            return false;
        TextFile.Write(path, updated, hasBom);
        return true;
    }

    public static string? Remove(string path, MemoryLanguage language)
    {
        var (text, hasBom) = ReadOrRefuse(path, language);
        if (FindBlock(path, text, language) is not var (start, end))
            return null;

        var before = text[..start];
        var after = text[end..];
        if (after.Length == 0)
        {
            // Appended to a file without a final line break: drop both breaks added before the block.
            before = before.EndsWith("\r\n\r\n", StringComparison.Ordinal) ? before[..^4]
                : before.EndsWith("\n\n", StringComparison.Ordinal) ? before[..^2]
                : before;
        }
        else
        {
            after = after.StartsWith("\r\n", StringComparison.Ordinal) ? after[2..] : after.StartsWith('\n') ? after[1..] : after;
            before = before.EndsWith("\r\n\r\n", StringComparison.Ordinal) ? before[..^2]
                : before.EndsWith("\n\n", StringComparison.Ordinal) ? before[..^1]
                : before;
        }

        var updated = before + after;
        TextFile.Write(path, updated, hasBom);
        return updated;
    }

    public static void Check(string path, MemoryLanguage language) => FindBlock(path, ReadOrRefuse(path, language).Text, language);

    private static (string Text, bool HasBom) ReadOrRefuse(string path, MemoryLanguage language) =>
        TextFile.Read(path) ?? throw new TacitException(TacitError.FileNotUtf8, Messages.FileNotUtf8.Format(language, path));

    internal static (int Start, int End)? FindBlock(string path, string text, MemoryLanguage language)
    {
        var begins = new List<(int Line, int Offset)>();
        var ends = new List<(int Line, int Offset)>();
        var offset = 0;
        var lineNumber = 1;
        foreach (var line in text.Split('\n'))
        {
            var content = line.TrimEnd('\r');
            if (content.TrimStart().StartsWith(ResidentBlock.BeginMarkerPrefix, StringComparison.Ordinal))
                begins.Add((lineNumber, offset));
            else if (content.Trim() == ResidentBlock.EndMarker)
                ends.Add((lineNumber, offset + content.Length));
            offset += line.Length + 1;
            lineNumber++;
        }

        if (begins.Count == 0 && ends.Count == 0)
            return null;
        if (begins.Count == 1 && ends.Count == 1 && begins[0].Offset < ends[0].Offset)
            return (begins[0].Offset, ends[0].Offset);

        var lines = string.Join(", ", begins.Concat(ends).Select(marker => marker.Line).Order());
        throw new TacitException(TacitError.MarkersBroken, Messages.MarkersBroken.Format(language, path, lines));
    }
}
