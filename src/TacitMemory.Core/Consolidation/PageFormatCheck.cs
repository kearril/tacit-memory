using TacitMemory.Core.Formats;
using TacitMemory.Core.Pages;

namespace TacitMemory.Core.Consolidation;

internal static class PageFormatCheck
{
    public static IReadOnlyList<FormatIssue> Check(string memoryPath, string relative, string text, PageLimits limits)
    {
        var id = PageId.TryFromRelativePath(relative, out var parsed) ? parsed : null;
        var slug = id?.Slug ?? Path.GetFileNameWithoutExtension(relative);
        var issues = new List<FormatIssue>();
        if (id is null)
            issues.Add(new FormatIssue("", "file name", "file name",
                $"A page file must be named pages/<workstream>/<slug>.md; the service does not read {relative} as a page."));

        var document = PageDocument.Parse(text, hasBom: false, slug);
        issues.AddRange(document.Problems(limits));
        foreach (var related in document.Header.Related)
        {
            if (!PageId.TryParse(related, out var target, out _) || !File.Exists(MemoryLayout.Full(memoryPath, target.RelativePath)))
                issues.Add(document.HeaderIssue("related", "related", $"related lists \"{related}\", which is not an existing page."));
        }

        foreach (var superseded in document.Header.Supersedes)
        {
            if (!PageId.TryParse(superseded, out var target, out _) || !File.Exists(MemoryLayout.Full(memoryPath, target.RelativePath)))
                issues.Add(document.HeaderIssue("supersedes", "supersedes", $"supersedes lists \"{superseded}\", which is not an existing page."));
            else if (id is not null && target == id)
                issues.Add(document.HeaderIssue("supersedes", "supersedes", $"supersedes lists \"{superseded}\", which is this page itself."));
            else if (id is not null && PageDocument.CreatesSupersedesCycle(memoryPath, id, target))
                issues.Add(document.HeaderIssue("supersedes", "supersedes", $"supersedes lists \"{superseded}\", which creates a supersedes cycle."));
        }

        return issues;
    }
}
