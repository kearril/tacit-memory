using System.Globalization;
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

/// <summary>A service write of the day: <see cref="Kind"/> is the write's op name, <see cref="Target"/> the page slug or workstream name it changed.</summary>
internal sealed record DayWrite(DateTimeOffset At, string Kind, string? Target, string? Title);

internal sealed record DayCandidate(int Number, string Section, string? Domain, string? Trigger, string? Tags, string Text, DateTimeOffset Added);

internal sealed record ActivityDay(DateOnly Date, IReadOnlyList<DaySession> Sessions, IReadOnlyList<DayWrite> Writes, IReadOnlyList<DayCandidate> Candidates);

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
        var candidates = (await CandidatesAsync(cancellationToken)).Where(candidate => candidate.Added >= start && candidate.Added < end).ToList();
        return new ActivityDay(date, sessions, writes, candidates);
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

    private async Task<IReadOnlyList<DayWrite>> WritesAsync(DateTimeOffset start, DateTimeOffset end, CancellationToken cancellationToken)
    {
        var git = new GitCli(memoryPath);
        if (!git.IsRepositoryRoot())
            return [];
        // git filters by commit date, which a rebase moves later, even days later for writes made offline; the author
        // date, when the write was made, decides the day. So only the start bounds the log, with room for clock skew.
        var since = start.AddDays(-2).ToString("O", CultureInfo.InvariantCulture);
        var (exitCode, output, _) = await git.TryRunAsync(cancellationToken,
            "log", $"--since={since}", $"--format=%aI%x1f%s%x1f%(trailers:key={WriteOp.Trailer},valueonly,separator=%x2C)%x1e");
        // A repository without commits has no log.
        if (exitCode != 0)
            return [];
        var writes = new List<DayWrite>();
        foreach (var record in output.Split('\x1e', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = record.Trim('\n').Split('\x1f');
            if (fields.Length < 3 || fields[2].Trim().Length == 0
                || !DateTimeOffset.TryParse(fields[0], CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
                || at < start || at >= end
                || Write(fields[1], at) is not { } write)
                continue;
            writes.Add(write);
        }
        return writes.OrderBy(write => write.At).ToList();
    }

    private DayWrite? Write(string subject, DateTimeOffset at)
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
            var title = kind is WriteOp.PageNew or WriteOp.PageUpdate or WriteOp.PageSupersede && target is not null && Markdown.IsSlug(target)
                && Load(Path.Combine(memoryPath, "pages", target + ".md")) is { } page
                ? PageText.Parse(page).Title
                : null;
            return new DayWrite(at, kind, target, title);
        }
        return null;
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
