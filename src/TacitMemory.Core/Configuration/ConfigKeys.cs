using System.Globalization;
using TacitMemory.Core.Decisions;
using TacitMemory.Core.Retrieval;

namespace TacitMemory.Core.Configuration;

internal class ConfigEntry(ConfigKeyPath id, string path)
{
    public ConfigKeyPath Id { get; } = id;

    public string Path { get; } = path;

    public string Section => Path.Contains('.') ? Path[..Path.LastIndexOf('.')] : "";

    public string Key => Path[(Path.LastIndexOf('.') + 1)..];

    public double? Min { get; init; }

    public double? Max { get; init; }

    public IReadOnlyList<string>? Choices { get; init; }

    public bool Restart { get; init; }

    public bool ReadOnly { get; init; }

    public string? SecretVariable { get; init; }

    public Func<ConfigFile, string?>? Value { get; init; }

    public Func<ConfigFile, string?, ConfigFile>? Rewrite { get; init; }

    public ConfigKey Contract => new(Id, Min, Max, Choices, Restart, ReadOnly, SecretVariable is not null);
}

internal sealed class IntegerEntry : ConfigEntry
{
    public IntegerEntry(ConfigKeyPath id, string path, int fallback, int min, int max) : base(id, path)
    {
        Default = fallback;
        Min = min;
        Max = max;
    }

    public int Default { get; }

    public int Lowest => (int)Min!.Value;

    public int Highest => (int)Max!.Value;
}

internal sealed class ProbabilityEntry : ConfigEntry
{
    public ProbabilityEntry(ConfigKeyPath id, string path, double fallback) : base(id, path)
    {
        Default = fallback;
        Min = 0;
        Max = 1;
    }

    public double Default { get; }
}

internal sealed class ModelKeys(
    string name,
    (ConfigKeyPath Provider, ConfigKeyPath Url, ConfigKeyPath Model, ConfigKeyPath ApiKey) ids,
    string secretVariable,
    Func<ModelsFile, ModelFile?> model,
    Func<ModelsFile, ModelFile, ModelsFile> replace)
{
    public string Name { get; } = name;

    public string Path { get; } = $"models.{name}";

    public ConfigEntry Provider { get; } = new(ids.Provider, $"models.{name}.provider") { Choices = ["cloudflare"] };

    public ConfigEntry Url { get; } = new(ids.Url, $"models.{name}.url");

    public ConfigEntry Model { get; } = new(ids.Model, $"models.{name}.model");

    public ConfigEntry ApiKey { get; } = new(ids.ApiKey, $"models.{name}.apiKey")
    {
        SecretVariable = secretVariable,
        Value = file => model(file.Models)?.ApiKey,
        Rewrite = (file, value) => model(file.Models) is { } configured
            ? file with { Models = replace(file.Models, configured with { ApiKey = value }) }
            : file,
    };

    public IEnumerable<ConfigEntry> All => [Provider, Url, Model, ApiKey];
}

internal sealed class ThresholdKeys(string name, (ConfigKeyPath Certain, ConfigKeyPath Unlikely) ids, Threshold builtIn)
{
    public string Name { get; } = name;

    public string Path { get; } = $"decision.{name}";

    public ProbabilityEntry Certain { get; } = new(ids.Certain, $"decision.{name}.certain", builtIn.Certain);

    public ProbabilityEntry Unlikely { get; } = new(ids.Unlikely, $"decision.{name}.unlikely", builtIn.Unlikely);

    public IEnumerable<ConfigEntry> All => [Certain, Unlikely];
}

internal static class ConfigKeys
{
    private const int CountMax = 100_000;

    public const string LoopbackHost = "127.0.0.1";

    public static readonly IntegerEntry Port = new(ConfigKeyPath.ServerPort, "server.port", 18888, 1, 65535)
    {
        Restart = true,
        Value = file => Number(file.Server.Port ?? Port!.Default),
    };

    public static readonly ConfigEntry Host = new(ConfigKeyPath.ServerHost, "server.host") { Restart = true, Value = file => file.Server.Host ?? LoopbackHost };
    public static readonly ConfigEntry MemoryPath = new(ConfigKeyPath.MemoryPath, "memory.path") { Restart = true, ReadOnly = true, Value = file => file.Memory.Path };

    public static readonly ConfigEntry Language = new(ConfigKeyPath.Language, "language")
    {
        Choices = ["zh", "en"],
        Restart = true,
        ReadOnly = true,
        Value = file => file.Language,
    };

    public static class Machine
    {
        public static readonly ConfigEntry Name = new(ConfigKeyPath.MachineName, "machine.name") { Value = file => file.Machine.Name };
        public static readonly ConfigEntry Description = new(ConfigKeyPath.MachineDescription, "machine.description") { Value = file => file.Machine.Description };
        public static IEnumerable<ConfigEntry> All => [Name, Description];
    }

    public static readonly ModelKeys Embedding = new(
        "embedding",
        (ConfigKeyPath.ModelsEmbeddingProvider, ConfigKeyPath.ModelsEmbeddingUrl, ConfigKeyPath.ModelsEmbeddingModel, ConfigKeyPath.ModelsEmbeddingApiKey),
        SecretVariables.EmbeddingApiKey, models => models.Embedding, (models, model) => models with { Embedding = model });

    public static readonly ModelKeys Reranker = new(
        "reranker",
        (ConfigKeyPath.ModelsRerankerProvider, ConfigKeyPath.ModelsRerankerUrl, ConfigKeyPath.ModelsRerankerModel, ConfigKeyPath.ModelsRerankerApiKey),
        SecretVariables.RerankerApiKey, models => models.Reranker, (models, model) => models with { Reranker = model });

    public static readonly ModelKeys Decision = new(
        "decision",
        (ConfigKeyPath.ModelsDecisionProvider, ConfigKeyPath.ModelsDecisionUrl, ConfigKeyPath.ModelsDecisionModel, ConfigKeyPath.ModelsDecisionApiKey),
        SecretVariables.DecisionApiKey, models => models.Decision, (models, model) => models with { Decision = model });

    public static readonly IntegerEntry Brief = Count(ConfigKeyPath.LimitsBrief, "limits.brief", 3000);

    public static readonly IntegerEntry MinAliases = new(ConfigKeyPath.LimitsPageMinAliases, "limits.page.minAliases", 2, 1, CountMax)
    {
        Restart = true,
        Value = file => Number(file.Limits.Page?.MinAliases ?? MinAliases!.Default),
    };

    public static readonly IntegerEntry RemindAfterDays = Count(ConfigKeyPath.ConsolidationRemindAfterDays, "consolidation.remindAfterDays", 3);
    public static readonly IntegerEntry RemindCandidates = Count(ConfigKeyPath.ConsolidationRemindCandidates, "consolidation.remindCandidates", 2);
    public static readonly IntegerEntry BudgetSeconds = Count(ConfigKeyPath.ConsolidationBudgetSeconds, "consolidation.budgetSeconds", 20);
    public static readonly IntegerEntry MaxConcurrency = Count(ConfigKeyPath.ConsolidationMaxConcurrency, "consolidation.maxConcurrency", 5);
    public static readonly IntegerEntry HintEntryLength = Count(ConfigKeyPath.ConsolidationHintEntryLength, "consolidation.hintEntryLength", 200);
    public static readonly IntegerEntry HintResidentLength = Count(ConfigKeyPath.ConsolidationHintResidentLength, "consolidation.hintResidentLength", 6000);

    public static readonly ThresholdKeys SamePreference = new(
        "samePreference", (ConfigKeyPath.DecisionSamePreferenceCertain, ConfigKeyPath.DecisionSamePreferenceUnlikely), Judgment.SamePreference);
    public static readonly ThresholdKeys SamePage = new(
        "samePage", (ConfigKeyPath.DecisionSamePageCertain, ConfigKeyPath.DecisionSamePageUnlikely), Judgment.SamePage);
    public static readonly ThresholdKeys SameTopic = new(
        "sameTopic", (ConfigKeyPath.DecisionSameTopicCertain, ConfigKeyPath.DecisionSameTopicUnlikely), Judgment.SameTopic);
    public static readonly ThresholdKeys RuleConflict = new(
        "ruleConflict", (ConfigKeyPath.DecisionRuleConflictCertain, ConfigKeyPath.DecisionRuleConflictUnlikely), Judgment.RuleConflict);

    public static readonly IntegerEntry Candidates = Count(ConfigKeyPath.RetrievalCandidates, "retrieval.candidates", 30);
    public static readonly IntegerEntry TopK = Count(ConfigKeyPath.RetrievalTopK, "retrieval.topK", 5);
    public static readonly ProbabilityEntry MinRerankScore = new(ConfigKeyPath.RetrievalMinRerankScore, "retrieval.minRerankScore", RecallPipeline.DefaultMinRerankScore);

    public static readonly IntegerEntry Keep = new(ConfigKeyPath.BackupKeep, "backup.keep", 7, 0, 1000);
    public static readonly ConfigEntry WebDavUrl = new(ConfigKeyPath.BackupWebDavUrl, "backup.webdav.url");
    public static readonly ConfigEntry WebDavUsername = new(ConfigKeyPath.BackupWebDavUsername, "backup.webdav.username");
    public static readonly ConfigEntry WebDavPassword = new(ConfigKeyPath.BackupWebDavPassword, "backup.webdav.password")
    {
        SecretVariable = SecretVariables.WebDavPassword,
        Value = file => file.Backup.WebDav?.Password,
        Rewrite = (file, value) => file.Backup.WebDav is { } webdav
            ? file with { Backup = file.Backup with { WebDav = webdav with { Password = value } } }
            : file,
    };
    public static readonly ConfigEntry WebDavFile = new(ConfigKeyPath.BackupWebDavFile, "backup.webdav.file") { Value = file => file.Backup.WebDav?.File };

    public static class Sync
    {
        public static readonly ConfigEntry Remote = new(ConfigKeyPath.SyncRemote, "sync.remote") { Value = file => file.Sync.Remote };

        public static readonly IntegerEntry PullMinutes = new(ConfigKeyPath.SyncPullMinutes, "sync.pullMinutes", 30, 0, 1440);

        public static IEnumerable<ConfigEntry> All => [Remote, PullMinutes];
    }

    public static readonly IReadOnlyList<ConfigEntry> All =
    [
        Port, Host, MemoryPath, Language,
        .. Machine.All,
        .. Embedding.All, .. Reranker.All, .. Decision.All,
        Brief, MinAliases,
        RemindAfterDays, RemindCandidates, BudgetSeconds, MaxConcurrency, HintEntryLength, HintResidentLength,
        .. SamePreference.All, .. SamePage.All, .. SameTopic.All, .. RuleConflict.All,
        Candidates, TopK, MinRerankScore,
        Keep, WebDavUrl, WebDavUsername, WebDavPassword, WebDavFile,
        .. Sync.All,
    ];

    private static readonly Dictionary<ConfigKeyPath, ConfigEntry> ById = All.ToDictionary(entry => entry.Id);

    public static ConfigEntry Of(ConfigKeyPath id) => ById[id];

    public static readonly IReadOnlyList<ConfigEntry> Secrets = [.. All.Where(entry => entry.SecretVariable is not null)];

    public static readonly IReadOnlyList<ConfigEntry> Restarting = [.. All.Where(entry => entry.Restart)];

    public static readonly IReadOnlyList<ConfigEntry> ReadOnly = [.. All.Where(entry => entry.ReadOnly)];

    public static string DefaultMemoryPath(string tacitHome) => System.IO.Path.Combine(tacitHome, "memory");

    private static IntegerEntry Count(ConfigKeyPath id, string path, int fallback) => new(id, path, fallback, 1, CountMax);

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}

internal static class SecretVariables
{
    public const string EmbeddingApiKey = "TACIT_EMBEDDING_API_KEY";

    public const string RerankerApiKey = "TACIT_RERANKER_API_KEY";

    public const string DecisionApiKey = "TACIT_DECISION_API_KEY";

    public const string WebDavPassword = "TACIT_WEBDAV_PASSWORD";

    public static readonly IReadOnlyList<string> All = [EmbeddingApiKey, RerankerApiKey, DecisionApiKey, WebDavPassword];
}

internal static class CloudFileName
{
    public const string Default = "tacit-backup.zip";

    // Reject / \ : ? # % so the name cannot alter URI resolution (or act as a drive/scheme) or escape the download folder.
    public static bool IsValid(string name) =>
        name.Trim() == name
        && name.IndexOfAny(['/', '\\', ':', '?', '#', '%']) < 0
        && name.Length > ".zip".Length
        && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
}
