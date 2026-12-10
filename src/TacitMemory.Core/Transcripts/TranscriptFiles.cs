using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TacitMemory.Core.Transcripts;

internal sealed record TranscriptMetaLine(string? Ts, string? Title, string? Cwd);

internal sealed record TranscriptHeadTail(DateTimeOffset Started, DateTimeOffset Ended, string Title, string? Cwd);

internal sealed record TranscriptFileSummary(string? Started, string? Ended, int Entries, string? Title);

/// <summary>
/// Reads metadata, titles and start/end timestamps from normalized raw/*.jsonl files without loading whole transcripts
/// when only the head and tail are needed.
/// </summary>
internal static partial class TranscriptFiles
{
    public const int TitleLength = 160;
    private const int SmallFileBytes = 8192;
    private const int TailChunkBytes = 4096;

    /// <summary>Parses a role="meta" header line, or returns null for any other record.</summary>
    public static TranscriptMetaLine? TryReadMeta(string line)
    {
        if (line.Trim().Length == 0)
            return null;
        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("role", out var role)
                || !role.ValueEquals("meta"))
                return null;
            var ts = StringOf(root, "ts");
            var title = StringOf(root, "title");
            var cwd = StringOf(root, "cwd");
            return new TranscriptMetaLine(ts, title, cwd);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// Reads start time, end time, display title (meta.title or first user turn) and cwd using O(1) head/tail IO on large
    /// files. Returns null when the file cannot be read or carries no usable timestamp and title.
    /// </summary>
    public static TranscriptHeadTail? ReadHeadTail(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length == 0)
                return null;
            if (stream.Length <= SmallFileBytes)
                return ReadSmallHeadTail(stream);

            var (started, title, cwd) = ReadHead(stream);
            if (started is null || title is null)
                return null;
            var ended = ReadTailTimestamp(stream) ?? started.Value;
            return new TranscriptHeadTail(started.Value, ended, title, cwd);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Reads start time, end time, line count and display title in a single streaming pass.</summary>
    public static TranscriptFileSummary? ReadSummary(string path)
    {
        try
        {
            using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            string? started = null;
            string? ended = null;
            string? metaTitle = null;
            string? firstUser = null;
            var count = 0;
            while (reader.ReadLine() is { } line)
            {
                if (line.Length == 0)
                    continue;
                count++;
                if (ParseLine(line) is not { } parsed)
                    continue;
                started ??= parsed.Ts;
                if (parsed.Role == "meta")
                {
                    metaTitle ??= parsed.Title;
                    continue;
                }

                if (parsed.Ts is not null)
                    ended = parsed.Ts;
                if (metaTitle is null && firstUser is null && parsed.Role == "user" && parsed.Text is { Length: > 0 } words)
                    firstUser = Cut(words);
            }

            return new TranscriptFileSummary(started, ended ?? started, count, metaTitle is { Length: > 0 } ? Cut(metaTitle) : firstUser);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Shortens a leading user home directory prefix to "~" and normalizes separators to "/".</summary>
    public static string ShortenHome(string path)
    {
        var normalized = path.Trim().Replace('\\', '/');
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).Replace('\\', '/').TrimEnd('/');
        if (home.Length == 0)
            return normalized;
        var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        if (string.Equals(normalized.TrimEnd('/'), home, comparison))
            return "~";
        if (normalized.StartsWith(home + "/", comparison))
            return "~" + normalized[home.Length..];
        return normalized;
    }

    /// <summary>The final path segment of a working directory (project name), or null for home/root-only paths.</summary>
    public static string? ProjectName(string? cwd)
    {
        if (string.IsNullOrWhiteSpace(cwd))
            return null;
        var segments = cwd.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        for (var i = segments.Length - 1; i >= 0; i--)
        {
            var segment = segments[i].Trim();
            if (segment.Length > 0 && segment != "~" && !segment.EndsWith(':'))
                return segment;
        }

        return null;
    }

    public static string Cut(string text)
    {
        var flat = Whitespace().Replace(text, " ").Trim();
        if (flat.Length <= TitleLength)
            return flat;
        var cut = TitleLength - 1;
        if (char.IsHighSurrogate(flat[cut - 1]))
            cut--;
        return flat[..cut] + "…";
    }

    private static TranscriptHeadTail? ReadSmallHeadTail(FileStream stream)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        DateTimeOffset? started = null;
        DateTimeOffset? ended = null;
        string? metaTitle = null;
        string? firstUser = null;
        string? cwd = null;
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || ParseLine(line) is not { } parsed)
                continue;
            var at = TryParseTime(parsed.Ts);
            started ??= at;
            if (parsed.Role == "meta")
            {
                metaTitle ??= parsed.Title;
                cwd ??= parsed.Cwd;
                continue;
            }

            if (at is not null)
                ended = at;
            if (metaTitle is null && firstUser is null && parsed.Role == "user" && parsed.Text is { Length: > 0 } words)
                firstUser = Cut(words);
        }

        var title = metaTitle is { Length: > 0 } ? Cut(metaTitle) : firstUser;
        if (started is null || title is null)
            return null;
        return new TranscriptHeadTail(started.Value, ended ?? started.Value, title, cwd);
    }

    private static (DateTimeOffset? Started, string? Title, string? Cwd) ReadHead(FileStream stream)
    {
        stream.Seek(0, SeekOrigin.Begin);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 2048, leaveOpen: true);
        DateTimeOffset? started = null;
        string? metaTitle = null;
        string? firstUser = null;
        string? cwd = null;
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || ParseLine(line) is not { } parsed)
                continue;
            started ??= TryParseTime(parsed.Ts);
            if (parsed.Role == "meta")
            {
                metaTitle ??= parsed.Title;
                cwd ??= parsed.Cwd;
                if (started is not null && metaTitle is { Length: > 0 })
                    return (started, Cut(metaTitle), cwd);
                continue;
            }

            if (firstUser is null && parsed.Role == "user" && parsed.Text is { Length: > 0 } words)
                firstUser = Cut(words);
            if (started is not null && (metaTitle is { Length: > 0 } || firstUser is not null))
                return (started, metaTitle is { Length: > 0 } ? Cut(metaTitle) : firstUser, cwd);
        }

        return (started, metaTitle is { Length: > 0 } ? Cut(metaTitle) : firstUser, cwd);
    }

    private static DateTimeOffset? ReadTailTimestamp(FileStream stream)
    {
        var length = stream.Length;
        long window = TailChunkBytes;
        while (true)
        {
            var offset = Math.Max(0, length - window);
            var size = (int)(length - offset);
            stream.Seek(offset, SeekOrigin.Begin);
            var buffer = new byte[size];
            var read = 0;
            while (read < size)
            {
                var n = stream.Read(buffer, read, size - read);
                if (n == 0)
                    break;
                read += n;
            }

            // Skip a potentially split UTF-8 line at the start of the chunk unless reading from byte 0.
            var start = 0;
            if (offset > 0)
            {
                var newline = Array.IndexOf(buffer, (byte)'\n', 0, read);
                start = newline >= 0 ? newline + 1 : read;
            }

            if (start < read)
            {
                var text = Encoding.UTF8.GetString(buffer, start, read - start);
                var lines = text.Split('\n');
                for (var i = lines.Length - 1; i >= 0; i--)
                {
                    if (lines[i].Trim().Length == 0 || ParseLine(lines[i]) is not { } parsed)
                        continue;
                    if (parsed.Role == "meta")
                        continue;
                    if (TryParseTime(parsed.Ts) is { } at)
                        return at;
                }
            }

            if (offset == 0)
                return null;
            window = Math.Min(length, window * 4);
        }
    }

    private readonly record struct ParsedLine(string? Ts, string? Role, string? Text, string? Title, string? Cwd);

    private static ParsedLine? ParseLine(string line)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;
            return new ParsedLine(
                StringOf(root, "ts"),
                StringOf(root, "role"),
                StringOf(root, "text"),
                StringOf(root, "title"),
                StringOf(root, "cwd"));
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private static string? StringOf(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
            return null;
        try
        {
            return value.GetString();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static DateTimeOffset? TryParseTime(string? text) =>
        text is not null && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : null;

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
