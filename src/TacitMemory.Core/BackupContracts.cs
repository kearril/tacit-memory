using System.Text.Json.Serialization;

namespace TacitMemory.Core;

public enum BackupTarget
{
    Local,

    [JsonStringEnumMemberName("remote")]
    Cloud,
}

public sealed record BackupResult(string Location, long Bytes, string Report, string? Notice);

public sealed record CloudBackupRecord(DateTimeOffset At, bool Succeeded, string? Error);

public enum LocalBackupKind
{
    Auto,

    Manual,

    PreRestore,
}

public sealed record LocalBackup(string Name, string Path, LocalBackupKind Kind, DateTimeOffset At, long Bytes);

public sealed record BackupList(IReadOnlyList<LocalBackup> Local, bool RemoteConfigured, CloudBackupRecord? LastRemote);
