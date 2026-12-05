using System.Globalization;
using System.Text.RegularExpressions;
using TacitMemory.Core.Formats;
using TacitMemory.Core.Injection;
using TacitMemory.Core.Pages;

namespace TacitMemory.Core.Recent;

internal static class RecentFile
{
    public static (string Text, int Line) Insert(string text, DateOnly day, IReadOnlyList<string> entry)
    {
        var cr = TextFile.CarriageReturnOf(text);
        var lines = text.Split('\n').ToList();
        if (lines[^1].Length == 0)
            lines.RemoveAt(lines.Count - 1);

        var heading = $"## {day:yyyy-MM-dd}";
        var headingAt = lines.FindIndex(line => line.TrimEnd('\r') == heading);
        int at;
        if (headingAt < 0 && SummaryLines.HeadingIndex(lines) is var summaryAt and >= 0)
        {
            // The new day goes above the summary section, which stays at the end of the file, with a blank line between.
            var before = summaryAt;
            while (before > 0 && lines[before - 1].Trim().Length == 0)
                before--;
            var block = new List<string>();
            if (before > 0)
                block.Add(cr);
            block.Add(heading + cr);
            at = before + block.Count;
            block.AddRange(entry.Select(line => line + cr));
            if (before == summaryAt)
                block.Add(cr);
            lines.InsertRange(before, block);
            return (string.Concat(lines.Select(line => line + "\n")), at);
        }

        if (headingAt < 0)
        {
            lines.Add(heading + cr);
            at = lines.Count;
        }
        else
        {
            var end = headingAt + 1;
            while (end < lines.Count && !lines[end].StartsWith("## ", StringComparison.Ordinal))
                end++;
            at = headingAt + 1;
            for (var i = headingAt + 1; i < end; i++)
            {
                if (lines[i].Trim().Length > 0)
                    at = i + 1;
            }
        }

        lines.InsertRange(at, entry.Select(line => line + cr));
        return (string.Concat(lines.Select(line => line + "\n")), at);
    }

    public static string CodeAt(string text, int line) => CodesByLine(text)[line];

    private static Dictionary<int, string> CodesByLine(string text)
    {
        var lines = text.Split('\n');
        var inSummary = SummaryLines.InSection(lines);
        var entries = lines
            .Select((content, index) => (Body: content.TrimEnd('\r'), Index: index))
            .Where(entry => !inSummary[entry.Index] && entry.Body.StartsWith("- ", StringComparison.Ordinal))
            .ToList();
        var codes = ShortCode.For(entries.Select(entry => ShortCode.Normalize(entry.Body[2..])));
        return entries
            .Select((entry, position) => (Line: entry.Index, Code: codes[position]))
            .ToDictionary(item => item.Line, item => item.Code);
    }

    public sealed record Activity(int Line, DateOnly Day, string? Workstream, string Body, string Code, string? Machine)
    {
        public string Labeled => Label(Workstream) + Body;

        public string MachineAfterDate => Machine is null ? "" : $"({Machine}) ";
    }

    public static List<Activity> Activities(string text)
    {
        var codes = CodesByLine(text);
        var lines = text.Split('\n');
        var result = new List<Activity>();
        DateOnly? day = null;
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index].TrimEnd('\r');
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                day = DateOnly.TryParseExact(line[3..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
                    ? parsed
                    : null;
                continue;
            }

            if (day is not { } date || !line.StartsWith("- ", StringComparison.Ordinal))
                continue;
            var (workstream, body) = SplitLabel(line[2..]);
            if (body.Length > 0)
                result.Add(new Activity(index, date, workstream, body, codes[index], CommentAt(lines, index + 1)?.Machine));
        }

        return result;
    }

    public static bool IsMonthFileName(string name) => Regex.IsMatch(name, @"^[0-9]{4}-[0-9]{2}\.md$");

    public static string Label(string? workstream) => workstream is null ? "" : $"[{workstream}] ";

    public static List<(string RelativePath, string FullPath)> MonthFiles(string memoryPath)
    {
        var folder = MemoryLayout.Full(memoryPath, MemoryLayout.Recent);
        if (!Directory.Exists(folder))
            return [];

        return Directory.EnumerateFiles(folder, "*.md", SearchOption.TopDirectoryOnly)
            .Where(file => IsMonthFileName(Path.GetFileName(file)))
            .OrderBy(file => Path.GetFileName(file), StringComparer.Ordinal)
            .Select(file => (MemoryLayout.In(MemoryLayout.Recent, Path.GetFileName(file)), file))
            .ToList();
    }

    public static List<Activity> AllActivities(string memoryPath)
    {
        var activities = new List<Activity>();
        foreach (var (_, file) in MonthFiles(memoryPath))
        {
            if (TextFile.Read(file) is { } read)
                activities.AddRange(Activities(read.Text));
        }

        return activities;
    }

    private static (string? Workstream, string Body) SplitLabel(string content)
    {
        var close = content.IndexOf("] ", StringComparison.Ordinal);
        if (content.StartsWith('[') && close > 1 && PageId.IsWorkstreamName(content[1..close]))
            return (content[1..close], content[(close + 2)..].Trim());
        return (null, content.Trim());
    }

    public static List<Activity> ActivitiesOn(string text, DateOnly day) =>
        Activities(text).Where(activity => activity.Day == day).ToList();

    public static string Replace(string text, int line, string entry, string comment)
    {
        var cr = TextFile.CarriageReturnOf(text);
        var lines = text.Split('\n').ToList();
        var span = CommentAt(lines, line + 1) is null ? 1 : 2;
        lines.RemoveRange(line, span);
        lines.InsertRange(line, [entry + cr, comment + cr]);
        return string.Join('\n', lines);
    }

    public static SourceComment.Parts? CommentAt(IReadOnlyList<string> lines, int index)
    {
        if (index >= lines.Count)
            return null;
        var line = lines[index].TrimEnd('\r');
        return line.StartsWith(' ') || line.StartsWith('\t') ? SourceComment.PartsOf(line) : null;
    }
}
