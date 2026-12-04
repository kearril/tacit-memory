using TacitMemory.Core.Formats;
using TacitMemory.Core.Pages;

namespace TacitMemory.Core.Consolidation;

internal static class PageFormatCheck
{
    public static IReadOnlyList<FormatIssue> Check(string memoryPath, string relative, string text, PageLimits limits)
    {
        var named = TryPageIdOf(relative, out var id);
        var slug = named ? id.Slug : Path.GetFileNameWithoutExtension(relative);
        var issues = new List<FormatIssue>();
        if (!named)
            issues.Add(new FormatIssue("", "file name", "file name",
                $"A page file must be named pages/<workstream>/<slug>.md; the service does not read {relative} as a page.",
                FormatHandling.FixDirectly));

        var document = PageDocument.Parse(text, hasBom: false, slug);
        issues.AddRange(document.Problems(limits));
        foreach (var related in document.Header.Related)
        {
            if (!PageId.TryParse(related, out var target, out _) || !File.Exists(MemoryLayout.Full(memoryPath, target.RelativePath)))
                issues.Add(new FormatIssue("", document.LocationOf("related"), "related",
                    $"related lists \"{related}\", which is not an existing page.", FormatHandling.FixDirectly));
        }

        foreach (var superseded in document.Header.Supersedes)
        {
            if (!PageId.TryParse(superseded, out var target, out _) || !File.Exists(MemoryLayout.Full(memoryPath, target.RelativePath)))
                issues.Add(new FormatIssue("", document.LocationOf("supersedes"), "supersedes",
                    $"supersedes lists \"{superseded}\", which is not an existing page.", FormatHandling.FixDirectly));
            else if (named && target == id)
                issues.Add(new FormatIssue("", document.LocationOf("supersedes"), "supersedes",
                    $"supersedes lists \"{superseded}\", which is this page itself.", FormatHandling.FixDirectly));
            else if (named && PageDocument.CreatesSupersedesCycle(memoryPath, id, target))
                issues.Add(new FormatIssue("", document.LocationOf("supersedes"), "supersedes",
                    $"supersedes lists \"{superseded}\", which creates a supersedes cycle.", FormatHandling.FixDirectly));
        }

        return issues;
    }

    private static bool TryPageIdOf(string relative, out PageId id)
    {
        var parts = relative.Split('/');
        id = null!;
        return parts.Length == 3
            && PageId.TryParse($"{parts[1]}/{Path.GetFileNameWithoutExtension(parts[2])}", out id, out _)
            && id.RelativePath == relative;
    }
}
