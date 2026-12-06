using System.Globalization;
using TacitMemory.Core.Documents;
using TacitMemory.Core.Index;
using TacitMemory.Core.Search;

namespace TacitMemory.Core.Writing;

/// <summary>The embedding model as the writers call it: a vector per text, or null when the model does not answer.</summary>
internal delegate Task<float[][]?> Embed(IReadOnlyList<string> texts, CancellationToken cancellationToken);

/// <summary>The decision model's choice question: a probability per option key, or null when the model does not answer.</summary>
internal delegate Task<IReadOnlyDictionary<string, double>?> Decide(
    string state, string instructions, IReadOnlyDictionary<string, string> options, CancellationToken cancellationToken);

/// <summary>An existing entry the new one may repeat: a page (label "page &lt;slug&gt;") or a persona rule or candidate.</summary>
internal sealed record SimilarEntry(string Label, string Text, double Probability);

internal enum GateVerdict
{
    New,
    Similar,
    DecisionDown,
}

internal sealed record GateResult(GateVerdict Verdict, IReadOnlyList<SimilarEntry> Similar);

/// <summary>
/// The one-step duplicate check before a new page or rule: the five most similar existing entries and "none" go to the
/// decision model once. A likely duplicate is not written; the main session decides what to do with the list. Nothing is
/// rewritten or deprecated here.
/// </summary>
internal sealed class Gatekeeper(SearchIndex index, Embed embed, Decide decide)
{
    /// <summary>
    /// Provisional: the retrieval abstain threshold reused. It answers a different question and is to be calibrated
    /// (v2-02 §5) before it is fixed.
    /// </summary>
    public const double NoneThreshold = 0.75;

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

    /// <summary>
    /// Compares a rule with the rules and candidates of the same scope (global or its domain), leaving out those whose tags
    /// can never apply together with its own.
    /// </summary>
    public async Task<GateResult> CheckRuleAsync(RuleInput rule, PersonaText persona, CandidateList candidates, CancellationToken cancellationToken)
    {
        var sections = rule.Domain is null ? persona.Sections : persona.Domain(rule.Domain)?.Sections ?? [];
        var existing = sections
            .SelectMany(section => section.Rules.Select(entry => (Label: $"{Where(rule.Domain, section.Name)} rule", entry.Tags, entry.Text)))
            .Concat(candidates.Items.Where(candidate => candidate.Domain == rule.Domain)
                .Select(candidate => (Label: $"{Where(rule.Domain, candidate.Section)} candidate {candidate.Number.ToString(CultureInfo.InvariantCulture)}", candidate.Tags, candidate.Text)))
            .Where(entry => ApplyTags.Overlap(entry.Tags, rule.Tags))
            .Select(entry => (entry.Label, Text: (entry.Tags is null ? "" : entry.Tags + " ") + entry.Text))
            .ToList();
        if (existing.Count == 0)
            return new GateResult(GateVerdict.New, []);

        var state = $"New rule for {Where(rule.Domain, rule.Section)}: {(rule.Tags is null ? "" : rule.Tags + " ")}{rule.Text}";
        var ranked = await RankAsync(state, existing.Select(entry => entry.Text).ToList(), cancellationToken);
        var options = ranked.Take(Options).Select(i => existing[i]).Select(entry => (entry.Label, $"[{entry.Label}] {entry.Text}")).ToList();
        return await AskAsync(state, options, cancellationToken);
    }

    private static string Where(string? domain, string section) => domain is null ? section : $"{section} @{domain}";

    // Nearest by vector; with the embedding model down, by shared full-text terms, and only those sharing any.
    private async Task<IReadOnlyList<int>> RankAsync(string query, IReadOnlyList<string> texts, CancellationToken cancellationToken)
    {
        if (await embed([query, .. texts], cancellationToken) is { } vectors && vectors.Length == texts.Count + 1)
            return Enumerable.Range(0, texts.Count).OrderByDescending(i => Cosine(vectors[0], vectors[i + 1])).ThenBy(i => i).ToList();
        var terms = Terms(query);
        return Enumerable.Range(0, texts.Count)
            .Select(i => (Index: i, Shared: Terms(texts[i]).Count(terms.Contains)))
            .Where(item => item.Shared > 0)
            .OrderByDescending(item => item.Shared)
            .ThenBy(item => item.Index)
            .Select(item => item.Index)
            .ToList();
    }

    private static HashSet<string> Terms(string text) =>
        IndexText.ForIndex(text.ToLowerInvariant()).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);

    private static double Cosine(float[] a, float[] b)
    {
        double dot = 0, na = 0, nb = 0;
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            dot += a[i] * b[i];
            na += a[i] * a[i];
            nb += b[i] * b[i];
        }

        return na == 0 || nb == 0 ? 0 : dot / Math.Sqrt(na * nb);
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
