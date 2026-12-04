using System.Globalization;
using System.Text.RegularExpressions;
using TacitMemory.Core.Localization;

namespace TacitMemory.Core.Recent;

internal enum SummaryKind
{
    Week,
    Month,
}

internal sealed record Summary(int Line, SummaryKind Kind, string Label, DateOnly First, DateOnly Last, string Body)
{
    public string Text => $"{Label}：{Body}";
}

internal static partial class SummaryLines
{
    public sealed record Shape(SummaryKind Kind, int Year, int Number, string Body);

    public static bool IsHeading(string line) =>
        line.TrimStart().StartsWith("## ", StringComparison.Ordinal) && StructureWords.Is(line.Trim()[3..].Trim(), StructureWords.Summary);

    public static int HeadingIndex(IReadOnlyList<string> lines)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            if (IsHeading(lines[i]))
                return i;
        }

        return -1;
    }

    public static bool[] InSection(IReadOnlyList<string> lines)
    {
        var mask = new bool[lines.Count];
        var inside = false;
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].StartsWith("## ", StringComparison.Ordinal))
                inside = IsHeading(lines[i]);
            mask[i] = inside;
        }

        return mask;
    }

    public static Shape? ShapeOf(string line)
    {
        var content = line.TrimEnd('\r');
        if (WeekLine().Match(content) is { Success: true } week && week.Groups["body"].Value.Trim() is { Length: > 0 } weekBody)
        {
            return new Shape(
                SummaryKind.Week,
                int.Parse(week.Groups["year"].Value, CultureInfo.InvariantCulture),
                int.Parse(week.Groups["number"].Value, CultureInfo.InvariantCulture),
                weekBody);
        }

        if (MonthLine().Match(content) is { Success: true } month && month.Groups["body"].Value.Trim() is { Length: > 0 } monthBody)
        {
            return new Shape(
                SummaryKind.Month,
                int.Parse(month.Groups["year"].Value, CultureInfo.InvariantCulture),
                int.Parse(month.Groups["number"].Value, CultureInfo.InvariantCulture),
                monthBody);
        }

        return null;
    }

    public static (string Label, DateOnly First, DateOnly Last)? PeriodOf(Shape shape)
    {
        if (shape.Year is < 1 or > 9998)
            return null;

        var year = shape.Year.ToString("0000", CultureInfo.InvariantCulture);
        if (shape.Kind == SummaryKind.Week)
        {
            if (shape.Number is < 1 || shape.Number > ISOWeek.GetWeeksInYear(shape.Year))
                return null;
            var monday = DateOnly.FromDateTime(ISOWeek.ToDateTime(shape.Year, shape.Number, DayOfWeek.Monday));
            return ($"{year}-W{shape.Number:00}", monday, monday.AddDays(6));
        }

        if (shape.Number is < 1 or > 12)
            return null;
        var first = new DateOnly(shape.Year, shape.Number, 1);
        return ($"{year}-{shape.Number:00}", first, new DateOnly(shape.Year, shape.Number, DateTime.DaysInMonth(shape.Year, shape.Number)));
    }

    public static Summary? Parse(int line, string text)
    {
        if (ShapeOf(text) is not { } shape || PeriodOf(shape) is not { } period)
            return null;
        return new Summary(line, shape.Kind, period.Label, period.First, period.Last, shape.Body);
    }

    public static List<Summary> All(string text)
    {
        var lines = text.Split('\n');
        var inSection = InSection(lines);
        var result = new List<Summary>();
        for (var index = 0; index < lines.Length; index++)
        {
            if (inSection[index] && Parse(index, lines[index].TrimEnd('\r')) is { } summary)
                result.Add(summary);
        }

        return result;
    }

    public static (string Label, DateOnly First, DateOnly Last) WeekOf(DateOnly day)
    {
        var date = day.ToDateTime(TimeOnly.MinValue);
        var year = ISOWeek.GetYear(date);
        var week = ISOWeek.GetWeekOfYear(date);
        var monday = DateOnly.FromDateTime(ISOWeek.ToDateTime(year, week, DayOfWeek.Monday));
        return ($"{year:0000}-W{week:00}", monday, monday.AddDays(6));
    }

    public static string MonthLabelOf(DateOnly day) => day.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    public static DateOnly FileMonthOfWeek(DateOnly monday)
    {
        var thursday = monday.AddDays(3);
        return new DateOnly(thursday.Year, thursday.Month, 1);
    }

    [GeneratedRegex(@"^- (?<year>\d{4})-W(?<number>\d{2})[：:](?<body>.*)$")]
    private static partial Regex WeekLine();

    [GeneratedRegex(@"^- (?<year>\d{4})-(?<number>\d{2})[：:](?<body>.*)$")]
    private static partial Regex MonthLine();
}
