namespace TacitMemory.Core.Formats;

internal enum FormatHandling
{
    FixDirectly,
    AskUser,
    HintOnly,
}

internal sealed record FormatIssue(string File, string Location, string Kind, string Description, FormatHandling Handling)
{
    public string ToFinding() => $"- {File}, {Location} ({Kind}): {Description} {HandlingPhrase(Handling)}";

    private static string HandlingPhrase(FormatHandling handling) => handling switch
    {
        FormatHandling.FixDirectly => "Fix directly.",
        FormatHandling.AskUser => "Ask the user.",
        FormatHandling.HintOnly => "Hint only, no change needed.",
        _ => throw new ArgumentOutOfRangeException(nameof(handling), handling, null),
    };
}
