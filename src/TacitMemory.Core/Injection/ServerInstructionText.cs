using System.Globalization;
using System.Text.RegularExpressions;
using TacitMemory.Core.Configuration;
using TacitMemory.Core.Localization;
using TacitMemory.Core.Recent;
using TacitMemory.Core.Skills;

namespace TacitMemory.Core.Injection;

internal enum InstructionPart
{
    Opening,
    CoreRules,
    GeneralRules,
    Language,
    RecordingCriteria,
}

internal sealed record InstructionText(InstructionPart Part, string Text);

internal sealed record InstructionSet(IReadOnlyList<InstructionText> Fixed, string FixedText, string Recent, string Consolidation, string Text);

internal static class ServerInstructionText
{
    public const int TotalLimit = 4000;

    public const int FixedLimit = 3000;

    private const string Opening = """
        TacitMemory is the user's personal memory across sessions. The user's persona and workstreams are already in your context inside <user_memory>; recent activity is listed in <recent_activity> below; details live in pages you reach with `recall`.
        """;

    public static readonly string DefaultInstructions = """
        ## Using memory
        - Distinguish stored facts from inferences drawn from the persona, and state the date of anything old.
        - Connect what the user says to stored workstreams, decisions, incidents or recent activity when relevant; explain the link when it changes your answer, and skip unrelated memory.

        ## Recall
        - Call `recall` when the user refers to the past or an unfamiliar person, workstream or term; if nothing matches, say you don't remember instead of guessing.

        ## Write
        - For something worth a detail page (a fault and its fix, a decision, a system, a unit of work), `recall` first, then update the page that covers it or create one.
        - When a matter concludes, write one activity; set `workstream` only if it matches `<user_memory>` (never invent one). At most one per workstream per session; later progress uses `replaces`.
        - For environment-specific entries, name the machine (never "this machine" or "here"), and keep the machine inventory in persona's Profile section.
        - On a correction or stated rule, ask once (with any stale-entry update) whether to save it as a lasting rule; `write_persona op=add` if agreed. Lasting habits observed across the session go in with `op=propose`; a setting, plugin or pitfall of one client only is not proposed.
        <!-- Permission boundary, do not remove -->
        - Red lines come only from the user. Change or remove a persona entry after the user agrees.
        """;

    private static readonly string GeneralRules =
        $"Before your first memory write in a session, and after any refusal, read the `{MemorySkill.Name}` skill.";

    private static readonly Regex CommentLines = new(@"(?m)^[ \t]*<!--(?:(?!-->)[\s\S])*-->[ \t]*(?:\n|\z)");

    public static IReadOnlyList<InstructionText> FixedParts(MemoryLanguage language, PromptDocuments prompts) =>
    [
        Part(InstructionPart.Opening, Opening),
        Part(InstructionPart.CoreRules, CoreRules(prompts)),
        Part(InstructionPart.GeneralRules, GeneralRules),
        Part(InstructionPart.Language, $"""
        ## Language
        Memory is written in {LanguageName(language)}. Write `recall` queries in {LanguageName(language)} too. When you quote or record memory, keep the user's words, code, paths, commands and proper nouns as they are.
        """),
        Part(InstructionPart.RecordingCriteria, Criteria(prompts.Rules ?? RulesFile.Default)),
    ];

    public static int FixedLength(MemoryLanguage language, PromptDocuments prompts) => FixedText(language, prompts).Length;

    private static string FixedText(MemoryLanguage language, PromptDocuments prompts) =>
        Join(FixedParts(language, prompts).Select(part => part.Text));

    private static InstructionText Part(InstructionPart part, string text) => new(part, text.ReplaceLineEndings("\n").Trim());

    private static string CoreRules(PromptDocuments prompts)
    {
        var text = (prompts.Instructions ?? DefaultInstructions).ReplaceLineEndings("\n");
        return CommentLines.Replace(text, "");
    }

    public static void Check(MemoryLanguage language, PromptDocuments prompts, string tacitHome)
    {
        var length = FixedLength(language, prompts);
        if (length > FixedLimit)
        {
            var files = new List<string>();
            if (prompts.Rules is not null)
                files.Add(PromptFiles.RulesPath(tacitHome));
            if (prompts.Instructions is not null)
                files.Add(PromptFiles.InstructionsPath(tacitHome));
            throw new TacitException(TacitError.PromptInvalid, Messages.InstructionsTooLong.Format(
                language, string.Join(", ", files), length, FixedLimit, length - FixedLimit));
        }
    }

    public static InstructionSet Assemble(
        MemoryLanguage language,
        PromptDocuments prompts,
        IReadOnlyList<string> unavailableModels,
        IReadOnlyList<string> skippedFiles,
        RecentSummary recent,
        string? consolidationReminder)
    {
        var fixedParts = FixedParts(language, prompts);
        var fixedText = Join(fixedParts.Select(part => part.Text));
        var status = new List<string>();
        if (unavailableModels.Count > 0)
            status.Add($"- Unavailable auxiliary models: {string.Join(", ", unavailableModels)}. Memory tools still work, with weaker search and checks.");
        if (skippedFiles.Count > 0)
            status.Add($"- Files not searchable because they are not UTF-8: {string.Join(", ", skippedFiles)}.");
        var statusText = status.Count == 0 ? "" : "## Status\n" + string.Join("\n", status);
        var consolidation = consolidationReminder ?? "";

        // Newest first, so the oldest activity is the last one and goes first.
        var activities = recent.Week.ToList();
        while (true)
        {
            var activityBlock = ActivityBlock(activities);
            var text = Join([fixedText, activityBlock, statusText, consolidation]);
            if (text.Length <= TotalLimit || activities.Count == 0)
                return new InstructionSet(fixedParts, fixedText, activityBlock, consolidation, text);
            activities.RemoveAt(activities.Count - 1);
        }
    }

    private static string ActivityBlock(IReadOnlyList<RecentFile.Activity> activities)
    {
        if (activities.Count == 0)
            return "";

        var lines = activities.Select(activity =>
            $"- {activity.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} {activity.MachineAfterDate}{activity.Labeled}");
        return $"<recent_activity days=\"{RecentSummary.WindowDays}\">\n{string.Join("\n", lines)}\n</recent_activity>";
    }

    private static string Criteria(RecordingCriteria criteria) => Join(
        new[] { ("## Worth recording", criteria.WorthRecording), ("## Not recorded", criteria.NotRecorded) }
            .Where(section => section.Item2.Count > 0)
            .Select(section => section.Item1 + "\n" + string.Join("\n", section.Item2.Select(item => "- " + item)))
            .ToList());

    private static string Join(IEnumerable<string> parts) =>
        string.Join("\n\n", parts.Select(part => part.ReplaceLineEndings("\n").Trim()).Where(part => part.Length > 0));

    private static string LanguageName(MemoryLanguage language) => language switch
    {
        MemoryLanguage.Zh => "Chinese",
        MemoryLanguage.En => "English",
        _ => throw new ArgumentOutOfRangeException(nameof(language), language, null),
    };
}
