namespace TacitMemory.Core;

public sealed record RestorePreview(
    string Path,
    DateTimeOffset? GeneratedAt,
    string? TacitVersion,
    string? Kind,
    string MemoryHead,
    string? MemoryHeadSubject,
    int FileCount,
    bool Config,
    IReadOnlyList<string> Replaces,
    IReadOnlyList<PreviewLine> ReportLines,
    string Prompt,
    string Cancelled)
{
    public string Report => string.Join('\n', ReportLines.Select(line => line.Text));
}

public sealed record PreviewLine(string Text, bool Replaces);

public sealed record RestoreResult(
    string SafetyBackup,
    string MemoryHead,
    ReindexResult Reindex,
    IReadOnlyList<string> Notices,
    IReadOnlyList<RestartChange> Restart,
    string Report);
