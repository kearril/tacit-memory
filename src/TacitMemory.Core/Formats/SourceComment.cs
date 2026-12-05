using System.Text.RegularExpressions;
using TacitMemory.Core.Localization;

namespace TacitMemory.Core.Formats;

internal static class SourceComment
{
    private static readonly Regex Line = new(@"^\s*<!--\s*(?<inner>.*?)\s*-->\s*$", RegexOptions.CultureInvariant);

    private static readonly Regex Anywhere = new("<!--.*?-->", RegexOptions.CultureInvariant);

    private static readonly Regex Day = new(@"^(?<day>\d{4}-\d{2}-\d{2})(?:\s+|$)", RegexOptions.CultureInvariant);

    private static readonly Regex Machine = new(
        $@"^{Regex.Escape(StructureWords.On)}\s+(?<machine>\S+)(?:\s+|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex Quote = new(
        $@"^{Regex.Escape(StructureWords.Quote)}「(?<quote>.*)」$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public sealed record Parts(string? Date, string? Machine, string? Quote)
    {
        public SourceView? Source => Date is null && Quote is null ? null : new SourceView(Date, Quote);
    }

    public static bool IsComment(string line) => Line.IsMatch(line);

    public static SourceView? Parse(string line) => PartsOf(line)?.Source;

    public static Parts? PartsOf(string line)
    {
        var comment = Line.Match(line);
        if (!comment.Success)
            return null;
        var rest = comment.Groups["inner"].Value;
        var day = Day.Match(rest);
        var date = day.Success ? day.Groups["day"].Value : null;
        rest = (day.Success ? rest[day.Length..] : rest).Trim();
        var on = Machine.Match(rest);
        var machine = on.Success ? on.Groups["machine"].Value : null;
        rest = (on.Success ? rest[on.Length..] : rest).Trim();
        var quote = Quote.Match(rest);
        if (!quote.Success && rest.Length > 0)
            return null;
        var parts = new Parts(date, machine, quote.Success ? quote.Groups["quote"].Value : null);
        return parts is { Date: null, Machine: null, Quote: null } ? null : parts;
    }

    public static string Format(Parts parts)
    {
        var inner = new List<string>();
        if (parts.Date is not null)
            inner.Add(parts.Date);
        if (parts.Machine is not null)
            inner.Add($"{StructureWords.On} {parts.Machine}");
        if (parts.Quote is not null)
            inner.Add($"{StructureWords.Quote}「{parts.Quote}」");
        return $"  <!-- {string.Join(' ', inner)} -->";
    }

    public static IReadOnlyList<SourceCommentView> In(string markdown) =>
        [.. Anywhere.Matches(markdown)
            .Select(match => (Comment: match.Value, Source: Parse(match.Value)))
            .Where(found => found.Source is not null)
            .DistinctBy(found => found.Comment)
            .Select(found => new SourceCommentView(found.Comment, found.Source!))];

    public static (IReadOnlyList<string> Lines, IReadOnlyList<SourceView> Sources) Split(IEnumerable<string> continuation)
    {
        var lines = new List<string>();
        var sources = new List<SourceView>();
        foreach (var line in continuation)
        {
            if (Parse(line) is { } source)
                sources.Add(source);
            else if (!IsComment(line))
                lines.Add(line.Trim());
        }

        return (lines, sources);
    }
}
