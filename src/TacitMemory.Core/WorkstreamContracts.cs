namespace TacitMemory.Core;

public sealed record WorkstreamList(
    IReadOnlyList<WorkstreamListItem> Established,
    IReadOnlyList<WorkstreamListItem> Unestablished,
    MemoryFileInfo File);

public sealed record WorkstreamListItem(string Name, string? Background, string? Recent, int Pages, string? LastActivity);

public sealed record WorkstreamBriefView(
    string Name,
    bool Established,
    string? Background,
    string? Recent,
    IReadOnlyList<PersonaSectionView> Conventions,
    IReadOnlyList<OpenItemView> OpenItems,
    IReadOnlyList<BriefPageGroup> Groups,
    IReadOnlyList<string> Overturned,
    IReadOnlyList<BriefActivity> Activities,
    BriefSummary? Summary);

public sealed record OpenItemView(string Page, IReadOnlyList<string> Lines);

public sealed record BriefPageGroup(PageType? Type, IReadOnlyList<BriefPage> Pages);

public sealed record BriefPage(string Id, string Title, IReadOnlyList<string> Aliases, string? Changed, long Uses, string? LastUse);

public sealed record BriefActivity(string Date, string Code, string Text);

public sealed record BriefSummary(string Label, string First, string Last, string Text);
