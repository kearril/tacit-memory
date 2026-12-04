using System.Globalization;
using TacitMemory.Core.Configuration;
using TacitMemory.Core.Index;

namespace TacitMemory.Core.Retrieval;

internal sealed record SearchRequest(string? Query, string? Workstream, string? From, string? To, string? Kind, RetrievalOverrides Overrides);

internal enum SearchFault
{
    QueryMissing,
    DateInvalid,
    DatesReversed,
    KindInvalid,
    OutOfRange,
}

internal sealed record SearchProblem(string Parameter, SearchFault Fault, string? Given = null, double Min = 0, double Max = 0);

internal sealed record RecallSearch(string Query, IndexFilter Filter, RetrievalOverrides Overrides)
{
    public static (RecallSearch? Search, IReadOnlyList<SearchProblem> Problems) Check(SearchRequest request)
    {
        var problems = new List<SearchProblem>();
        if (string.IsNullOrWhiteSpace(request.Query))
            problems.Add(new SearchProblem("query", SearchFault.QueryMissing));
        var (from, to) = Dates(request.From, request.To, problems);

        var kind = string.IsNullOrWhiteSpace(request.Kind) ? null : request.Kind.Trim();
        if (kind is not (null or ToolValues.RecallKinds.Pages or ToolValues.RecallKinds.Activities))
            problems.Add(new SearchProblem("kind", SearchFault.KindInvalid, kind));

        InRange(request.Overrides.MinRerankScore, "minRerankScore", ConfigKeys.MinRerankScore, problems);
        InRange(request.Overrides.TopK, "topK", ConfigKeys.TopK, problems);
        InRange(request.Overrides.Candidates, "candidates", ConfigKeys.Candidates, problems);
        if (problems.Count > 0)
            return (null, problems);

        var workstream = string.IsNullOrWhiteSpace(request.Workstream) ? null : request.Workstream.Trim().ToLowerInvariant();
        var activities = kind switch { ToolValues.RecallKinds.Activities => true, ToolValues.RecallKinds.Pages => false, _ => (bool?)null };
        return (new RecallSearch(request.Query!, new IndexFilter(workstream, from, to, activities), request.Overrides), []);
    }

    public static (DateOnly? From, DateOnly? To) Dates(string? from, string? to, List<SearchProblem> problems)
    {
        var first = Date(from, "from", problems);
        var last = Date(to, "to", problems);
        if (first > last)
            problems.Add(new SearchProblem("to", SearchFault.DatesReversed));
        return (first, last);
    }

    private static DateOnly? Date(string? raw, string name, List<SearchProblem> problems)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        if (DateOnly.TryParseExact(raw.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return date;
        problems.Add(new SearchProblem(name, SearchFault.DateInvalid, raw));
        return null;
    }

    private static void InRange(double? value, string name, ConfigEntry range, List<SearchProblem> problems)
    {
        if (value is { } given && (given < range.Min || given > range.Max))
            problems.Add(new SearchProblem(name, SearchFault.OutOfRange, null, range.Min!.Value, range.Max!.Value));
    }
}
