using TacitMemory.Core.Decisions;

namespace TacitMemory.Core.Consolidation;

internal sealed record PairFinding<T>(T First, T Second, Tier Tier);

internal sealed class PairFindings<T>(Func<T, string> keyOf)
{
    private readonly List<PairFinding<T>> _pairs = [];
    private readonly Dictionary<(string, string), int> _at = [];

    public IReadOnlyList<PairFinding<T>> Pairs => _pairs;

    public void Add(T first, T second, Tier tier)
    {
        var (a, b) = (keyOf(first), keyOf(second));
        var key = string.CompareOrdinal(a, b) <= 0 ? (a, b) : (b, a);
        if (!_at.TryGetValue(key, out var at))
        {
            _at[key] = _pairs.Count;
            _pairs.Add(new PairFinding<T>(first, second, tier));
        }
        else if (tier == Tier.Certain && _pairs[at].Tier != Tier.Certain)
        {
            _pairs[at] = _pairs[at] with { Tier = Tier.Certain };
        }
    }
}
