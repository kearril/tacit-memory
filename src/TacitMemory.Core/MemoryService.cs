using System.Net;
using Microsoft.Extensions.Logging;
using TacitMemory.Core.Backup;
using TacitMemory.Core.ClientRecords;
using TacitMemory.Core.Clients;
using TacitMemory.Core.Configuration;
using TacitMemory.Core.Consolidation;
using TacitMemory.Core.Decisions;
using TacitMemory.Core.Git;
using TacitMemory.Core.Index;
using TacitMemory.Core.Injection;
using TacitMemory.Core.Localization;
using TacitMemory.Core.Logging;
using TacitMemory.Core.Maintenance;
using TacitMemory.Core.Models;
using TacitMemory.Core.Pages;
using TacitMemory.Core.Persona;
using TacitMemory.Core.Recent;
using TacitMemory.Core.Retrieval;
using TacitMemory.Core.Skills;
using TacitMemory.Core.Status;
using TacitMemory.Core.Sync;
using TacitMemory.Core.Updates;
using TacitMemory.Core.Upkeep;
using TacitMemory.Core.Workstreams;

namespace TacitMemory.Core;

public sealed class MemoryService : IDisposable
{
    internal const string LogCategory = "TacitMemory";

    private readonly TacitOptions _options;
    private readonly ServiceLog _log;
    private readonly ReleaseCheck _releases;
    private readonly ClientRecordStore _clients;
    private readonly DerivedUpkeep _upkeep;
    private readonly MaintenanceGate _gate = new();
    private readonly MaintenanceRunner _runner;
    private ServiceRuntime _runtime;
    private volatile ExtraListenerStatus? _extraListener;

    private readonly TaskCompletionSource<Exception> _failed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal MemoryService(TacitOptions options, TacitConfig config, Action<string> notice, ILogger logger)
    {
        _options = options;
        var startedAt = options.Time.GetUtcNow();
        _log = new ServiceLog(logger, config.Language, notice);
        Access = new AccessControl(options, config, logger);
        SkillSet.Write(options.TacitHome, config.Prompts.Skill);
        StartupRender = Binder.RenderAll(options, config, config.Prompts);
        _log.Record(LogLevel.Information, LogMessages.Started, ProductVersion.Current, config.Port, config.MemoryPath);
        foreach (var render in StartupRender)
            _log.Record(DerivedUpkeep.LevelOf(render), render.Message);
        _releases = new ReleaseCheck(options.LatestReleaseAddress, options.Time);
        _clients = new ClientRecordStore(ClientRecordStore.PathFor(options), options.Time, _log);

        _upkeep = new DerivedUpkeep(
            options, _log, _gate,
            () =>
            {
                var r = CurrentRuntime;
                return new UpkeepRuntime(r.Config, r.Sources, r.Index, r.Vectors, r.Models, r.Backup.Completion, r.Judgments.Completion, r.SyncSchedule.Completion);
            },
            config.Prompts);
        _runner = new MaintenanceRunner(_gate, _upkeep, _log, () =>
        {
            var r = CurrentRuntime;
            return [r.Vectors.Background, r.Judgments.Completion];
        });

        Tools = new ServiceTools(
            options, _gate, _upkeep, _log,
            () =>
            {
                var r = CurrentRuntime;
                return new ToolRuntime(r.Config, r.Recall, r.Pages, r.Recent, r.Persona, r.Consolidation, r.Sync);
            });
        Browse = new MemoryBrowser(_gate, () =>
        {
            var r = CurrentRuntime;
            return new BrowseRuntime(r.Config, r.Index, r.Reader);
        }, () => _options.Today);
        Reports = new ServiceReports(options, startedAt, _upkeep, () =>
        {
            var r = CurrentRuntime;
            return new ReportRuntime(r.Config, r.Models);
        }, () => _extraListener, _releases);
        Settings = new ServiceSettings(options, _gate, _upkeep, _runner, Access, () => Config, ReloadCore);
        Maintenance = new ServiceMaintenance(
            options, _gate, _upkeep, _runner, _log,
            () =>
            {
                var r = CurrentRuntime;
                return new MaintenanceRuntime(r.Config, r.Index, r.Vectors, r.Models, r.Sources, r.Manual, r.Remote, r.Sync);
            },
            ReloadCore);
        _runtime = OpenRuntime(config);
    }

    private ServiceRuntime CurrentRuntime => Volatile.Read(ref _runtime);

    // Construct all fallible components before assigning state so a failed open leaves no half-initialized runtime.
    private ServiceRuntime OpenRuntime(TacitConfig config)
    {
        AuxiliaryModels? models = null;
        MemoryIndex? index = null;
        ISourceWatch? sources = null;
        try
        {
            OnOpening?.Invoke(config);
            models = new AuxiliaryModels(config, _options.ModelClock, _log);
            index = new MemoryIndex(
                config.MemoryPath, config.Models.Embedding?.Model,
                () => _options.Today, () => new GitCli(config.MemoryPath, config.Language).LastCommitDays(MemoryLayout.Pages));
            index.SyncAll();
            sources = _options.Sources?.Attach(_upkeep) ?? new FileSourceWatch(config.MemoryPath, _options.TacitHome, _upkeep, _log);
        }
        catch
        {
            sources?.Dispose();
            index?.Dispose();
            models?.Dispose();
            throw;
        }

        _upkeep.UsePrompts(config.Prompts);
        if (models.Unconfigured is { Count: > 0 } unconfigured)
            _log.Record(LogLevel.Information, LogMessages.ModelsNotConfigured, string.Join(", ", unconfigured));
        var vectors = new VectorSync(index, models.Embedding);
        var judge = new ChoiceJudge(index, models.Decision);
        var judgments = new JudgmentPool(index, judge, _options.Time, config.Consolidation.MaxConcurrency);
        var consolidation = new ConsolidationServices(index, models.Embedding, vectors, judgments);
        var writer = new MemoryWriter(config, _log, index, vectors, OnWritten);
        var pages = new PageTools(
            _options, config, new DuplicatePageCheck(config, index, models.Embedding, vectors, judge), writer);
        var recent = new RecentTools(_options, config, judge, writer);
        var persona = new PersonaTools(
            _options, config,
            new SamePreferenceCheck(config, index, models.Embedding, vectors, judge),
            new RuleConflictCheck(config, index, models.Embedding, vectors, judge),
            writer);
        var pipeline = new RecallPipeline(config, index, models.Embedding, models.Reranker, vectors, () => _options.Today);
        var reader = new MemoryReader(config, index, pipeline, new WorkstreamBrief(config, index));
        var recall = new RecallTool(config, index, reader);
        var backup = new AutomaticBackup(_options, config, _log, _gate);
        var manual = new ManualBackup(_options, config, _log);
        var remote = new CloudBackup(_options, config, _log);
        var sync = new MemorySync(_options, config, _log, OnPulled);
        var syncSchedule = new SyncSchedule(sync, _gate, _log, _options.Time, config.Sync);

        var runtime = new ServiceRuntime(
            config, models, index, vectors, judgments, consolidation, pages, recent, persona, reader, recall,
            backup, manual, remote, sync, syncSchedule, sources);
        Volatile.Write(ref _runtime, runtime);
        vectors.FillInBackground();
        _upkeep.InvalidateInstructions();
        return runtime;
    }

    // Release runtime resources without nulling _runtime so un-gated readers (Config, statuses, tasks) never throw during reload.
    private void CloseRuntime() => CurrentRuntime.Dispose();

    internal Action<TacitConfig>? OnOpening { get; set; }

    public Task<IReadOnlyList<RestartChange>> ReloadAsync(CancellationToken cancellationToken = default) =>
        _runner.RunAsync("reload", _ => Task.FromResult(ReloadCore()), cancellationToken);

    private IReadOnlyList<RestartChange> ReloadCore()
    {
        var running = Config;
        var loaded = ConfigLoader.Read(_options);
        var next = loaded with
        {
            Port = running.Port,
            ExtraAddress = running.ExtraAddress,
            MemoryPath = running.MemoryPath,
            Language = running.Language,
            Limits = loaded.Limits with { Page = running.Limits.Page },
            Prompts = loaded.Language == running.Language ? loaded.Prompts : PromptFiles.Load(_options.TacitHome, running.Language),
        };

        CloseRuntime();
        try
        {
            OpenRuntime(next);
        }
        catch (Exception failure)
        {
            try
            {
                OpenRuntime(running);
            }
            catch (Exception again)
            {
                _log.Record(LogLevel.Error, LogMessages.ReloadFatal, failure.Message, again.Message);
                _failed.TrySetResult(again);
                throw new TacitException(TacitError.ReloadFailed, MaintenanceMessages.ReloadFatal.Format(running.Language, again.Message), again);
            }

            _log.Record(LogLevel.Warning, LogMessages.ReloadFailed, failure.Message);
            throw new TacitException(TacitError.ReloadFailed, MaintenanceMessages.ReloadFailed.Format(running.Language, failure.Message), failure);
        }

        _upkeep.RefreshNow(Refresh.Skills | Refresh.Resident);
        return RestartChange.Between(running, loaded);
    }

    public Task<Exception> Failed => _failed.Task;

    public TacitConfig Config => CurrentRuntime.Config;

    public MemoryLanguage Language => Config.Language;

    public ServiceTools Tools { get; }

    public MemoryBrowser Browse { get; }

    public ServiceReports Reports { get; }

    public ServiceSettings Settings { get; }

    public ServiceMaintenance Maintenance { get; }

    public AccessControl Access { get; }

    public string Version => ProductVersion.Current;

    public void CheckExtraListenerAllowed()
    {
        if (Config.ExtraAddress is { } extra && !Access.PasswordSet)
            throw new TacitException(TacitError.ConfigInvalid, AccessMessages.PasswordRequiredForExtraAddress.Format(Language, extra));
    }

    public IReadOnlyList<BlockRender> StartupRender { get; }

    public ExtraListenerStatus? ExtraListener => _extraListener;

    public void RecordExtraListener(IPAddress address, int port, string? failureReason)
    {
        var listener = new ExtraListenerStatus(ExtraListenerStatus.AddressOf(address, port), failureReason);
        _extraListener = listener;
        if (listener.FailureReason is null)
            _log.Record(LogLevel.Information, LogMessages.ExtraListenerBound, StatusMessages.ExtraListenerName(listener.Address, Language));
        else
            _log.Notify(LogLevel.Warning, LogMessages.ExtraListenerFailed, StatusMessages.ExtraListenerName(listener.Address, Language), listener.FailureReason);
    }

    public void RecordUnexpectedFailure(Exception cause) =>
        _log.Record(LogLevel.Error, LogMessages.UnexpectedFailure, cause.GetType().Name, cause.Message);

    internal Task SettledAsync() => _upkeep.SettledAsync();

    public void RecordClient(ClientObservation observation) => _clients.Observe(observation);

    public void RecordApiCall(string method, string route, int statusCode, TimeSpan elapsed) =>
        _log.Record(LogLevel.Information, LogMessages.ApiCall, method, route, statusCode, (int)elapsed.TotalMilliseconds);

    private void OnWritten(WrittenSource source)
    {
        var runtime = CurrentRuntime;
        if (runtime.IsDisposed)
            return;
        runtime.Backup.ScheduleIfDue();
        _upkeep.Written(source);
        runtime.SyncSchedule.Schedule(SyncTrigger.AfterWrite);
    }

    private void OnPulled()
    {
        var runtime = CurrentRuntime;
        if (runtime.IsDisposed)
            return;
        runtime.Index.SyncAll();
        runtime.Vectors.FillInBackground();
        _upkeep.EventsLost();
    }

    public void Dispose()
    {
        _upkeep.Dispose();
        var runtime = CurrentRuntime;
        if (!runtime.IsDisposed)
        {
            runtime.Vectors.Background.Wait(TimeSpan.FromSeconds(5));
            runtime.Judgments.Completion.Wait(TimeSpan.FromSeconds(5));
            runtime.Backup.Completion.Wait(TimeSpan.FromSeconds(5));
            runtime.SyncSchedule.Completion.Wait(TimeSpan.FromSeconds(5));
        }
        CloseRuntime();
        _releases.Dispose();
        _gate.Dispose();
    }

    private sealed record ServiceRuntime(
        TacitConfig Config,
        AuxiliaryModels Models,
        MemoryIndex Index,
        VectorSync Vectors,
        JudgmentPool Judgments,
        ConsolidationServices Consolidation,
        PageTools Pages,
        RecentTools Recent,
        PersonaTools Persona,
        MemoryReader Reader,
        RecallTool Recall,
        AutomaticBackup Backup,
        ManualBackup Manual,
        CloudBackup Remote,
        MemorySync Sync,
        SyncSchedule SyncSchedule,
        ISourceWatch Sources) : IDisposable
    {
        private int _disposed;

        public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;
            SyncSchedule.Dispose();
            Sources.Dispose();
            Index.Dispose();
            Models.Dispose();
        }
    }
}
