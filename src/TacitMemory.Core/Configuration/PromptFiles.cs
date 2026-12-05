using System.Text;
using System.Text.RegularExpressions;
using TacitMemory.Core.Injection;
using TacitMemory.Core.Localization;

namespace TacitMemory.Core.Configuration;

internal static partial class PromptFiles
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    public const int SkillLimit = 3000;

    public static string Folder(string tacitHome) => Path.Combine(tacitHome, "prompts");

    public static string RulesPath(string tacitHome) => Path.Combine(Folder(tacitHome), "rules.md");

    public static string InstructionsPath(string tacitHome) => Path.Combine(Folder(tacitHome), "instructions.md");

    public static string SkillPath(string tacitHome) => Path.Combine(Folder(tacitHome), "skill.md");

    public static string ResidentPath(string tacitHome) => Path.Combine(Folder(tacitHome), "resident.md");

    public static string PathOf(string tacitHome, PromptName name) => name switch
    {
        PromptName.Instructions => InstructionsPath(tacitHome),
        PromptName.Rules => RulesPath(tacitHome),
        PromptName.Resident => ResidentPath(tacitHome),
        PromptName.Skill => SkillPath(tacitHome),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
    };

    public static string DefaultText(PromptName name) => name switch
    {
        PromptName.Instructions => ServerInstructionText.DefaultInstructions,
        PromptName.Rules => RulesFile.Compose(RulesFile.Default),
        PromptName.Resident => ResidentFile.Compose(ResidentBlock.Default),
        PromptName.Skill => "",
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
    };

    public static IReadOnlyList<string> Check(
        string tacitHome, MemoryLanguage language, PromptDocuments running, PromptName name, string text)
    {
        var path = PathOf(tacitHome, name);
        text = text.ReplaceLineEndings("\n");
        var problems = new List<string>();
        var candidate = running;
        switch (name)
        {
            case PromptName.Instructions:
                candidate = running with { Instructions = text };
                break;
            case PromptName.Rules:
                var criteria = RulesFile.Read(text);
                problems.AddRange(RulesFile.Problems(criteria, path, language));
                candidate = running with { Rules = criteria };
                break;
            case PromptName.Resident:
                Refusal(() => ResidentFile.Parse(text, path, language));
                break;
            case PromptName.Skill:
                Refusal(() => ParseSkill(text, path, language));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(name), name, null);
        }
        Refusal(() => ServerInstructionText.Check(language, candidate, tacitHome));
        return problems;

        void Refusal(Action check)
        {
            try
            {
                check();
            }
            catch (TacitException e)
            {
                problems.Add(e.Message);
            }
        }
    }

    public static PromptMeasure Measure(MemoryLanguage language, PromptDocuments running, PromptName name, string text)
    {
        text = text.ReplaceLineEndings("\n");
        switch (name)
        {
            case PromptName.Instructions:
                return Fixed(running with { Instructions = text }, null);
            case PromptName.Rules:
                var criteria = RulesFile.Read(text);
                return Fixed(running with { Rules = criteria },
                    new PromptItems(criteria.WorthRecording.Count, criteria.NotRecorded.Count, RulesFile.MaxItemsPerSection));
            case PromptName.Resident:
                return new PromptMeasure(text.Length, ResidentFile.MaxLength, null, null);
            case PromptName.Skill:
                return new PromptMeasure(text.Length, SkillLimit, null, null);
            default:
                throw new ArgumentOutOfRangeException(nameof(name), name, null);
        }

        PromptMeasure Fixed(PromptDocuments candidate, PromptItems? items)
        {
            var length = ServerInstructionText.FixedLength(language, candidate);
            return new PromptMeasure(length, ServerInstructionText.FixedLimit, ServerInstructionText.TotalLimit - length, items);
        }
    }

    public static PromptDocumentView View(
        string tacitHome, MemoryLanguage language, PromptDocuments running, PromptName name, string? problem)
    {
        var path = PathOf(tacitHome, name);
        if (!File.Exists(path))
        {
            var builtIn = DefaultText(name);
            return new PromptDocumentView(name, builtIn, BuiltIn: true, Hash: null, Measure(language, running, name, builtIn), problem);
        }
        var text = File.ReadAllText(path, Utf8);
        return new PromptDocumentView(name, text, BuiltIn: false, ContentHash.Of(text), Measure(language, running, name, text), problem);
    }

    public static PromptDocuments Load(string tacitHome, MemoryLanguage language)
    {
        Directory.CreateDirectory(Folder(tacitHome));
        return new PromptDocuments(
            RulesFile.Load(RulesPath(tacitHome), language),
            ReadInstructions(tacitHome),
            ResidentFile.Load(ResidentPath(tacitHome), language),
            ReadSkill(tacitHome, language));
    }

    public static PromptDocuments Reload(
        string tacitHome, MemoryLanguage language, PromptDocuments previous, Dictionary<PromptName, string> problems)
    {
        Directory.CreateDirectory(Folder(tacitHome));
        var candidate = new PromptDocuments(
            Keep(PromptName.Rules, () => RulesFile.Load(RulesPath(tacitHome), language), previous.Rules, problems),
            Keep(PromptName.Instructions, () => ReadInstructions(tacitHome), previous.Instructions, problems),
            Keep(PromptName.Resident, () => ResidentFile.Load(ResidentPath(tacitHome), language), previous.Resident, problems),
            Keep(PromptName.Skill, () => ReadSkill(tacitHome, language), previous.Skill, problems));
        try
        {
            ServerInstructionText.Check(language, candidate, tacitHome);
            return candidate;
        }
        catch (TacitException e)
        {
            problems.TryAdd(PromptName.Rules, e.Message);
            problems.TryAdd(PromptName.Instructions, e.Message);
            return candidate with { Rules = previous.Rules, Instructions = previous.Instructions };
        }
    }

    public static string? ReadInstructions(string tacitHome)
    {
        var path = InstructionsPath(tacitHome);
        return File.Exists(path) ? File.ReadAllText(path, Utf8) : null;
    }

    // Disallow YAML frontmatter because TacitMemory owns the skill's name and description.
    public static string? ReadSkill(string tacitHome, MemoryLanguage language)
    {
        var path = SkillPath(tacitHome);
        return File.Exists(path) ? ParseSkill(File.ReadAllText(path, Utf8), path, language) : null;
    }

    public static string? ParseSkill(string text, string path, MemoryLanguage language)
    {
        if (FrontmatterStart().IsMatch(text))
            throw new TacitException(TacitError.PromptInvalid, Messages.SkillHasFrontmatter.Format(language, path));
        if (text.Length > SkillLimit)
            throw new TacitException(TacitError.PromptInvalid, Messages.SkillTooLong.Format(
                language, path, text.Length, SkillLimit, text.Length - SkillLimit));
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    private static T Keep<T>(PromptName name, Func<T> read, T previous, Dictionary<PromptName, string> problems)
    {
        try
        {
            return read();
        }
        catch (Exception e) when (e is TacitException or UnauthorizedAccessException)
        {
            problems[name] = e.Message;
            return previous;
        }
    }

    [GeneratedRegex(@"\A\s*---[ \t]*(\r?\n|\z)")]
    private static partial Regex FrontmatterStart();
}
