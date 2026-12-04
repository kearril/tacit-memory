using System.Globalization;
using TacitMemory.Core.Index;
using TacitMemory.Core.Models;

namespace TacitMemory.Core.Decisions;

internal sealed record ChoiceOption<T>(string Text, T Target);

internal sealed record ChoiceQuestion<T>(string State, string Instructions, string NoneText, IReadOnlyList<ChoiceOption<T>> Options);

internal sealed record PreparedChoice<T>(ChoiceQuestion<T>? Question, UncheckedReason? Unchecked)
{
    public static PreparedChoice<T> Nothing { get; } = new(null, null);
}

internal enum UncheckedReason
{
    ModelUnavailable,
    Unconfigured,
    Budget,
}

internal sealed record JudgmentOutcome<T>(Tier? Tier, T? Target, UncheckedReason? Reason)
{
    public static JudgmentOutcome<T> NothingToAsk { get; } = new(Decisions.Tier.Unlikely, default, null);

    public static JudgmentOutcome<T> Unchecked(UncheckedReason reason) => new(null, default, reason);

    public T? Certain => Tier == Decisions.Tier.Certain ? Target : default;
}

internal enum Neighbours
{
    Elsewhere,
    PersonaEntries,
}

internal sealed record NumberedChoice<T>(
    string State, string Instructions, IReadOnlyDictionary<string, string> Options, IReadOnlyDictionary<string, T> Targets)
{
    public JudgmentOutcome<T> Outcome(IReadOnlyDictionary<string, double> probabilities, Threshold threshold)
    {
        var verdict = Judgment.Choice(probabilities, ChoiceJudge.NoneKey, threshold);
        var target = verdict.Option is null ? default : Targets[verdict.Option];
        return new JudgmentOutcome<T>(verdict.Tier, target, null);
    }
}

internal sealed class ChoiceJudge(MemoryIndex index, SystemOneDecisionModel decision)
{
    public const string NoneKey = "none";

    public bool Configured => decision.Configured;

    public ModelHealth Health => decision.Health;

    public static NumberedChoice<T> Number<T>(ChoiceQuestion<T> question)
    {
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        var targets = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (var option in question.Options)
        {
            var key = "o" + (texts.Count + 1).ToString(CultureInfo.InvariantCulture);
            texts[key] = option.Text;
            targets[key] = option.Target;
        }
        texts[NoneKey] = question.NoneText;
        return new NumberedChoice<T>(question.State, question.Instructions, texts, targets);
    }

    public void SyncPersonaEntries() => index.SyncJudgments();

    public Task<IReadOnlyDictionary<string, double>?> ProbabilitiesAsync<T>(NumberedChoice<T> choice, CancellationToken cancellationToken) =>
        decision.ChooseAsync(choice.State, choice.Instructions, choice.Options, cancellationToken);

    public async Task<JudgmentOutcome<T>> AskAsync<T>(
        Neighbours neighbours, Func<CancellationToken, Task<PreparedChoice<T>>> prepare, Threshold threshold, CancellationToken cancellationToken)
    {
        if (neighbours == Neighbours.PersonaEntries)
            SyncPersonaEntries();
        var prepared = await prepare(cancellationToken);
        if (prepared.Unchecked is { } reason)
            return JudgmentOutcome<T>.Unchecked(reason);
        if (prepared.Question is not { } question)
            return JudgmentOutcome<T>.NothingToAsk;
        if (!decision.Configured)
            return JudgmentOutcome<T>.Unchecked(UncheckedReason.Unconfigured);

        var choice = Number(question);
        var probabilities = await ProbabilitiesAsync(choice, cancellationToken);
        return probabilities is null
            ? JudgmentOutcome<T>.Unchecked(UncheckedReason.ModelUnavailable)
            : choice.Outcome(probabilities, threshold);
    }

    public static string? NoteOf(UncheckedReason? reason, bool embeddingFailed, string embeddingDown, string decisionDown) =>
        reason == UncheckedReason.ModelUnavailable ? embeddingFailed ? embeddingDown : decisionDown : null;

    public static UncheckedReason NoAnswerReason(bool configured) =>
        configured ? UncheckedReason.ModelUnavailable : UncheckedReason.Unconfigured;
}
