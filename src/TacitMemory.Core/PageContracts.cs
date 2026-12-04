namespace TacitMemory.Core;

public enum PageType
{
    Incident,

    Decision,

    Entity,

    Work,
}

public enum RecognizedSection
{
    Lesson,

    Overturned,

    Leftovers,
}

public sealed record PageList(IReadOnlyList<PageListItem> Pages);

public sealed record PageListItem(
    string Id,
    string Workstream,
    string Title,
    IReadOnlyList<string> Aliases,
    PageType? Type,
    string? WrittenType,
    string? First,
    string? Last,
    string? Changed,
    long Uses,
    bool Overturned = false);

public sealed record PageView(
    string Id,
    string Workstream,
    string Title,
    IReadOnlyList<string> Aliases,
    PageType? Type,
    string? WrittenType,
    string? First,
    string? Last,
    IReadOnlyList<RelatedPage> Related,
    MemoryFileInfo File,
    long Uses,
    IReadOnlyList<PageSectionView> Sections,
    IReadOnlyList<RelatedPage> Supersedes,
    IReadOnlyList<RelatedPage> SupersededBy,
    bool Overturned);

public sealed record RelatedPage(string Id, bool Exists);

public sealed record PageSectionView(
    string Name, string Code, string? Changed, long Uses, string Body, IReadOnlyList<SourceCommentView> Sources, RecognizedSection? Recognized);
