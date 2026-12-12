using System.Globalization;
using TacitMemory.Core.Search;

namespace TacitMemory.Core.Writing;

/// <summary>An existing page the new one may repeat (label "page &lt;slug&gt;").</summary>
internal sealed record SimilarEntry(string Label, string Text, double Probability);

internal enum GateVerdict
{
    New,
    Similar,
    DecisionDown,
}

internal sealed record GateResult(GateVerdict Verdict, IReadOnlyList<SimilarEntry> Similar);

/// <summary>
/// The one-step duplicate check before a new page: the five most similar existing pages and "none" go to the
/// decision model once. A likely duplicate is not written; the main session decides what to do with the list. Nothing is
/// rewritten or deprecated here.
/// </summary>
internal sealed class Gatekeeper(SearchIndex index, Embed embed, Decide decide)
{
    /// <summary>
    /// Calibrated on real decision-model scores (32 pairs: true duplicates/conflicts all scored P(none) &lt;= 0.03;
    /// 0.50 gave 0% missed duplicates and 6.2% false blocks vs. 37.5% at 0.75).
    /// </summary>
    public const double NoneThreshold = 0.50;

    public const int Options = 5;

    private const int QueryLength = 2000;

    public const string Instructions =
        "The state is a new entry for a personal memory. Each option is an existing entry. Choose the existing entry that the "
        + "new one repeats, largely overlaps, or contradicts. If the new entry is about a separate matter, choose none.";

    public const string NoneText = "None of the existing entries: the new entry is about a separate matter.";

    public async Task<GateResult> CheckPageAsync(string slug, string title, string body, CancellationToken cancellationToken)
    {
        var state = $"New page: {title}\n\n{body.Trim()}";
        var query = state.Length <= QueryLength ? state : state[..QueryLength];
        var vector = (await embed([query], cancellationToken))?[0];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var options = index.Search(Layers.Page, query, vector, new SearchFilter(ActiveOnly: true, Except: slug))
            .Where(hit => seen.Add(hit.Source))
            .Take(Options)
            .Select(hit => ("page " + hit.Source, $"[page {hit.Source}] {index.Title(hit.Source)}\n{hit.Text}"))
            .ToList();
        return await AskAsync(state, options, cancellationToken);
    }

    private async Task<GateResult> AskAsync(string state, IReadOnlyList<(string Label, string Text)> candidates, CancellationToken cancellationToken)
    {
        if (candidates.Count == 0)
            return new GateResult(GateVerdict.New, []);
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < candidates.Count; i++)
            options["o" + (i + 1).ToString(CultureInfo.InvariantCulture)] = candidates[i].Text;
        options["none"] = NoneText;

        if (await decide(state, Instructions, options, cancellationToken) is not { } probabilities)
            return new GateResult(GateVerdict.DecisionDown, []);
        if (probabilities.GetValueOrDefault("none") >= NoneThreshold)
            return new GateResult(GateVerdict.New, []);
        var similar = candidates
            .Select((candidate, i) => new SimilarEntry(candidate.Label, candidate.Text, probabilities.GetValueOrDefault("o" + (i + 1).ToString(CultureInfo.InvariantCulture))))
            .OrderByDescending(entry => entry.Probability)
            .ToList();
        return new GateResult(GateVerdict.Similar, similar);
    }
}
