using System.Globalization;
using System.Text;
using System.Text.Json;
using TacitMemory.Core.Documents;
using TacitMemory.Core.Git;
using TacitMemory.Core.Injection;
using TacitMemory.Core.Writing;

namespace TacitMemory.Core.Service;

internal sealed record DayCount(DateOnly Date, int Sessions);

internal sealed record ClientLatest(string Client, string Machine, DateTimeOffset Started);

internal sealed record ActivityDays(DateOnly From, DateOnly To, IReadOnlyList<DayCount> Days, IReadOnlyList<ClientLatest> Clients);

internal sealed record DaySession(string Id, string Machine, string Client, DateTimeOffset Started, string First);

/// <summary>
/// A service write of the day: <see cref="Kind"/> is the write's op name, <see cref="Target"/> the page slug or
/// workstream name it changed, and <see cref="Excerpt"/> a single-line plain excerpt of the added content when available.
/// </summary>
internal sealed record DayWrite(DateTimeOffset At, string Kind, string? Target, string? Title, string? Excerpt);

internal sealed record DayCandidate(int Number, string Section, string? Domain, string? Trigger, string? Tags, string Text, DateTimeOffset Added);

internal sealed record ActivityDay(
    DateOnly Date,
    IReadOnlyList<DaySession> Sessions,
    IReadOnlyList<DayWrite> Writes,
    IReadOnlyList<DayCandidate> Candidates,
    IReadOnlyList<DayCandidate> EarlierCandidates);

/// <summary>
/// What happened on a day, in a given time zone: the sessions that started (from raw/), the service writes to memory/
/// (commits that carry a Tacit-Op trailer: not hand edits, not syncs), and the candidates still waiting that were added
/// that day (by the commit that added each line). Read from the files and git, never from session text beyond each
/// session's first user turn.
/// </summary>
internal sealed class ActivityReads(string memoryPath, string rawPath, TimeProvider time)
{
    /// <summary>The most days one request for counts covers: eighteen weeks.</summary>
    public const int MaxDays = 18 * 7;

    /// <summary>A first user turn is cut to this length, as tool summaries are in raw/.</summary>
    public const int FirstLength = 160;

    // The writes the day lists, by the subject the write commits with; corroborations, candidates and reviews are not
    // something the agent wrote down.
    private static readonly (string Prefix, string Kind)[] Recorded =
    [
        ("page: new ", WriteOp.PageNew),
        ("page: update ", WriteOp.PageUpdate),
        ("page: supersede ", WriteOp.PageSupersede),
        ("ws: set ", WriteOp.WorkstreamSet),
        ("ws: log ", WriteOp.WorkstreamLog),
        ("ws: status ", WriteOp.WorkstreamStatus),
        ("persona: add rule", WriteOp.RuleAdd),
    ];

    /// <summary>How many sessions started on each day from <paramref name="from"/> to <paramref name="to"/>; days without any are left out.</summary>
    public ActivityDays Days(DateOnly from, DateOnly to, TimeZoneInfo zone)
    {
        if (to < from || to.DayNumber - from.DayNumber + 1 > MaxDays)
            throw new TacitException(TacitError.RequestInvalid, $"A request covers 1 to {MaxDays} days; {from:yyyy-MM-dd} to {to:yyyy-MM-dd} does not.");
        var start = Midnight(from, zone);
        var end = Midnight(to.AddDays(1), zone);
        var days = Sessions(start, end)
            .GroupBy(session => LocalDate(session.Started, zone))
            .Select(group => new DayCount(group.Key, group.Count()))
            .OrderBy(day => day.Date)
            .ToList();
        return new ActivityDays(from, to, days, Latest());
    }

    public async Task<ActivityDay> DayAsync(DateOnly date, TimeZoneInfo zone, CancellationToken cancellationToken)
    {
        var start = Midnight(date, zone);
        var end = Midnight(date.AddDays(1), zone);
        var sessions = Sessions(start, end).OrderBy(session => session.Started).ToList();
        var writes = await WritesAsync(start, end, cancellationToken);
        var allCandidates = await CandidatesAsync(cancellationToken);
        var candidates = allCandidates.Where(candidate => candidate.Added >= start && candidate.Added < end).ToList();
        var earlierCandidates = allCandidates
            .Where(candidate => candidate.Added < start)
            .OrderByDescending(candidate => candidate.Added)
            .ToList();
        return new ActivityDay(date, sessions, writes, candidates, earlierCandidates);
    }

    private static DateTimeOffset Midnight(DateOnly date, TimeZoneInfo zone)
    {
        var local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        // Where a clock change skips midnight, the day starts at the first hour that exists.
        while (zone.IsInvalidTime(local))
            local = local.AddMinutes(30);
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone), TimeSpan.Zero);
    }

    private static DateOnly LocalDate(DateTimeOffset at, TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime);

    // A session's month folder is the month its first line was written, in UTC.
    private IEnumerable<DaySession> Sessions(DateTimeOffset start, DateTimeOffset end)
    {
        if (!Directory.Exists(rawPath))
            yield break;
        var months = new List<string>();
        for (var month = new DateOnly(start.UtcDateTime.Year, start.UtcDateTime.Month, 1); month.ToDateTime(TimeOnly.MinValue) < end.UtcDateTime; month = month.AddMonths(1))
            months.Add(month.ToString("yyyy-MM", CultureInfo.InvariantCulture));
        foreach (var machineFolder in Directory.EnumerateDirectories(rawPath))
        {
            var machine = Path.GetFileName(machineFolder);
            if (machine.StartsWith('.'))
                continue;
            foreach (var clientFolder in Directory.EnumerateDirectories(machineFolder))
            {
                var client = Path.GetFileName(clientFolder);
                foreach (var month in months)
                {
                    var folder = Path.Combine(clientFolder, month);
                    if (!Directory.Exists(folder))
                        continue;
                    foreach (var file in Directory.EnumerateFiles(folder, "*.jsonl"))
                    {
                        if (Opening(file) is not { } opening || opening.Started < start || opening.Started >= end)
                            continue;
                        var id = $"{machine}/{client}/{month}/{Path.GetFileNameWithoutExtension(file)}";
                        yield return new DaySession(id, machine, client, opening.Started, opening.First);
                    }
                }
            }
        }
    }

    // The latest session of each client, on any machine: read from the newest month folder each machine has for it.
    private IReadOnlyList<ClientLatest> Latest()
    {
        if (!Directory.Exists(rawPath))
            return [];
        var latest = new Dictionary<string, ClientLatest>(StringComparer.Ordinal);
        foreach (var machineFolder in Directory.EnumerateDirectories(rawPath).Where(folder => !Path.GetFileName(folder).StartsWith('.')))
        {
            foreach (var clientFolder in Directory.EnumerateDirectories(machineFolder))
            {
                var client = Path.GetFileName(clientFolder);
                var newest = Directory.EnumerateDirectories(clientFolder).Select(Path.GetFileName).OfType<string>()
                    .Where(name => DateOnly.TryParseExact(name, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                    .Order(StringComparer.Ordinal).LastOrDefault();
                if (newest is null)
                    continue;
                foreach (var file in Directory.EnumerateFiles(Path.Combine(clientFolder, newest), "*.jsonl"))
                {
                    if (Opening(file) is { } opening && (!latest.TryGetValue(client, out var seen) || opening.Started > seen.Started))
                        latest[client] = new ClientLatest(client, Path.GetFileName(machineFolder), opening.Started);
                }
            }
        }
        return latest.Values.OrderBy(item => item.Client, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// When a session started (its first readable line) and its first user turn, cut to <see cref="FirstLength"/>; reads
    /// only up to that turn. Null for a session without a user turn, or one that cannot be read.
    /// </summary>
    internal static (DateTimeOffset Started, string First)? Opening(string path)
    {
        try
        {
            using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            DateTimeOffset? started = null;
            while (reader.ReadLine() is { } line)
            {
                if (line.Length == 0)
                    continue;
                using var document = Parsed(line);
                if (document is null)
                    continue;
                var root = document.RootElement;
                if (started is null)
                {
                    if (!root.TryGetProperty("ts", out var ts) || ts.ValueKind != JsonValueKind.String
                        || !DateTimeOffset.TryParse(StringOf(ts), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at))
                        return null;
                    started = at;
                }
                if (root.TryGetProperty("role", out var role) && role.ValueEquals("user")
                    && root.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String
                    && StringOf(text) is { } words)
                    return (started.Value, Cut(words));
            }
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // A string with half an emoji, left by a client cutting text, cannot be read; it counts as missing, not the session.
    internal static string? StringOf(JsonElement value)
    {
        try
        {
            return value.GetString();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    // A line that is not a JSON object is passed over, as a reader of the transcript would.
    private static JsonDocument? Parsed(string line)
    {
        try
        {
            var document = JsonDocument.Parse(line);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
                return document;
            document.Dispose();
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Cut(string text)
    {
        var line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (line.Length <= FirstLength)
            return line;
        var length = FirstLength - 1;
        // Never split a surrogate pair, which would leave half an emoji.
        if (char.IsHighSurrogate(line[length - 1]))
            length--;
        return line[..length] + "…";
    }

    private static readonly HashSet<string> FrontMatterKeys = new(StringComparer.Ordinal)
    {
        "title", "type", "tags", "sources", "created", "updated", "verified", "corroborated",
        "deprecated", "replaced_by", "supersedes", "status", "summary",
    };

    private async Task<IReadOnlyList<DayWrite>> WritesAsync(DateTimeOffset start, DateTimeOffset end, CancellationToken cancellationToken)
    {
        var git = new GitCli(memoryPath);
        if (!git.IsRepositoryRoot())
            return [];
        // git filters by commit date, which a rebase moves later, even days later for writes made offline; the author
        // date, when the write was made, decides the day. So only the start bounds the log, with room for clock skew.
        var since = start.AddDays(-2).ToString("O", CultureInfo.InvariantCulture);
        var (exitCode, output, _) = await git.TryRunAsync(cancellationToken,
            "log", $"--since={since}", $"--format=%H%x1f%aI%x1f%s%x1f%(trailers:key={WriteOp.Trailer},valueonly,separator=%x2C)%x1e");
        // A repository without commits has no log.
        if (exitCode != 0)
            return [];
        var matches = new List<(string Sha, DateTimeOffset At, string Kind, string? Target)>();
        foreach (var record in output.Split('\x1e', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = record.Trim('\n').Split('\x1f');
            if (fields.Length < 4 || fields[3].Trim().Length == 0
                || !DateTimeOffset.TryParse(fields[1], CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
                || at < start || at >= end
                || ParseWrite(fields[2]) is not { } parsed)
                continue;
            matches.Add((fields[0].Trim(), at, parsed.Kind, parsed.Target));
        }
        if (matches.Count == 0)
            return [];
        var patches = await PatchesAsync(git, matches.Select(match => match.Sha).ToList(), cancellationToken);
        return matches
            .OrderBy(match => match.At)
            .Select(match => BuildWrite(match.At, match.Kind, match.Target, patches.GetValueOrDefault(match.Sha)))
            .ToList();
    }

    private static (string Kind, string? Target)? ParseWrite(string subject)
    {
        foreach (var (prefix, kind) in Recorded)
        {
            if (!subject.StartsWith(prefix, StringComparison.Ordinal))
                continue;
            var rest = subject[prefix.Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var target = kind switch
            {
                WriteOp.RuleAdd => null,
                // page: supersede <old> with <new>
                WriteOp.PageSupersede => rest.Length >= 3 ? rest[2] : null,
                _ => rest.FirstOrDefault(),
            };
            return (kind, target);
        }
        return null;
    }

    private DayWrite BuildWrite(DateTimeOffset at, string kind, string? target, string? patch)
    {
        var title = kind is WriteOp.PageNew or WriteOp.PageUpdate or WriteOp.PageSupersede && target is not null && Markdown.IsSlug(target)
            && Load(Path.Combine(memoryPath, "pages", target + ".md")) is { } page
            ? PageText.Parse(page).Title
            : null;
        return new DayWrite(at, kind, target, title, ExtractExcerpt(kind, target, patch));
    }

    // Fetch patches for only the day's matching commits in one git invocation, avoiding diffing the whole log range.
    private static async Task<Dictionary<string, string>> PatchesAsync(GitCli git, IReadOnlyList<string> shas, CancellationToken cancellationToken)
    {
        var args = new List<string>(shas.Count + 6)
        {
            "show", "--patch", "--unified=0", "--no-color", "--format=%x1e%H%x1f",
        };
        args.AddRange(shas);
        var (exitCode, output, _) = await git.TryRunAsync(cancellationToken, [.. args]);
        var patches = new Dictionary<string, string>(StringComparer.Ordinal);
        if (exitCode != 0)
            return patches;
        foreach (var chunk in output.Split('\x1e', StringSplitOptions.RemoveEmptyEntries))
        {
            var sep = chunk.IndexOf('\x1f');
            if (sep <= 0)
                continue;
            var sha = chunk[..sep].Trim();
            if (sha.Length > 0)
                patches[sha] = chunk[(sep + 1)..];
        }
        return patches;
    }

    private static string? ExtractExcerpt(string kind, string? target, string? patch)
    {
        if (string.IsNullOrEmpty(patch))
            return null;
        var expectedPath = kind switch
        {
            WriteOp.RuleAdd => "persona.md",
            WriteOp.PageNew or WriteOp.PageUpdate or WriteOp.PageSupersede when target is not null => $"pages/{target}.md",
            WriteOp.WorkstreamSet or WriteOp.WorkstreamLog or WriteOp.WorkstreamStatus when target is not null => $"workstreams/{target}.md",
            _ => null,
        };
        var hasFrontMatter = kind != WriteOp.RuleAdd;
        var inTarget = false;
        var inHunk = false;
        var inFrontMatter = false;
        var frontMatterClosed = false;
        var seenBody = false;
        var inFrontMatterList = false;
        var inSources = false;
        var newLine = 0;

        string? addedSummary = null;
        string? addedStatus = null;
        string? bulletLine = null;
        string? bodyLine = null;
        string? headingLine = null;

        foreach (var raw in patch.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("diff --git ", StringComparison.Ordinal))
            {
                inTarget = false;
                inHunk = false;
                inFrontMatter = false;
                frontMatterClosed = false;
                seenBody = false;
                inFrontMatterList = false;
                inSources = false;
                continue;
            }
            if (!inHunk && line.StartsWith("+++ ", StringComparison.Ordinal))
            {
                var path = line[4..];
                if (path.StartsWith("b/", StringComparison.Ordinal))
                    path = path[2..];
                inTarget = expectedPath is null || string.Equals(path, expectedPath, StringComparison.Ordinal);
                inFrontMatter = false;
                frontMatterClosed = false;
                seenBody = false;
                inFrontMatterList = false;
                inSources = false;
                continue;
            }
            if (!inTarget)
                continue;
            if (line.StartsWith("@@ ", StringComparison.Ordinal))
            {
                inHunk = true;
                newLine = ParseHunkStart(line);
                inFrontMatterList = false;
                continue;
            }
            if (!inHunk || !line.StartsWith('+'))
                continue;

            var content = line[1..];
            var lineNumber = newLine++;
            var trimmed = content.Trim();

            if (hasFrontMatter)
            {
                if (lineNumber == 1 && trimmed == "---")
                {
                    inFrontMatter = true;
                    continue;
                }
                if (inFrontMatter)
                {
                    if (trimmed == "---")
                    {
                        inFrontMatter = false;
                        frontMatterClosed = true;
                    }
                    else if (TryFrontMatterField(content, out var key, out var value))
                    {
                        RecordWorkstreamField(key, value, ref addedSummary, ref addedStatus);
                    }
                    continue;
                }
                if (!frontMatterClosed && !seenBody)
                {
                    if (trimmed == "---")
                    {
                        frontMatterClosed = true;
                        continue;
                    }
                    if (TryFrontMatterField(content, out var fieldKey, out var fieldValue))
                    {
                        RecordWorkstreamField(fieldKey, fieldValue, ref addedSummary, ref addedStatus);
                        inFrontMatterList = fieldValue.Length == 0 && fieldKey is "tags" or "sources" or "supersedes";
                        continue;
                    }
                    if (inFrontMatterList)
                    {
                        if (content.Length > 0 && char.IsWhiteSpace(content[0]) && trimmed.StartsWith("- ", StringComparison.Ordinal))
                            continue;
                        inFrontMatterList = false;
                    }
                }
            }

            if (trimmed.Length == 0 || trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("<!--", StringComparison.Ordinal))
                continue;

            seenBody = true;

            if (trimmed.StartsWith('#'))
            {
                var heading = trimmed.TrimStart('#').Trim();
                if (kind is WriteOp.PageNew or WriteOp.PageUpdate or WriteOp.PageSupersede)
                    inSources = string.Equals(heading, "Sources", StringComparison.OrdinalIgnoreCase);
                if (!inSources && heading.Length > 0 && headingLine is null)
                    headingLine = heading;
                continue;
            }

            if (inSources)
                continue;

            if (kind == WriteOp.RuleAdd)
            {
                if (IsBullet(trimmed))
                    bulletLine ??= CleanExcerpt(trimmed, stripLogPrefix: false);
                else if (!trimmed.StartsWith('>'))
                    bodyLine ??= CleanExcerpt(trimmed, stripLogPrefix: false);
                continue;
            }

            if (kind == WriteOp.WorkstreamLog)
            {
                if (IsBullet(trimmed))
                    bulletLine ??= CleanExcerpt(trimmed, stripLogPrefix: true);
                else
                    bodyLine ??= CleanExcerpt(trimmed, stripLogPrefix: true);
                continue;
            }

            if (kind is WriteOp.PageNew or WriteOp.PageUpdate or WriteOp.PageSupersede
                && IsBullet(trimmed) && trimmed[2..].TrimStart().StartsWith("raw:", StringComparison.Ordinal))
                continue;

            bodyLine ??= CleanExcerpt(trimmed, stripLogPrefix: false);
        }

        var chosen = kind switch
        {
            WriteOp.RuleAdd => bulletLine ?? bodyLine,
            WriteOp.WorkstreamLog => bulletLine ?? bodyLine,
            WriteOp.WorkstreamStatus => CleanScalar(addedSummary) ?? CleanScalar(addedStatus),
            WriteOp.WorkstreamSet => bodyLine ?? CleanScalar(addedSummary) ?? CleanExcerpt(headingLine, stripLogPrefix: false),
            _ => bodyLine ?? CleanExcerpt(headingLine, stripLogPrefix: false),
        };
        return string.IsNullOrEmpty(chosen) ? null : Cut(chosen);
    }

    private static void RecordWorkstreamField(string key, string value, ref string? summary, ref string? status)
    {
        if (string.Equals(key, "summary", StringComparison.OrdinalIgnoreCase) && value.Length > 0)
            summary ??= value;
        else if (string.Equals(key, "status", StringComparison.OrdinalIgnoreCase) && value.Length > 0)
            status ??= value;
    }

    private static int ParseHunkStart(string header)
    {
        var plus = header.IndexOf('+');
        if (plus < 0)
            return 0;
        var end = plus + 1;
        while (end < header.Length && char.IsAsciiDigit(header[end]))
            end++;
        return int.TryParse(header.AsSpan(plus + 1, end - plus - 1), CultureInfo.InvariantCulture, out var line) ? line : 0;
    }

    private static bool TryFrontMatterField(string content, out string key, out string value)
    {
        key = "";
        value = "";
        if (content.Length == 0 || char.IsWhiteSpace(content[0]))
            return false;
        var colon = content.IndexOf(':');
        if (colon <= 0)
            return false;
        var candidate = content[..colon];
        if (!FrontMatterKeys.Contains(candidate))
            return false;
        key = candidate;
        value = content[(colon + 1)..].Trim();
        return true;
    }

    private static bool IsBullet(string trimmed) =>
        trimmed.Length > 2 && (trimmed[0] is '-' or '*' or '+') && trimmed[1] == ' ';

    private static string? CleanScalar(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        var text = raw.Trim();
        if (text.Length >= 2 && ((text[0] == '"' && text[^1] == '"') || (text[0] == '\'' && text[^1] == '\'')))
            text = text[1..^1].Replace("\\\"", "\"", StringComparison.Ordinal).Replace("\\\\", "\\", StringComparison.Ordinal);
        return CleanExcerpt(text, stripLogPrefix: false);
    }

    private static string? CleanExcerpt(string? raw, bool stripLogPrefix)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        var text = raw.Trim();
        if (IsBullet(text))
            text = text[2..].TrimStart();
        else if (text.StartsWith("> ", StringComparison.Ordinal))
            text = text[2..].TrimStart();
        if (stripLogPrefix)
            text = StripWorkstreamLogPrefix(text);
        text = StripInlineMarkdown(text);
        text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length == 0 ? null : text;
    }

    // Strips leading "YYYY-MM-DD (machine): " or "YYYY-MM-DD: " from ws-log entries so the card shows the note itself.
    private static string StripWorkstreamLogPrefix(string text)
    {
        if (text.Length < 10 || !DateOnly.TryParseExact(text.AsSpan(0, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            return text;
        var rest = text.AsSpan(10).TrimStart();
        if (rest.StartsWith("("))
        {
            var close = rest.IndexOf(')');
            if (close > 0)
                rest = rest[(close + 1)..].TrimStart();
        }
        if (rest.StartsWith(":") || rest.StartsWith("—") || rest.StartsWith("-"))
            rest = rest[1..].TrimStart();
        return rest.Length > 0 ? rest.ToString() : text;
    }

    private static string StripInlineMarkdown(string text)
    {
        var output = new StringBuilder(text.Length);
        var i = 0;
        while (i < text.Length)
        {
            // [[slug|label]] or [[slug]] -> label / slug
            if (i + 1 < text.Length && text[i] == '[' && text[i + 1] == '[')
            {
                var close = text.IndexOf("]]", i + 2, StringComparison.Ordinal);
                if (close > i + 2)
                {
                    var inner = text.AsSpan(i + 2, close - i - 2);
                    var pipe = inner.IndexOf('|');
                    output.Append(pipe >= 0 ? inner[(pipe + 1)..] : inner);
                    i = close + 2;
                    continue;
                }
            }
            // [label](url) -> label
            if (text[i] == '[')
            {
                var closeBracket = text.IndexOf(']', i + 1);
                if (closeBracket > i + 1 && closeBracket + 1 < text.Length && text[closeBracket + 1] == '(')
                {
                    var closeParen = text.IndexOf(')', closeBracket + 2);
                    if (closeParen > closeBracket + 2)
                    {
                        output.Append(text.AsSpan(i + 1, closeBracket - i - 1));
                        i = closeParen + 1;
                        continue;
                    }
                }
            }
            if (text[i] == '`')
            {
                i++;
                continue;
            }
            if (i + 1 < text.Length && ((text[i] == '*' && text[i + 1] == '*') || (text[i] == '_' && text[i + 1] == '_')))
            {
                i += 2;
                continue;
            }
            output.Append(text[i++]);
        }
        return output.ToString();
    }

    // Each waiting candidate with the time of the commit that added its line; a line not yet committed counts from now.
    private async Task<IReadOnlyList<DayCandidate>> CandidatesAsync(CancellationToken cancellationToken)
    {
        var path = Path.Combine(memoryPath, "candidates.md");
        if (Load(path) is not { } text)
            return [];
        var list = CandidateList.Parse(text);
        if (list.Items.Count == 0)
            return [];
        var added = await LineTimesAsync(cancellationToken);
        var now = time.GetUtcNow();
        return list.Items
            .Select(item => new DayCandidate(item.Number, item.Section, item.Domain, item.Trigger, item.Tags?.ToString(), item.Text,
                added.TryGetValue(item.Line, out var at) ? at : now))
            .ToList();
    }

    // 0-based line of candidates.md -> when the commit that last changed it was authored.
    private async Task<Dictionary<int, DateTimeOffset>> LineTimesAsync(CancellationToken cancellationToken)
    {
        var times = new Dictionary<int, DateTimeOffset>();
        var git = new GitCli(memoryPath);
        if (!git.IsRepositoryRoot())
            return times;
        var (exitCode, output, _) = await git.TryRunAsync(cancellationToken, "blame", "--line-porcelain", "--", "candidates.md");
        if (exitCode != 0)
            return times;
        int? line = null;
        DateTimeOffset? at = null;
        var committed = true;
        foreach (var row in output.Split('\n'))
        {
            if (row.StartsWith('\t'))
            {
                if (line is { } number && at is { } time && committed)
                    times[number - 1] = time;
                line = null;
                at = null;
                committed = true;
            }
            else if (line is null)
            {
                var parts = row.Split(' ');
                if (parts.Length >= 3 && int.TryParse(parts[2], CultureInfo.InvariantCulture, out var final))
                {
                    line = final;
                    committed = parts[0].Any(c => c != '0');
                }
            }
            else if (row.StartsWith("author-time ", StringComparison.Ordinal) && long.TryParse(row["author-time ".Length..], CultureInfo.InvariantCulture, out var seconds))
            {
                at = DateTimeOffset.FromUnixTimeSeconds(seconds);
            }
        }
        return times;
    }

    private static string? Load(string path) => File.Exists(path) ? TextFile.Read(path)?.Text : null;
}
