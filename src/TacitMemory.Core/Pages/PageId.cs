using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.RegularExpressions;

namespace TacitMemory.Core.Pages;

internal sealed partial record PageId(string Workstream, string Slug)
{
    public const string Topics = "_topics";

    public string RelativePath => MemoryLayout.Page(Workstream, Slug);

    public override string ToString() => $"{Workstream}/{Slug}";

    public static bool TryParse(string raw, out PageId id, out string problem)
    {
        id = null!;
        var parts = raw.Trim().Split('/');
        if (parts.Length != 2)
        {
            problem = $"Page ID \"{raw}\" must be <workstream>/<slug>, for example my-app/db-upgrade or {Topics}/pgroonga.";
            return false;
        }

        var workstream = parts[0].ToLowerInvariant();
        var slug = parts[1];
        if (workstream != Topics && !WorkstreamPattern().IsMatch(workstream))
        {
            problem = $"Workstream \"{parts[0]}\" may only use a-z, 0-9, '.', '_' and '-', must not start with '.' or '_' (except {Topics}), for example {Suggest(parts[0])}.";
            return false;
        }

        if (!SlugPattern().IsMatch(slug))
        {
            problem = $"Slug \"{slug}\" must be lowercase words of a-z and 0-9 joined by single hyphens, for example {Suggest(slug)}.";
            return false;
        }

        id = new PageId(workstream, slug);
        problem = "";
        return true;
    }

    public static bool TryFromRelativePath(string relative, [NotNullWhen(true)] out PageId? id)
    {
        var parts = relative.Split('/');
        if (parts.Length == 3
            && parts[0] == MemoryLayout.Pages
            && TryParse($"{parts[1]}/{Path.GetFileNameWithoutExtension(parts[2])}", out var parsed, out _)
            && parsed.RelativePath == relative)
        {
            id = parsed;
            return true;
        }

        id = null;
        return false;
    }

    internal static string Suggest(string text)
    {
        var words = new StringBuilder();
        foreach (var c in text.ToLowerInvariant())
            words.Append(c is >= 'a' and <= 'z' or >= '0' and <= '9' ? c : ' ');
        var joined = string.Join('-', words.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return joined.Length == 0 ? "db-upgrade" : joined;
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9._-]*$")]
    private static partial Regex WorkstreamPattern();

    internal static bool IsWorkstreamName(string workstream) => WorkstreamPattern().IsMatch(workstream);

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex SlugPattern();
}
