using Microsoft.Extensions.Logging;
using TacitMemory.Core.Configuration;
using TacitMemory.Core.Localization;
using TacitMemory.Core.Logging;

namespace TacitMemory.Core.Upkeep;

internal interface ISourceWatch : IDisposable
{
    void Pause();

    void Resume();

    // Re-arm watcher before reading prompts/ so edits made during a reload trigger a follow-up reload.
    void WatchPromptsAgain();
}

internal sealed class FileSourceWatch : ISourceWatch
{
    private readonly string _memoryPath;
    private readonly string _prompts;
    private readonly DerivedUpkeep _upkeep;
    private readonly ServiceLog _log;
    private readonly FileSystemWatcher _memory;
    private readonly Lock _gate = new();
    private FileSystemWatcher? _promptsWatcher;
    private bool _paused;
    private bool _disposed;

    public FileSourceWatch(string memoryPath, string tacitHome, DerivedUpkeep upkeep, ServiceLog log)
    {
        _memoryPath = memoryPath;
        _prompts = PromptFiles.Folder(tacitHome);
        _upkeep = upkeep;
        _log = log;
        _memory = new FileSystemWatcher(memoryPath) { IncludeSubdirectories = true, InternalBufferSize = 64 * 1024 };
        try
        {
            _memory.Changed += OnMemoryChange;
            _memory.Created += OnMemoryChange;
            _memory.Deleted += OnMemoryChange;
            _memory.Renamed += OnMemoryChange;
            _memory.Error += OnMemoryError;
            _memory.EnableRaisingEvents = true;
            WatchPromptsAgain();
        }
        catch
        {
            _memory.Dispose();
            throw;
        }
    }

    public void Pause()
    {
        lock (_gate)
        {
            _paused = true;
            _memory.EnableRaisingEvents = false;
            _promptsWatcher?.Dispose();
            _promptsWatcher = null;
        }
    }

    public void Resume()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _paused = false;
            _memory.EnableRaisingEvents = true;
        }
        WatchPromptsAgain();
    }

    public void WatchPromptsAgain()
    {
        lock (_gate)
        {
            Directory.CreateDirectory(_prompts);
            if (_disposed || _paused)
                return;
            // The new watcher is armed before the old one goes, so a failure leaves the folder watched as it was.
            var next = new FileSystemWatcher(_prompts);
            try
            {
                next.Changed += OnPromptsChange;
                next.Created += OnPromptsChange;
                next.Deleted += OnPromptsChange;
                next.Renamed += OnPromptsChange;
                next.Error += OnPromptsError;
                next.EnableRaisingEvents = true;
            }
            catch
            {
                next.Dispose();
                throw;
            }
            _promptsWatcher?.Dispose();
            _promptsWatcher = next;
        }
    }

    private void OnMemoryChange(object sender, FileSystemEventArgs e) => Tell(() =>
    {
        var paths = e is RenamedEventArgs renamed ? [e.FullPath, renamed.OldFullPath] : new[] { e.FullPath };
        foreach (var path in paths)
            _upkeep.MemoryChanged(Path.GetRelativePath(_memoryPath, path).Replace('\\', '/'));
    });

    private void OnMemoryError(object sender, ErrorEventArgs e) => Tell(_upkeep.EventsLost);

    private void OnPromptsChange(object sender, FileSystemEventArgs e) => Tell(_upkeep.PromptsChanged);

    private void OnPromptsError(object sender, ErrorEventArgs e) => Tell(_upkeep.PromptsChanged);

    // Watcher callbacks must not throw onto FileSystemWatcher's internal thread.
    private void Tell(Action work)
    {
        try
        {
            work();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _log.Notify(LogLevel.Warning, Messages.BackgroundFailed, e.Message);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _memory.Dispose();
            _promptsWatcher?.Dispose();
        }
    }
}

internal sealed class ManualSources
{
    private readonly Lock _gate = new();
    private Attached? _current;

    internal ISourceWatch Attach(DerivedUpkeep upkeep)
    {
        lock (_gate)
            return _current = new Attached(this, upkeep);
    }

    public void MemoryChanged(string relative) => Listening()?.MemoryChanged(relative);

    public void PromptsChanged() => Listening()?.PromptsChanged();

    public void EventsLost() => Listening()?.EventsLost();

    private DerivedUpkeep? Listening()
    {
        lock (_gate)
            return _current is { Paused: false } current ? current.Upkeep : null;
    }

    private sealed class Attached(ManualSources owner, DerivedUpkeep upkeep) : ISourceWatch
    {
        public DerivedUpkeep Upkeep => upkeep;

        public bool Paused { get; private set; }

        public void Pause()
        {
            lock (owner._gate)
                Paused = true;
        }

        public void Resume()
        {
            lock (owner._gate)
                Paused = false;
        }

        public void WatchPromptsAgain()
        {
        }

        public void Dispose()
        {
            lock (owner._gate)
            {
                if (owner._current == this)
                    owner._current = null;
            }
        }
    }
}
