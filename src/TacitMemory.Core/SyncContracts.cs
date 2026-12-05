using System.Text.Json.Serialization;

namespace TacitMemory.Core;

public enum SyncOutcome
{
    Synced,

    Failed,

    HandEdits,

    Conflict,

    Unrelated,

    RestorePaused,
}

public enum SyncSide
{
    Local,

    Remote,
}

public sealed record SyncRecord(DateTimeOffset At, SyncOutcome Outcome, string? Detail)
{
    [JsonIgnore]
    public bool Paused => Outcome is SyncOutcome.Conflict or SyncOutcome.Unrelated or SyncOutcome.RestorePaused;
}

public sealed record SyncResult(bool Enabled, SyncRecord? Record, string Report);

public sealed record SyncSidePreview(SyncSide Side, string? RemoteHead, int LocalOnly, int RemoteOnly, string Report, string Prompt, string Cancelled);

public sealed record SyncSideChoice(SyncSide Side, string? RemoteHead);
