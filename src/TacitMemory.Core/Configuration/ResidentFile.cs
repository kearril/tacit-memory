using System.Text;
using TacitMemory.Core.Localization;

namespace TacitMemory.Core.Configuration;

internal sealed record ResidentSection(string Name, ResidentPart Part, string Title);

internal static class ResidentFile
{
    public const int MaxLength = 1500;

    public const string SituationalRulesName = "situational_rules";

    public const string WorkstreamsName = "workstreams";

    public static readonly ResidentSection[] Sections =
    [
        new(ToolValues.PersonaSections.RedLines, ResidentPart.RedLines, "Red lines"),
        new(ToolValues.PersonaSections.WorkingRules, ResidentPart.WorkingRules, "Working rules"),
        new(ToolValues.PersonaSections.Preferences, ResidentPart.Preferences, "Preferences"),
        new(ToolValues.PersonaSections.Profile, ResidentPart.Profile, "Profile"),
        new(SituationalRulesName, ResidentPart.SituationalRules, "Situational rules"),
        new(WorkstreamsName, ResidentPart.Workstreams, "Workstreams"),
    ];

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    public static ResidentDocument? Load(string path, MemoryLanguage language) =>
        File.Exists(path) ? Parse(ReadText(path), path, language) : null;

    public static ResidentDocument Parse(string text, string path, MemoryLanguage language)
    {
        if (text.Length > MaxLength)
            throw new TacitException(TacitError.PromptInvalid, Messages.ResidentTooLong.Format(
                language, path, text.Length, MaxLength, text.Length - MaxLength));

        var shell = new List<string>();
        var sections = new Dictionary<ResidentPart, List<string>>();
        var current = shell;
        var lines = text.Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            if (!line.StartsWith("## ", StringComparison.Ordinal))
            {
                current.Add(line);
                continue;
            }

            var name = line[3..].Trim();
            var section = Sections.FirstOrDefault(candidate => candidate.Name == name)
                ?? throw new TacitException(TacitError.PromptInvalid, Messages.ResidentUnknownSection.Format(
                    language, path, index + 1, name, string.Join(", ", Sections.Select(candidate => candidate.Name))));
            if (sections.ContainsKey(section.Part))
                throw new TacitException(TacitError.PromptInvalid, Messages.ResidentRepeatedSection.Format(
                    language, path, index + 1, name));

            current = [];
            sections[section.Part] = current;
        }

        return new ResidentDocument(
            Joined(shell) ?? "",
            Guidance(sections, ResidentPart.RedLines),
            Guidance(sections, ResidentPart.WorkingRules),
            Guidance(sections, ResidentPart.Preferences),
            Guidance(sections, ResidentPart.Profile),
            Guidance(sections, ResidentPart.SituationalRules),
            Guidance(sections, ResidentPart.Workstreams));
    }

    public static int FileLength(string path) => ReadText(path).Length;

    private static string ReadText(string path) => File.ReadAllText(path, Utf8).ReplaceLineEndings("\n");

    public static string Compose(ResidentDocument document)
    {
        var parts = new List<string>();
        if (document.Shell.Length > 0)
            parts.Add(document.Shell);
        foreach (var section in Sections)
        {
            if (GuidanceOf(document, section.Part) is { } guidance)
                parts.Add($"## {section.Name}\n{guidance}");
        }
        return string.Join("\n\n", parts);
    }

    public static string? GuidanceOf(ResidentDocument document, ResidentPart part) => part switch
    {
        ResidentPart.RedLines => document.RedLines,
        ResidentPart.WorkingRules => document.WorkingRules,
        ResidentPart.Preferences => document.Preferences,
        ResidentPart.Profile => document.Profile,
        ResidentPart.SituationalRules => document.SituationalRules,
        ResidentPart.Workstreams => document.Workstreams,
        _ => throw new ArgumentOutOfRangeException(nameof(part), part, null),
    };

    private static string? Guidance(Dictionary<ResidentPart, List<string>> sections, ResidentPart part) =>
        sections.TryGetValue(part, out var lines) ? Joined(lines) : null;

    private static string? Joined(List<string> lines) =>
        string.Join("\n", lines).Trim() is { Length: > 0 } text ? text : null;
}
