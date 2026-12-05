using TacitMemory.Core.Decisions;

namespace TacitMemory.Core.Consolidation;

internal sealed record Unanswered(int ModelUnavailable, int Unconfigured, int OutOfBudget)
{
    public static Unanswered Of(IEnumerable<UncheckedReason?> reasons)
    {
        var all = reasons.ToList();
        return new Unanswered(
            all.Count(reason => reason == UncheckedReason.ModelUnavailable),
            all.Count(reason => reason == UncheckedReason.Unconfigured),
            all.Count(reason => reason == UncheckedReason.Budget));
    }

    public string? Status(Func<int, string> modelUnavailable, Func<int, string> unconfigured, Func<int, string> outOfBudget)
    {
        var lines = new List<string>();
        if (ModelUnavailable > 0)
            lines.Add(modelUnavailable(ModelUnavailable));
        if (Unconfigured > 0)
            lines.Add(unconfigured(Unconfigured));
        if (OutOfBudget > 0)
            lines.Add(outOfBudget(OutOfBudget));
        return lines.Count == 0 ? null : string.Join('\n', lines);
    }
}
