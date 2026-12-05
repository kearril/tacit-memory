using System.Globalization;
using TacitMemory.Core.Index;
using TacitMemory.Core.Injection;
using TacitMemory.Core.Pages;
using TacitMemory.Core.Persona;
using TacitMemory.Core.Recent;
using TacitMemory.Core.Workstreams;

namespace TacitMemory.Core.Retrieval;

internal sealed class WorkstreamBrief(TacitConfig config, MemoryIndex index)
{
    private const int ListedActivities = 3;

    private const string DecisionsHeading = "Decisions";
    private const string IncidentsHeading = "Incidents";
    private const string WorkHeading = "Work";
    private const string EntitiesHeading = "Entities";
    private const string UntypedHeading = "Untyped";

    public (string Text, IReadOnlyList<PageId> Listed) Compose(Parts parts)
    {
        var limit = config.Limits.Brief;
        var shown = new HashSet<Entry>(parts.Entries);
        var omitted = 0;
        var text = Render(parts, shown, omitted, limit);
        // Only the page index is shortened: the oldest entries go first, until the brief fits or none is left.
        foreach (var oldest in parts.Entries.AsEnumerable().Reverse())
        {
            if (text.Length <= limit)
                break;
            shown.Remove(oldest);
            omitted++;
            text = Render(parts, shown, omitted, limit);
        }

        text = CutAtLimit(text, limit);
        var listed = shown.Select(entry => entry.Id).Concat(parts.Overturned).Concat(parts.OpenItems.Select(item => item.Id)).Distinct().ToList();
        return (text, listed);
    }

    public Parts? Gather(string workstream, DateOnly? from, DateOnly? to)
    {
        var pages = PageEntries(workstream, from, to);
        var activities = ActivitiesOf(workstream, from, to);
        // An established workstream has its background to say even when it has no pages or activities yet.
        var established = WorkstreamFile.Established(config.MemoryPath).FirstOrDefault(entry => entry.Name == workstream);
        if (pages.Count == 0 && activities.Count == 0 && established is null)
            return null;

        // Overturned decisions are identifiers only: they are never listed as entries, so truncation does not touch them.
        var superseded = index.SupersededPages();
        var entries = pages.Where(entry => !IsOverturned(entry, superseded)).ToList();
        var overturned = pages.Where(entry => IsOverturned(entry, superseded)).Select(entry => entry.Id).ToList();
        var recent = activities.AsEnumerable().Reverse().OrderByDescending(activity => activity.Day).Take(ListedActivities).ToList();
        return new Parts(
            workstream, established?.Background, established?.Recent, Conventions(workstream), OpenItems(pages), entries, overturned, recent,
            LatestWeekSummary(activities));
    }

    public sealed record Entry(PageId Id, PageDocument Document, DateOnly? Changed, long Uses, string? LastUse);

    public sealed record OpenItem(PageId Id, IReadOnlyList<string> Lines);

    public sealed record Parts(
        string Workstream,
        string? Background,
        string? Recent,
        PersonaBlock? Conventions,
        IReadOnlyList<OpenItem> OpenItems,
        IReadOnlyList<Entry> Entries,
        IReadOnlyList<PageId> Overturned,
        IReadOnlyList<RecentFile.Activity> Activities,
        Summary? Summary);

    private List<Entry> PageEntries(string workstream, DateOnly? from, DateOnly? to)
    {
        var folder = MemoryLayout.Full(config.MemoryPath, MemoryLayout.WorkstreamPages(workstream));
        if (!Directory.Exists(folder))
            return [];

        var uses = index.PageUsages().ToDictionary(row => row.Page, StringComparer.Ordinal);
        var entries = new List<Entry>();
        foreach (var file in Directory.EnumerateFiles(folder, "*.md", SearchOption.TopDirectoryOnly))
        {
            if (!PageId.TryParse($"{workstream}/{Path.GetFileNameWithoutExtension(file)}", out var id, out _))
                continue;
            if (PageDocument.TryLoad(config.MemoryPath, id) is not { } document || !InRange(document.Header, from, to))
                continue;

            index.SyncPage(id);
            var changes = index.SectionChanges(id);
            var changed = changes.Count > 0 ? changes.Values.Max() : document.Header.Last;
            var use = uses.GetValueOrDefault(id.ToString());
            entries.Add(new Entry(id, document, changed, use?.Count ?? 0, use?.Last));
        }

        return entries
            .OrderByDescending(entry => entry.Changed ?? DateOnly.MinValue)
            .ThenByDescending(entry => entry.Uses)
            .ThenBy(entry => entry.Id.ToString(), StringComparer.Ordinal)
            .ToList();
    }

    private static bool InRange(PageHeader header, DateOnly? from, DateOnly? to) =>
        (from is null || (header.Last is { } last && last >= from))
        && (to is null || (header.First is { } first && first <= to));

    private List<RecentFile.Activity> ActivitiesOf(string workstream, DateOnly? from, DateOnly? to)
    {
        return RecentFile.AllActivities(config.MemoryPath)
            .Where(activity =>
                activity.Workstream == workstream
                && (from is null || activity.Day >= from)
                && (to is null || activity.Day <= to))
            .ToList();
    }

    private PersonaBlock? Conventions(string workstream) =>
        PersonaDocument.Read(MemoryLayout.Full(config.MemoryPath, MemoryLayout.Persona))?.BlockOf(new PersonaScope(PersonaScopeKind.Workstream, workstream));

    private static List<string> ConventionLines(PersonaBlock? block) =>
        block is null
            ? []
            : block.Entries
                .SelectMany(item => new[] { "- " + item.Text }.Concat(item.ContinuationWithoutComments.Select(line => "  " + line.Trim())))
                .ToList();

    private static IReadOnlyList<OpenItem> OpenItems(IEnumerable<Entry> entries) =>
        entries
            .Where(entry => entry.Document.Header.Type == ToolValues.PageTypes.Work && entry.Document.Leftovers is not null)
            .Select(entry => new OpenItem(entry.Id, Lines(entry.Document.Leftovers!.Body)))
            .Where(item => item.Lines.Count > 0)
            .ToList();

    private static bool IsOverturned(Entry entry, HashSet<string> superseded) =>
        entry.Document.Header.Type == ToolValues.PageTypes.Decision
        && (entry.Document.HasOverturnedSection || superseded.Contains(entry.Id.ToString()));

    private static string GroupOf(PageDocument document) => document.Header.Type switch
    {
        ToolValues.PageTypes.Decision => DecisionsHeading,
        ToolValues.PageTypes.Incident => IncidentsHeading,
        ToolValues.PageTypes.Work => WorkHeading,
        ToolValues.PageTypes.Entity => EntitiesHeading,
        _ => UntypedHeading,
    };

    private Summary? LatestWeekSummary(IReadOnlyList<RecentFile.Activity> activities)
    {
        var weeks = activities.Select(activity => SummaryLines.WeekOf(activity.Day).Label).ToHashSet(StringComparer.Ordinal);
        Summary? latest = null;
        foreach (var (_, file) in RecentFile.MonthFiles(config.MemoryPath))
        {
            if (TextFile.Read(file) is not { } read)
                continue;
            foreach (var summary in SummaryLines.All(read.Text))
            {
                if (summary.Kind == SummaryKind.Week && weeks.Contains(summary.Label) && (latest is null || summary.First > latest.First))
                    latest = summary;
            }
        }

        return latest;
    }

    private static string Render(Parts parts, HashSet<Entry> shown, int omitted, int limit)
    {
        var header = $"Workstream brief: {parts.Workstream}";
        if (parts.Background is not null)
            header += "\nBackground: " + parts.Background;
        if (parts.Recent is not null)
            header += "\nRecent: " + parts.Recent;
        var blocks = new List<string> { header };
        var conventions = ConventionLines(parts.Conventions);
        if (conventions.Count > 0)
            blocks.Add(Block("Conventions:", conventions));

        if (parts.OpenItems.Count > 0)
        {
            var open = parts.OpenItems.SelectMany(item => new[] { "- " + item.Id }.Concat(item.Lines.Select(line => "  " + line)));
            blocks.Add(Block("Open items:", open.ToList()));
        }

        var directory = DirectoryLines(parts, shown);
        if (omitted > 0)
            directory.Add($"{omitted} page entries omitted (oldest first; limits.brief is {limit} characters).");
        if (directory.Count > 0)
            blocks.Add(string.Join('\n', directory));

        if (parts.Activities.Count > 0)
            blocks.Add(Block("Recent activities:", parts.Activities.Select(activity =>
                $"- {activity.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} {activity.MachineAfterDate}[{activity.Code}] {activity.Body}").ToList()));

        if (parts.Summary is not null)
            blocks.Add(Block("Latest weekly summary:", ["- " + parts.Summary.Text]));

        return string.Join("\n\n", blocks);
    }

    private static List<string> DirectoryLines(Parts parts, HashSet<Entry> shown)
    {
        var lines = new List<string>();
        var groups = new[] { DecisionsHeading, IncidentsHeading, WorkHeading, EntitiesHeading, UntypedHeading };
        foreach (var group in groups)
        {
            var members = parts.Entries.Where(entry => shown.Contains(entry) && GroupOf(entry.Document) == group).ToList();
            var overturned = group == DecisionsHeading ? parts.Overturned : [];
            if (members.Count == 0 && overturned.Count == 0)
                continue;

            lines.Add(group + ":");
            lines.AddRange(members.Select(Describe));
            if (overturned.Count > 0)
                lines.Add("Overturned: " + string.Join(", ", overturned.Select(id => id.ToString())));
        }

        return lines;
    }

    private static string Describe(Entry entry)
    {
        var header = entry.Document.Header;
        var aliases = header.Aliases.Count > 0 ? $" (aliases: {string.Join(", ", header.Aliases)})" : "";
        var changed = entry.Changed is { } date ? $" (last changed {date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)})" : "";
        return $"- {entry.Id}: {header.Title}{aliases}{changed}";
    }

    private static string Block(string heading, IReadOnlyList<string> lines) => heading + "\n" + string.Join('\n', lines);

    private static List<string> Lines(string body) =>
        body.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Trim().Length > 0).ToList();

    private static string CutAtLimit(string text, int limit)
    {
        if (text.Length <= limit)
            return text;

        var note = $"Brief cut at limits.brief ({limit} characters).";
        var keep = Math.Max(0, limit - note.Length - 1);
        if (keep == 0)
            return note[..Math.Min(note.Length, limit)];
        if (char.IsHighSurrogate(text[keep - 1]))
            keep--;
        return text[..keep] + "\n" + note;
    }
}
