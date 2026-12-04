using System.Text;
using TacitMemory.Core.Injection;

namespace TacitMemory.Core.Skills;

public sealed record SkillResult(IReadOnlyList<GeneratedSkill> Skills);

public sealed record GeneratedSkill(string Name, string Path, bool Written);

internal static class SkillSet
{
    public static readonly IReadOnlyList<string> Names = [MemorySkill.Name, RememberSkill.Name, ConsolidationSkill.Name];

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    public static string Folder(string tacitHome, string name) => Path.Combine(tacitHome, "skills", name);

    public static IReadOnlyList<(string Link, string SkillFolder)> Links(string clientSkills, string tacitHome) =>
        Names.Select(name => (Path.Combine(clientSkills, name), Folder(tacitHome, name))).ToList();

    public static SkillResult Write(string tacitHome, string? userConventions) =>
        new([
            WriteOne(tacitHome, MemorySkill.Name, MemorySkill.Compose(userConventions)),
            WriteOne(tacitHome, RememberSkill.Name, RememberSkill.Compose()),
            WriteOne(tacitHome, ConsolidationSkill.Name, ConsolidationSkill.Compose()),
        ]);

    private static GeneratedSkill WriteOne(string tacitHome, string name, string text)
    {
        var path = Path.Combine(Folder(tacitHome, name), "SKILL.md");
        if (File.Exists(path) && File.ReadAllText(path, Utf8) == text)
            return new GeneratedSkill(name, path, false);
        TextFile.Write(path, text, hasBom: false);
        return new GeneratedSkill(name, path, true);
    }
}
