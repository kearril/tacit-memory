using System.Globalization;
using System.Text.Json;
using TacitMemory.Core.Backup;
using TacitMemory.Core.ClientRecords;
using TacitMemory.Core.Configuration;
using TacitMemory.Core.Consolidation;
using TacitMemory.Core.Localization;
using TacitMemory.Core.Logging;
using TacitMemory.Core.Sync;

namespace TacitMemory.Core.Status;

internal static class StatusReporter
{
    public static async Task<StatusReport> RunningAsync(
        TacitOptions options, TacitConfig config, Uri endpoint, string version, TimeSpan uptime, IReadOnlyList<ModelStatus> models,
        ExtraListenerStatus? extraListener, IReadOnlyList<PromptProblem> prompts, CancellationToken cancellationToken)
    {
        var language = config.Language;
        var shared = await SharedAsync(options, config, cancellationToken);
        var web = WebAddress(endpoint);
        List<string> lines =
        [
            StatusMessages.ServiceRunning.In(language),
            StatusMessages.ServiceAddress.Format(language, endpoint),
            StatusMessages.ServiceVersion.Format(language, version),
            StatusMessages.ServiceUptime.Format(language, Uptime(language, uptime)),
            StatusMessages.WebAddress.Format(language, web),
        ];
        if (extraListener is not null)
            lines.Add(extraListener.Line(language));
        return shared with
        {
            Service = new ServiceStatus(
                StatusMessages.ServiceTitle.In(language),
                lines,
                Running: true,
                endpoint,
                version,
                (long)uptime.TotalSeconds,
                OtherProgramAnswered: false,
                web,
                extraListener),
            Models = Models(language, models),
            Prompts = prompts.Count == 0 ? null : new PromptsStatus(
                StatusMessages.PromptsTitle.In(language),
                [.. prompts.Select(item => StatusMessages.PromptKept.Format(language, $"prompts/{FileName(item.Name)}", item.Problem))],
                prompts),
        };
    }

    private static string FileName(PromptName name) => Path.GetFileName(PromptFiles.PathOf("", name));

    private static Uri WebAddress(Uri endpoint) => new(endpoint, "/ui/");

    public static async Task<StatusReport> OfflineAsync(TacitOptions options, TacitConfig config, bool otherProgramAnswered, CancellationToken cancellationToken)
    {
        var shared = await SharedAsync(options, config, cancellationToken);
        return shared with
        {
            Service = OfflineService(config.Language, config.Port, otherProgramAnswered, config.ExtraAddress),
            Models = OfflineModels(config.Language, config.Models),
        };
    }

    private static ModelsStatus? OfflineModels(MemoryLanguage language, ModelsConfig models)
    {
        var unconfigured = ModelRoles.Unconfigured(models)
            .Select(role => new ModelStatus(ModelRoles.Name(role), ModelState.Unconfigured, null))
            .ToList();
        return unconfigured.Count == 0 ? null : Models(language, unconfigured);
    }

    private static ServiceStatus OfflineService(MemoryLanguage language, int port, bool otherProgramAnswered, System.Net.IPAddress? extra = null)
    {
        var endpoint = new Uri($"http://127.0.0.1:{port}/mcp");
        var line = otherProgramAnswered
            ? StatusMessages.ServiceNotRunningOtherProgram.Format(language, port)
            : StatusMessages.ServiceNotRunning.In(language);
        var web = WebAddress(endpoint);
        var extraListener = extra is null ? null : new ExtraListenerStatus(ExtraListenerStatus.AddressOf(extra, port), null);
        List<string> lines = [line, StatusMessages.ServiceAddress.Format(language, endpoint), StatusMessages.WebAddress.Format(language, web)];
        if (extraListener is not null)
            lines.Add(StatusMessages.ExtraListenerNotRunning.Format(language, StatusMessages.ExtraListenerName(extraListener.Address, language)));
        return new ServiceStatus(
            StatusMessages.ServiceTitle.In(language),
            lines,
            Running: false,
            Endpoint: endpoint,
            Version: null,
            UptimeSeconds: null,
            OtherProgramAnswered: otherProgramAnswered,
            WebAddress: web,
            ExtraListener: extraListener);
    }

    public static StatusReport InvalidConfig(TacitOptions options, TacitException error, LooseSettings settings, bool otherProgramAnswered)
    {
        var language = settings.Language;
        var lines = error.Message.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return new StatusReport
        {
            Config = new ConfigStatus(StatusMessages.ConfigTitle.In(language), lines),
            Service = OfflineService(language, settings.Port, otherProgramAnswered),
            Clients = Clients(options, language),
            Logs = Logs(options, language),
        };
    }

    public static string NotRunningHint(MemoryLanguage language, int port, bool otherProgramAnswered) => otherProgramAnswered
        ? StatusMessages.NotRunningHintOtherProgram.Format(language, port)
        : StatusMessages.NotRunningHint.Format(language);

    private static async Task<StatusReport> SharedAsync(TacitOptions options, TacitConfig config, CancellationToken cancellationToken)
    {
        var language = config.Language;
        var (summary, unreadable) = await ReadConsolidationAsync(options, config, cancellationToken);
        return new StatusReport
        {
            Clients = Clients(options, language),
            Bindings = BindingChecks.Produce(options, language),
            Consolidation = Consolidation(language, summary, unreadable),
            Pending = Pending(language, summary, unreadable),
            Backups = Backups(options, config),
            Sync = await SyncAsync(options, config, cancellationToken),
            Logs = Logs(options, language),
            Secrets = Secrets(config),
        };
    }

    private static ClientsStatus Clients(TacitOptions options, MemoryLanguage language)
    {
        var title = StatusMessages.ClientsTitle.In(language);
        var (clients, unreadable) = ClientRecordStore.ReadFor(ClientRecordStore.PathFor(options));
        if (unreadable is not null)
            return new ClientsStatus(title, [StatusMessages.ClientsUnreadable.Format(language, unreadable)], []);
        if (clients.Count == 0)
            return new ClientsStatus(title, [StatusMessages.ClientsNone.In(language)], []);

        var items = clients.OrderByDescending(client => client.LastSeen).ThenBy(client => client.Name, StringComparer.Ordinal).ToList();
        var lines = items.Select(client => StatusMessages.ClientLine.Format(
            language,
            client.Name,
            client.LastSeen.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            client.ProtocolVersion,
            Declared(client.Capabilities, language),
            Declared(client.Extensions, language)))
            .ToList();
        return new ClientsStatus(title, lines, items);
    }

    private static string Declared(IReadOnlyList<string> values, MemoryLanguage language) =>
        values.Count == 0 ? StatusMessages.ClientNothingDeclared.In(language) : string.Join(", ", values);

    private static async Task<(ConsolidationSummary? Summary, string? Unreadable)> ReadConsolidationAsync(
        TacitOptions options, TacitConfig config, CancellationToken cancellationToken)
    {
        try
        {
            return (await ConsolidationSummary.ReadAsync(config, options.Today, cancellationToken), null);
        }
        catch (TacitException e) when (e.Error == TacitError.GitFailed)
        {
            return (null, e.Message);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (null, e.Message);
        }
    }

    private static ConsolidationStatus Consolidation(MemoryLanguage language, ConsolidationSummary? summary, string? unreadable)
    {
        var title = StatusMessages.ConsolidationTitle.In(language);
        if (summary is null)
            return new ConsolidationStatus(title, [StatusMessages.ConsolidationUnreadable.Format(language, unreadable)], null, null);

        var baseline = summary.Baseline;
        if (baseline.Commit is not { } commit)
            return new ConsolidationStatus(title, [StatusMessages.ConsolidationNever.In(language)], null, null);

        var day = commit.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var ago = DaysAgo(language, summary.DaysSince!.Value);
        var line = baseline.Kind == BaselineKind.Consolidation
            ? StatusMessages.ConsolidationOn.Format(language, day, ago)
            : StatusMessages.ConsolidationFromInit.Format(language, day, ago);
        return new ConsolidationStatus(title, [line], commit.Day, summary.DaysSince);
    }

    private static PendingStatus Pending(MemoryLanguage language, ConsolidationSummary? summary, string? unreadable)
    {
        var title = StatusMessages.PendingTitle.In(language);
        if (summary is null)
            return new PendingStatus(title, [StatusMessages.PendingUnreadable.Format(language, unreadable)], null, null, null);

        var candidates = summary.CandidatesReadable ? summary.Candidates : (int?)null;
        return new PendingStatus(
            title,
            [
                candidates is { } count
                    ? StatusMessages.PendingCandidates.Format(language, count)
                    : StatusMessages.PendingCandidatesUnknown.In(language),
                StatusMessages.PendingFormatProblems.Format(language, summary.Problems),
                summary.WorkstreamEmpty ? StatusMessages.PendingWorkstreamEmpty.In(language) : StatusMessages.PendingWorkstreamSet.In(language),
                StatusMessages.PendingWeeks.Format(language, summary.UnsummarizedWeeks),
            ],
            candidates,
            summary.Problems,
            summary.WorkstreamEmpty,
            summary.UnsummarizedWeeks);
    }

    private static BackupsStatus Backups(TacitOptions options, TacitConfig config)
    {
        var language = config.Language;
        var title = BackupMessages.BackupsTitle.In(language);
        var latest = LocalBackups.Read(options).FirstOrDefault();
        var local = latest is null
            ? BackupMessages.BackupNone.In(language)
            : BackupMessages.BackupLatest.Format(language, latest.Name, latest.At.LocalDateTime);
        var (remote, lastRemote) = RemoteLine(options, config);
        return new BackupsStatus(
            title,
            [local, remote],
            latest?.Name,
            latest?.At,
            lastRemote);
    }

    private static (string Line, CloudBackupRecord? Record) RemoteLine(TacitOptions options, TacitConfig config)
    {
        var language = config.Language;
        if (config.Backup.WebDav is null)
            return (BackupMessages.BackupCloudNotConfigured.In(language), null);

        try
        {
            if (CloudBackup.ReadLast(options) is not { } record)
                return (BackupMessages.BackupCloudNever.In(language), null);
            var when = record.At.LocalDateTime;
            return record.Succeeded
                ? (BackupMessages.BackupCloudSucceeded.Format(language, when), record)
                : (BackupMessages.BackupCloudFailed.Format(language, when, record.Error), record);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return (BackupMessages.BackupCloudUnreadable.Format(language, e.Message), null);
        }
    }

    private static async Task<SyncStatus> SyncAsync(TacitOptions options, TacitConfig config, CancellationToken cancellationToken)
    {
        var language = config.Language;
        var title = SyncMessages.Title.In(language);
        if (config.Sync.Remote is not { } remote)
            return new SyncStatus(title, [SyncMessages.StatusOff.In(language)], null, null, null);

        SyncRecord? last = null;
        string lastLine;
        try
        {
            last = MemorySync.ReadLast(options);
            lastLine = last is null
                ? SyncMessages.StatusNever.In(language)
                : SyncMessages.StatusLast.Format(language, last.At.LocalDateTime, OutcomeText(language, last));
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            lastLine = SyncMessages.StatusUnreadable.Format(language, e.Message);
        }

        int? unpushed = null;
        string unpushedLine;
        try
        {
            unpushed = await MemorySync.UnpushedAsync(config, cancellationToken);
            unpushedLine = SyncMessages.StatusUnpushed.Format(language, unpushed);
        }
        catch (TacitException e) when (e.Error == TacitError.GitFailed)
        {
            unpushedLine = SyncMessages.StatusUnpushedUnknown.Format(language, e.Message);
        }

        List<string> lines = [SyncMessages.StatusRemote.Format(language, remote), lastLine, unpushedLine];
        if (last is { Paused: true })
            lines.Add((last.Outcome == SyncOutcome.Conflict ? SyncMessages.StatusResolve : SyncMessages.StatusChooseSide).In(language));
        return new SyncStatus(title, lines, remote, last, unpushed);
    }

    private static string OutcomeText(MemoryLanguage language, SyncRecord record) => record.Outcome switch
    {
        SyncOutcome.Synced => SyncMessages.OutcomeSynced.In(language),
        SyncOutcome.Failed => SyncMessages.OutcomeFailed.Format(language, record.Detail),
        SyncOutcome.HandEdits => SyncMessages.OutcomeHandEdits.Format(language, record.Detail),
        SyncOutcome.Conflict => SyncMessages.OutcomeConflict.Format(language, record.Detail),
        SyncOutcome.Unrelated => SyncMessages.OutcomeUnrelated.In(language),
        _ => SyncMessages.OutcomeRestorePaused.In(language),
    };

    private static SecretsStatus Secrets(TacitConfig config)
    {
        var language = config.Language;
        var items = new List<SecretStatus>();
        var lines = new List<string>();

        void Add(string owner, string key, string variable, bool configured, SecretValue? secret)
        {
            if (!configured)
            {
                lines.Add(StatusMessages.SecretNotConfigured.Format(language, owner));
                return;
            }
            var item = SecretItem($"{owner}.{key}", variable, secret);
            items.Add(item);
            lines.Add(SecretLine(language, item));
        }

        Add("models.embedding", "apiKey", SecretVariables.EmbeddingApiKey, config.Models.Embedding is not null, config.Models.Embedding?.ApiKey);
        Add("models.reranker", "apiKey", SecretVariables.RerankerApiKey, config.Models.Reranker is not null, config.Models.Reranker?.ApiKey);
        Add("models.decision", "apiKey", SecretVariables.DecisionApiKey, config.Models.Decision is not null, config.Models.Decision?.ApiKey);
        Add("backup.webdav", "password", SecretVariables.WebDavPassword, config.Backup.WebDav is not null, config.Backup.WebDav?.Password);
        return new SecretsStatus(StatusMessages.SecretsTitle.In(language), lines, items);
    }

    private static SecretStatus SecretItem(string key, string variable, SecretValue? secret) => new(
        key,
        variable,
        secret?.Source,
        Overridden: secret is { Source: SecretSource.Environment, WrittenInConfig: true });

    private static string SecretLine(MemoryLanguage language, SecretStatus item) => item.Source switch
    {
        SecretSource.Environment when item.Overridden => StatusMessages.SecretFromEnvironmentOverridden.Format(language, item.Key, item.Variable),
        SecretSource.Environment => StatusMessages.SecretFromEnvironment.Format(language, item.Key, item.Variable),
        SecretSource.ConfigFile => StatusMessages.SecretFromConfig.Format(language, item.Key),
        _ => StatusMessages.SecretMissing.Format(language, item.Key, item.Variable),
    };

    private static ModelsStatus Models(MemoryLanguage language, IReadOnlyList<ModelStatus> models) => new(
        StatusMessages.ModelsTitle.In(language),
        models.Select(model => ModelLine(language, model)).ToList(),
        models);

    private static string ModelLine(MemoryLanguage language, ModelStatus model) => model.State switch
    {
        ModelState.CoolingDown => StatusMessages.ModelCoolingDown.Format(language, model.Role, model.CoolingSeconds),
        ModelState.Unconfigured => StatusMessages.ModelUnconfigured.Format(language, model.Role),
        _ => StatusMessages.ModelAvailable.Format(language, model.Role),
    };

    private static string DaysAgo(MemoryLanguage language, int days) =>
        days == 1 ? StatusMessages.DayAgo.In(language) : StatusMessages.DaysAgo.Format(language, days);

    private static LogsStatus Logs(TacitOptions options, MemoryLanguage language)
    {
        var directory = ServiceLogFiles.DirectoryOf(options.TacitHome);
        var title = StatusMessages.LogsTitle.In(language);
        var where = StatusMessages.LogsDirectory.Format(language, directory);
        IReadOnlyList<ServiceLogEntry> today;
        try
        {
            today = ServiceLogReader.Read(options.TacitHome, options.Today) ?? [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new LogsStatus(title, [where, StatusMessages.LogsTodayUnreadable.Format(language, e.Message)], directory, null, null);
        }

        var warnings = today.Count(entry => entry.Level == ServiceLogLevel.Warning);
        var errors = today.Count(entry => entry.Level == ServiceLogLevel.Error);
        var counts = warnings + errors == 0
            ? StatusMessages.LogsTodayQuiet.In(language)
            : StatusMessages.LogsToday.Format(language, warnings, errors);
        return new LogsStatus(title, [where, counts], directory, warnings, errors);
    }

    private static string Uptime(MemoryLanguage language, TimeSpan uptime)
    {
        var parts = new List<string>();
        if (uptime.Days > 0)
            parts.Add(StatusMessages.UptimeDays.Format(language, uptime.Days));
        if (uptime.Hours > 0)
            parts.Add(StatusMessages.UptimeHours.Format(language, uptime.Hours));
        if (uptime.Minutes > 0)
            parts.Add(StatusMessages.UptimeMinutes.Format(language, uptime.Minutes));
        parts.Add(StatusMessages.UptimeSeconds.Format(language, uptime.Seconds));
        return string.Join(" ", parts);
    }
}
