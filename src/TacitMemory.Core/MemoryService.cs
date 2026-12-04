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
using TacitMemory.Core.Upkeep;
using TacitMemory.Core.Workstreams;

namespace TacitMemory.Core;

public sealed class MemoryService : IDisposable
{
    internal const string LogCategory = "TacitMemory";

    private readonly TacitOptions _options;
    private AutomaticBackup _backup = null!;
    private ManualBackup _manual = null!;
    private CloudBackup _remote = null!;
    private MemorySync _sync = null!;
    private SyncSchedule _syncSchedule = null!;
    private readonly ServiceLog _log;
    private readonly ClientRecordStore _clients;
    private ISourceWatch _sources = null!;

    private readonly DerivedUpkeep _upkeep;

    private readonly MaintenanceGate _gate = new();
    private readonly MaintenanceRunner _runner;
    private PageTools _pages = null!;
    private RecentTools _recent = null!;
    private PersonaTools _persona = null!;
    private AuxiliaryModels _models = null!;
    private MemoryIndex _index = null!;
    private VectorSync _vectors = null!;
    private JudgmentPool _judgments = null!;
    private ConsolidationServices _consolidation = null!;
    private RecallPipeline _pipeline = null!;
    private MemoryReader _reader = null!;

    private RecallTool _recall = null!;
    private volatile ExtraListenerStatus? _extraListener;

    private bool _runtimeOpen;

    private readonly TaskCompletionSource<Exception> _failed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal MemoryService(TacitOptions options, TacitConfig config, Action<string> notice, ILogger logger)
    {
        _options = options;
        var startedAt = options.Time.GetUtcNow();
        Config = config;
        _log = new ServiceLog(logger, config.Language, notice);
        Access = new AccessControl(options, config, logger);
        SkillSet.Write(options.TacitHome, config.Prompts.Skill);
        StartupRender = Binder.RenderAll(options, config, config.Prompts);
        _log.Record(LogLevel.Information, LogMessages.Started, ProductVersion.Current, config.Port, config.MemoryPath);
        foreach (var render in StartupRender)
            _log.Record(DerivedUpkeep.LevelOf(render), render.Message);
        _clients = new ClientRecordStore(ClientRecordStore.PathFor(options), options.Time, _log);

        _upkeep = new DerivedUpkeep(
            options, _log, _gate,
            () => new UpkeepRuntime(Config, _sources, _index, _vectors, _models, _backup.Completion, _judgments.Completion, _syncSchedule.Completion));
        _runner = new MaintenanceRunner(_gate, _upkeep, _log, () => [_vectors.Background, _judgments.Completion]);

        Tools = new ServiceTools(
            options, _gate, _upkeep, _log, () => new ToolRuntime(Config, _recall, _pages, _recent, _persona, _consolidation, _sync));
        Browse = new MemoryBrowser(_gate, () => new BrowseRuntime(Config, _index, _reader), () => _options.Today);
        Reports = new ServiceReports(options, startedAt, _upkeep, () => new ReportRuntime(Config, _models), () => _extraListener);
        Settings = new ServiceSettings(options, _gate, _upkeep, _runner, Access, () => Config, ReloadCore);
        Maintenance = new ServiceMaintenance(
            options, _gate, _upkeep, _runner, _log,
            () => new MaintenanceRuntime(Config, _index, _vectors, _models, _sources, _manual, _remote, _sync), ReloadCore);
        OpenRuntime(config);
    }

    // Construct all fallible components before assigning fields so a failed open leaves no half-initialized state.
    private void OpenRuntime(TacitConfig config)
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

        Config = config;
        _upkeep.UsePrompts(config.Prompts);
        _models = models;
        if (_models.Unconfigured is { Count: > 0 } unconfigured)
            _log.Record(LogLevel.Information, LogMessages.ModelsNotConfigured, string.Join(", ", unconfigured));
        _index = index;
        _vectors = new VectorSync(_index, _models.Embedding);
        var judge = new ChoiceJudge(_index, _models.Decision);
        _judgments = new JudgmentPool(_index, judge, _options.Time, config.Consolidation.MaxConcurrency);
        _consolidation = new ConsolidationServices(_index, _models.Embedding, _vectors, _judgments);
        _vectors.FillInBackground();
        var writer = new MemoryWriter(config, _log, _index, _vectors, OnWritten);
        _pages = new PageTools(
            _options, config, new DuplicatePageCheck(config, _index, _models.Embedding, _vectors, judge), writer);
        _recent = new RecentTools(_options, config, judge, writer);
        _persona = new PersonaTools(
            _options, config,
            new SamePreferenceCheck(config, _index, _models.Embedding, _vectors, judge),
            new RuleConflictCheck(config, _index, _models.Embedding, _vectors, judge),
            writer);
        _pipeline = new RecallPipeline(config, _index, _models.Embedding, _models.Reranker, _vectors, () => _options.Today);
        _reader = new MemoryReader(_index, _pages, _pipeline, new WorkstreamBrief(config, _index));
        _recall = new RecallTool(config, _index, _reader);
        _backup = new AutomaticBackup(_options, config, _log, _gate);
        _manual = new ManualBackup(_options, config, _log);
        _remote = new CloudBackup(_options, config, _log);
        _sync = new MemorySync(_options, config, _log, OnPulled);
        _syncSchedule = new SyncSchedule(_sync, _gate, _log, _options.Time, config.Sync);

        _sources = sources;
        _runtimeOpen = true;
        _upkeep.InvalidateInstructions();
    }

    private void CloseRuntime()
    {
        if (!_runtimeOpen)
            return;
        _runtimeOpen = false;
        _syncSchedule.Dispose();
        _sources.Dispose();
        _index.Dispose();
        _models.Dispose();
    }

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

    public TacitConfig Config { get; private set; }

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
        _backup.ScheduleIfDue();
        _upkeep.Written(source);
        _syncSchedule.Schedule(SyncTrigger.AfterWrite);
    }

    private void OnPulled()
    {
        _index.SyncAll();
        _vectors.FillInBackground();
        _upkeep.EventsLost();
    }

    public void Dispose()
    {
        _upkeep.Dispose();
        _vectors.Background.Wait(TimeSpan.FromSeconds(5));
        _judgments.Completion.Wait(TimeSpan.FromSeconds(5));
        _backup.Completion.Wait(TimeSpan.FromSeconds(5));
        _syncSchedule.Completion.Wait(TimeSpan.FromSeconds(5));
        CloseRuntime();
        _gate.Dispose();
    }
}
