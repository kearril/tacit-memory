using System.Globalization;
using System.Text;
using TacitMemory.Core.Injection;
using TacitMemory.Core.Tools;

namespace TacitMemory.Core.Pages;

internal sealed record LoadedPage(PageDocument? Document, ToolResult? Refusal);

internal static class PageReading
{
    public static LoadedPage Load(string memoryPath, PageId id)
    {
        var path = MemoryLayout.Full(memoryPath, id.RelativePath);
        if (!File.Exists(path))
            return new(null, ToolText.Refuse($"Page {id} does not exist.", "Check the page ID, or create the page with write_page op=create."));
        if (TextFile.Read(path) is not { } read)
            return new(null, ToolText.Refuse($"Page {id} is not UTF-8 encoded, so it is left alone.", "Ask the user to save the file as UTF-8."));
        return new(PageDocument.Parse(read.Text, read.HasBom, id.Slug), null);
    }

    public static string Format(PageId id, PageDocument document, IReadOnlyDictionary<string, DateOnly> changed, IReadOnlyList<string>? supersededBy = null)
    {
        var header = document.Header;
        var text = new StringBuilder();
        text.Append($"# {id}: {header.Title}\n");
        if (document.HeaderBroken)
            text.Append("Note: this page's header cannot be read as a YAML header; the user must fix it before the page can be written.\n");
        if (header.Aliases.Count > 0)
            text.Append($"Aliases: {string.Join("; ", header.Aliases)}\n");
        if (header.First is { } first && header.Last is { } last)
            text.Append(CultureInfo.InvariantCulture, $"Dates: {first:yyyy-MM-dd} to {last:yyyy-MM-dd}\n");
        if (header.Related.Count > 0)
            text.Append($"Related: {string.Join(", ", header.Related)}\n");
        if (header.Supersedes.Count > 0)
            text.Append($"Supersedes: {string.Join(", ", header.Supersedes)}\n");
        if (supersededBy is { Count: > 0 })
            text.Append($"Superseded by: {string.Join(", ", supersededBy)}\n");
        if (header.Type is { } type)
            text.Append($"Type: {type}\n");
        text.Append("Short codes in brackets identify sections for write_page.\n");
        foreach (var section in document.Sections)
            text.Append($"\n## {section.Name} [{section.Code}]{SectionDateNote(changed, section.Name)}\n{section.Body}\n");
        return text.ToString();
    }

    public static string SectionDateNote(IReadOnlyDictionary<string, DateOnly> changed, string section) =>
        changed.TryGetValue(section, out var date)
            ? $" (last changed {date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)})"
            : "";
}
