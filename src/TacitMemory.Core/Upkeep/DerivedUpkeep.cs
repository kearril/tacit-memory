using System.Globalization;
using Microsoft.Extensions.Logging;
using TacitMemory.Core.Clients;
using TacitMemory.Core.Configuration;
using TacitMemory.Core.Consolidation;
using TacitMemory.Core.Index;
using TacitMemory.Core.Injection;
using TacitMemory.Core.Localization;
using TacitMemory.Core.Logging;
using TacitMemory.Core.Maintenance;
using TacitMemory.Core.Models;
using TacitMemory.Core.Recent;
using TacitMemory.Core.Skills;

namespace TacitMemory.Core.Upkeep;

internal sealed record UpkeepRuntime(
    TacitConfig Config, ISourceWatch Sources, MemoryIndex Index, VectorSync Vectors, AuxiliaryModels Models, Task Backup, Task Judgments, Task Sync);

[Flags]
internal enum Refresh
{
    None = 0,

    Prompts = 1,

    Skills = 2,

    Resident = 4,

    Instructions = 8,
}

internal sealed class DerivedUpkeep : IDisposable
{
    // Debounce window so multi-step editor saves coalesce into a single refresh.
    internal static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(300);

    internal const int RetryLimit = 5;

    private readonly TacitOptions _options;
    private readonly ServiceLog _log;
    private readonly MaintenanceGate _gate;
    private readonly Func<UpkeepRuntime> _runtime;
    private readonly Debounced _resident;
    private readonly Debounced _index;
    private readonly Debounced _prompts;
    private readonly Lock _promptsGate = new();
    private PromptDocuments _promptDocuments;
    private IReadOnlyDictionary<PromptName, string> _promptProblems = new Dictionary<PromptName, string>();
    private readonly Lock _instructionsGate = new();
    private readonly SemaphoreSlim _instructionsBuild = new(1, 1);
    private string? _instructions;
    private string? _instructionsStatus;
    private int _instructionsVersion;
    private readonly HashSet<Task> _running = [];
    private ITimer _dayTimer;
    private bool _disposed;

    public DerivedUpkeep(TacitOptions options, ServiceLog log, MaintenanceGate gate, Func<UpkeepRuntime> runtime, PromptDocuments? prompts = null)
    {
        _options = options;
        _log = log;
        _gate = gate;
        _runtime = runtime;
        _promptDocuments = prompts ?? new PromptDocuments(null, null, null, null);
        _resident = new Debounced(this, RenderResident, Messages.RenderFailed, RenderLock);
        _index = new Debounced(this, SyncIndex, Messages.IndexSyncFailed, exclusive: null, gaveUp: () => _runtime().Index.MarkPossiblyStale());
        // Watching prompts/ afresh throws ArgumentException while the folder is being replaced.
        _prompts = new Debounced(this, ReloadPrompts, Messages.PromptsNotApplied, RenderLock, e => e is ArgumentException);
        _dayTimer = ArmDayTimer();
    }

    internal Lock RenderLock { get; } = new();

    // Held only briefly around refresh state transitions (never while a refresh runs) so watcher threads are not blocked.
    private readonly Lock _state = new();

    public void MemoryChanged(string relative)
    {
        if (AffectsResident(relative))
            _resident.Schedule();
        if (AffectsIndex(relative))
            _index.Schedule();
        if (AffectsInstructions(relative))
            InvalidateInstructions();
    }

    public void EventsLost()
    {
        InvalidateInstructions();
        _resident.Schedule();
        _index.Schedule();
    }

    public void Written(WrittenSource source)
    {
        InvalidateInstructions();
        if (source == WrittenSource.Persona)
            _resident.Schedule();
    }

    public void InvalidateInstructions()
    {
        lock (_instructionsGate)
        {
            _instructions = null;
            _instructionsVersion++;
        }
    }

    public async Task<string> InstructionsAsync(CancellationToken cancellationToken)
    {
        await _instructionsBuild.WaitAsync(cancellationToken);
        try
        {
            var runtime = _runtime();
            var today = _options.Today;
            var unavailable = runtime.Models.Unavailable;
            var skipped = runtime.Index.SkippedFiles;
            var status = string.Join("|", unavailable) + "\n" + string.Join("|", skipped) + "\n" + today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            int version;
            lock (_instructionsGate)
            {
                if (_instructions is not null && _instructionsStatus == status)
                    return _instructions;
                version = _instructionsVersion;
            }

            var recent = RecentSummary.Read(runtime.Config.MemoryPath, today);
            var consolidation = await ConsolidationReminder.RenderAsync(runtime.Config, today, cancellationToken);
            var text = ServerInstructionText.Assemble(runtime.Config.Language, PromptState.Running, unavailable, skipped, recent, consolidation).Text;

            lock (_instructionsGate)
            {
                // A change that arrived while the text was being built makes it stale, so it is not kept.
                if (version == _instructionsVersion)
                {
                    _instructions = text;
                    _instructionsStatus = status;
                }
            }
            return text;
        }
        finally
        {
            _instructionsBuild.Release();
        }
    }

    public void PromptsChanged() => _prompts.Schedule();

    public (PromptDocuments Running, IReadOnlyDictionary<PromptName, string> Problems) PromptState
    {
        get
        {
            lock (_promptsGate)
                return (_promptDocuments, _promptProblems);
        }
    }

    public void UsePrompts(PromptDocuments prompts)
    {
        lock (_promptsGate)
        {
            _promptDocuments = prompts;
            _promptProblems = new Dictionary<PromptName, string>();
        }
    }

    public IReadOnlyList<string> RefreshNow(Refresh what)
    {
        var notices = new List<string>();
        lock (RenderLock)
        {
            if (what.HasFlag(Refresh.Prompts))
                _prompts.RunNow();
            if (what.HasFlag(Refresh.Skills))
                SkillSet.Write(_options.TacitHome, PromptState.Running.Skill);
            if (what.HasFlag(Refresh.Instructions))
                InvalidateInstructions();
            if (what.HasFlag(Refresh.Resident))
                RenderResidentNow(notices);
        }
        return notices;
    }

    public async Task SettledAsync()
    {
        await Settled(_runtime().Sync);
        // A refresh can schedule another, as a prompt reload that changed resident.md schedules a render: go on until no
        // refresh starts and none runs.
        while (true)
        {
            var started = _prompts.Flush() | _resident.Flush() | _index.Flush();
            Task[] running;
            lock (_state)
                running = [.. _running];
            if (!started && running.Length == 0)
                break;
            await Task.WhenAll(running);
        }
        var runtime = _runtime();
        await Task.WhenAll(Settled(runtime.Backup), Settled(runtime.Vectors.Background), Settled(runtime.Judgments));
    }

    internal Task UnderWriteGate(Action work)
    {
        lock (_state)
            return Start(work);
    }

    // Transition from waiting to in-flight under _state so SettledAsync never observes a gap.
    private Task Start(Action work)
    {
        var run = Task.Run(() => RunUnderWriteGateAsync(work));
        _running.Add(run);
        _ = run.ContinueWith(
            done =>
            {
                lock (_state)
                    _running.Remove(done);
            },
            TaskScheduler.Default);
        return run;
    }

    private async Task RunUnderWriteGateAsync(Action work)
    {
        Hold hold;
        try
        {
            hold = await _gate.WriteAsync(CancellationToken.None);
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        try
        {
            work();
        }
        catch (Exception e)
        {
            _log.Notify(LogLevel.Warning, Messages.BackgroundFailed, e.Message);
        }
        finally
        {
            hold.Dispose();
        }
    }

    internal static LogLevel LevelOf(BlockRender render) =>
        render.State is BlockState.Written or BlockState.Unchanged ? LogLevel.Information : LogLevel.Warning;

    private IReadOnlyList<BlockRender> RenderAll() => Binder.RenderAll(_options, _runtime().Config, PromptState.Running);

    private void RenderResident()
    {
        foreach (var result in RenderAll())
            _log.Notify(LevelOf(result), result.Message);
    }

    private void RenderResidentNow(List<string> notices)
    {
        _resident.Cancel();
        try
        {
            foreach (var render in RenderAll())
            {
                _log.Record(LevelOf(render), render.Message);
                if (LevelOf(render) != LogLevel.Information)
                    notices.Add(render.Message);
            }
        }
        catch (Exception e) when (e is TacitException or IOException or UnauthorizedAccessException)
        {
            _log.Record(LogLevel.Warning, Messages.RenderFailed, e.Message);
            notices.Add(Messages.RenderFailed.Format(_runtime().Config.Language, e.Message));
        }
    }

    private void ReloadPrompts()
    {
        var runtime = _runtime();
        runtime.Sources.WatchPromptsAgain();
        var language = runtime.Config.Language;
        var current = PromptState.Running;
        var problems = new Dictionary<PromptName, string>();
        var prompts = PromptFiles.Reload(_options.TacitHome, language, current, problems);
        foreach (var problem in problems.Values.Distinct())
            _log.Notify(LogLevel.Warning, Messages.PromptsNotApplied, problem);
        SkillSet.Write(_options.TacitHome, prompts.Skill);
        _log.Record(LogLevel.Information, LogMessages.PromptsReloaded);
        lock (_promptsGate)
        {
            _promptDocuments = prompts;
            _promptProblems = problems;
        }
        InvalidateInstructions();
        // The resident blocks show resident.md: render them with the new text, as a persona change does.
        if (prompts.Resident != current.Resident)
            _resident.Schedule();
    }

    private void SyncIndex()
    {
        var runtime = _runtime();
        runtime.Index.SyncAll();
        runtime.Vectors.FillInBackground();
    }

    private static bool AffectsIndex(string relative) =>
        relative is MemoryLayout.Persona or MemoryLayout.Candidates
        || MemoryLayout.IsIn(relative, MemoryLayout.Pages)
        || MemoryLayout.IsIn(relative, MemoryLayout.Recent);

    private static bool AffectsInstructions(string relative) =>
        relative is MemoryLayout.Persona or MemoryLayout.Candidates or MemoryLayout.Workstreams
        || MemoryLayout.IsIn(relative, MemoryLayout.Recent)
        || MemoryLayout.IsIn(relative, MemoryLayout.Pages)
        || IsGitHistory(relative);

    private static bool IsGitHistory(string relative) =>
        relative is ".git/HEAD" or ".git/packed-refs"
        || relative.StartsWith(".git/refs/", StringComparison.Ordinal)
        || relative.StartsWith(".git/logs/", StringComparison.Ordinal);

    private static bool AffectsResident(string relative) =>
        relative is MemoryLayout.Persona or MemoryLayout.Workstreams
        || MemoryLayout.IsIn(relative, MemoryLayout.Recent)
        || relative == MemoryLayout.Pages || (relative.StartsWith($"{MemoryLayout.Pages}/", StringComparison.Ordinal) && relative.IndexOf('/', MemoryLayout.Pages.Length + 1) < 0);

    private ITimer ArmDayTimer() => _options.Time.CreateTimer(_ => OnDayChanged(), null, UntilNextMidnight(), Timeout.InfiniteTimeSpan);

    private TimeSpan UntilNextMidnight()
    {
        var now = _options.Time.GetLocalNow().DateTime;
        return now.Date.AddDays(1) - now;
    }

    private void OnDayChanged()
    {
        try
        {
            lock (_state)
            {
                if (_disposed)
                    return;
                _dayTimer.Dispose();
                _dayTimer = ArmDayTimer();
            }
            _resident.Schedule();
        }
        catch (Exception e)
        {
            _log.Notify(LogLevel.Warning, Messages.BackgroundFailed, e.Message);
        }
    }

    private static Task Settled(Task task) => task.ContinueWith(_ => { }, TaskScheduler.Default);

    public void Dispose()
    {
        lock (_state)
        {
            _disposed = true;
            _resident.Dispose();
            _index.Dispose();
            _prompts.Dispose();
            _dayTimer.Dispose();
        }
    }

    private sealed class Debounced : IDisposable
    {
        private readonly DerivedUpkeep _owner;
        private readonly Action _work;
        private readonly Localized _failed;
        private readonly Func<Exception, bool> _alsoTransient;
        private readonly Lock? _exclusive;
        private readonly Action? _gaveUp;
        private readonly ITimer _timer;
        private int _retries;
        private bool _pending;

        // Retries wait for an external process to release a file lock, so Flush leaves them on their timer.
        private bool _retrying;

        public Debounced(
            DerivedUpkeep owner, Action work, Localized failed, Lock? exclusive, Func<Exception, bool>? alsoTransient = null, Action? gaveUp = null)
        {
            _gaveUp = gaveUp;
            _owner = owner;
            _work = work;
            _failed = failed;
            _exclusive = exclusive;
            _alsoTransient = alsoTransient ?? (_ => false);
            _timer = owner._options.Time.CreateTimer(_ => OnTimer(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        public void Schedule()
        {
            lock (_owner._state)
            {
                if (_owner._disposed)
                    return;
                // A new change starts the count again: the file that was held may not be the one that matters now.
                _retries = 0;
                _pending = true;
                _retrying = false;
                _timer.Change(Debounce, Timeout.InfiniteTimeSpan);
            }
        }

        public void Cancel()
        {
            lock (_owner._state)
            {
                if (_owner._disposed)
                    return;
                _pending = false;
                _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            }
        }

        public void RunNow()
        {
            Cancel();
            Run();
        }

        public bool Flush()
        {
            lock (_owner._state)
            {
                if (!_pending || _retrying || _owner._disposed)
                    return false;
                _pending = false;
                _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                _owner.Start(Run);
                return true;
            }
        }

        private void OnTimer()
        {
            try
            {
                lock (_owner._state)
                {
                    if (!_pending || _owner._disposed)
                        return;
                    _pending = false;
                    _owner.Start(Run);
                }
            }
            catch (Exception e)
            {
                _owner._log.Notify(LogLevel.Warning, Messages.BackgroundFailed, e.Message);
            }
        }

        private void Run()
        {
            lock (_owner._state)
            {
                if (_owner._disposed)
                    return;
            }
            try
            {
                if (_exclusive is null)
                    _work();
                else
                    lock (_exclusive)
                        _work();
                lock (_owner._state)
                    _retries = 0;
            }
            catch (Exception e)
            {
                lock (_owner._state)
                {
                    if (_owner._disposed)
                        return;
                    if ((e is IOException or UnauthorizedAccessException || _alsoTransient(e)) && _retries < RetryLimit)
                    {
                        // A file is still held open, which Windows refuses to replace; try again once it settles.
                        _retries++;
                        _pending = true;
                        _retrying = true;
                        _timer.Change(Debounce, Timeout.InfiniteTimeSpan);
                        return;
                    }
                    _retries = 0;
                }
                _owner._log.Notify(LogLevel.Warning, _failed, e.Message);
                _gaveUp?.Invoke();
            }
        }

        public void Dispose() => _timer.Dispose();
    }
}
