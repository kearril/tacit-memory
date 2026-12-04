using TacitMemory.Core.Decisions;
using TacitMemory.Core.Index;
using TacitMemory.Core.Models;

namespace TacitMemory.Core.Persona;

internal sealed record PreferenceMatch(string Kind, PersonaSection Section, string Text, PersonaScope Scope);

internal sealed record SamePreferenceVerdict(PreferenceMatch? Same, string? Note);

internal sealed class SamePreferenceCheck(TacitConfig config, MemoryIndex index, EmbeddingModel embedding, VectorSync vectors, ChoiceJudge judge)
{
    public const int OtherOptions = 9;

    public static readonly string[] Sources = [SourceKinds.Persona, SourceKinds.Candidates];

    public const string DecisionDown =
        "Note: the decision model is unavailable, so whether this preference is already a candidate, on the rejection list or in the persona was not checked.";

    public const string EmbeddingDown =
        "Note: the embedding model is unavailable, so whether this preference is already a candidate, on the rejection list or in the persona was not checked.";

    internal const string Instructions =
        "The state is a new preference or working rule proposed from a conversation, with its section in brackets. "
        + "Each option is an existing entry, with its source and section in brackets: candidate (a pending preference not yet confirmed), "
        + "rejected (a preference the user declined), or persona (a confirmed entry of the user's persona file). "
        + "Entries are kept as written, in whatever language they are in. "
        + "Choose the option if it states the same preference or rule as the new one: the same thing asked for, even if phrased differently. "
        + "Entries on the same topic that ask for different things are different, and so are opposite preferences. "
        + "If no option states the same preference or rule, choose the none option. Answer with the option key only.";

    internal const string NoneText = "None of the options states the same preference or rule as the new one.";

    private const int OptionLength = 250;

    internal static string OptionText(string kind, PersonaScope scope, PersonaSection section, string text)
    {
        var label = $"[{kind} | {PersonaDocument.HeadingOf(section)} | {scope}] {text}";
        return label.Length > OptionLength ? label[..OptionLength] : label;
    }

    internal static string StateOf(string text, PersonaSection section) =>
        $"[{PersonaDocument.HeadingOf(section)}] {text}";

    public async Task<SamePreferenceVerdict> RunAsync(string text, PersonaSection section, CancellationToken cancellationToken)
    {
        var outcome = await judge.AskAsync(
            Neighbours.PersonaEntries,
            token => PrepareAsync(index, embedding, vectors, text, section, token),
            config.Decision.SamePreference ?? Judgment.SamePreference,
            cancellationToken);
        return new SamePreferenceVerdict(outcome.Certain, outcome.Note(DecisionDown, EmbeddingDown));
    }

    internal static async Task<PreparedChoice<PreferenceMatch>> PrepareAsync(
        MemoryIndex index,
        EmbeddingModel embedding,
        VectorSync vectors,
        string text,
        PersonaSection section,
        CancellationToken cancellationToken,
        IReadOnlyCollection<string>? unitKinds = null)
    {
        if (!index.HasJudgments(Sources))
            return PreparedChoice<PreferenceMatch>.Nothing;
        var vector = await embedding.EmbedAsync([text], cancellationToken);
        if (vector is null)
            return PreparedChoice<PreferenceMatch>.EmbeddingUnavailable(embedding.Configured);
        await vectors.PrepareSearchAsync(vector[0].Length, cancellationToken);
        var options = index.SearchJudgments(vector[0], Sources, OtherOptions, unitKinds)
            .Where(hit => hit.Section is not null)
            .Select(hit => new ChoiceOption<PreferenceMatch>(
                OptionText(hit.Kind, hit.Scope, hit.Section!.Value, hit.Text),
                new PreferenceMatch(hit.Kind, hit.Section!.Value, hit.Text, hit.Scope)))
            .ToList();
        return options.Count == 0
            ? PreparedChoice<PreferenceMatch>.Nothing
            : new PreparedChoice<PreferenceMatch>(new ChoiceQuestion<PreferenceMatch>(StateOf(text, section), Instructions, NoneText, options), null);
    }
}
