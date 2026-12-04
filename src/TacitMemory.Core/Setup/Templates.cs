using TacitMemory.Core.Localization;

namespace TacitMemory.Core.Setup;

internal static class Templates
{
    public static readonly string Persona =
        Sections(StructureWords.RedLines, StructureWords.WorkingRules, StructureWords.Preferences, StructureWords.Profile);

    public static readonly string Candidates = Sections(StructureWords.Candidates, StructureWords.RejectionList);

    public static readonly string Workstreams = Sections(StructureWords.Workstream);

    public const string MemoryGitignore = ".cache/\n";

    private static string Sections(params string[] headings) => string.Join("\n", headings.Select(heading => $"## {heading}\n"));
}
