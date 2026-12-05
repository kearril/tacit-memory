using System.Text.Json;

namespace TacitMemory.Core.Backup;

// Keep fields nullable (except Files) for compatibility with backups created by older versions.
internal sealed record BackupManifest(
    DateTimeOffset? GeneratedAt,
    string? TacitVersion,
    string? Kind,
    string? MemoryHead,
    string? MemoryHeadSubject,
    IReadOnlyList<string>? Files)
{
    public static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, TypeInfoResolver = CoreJson.Default };
}
