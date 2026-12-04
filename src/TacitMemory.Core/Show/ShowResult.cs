namespace TacitMemory.Core.Show;

public enum ShowTarget
{
    Instructions,

    Rules,

    Resident,

    Skill,

    Remember,

    Consolidation,
}

public enum ShowSource
{
    Code,

    BuiltInDefault,

    UserFile,
}

public sealed record ShowPart(string Key, ShowSource Source, string? Path, string Text, int? Limit = null)
{
    public int Length => Text.Length;
}

public sealed record ShowLimit(int Length, int Limit);

public sealed record ShowResult(string Report, IReadOnlyList<ShowPart> Parts, ShowLimit? Fixed = null, ShowLimit? Whole = null);
