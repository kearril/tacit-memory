using System.Globalization;
using System.Text.Json.Serialization;
using TacitMemory.Core.Configuration;
using TacitMemory.Core.Localization;

namespace TacitMemory.Core;

public sealed record ConfigView(
    string Hash, ConfigFile File, ConfigFile Running, ConfigFile Defaults, IReadOnlyList<ConfigKey> Keys, IReadOnlyList<SecretState> Secrets);

public sealed record SecretState(ConfigKeyPath Path, SecretSource? Source, string Variable, string? Value);

public enum ConfigKeyPath
{
    [JsonStringEnumMemberName("server.port")]
    ServerPort,

    [JsonStringEnumMemberName("server.host")]
    ServerHost,

    [JsonStringEnumMemberName("memory.path")]
    MemoryPath,

    [JsonStringEnumMemberName("language")]
    Language,

    [JsonStringEnumMemberName("machine.name")]
    MachineName,

    [JsonStringEnumMemberName("machine.description")]
    MachineDescription,

    [JsonStringEnumMemberName("models.embedding.provider")]
    ModelsEmbeddingProvider,

    [JsonStringEnumMemberName("models.embedding.url")]
    ModelsEmbeddingUrl,

    [JsonStringEnumMemberName("models.embedding.model")]
    ModelsEmbeddingModel,

    [JsonStringEnumMemberName("models.embedding.apiKey")]
    ModelsEmbeddingApiKey,

    [JsonStringEnumMemberName("models.reranker.provider")]
    ModelsRerankerProvider,

    [JsonStringEnumMemberName("models.reranker.url")]
    ModelsRerankerUrl,

    [JsonStringEnumMemberName("models.reranker.model")]
    ModelsRerankerModel,

    [JsonStringEnumMemberName("models.reranker.apiKey")]
    ModelsRerankerApiKey,

    [JsonStringEnumMemberName("models.decision.provider")]
    ModelsDecisionProvider,

    [JsonStringEnumMemberName("models.decision.url")]
    ModelsDecisionUrl,

    [JsonStringEnumMemberName("models.decision.model")]
    ModelsDecisionModel,

    [JsonStringEnumMemberName("models.decision.apiKey")]
    ModelsDecisionApiKey,

    [JsonStringEnumMemberName("limits.brief")]
    LimitsBrief,

    [JsonStringEnumMemberName("limits.page.minAliases")]
    LimitsPageMinAliases,

    [JsonStringEnumMemberName("consolidation.remindAfterDays")]
    ConsolidationRemindAfterDays,

    [JsonStringEnumMemberName("consolidation.remindCandidates")]
    ConsolidationRemindCandidates,

    [JsonStringEnumMemberName("consolidation.budgetSeconds")]
    ConsolidationBudgetSeconds,

    [JsonStringEnumMemberName("consolidation.maxConcurrency")]
    ConsolidationMaxConcurrency,

    [JsonStringEnumMemberName("consolidation.hintEntryLength")]
    ConsolidationHintEntryLength,

    [JsonStringEnumMemberName("consolidation.hintResidentLength")]
    ConsolidationHintResidentLength,

    [JsonStringEnumMemberName("decision.samePreference.certain")]
    DecisionSamePreferenceCertain,

    [JsonStringEnumMemberName("decision.samePreference.unlikely")]
    DecisionSamePreferenceUnlikely,

    [JsonStringEnumMemberName("decision.samePage.certain")]
    DecisionSamePageCertain,

    [JsonStringEnumMemberName("decision.samePage.unlikely")]
    DecisionSamePageUnlikely,

    [JsonStringEnumMemberName("decision.sameTopic.certain")]
    DecisionSameTopicCertain,

    [JsonStringEnumMemberName("decision.sameTopic.unlikely")]
    DecisionSameTopicUnlikely,

    [JsonStringEnumMemberName("decision.ruleConflict.certain")]
    DecisionRuleConflictCertain,

    [JsonStringEnumMemberName("decision.ruleConflict.unlikely")]
    DecisionRuleConflictUnlikely,

    [JsonStringEnumMemberName("retrieval.candidates")]
    RetrievalCandidates,

    [JsonStringEnumMemberName("retrieval.topK")]
    RetrievalTopK,

    [JsonStringEnumMemberName("retrieval.minRerankScore")]
    RetrievalMinRerankScore,

    [JsonStringEnumMemberName("backup.keep")]
    BackupKeep,

    [JsonStringEnumMemberName("backup.webdav.url")]
    BackupWebDavUrl,

    [JsonStringEnumMemberName("backup.webdav.username")]
    BackupWebDavUsername,

    [JsonStringEnumMemberName("backup.webdav.password")]
    BackupWebDavPassword,

    [JsonStringEnumMemberName("backup.webdav.file")]
    BackupWebDavFile,

    [JsonStringEnumMemberName("sync.remote")]
    SyncRemote,

    [JsonStringEnumMemberName("sync.pullMinutes")]
    SyncPullMinutes,
}

public sealed record ConfigKey(
    ConfigKeyPath Path, double? Min, double? Max, IReadOnlyList<string>? Choices, bool Restart, bool ReadOnly, bool Secret);

public sealed record ConfigSaved(string Hash, IReadOnlyList<RestartChange> Restart);

public sealed record RestartChange(ConfigKeyPath Path, string Running, string Saved)
{
    internal static IReadOnlyList<RestartChange> Between(TacitConfig running, TacitConfig saved)
    {
        var (before, after) = (ConfigFile.From(running), ConfigFile.From(saved));
        return
        [
            .. ConfigKeys.Restarting
                .Select(key => (key.Id, Running: before.ValueAt(key) ?? "", Saved: after.ValueAt(key) ?? ""))
                .Where(item => item.Running != item.Saved)
                .Select(item => new RestartChange(item.Id, item.Running, item.Saved)),
        ];
    }
}

public sealed record ConfigProblem(string Path, string Message);
