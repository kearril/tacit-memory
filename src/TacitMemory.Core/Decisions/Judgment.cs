namespace TacitMemory.Core.Decisions;

internal enum Tier
{
    Certain,

    Uncertain,

    Unlikely,
}

internal sealed record ChoiceVerdict(Tier Tier, string? Option);

internal static class Judgment
{
    public static readonly Threshold SamePreference = new(Certain: 0.85, Unlikely: 0.25);

    public static readonly Threshold SamePage = new(Certain: 0.85, Unlikely: 0.25);

    public static readonly Threshold SameTopic = new(Certain: 0.85, Unlikely: 0.25);

    public static readonly Threshold RuleConflict = new(Certain: 0.85, Unlikely: 0.25);

    public static ChoiceVerdict Choice(IReadOnlyDictionary<string, double> probabilities, string noneOption, Threshold threshold)
    {
        var best = probabilities.Where(option => option.Key != noneOption).MaxBy(option => option.Value);
        if (best.Key is null || probabilities.GetValueOrDefault(noneOption) >= best.Value)
            return new ChoiceVerdict(Tier.Unlikely, null);
        if (best.Value >= threshold.Certain)
            return new ChoiceVerdict(Tier.Certain, best.Key);
        return best.Value <= threshold.Unlikely ? new ChoiceVerdict(Tier.Unlikely, null) : new ChoiceVerdict(Tier.Uncertain, best.Key);
    }
}
