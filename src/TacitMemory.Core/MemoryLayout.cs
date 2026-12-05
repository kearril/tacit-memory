namespace TacitMemory.Core;

internal static class MemoryLayout
{
    public const string Persona = "persona.md";

    public const string Candidates = "candidates.md";

    public const string Workstreams = "workstreams.md";

    public const string Recent = "recent";

    public const string Pages = "pages";

    public const string Cache = ".cache";

    public const string IndexDatabase = $"{Cache}/index.db";

    public static string RecentMonth(DateOnly day) => In(Recent, $"{day:yyyy-MM}.md");

    public static string WorkstreamPages(string workstream) => $"{Pages}/{workstream}";

    public static string Page(string workstream, string slug) => In(WorkstreamPages(workstream), $"{slug}.md");

    public static string In(string folder, string name) => $"{folder}/{name}";

    public static bool IsIn(string relative, string folder) =>
        relative == folder || relative.StartsWith($"{folder}/", StringComparison.Ordinal);

    public static string Full(string memoryPath, string relative) => Path.Combine(memoryPath, relative);
}
