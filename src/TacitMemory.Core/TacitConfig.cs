using System.Net;

namespace TacitMemory.Core;

public sealed record TacitConfig
{
    public required int Port { get; init; }

    public IPAddress? ExtraAddress { get; init; }

    public required string MemoryPath { get; init; }

    public required MemoryLanguage Language { get; init; }

    public required MachineConfig Machine { get; init; }

    public required ModelsConfig Models { get; init; }

    public required LimitsConfig Limits { get; init; }

    public required ConsolidationConfig Consolidation { get; init; }

    public required DecisionThresholds Decision { get; init; }

    public required RetrievalConfig Retrieval { get; init; }

    public required BackupConfig Backup { get; init; }

    public required SyncConfig Sync { get; init; }

    public required PromptDocuments Prompts { get; init; }

    internal bool HoldsPlaintextSecret =>
        Models.Embedding?.ApiKey?.WrittenInConfig == true || Models.Reranker?.ApiKey?.WrittenInConfig == true
        || Models.Decision?.ApiKey?.WrittenInConfig == true || Backup.WebDav?.Password?.WrittenInConfig == true;
}

public sealed record ModelsConfig(ModelConfig? Embedding, ModelConfig? Reranker, ModelConfig? Decision);

public sealed record ModelConfig(Uri Url, string Model, SecretValue? ApiKey, ModelProvider Provider);

public enum ModelProvider
{
    Generic,

    Cloudflare,
}

public sealed record LimitsConfig(int Brief, PageLimits Page);

public sealed record PageLimits(int MinAliases);

public sealed record ConsolidationConfig(int RemindAfterDays, int BudgetSeconds, int MaxConcurrency, int RemindCandidates, int HintEntryLength, int HintResidentLength);

public sealed record DecisionThresholds(Threshold? SamePreference, Threshold? SamePage, Threshold? SameTopic, Threshold? RuleConflict);

public sealed record Threshold(double Certain, double Unlikely);

public sealed record RetrievalConfig(int Candidates, int TopK, double? MinRerankScore);

public sealed record BackupConfig(int Keep, WebDavConfig? WebDav);

public sealed record WebDavConfig(Uri Url, string? Username, SecretValue? Password, string File);

public sealed record MachineConfig(string Name, string? Description);

public sealed record SyncConfig(string? Remote, int PullMinutes);

public enum SecretSource
{
    Environment,
    ConfigFile,
}

public sealed record SecretValue(string Value, SecretSource Source, string? InConfig)
{
    public bool WrittenInConfig => InConfig is not null;

    // Never include the secret value; config records may be printed or logged.
    public override string ToString() => $"secret from {Source}";
}

public sealed record RecordingCriteria(IReadOnlyList<string> WorthRecording, IReadOnlyList<string> NotRecorded);

public sealed record PromptDocuments(RecordingCriteria? Rules, string? Instructions, ResidentDocument? Resident, string? Skill);

public sealed record ResidentDocument(
    string Shell,
    string? RedLines,
    string? WorkingRules,
    string? Preferences,
    string? Profile,
    string? SituationalRules,
    string? Workstreams);
