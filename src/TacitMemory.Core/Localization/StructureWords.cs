namespace TacitMemory.Core.Localization;

internal static class StructureWords
{
    public const string RedLines = "Red lines";
    public const string WorkingRules = "Working rules";
    public const string Preferences = "Preferences";
    public const string Profile = "Profile";
    public const string Candidates = "Candidates";
    public const string RejectionList = "Rejection list";
    public const string Summary = "Summary";
    public const string BelongsTo = "Belongs to";
    public const string Scope = "Scope";
    public const string Quote = "quote";
    public const string Rejected = "rejected";
    public const string WorthRecording = "Worth recording";
    public const string NotRecorded = "Not recorded";
    public const string Leftovers = "Leftovers";
    public const string Overturned = "Overturned";
    public const string Domain = "Domain";
    public const string Workstream = "Workstream";
    public const string Background = "Background";
    public const string Recent = "Recent";
    public const string Trigger = "Trigger";
    public const string Lesson = "Lesson";
    public const string Machine = "Machine";
    public const string On = "on";

    public const string Separator = ": ";

    public static bool Is(string text, string word) => string.Equals(text, word, StringComparison.OrdinalIgnoreCase);

    public static string? After(string line, string word)
    {
        if (!line.StartsWith(word, StringComparison.OrdinalIgnoreCase))
            return null;
        var rest = line[word.Length..].TrimStart();
        return rest.StartsWith(':') ? rest[1..].Trim() : null;
    }

    public static string Field(string word, string value) => word + Separator + value;
}
