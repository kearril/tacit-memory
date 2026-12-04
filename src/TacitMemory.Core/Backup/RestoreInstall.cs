using Microsoft.Extensions.Logging;
using TacitMemory.Core.Configuration;
using TacitMemory.Core.Localization;
using TacitMemory.Core.Logging;
using TacitMemory.Core.Maintenance;

namespace TacitMemory.Core.Backup;

internal sealed record RestoredConfig(string? MemoryPath, string? Problem);

// Staging and previous-content folders live inside memory.path (prefixed .tacit-) so moves are same-volume renames and ignored as content.
internal sealed class RestoreInstall(TacitOptions options, TacitConfig config, ServiceLog log, string id)
{
    private const string StagingPrefix = ".tacit-restore-";
    private const string PreviousPrefix = ".tacit-previous-";

    private readonly string _memory = Path.TrimEndingDirectorySeparator(config.MemoryPath);
    private readonly MoveJournal _journal = new();

    private string Staging => Path.Combine(_memory, StagingPrefix + id);
    private string Previous => Path.Combine(_memory, PreviousPrefix + id);
    private string Work => Path.Combine(options.TacitHome, "restore-" + id);
    private string[] Folders => [Staging, Previous, Work];

    public static bool IsRestoreFolder(string name) =>
        name.StartsWith(StagingPrefix, StringComparison.Ordinal) || name.StartsWith(PreviousPrefix, StringComparison.Ordinal);

    public async Task<string> WriteSafetyBackupAsync(List<string> notices, CancellationToken cancellationToken)
    {
        var target = Path.Combine(options.TacitHome, "backups", $"pre-restore-{BackupNames.Stamp(options)}.zip");
        var bytes = await new BackupArchive(options, config).WriteAsync(BackupKind.PreRestore, target, cancellationToken);
        log.Record(LogLevel.Information, LogMessages.PreRestoreWritten, target, bytes);
        if (config.HoldsPlaintextSecret)
        {
            var notice = BackupMessages.BackupPlaintextKey.Format(config.Language, Path.Combine(options.TacitHome, "config.yaml"));
            log.Record(LogLevel.Information, notice);
            notices.Add(notice);
        }

        return target;
    }

    public RestoredConfig Apply(RestoreArchive archive, bool withConfig)
    {
        archive.ExtractMemory(Staging);
        Directory.CreateDirectory(Previous);
        SwapMemory();
        if (!withConfig)
            return new RestoredConfig(null, null);

        Directory.CreateDirectory(Work);
        SwapConfigAndPrompts(archive);
        return ReadRestoredConfig();
    }

    private RestoredConfig ReadRestoredConfig()
    {
        try
        {
            return new RestoredConfig(ConfigLoader.Read(options).MemoryPath, null);
        }
        catch (TacitException e)
        {
            return new RestoredConfig(null, e.Message);
        }
    }

    public void Finish()
    {
        _journal.Forget();
        foreach (var folder in Folders)
            CleanUp(folder);
    }

    public TacitException RollBack(Exception cause, string safety)
    {
        var language = config.Language;
        string? undoFailure = null;
        try
        {
            _journal.Undo();
        }
        catch (Exception undo)
        {
            undoFailure = undo.Message;
        }

        if (undoFailure is null)
        {
            foreach (var folder in Folders)
                CleanUp(folder);
            log.Record(LogLevel.Warning, LogMessages.RestoreRolledBack, safety);
            return new TacitException(TacitError.RestoreFailed, RestoreMessages.Failed.Format(language, cause.Message, safety), cause);
        }

        var kept = string.Join(", ", Folders.Where(Directory.Exists));
        log.Record(LogLevel.Warning, LogMessages.RestoreRollbackFailed, undoFailure, kept);
        return new TacitException(
            TacitError.RestoreFailed, RestoreMessages.FailedRollbackFailed.Format(language, cause.Message, undoFailure, kept, safety), cause);
    }

    private void SwapMemory()
    {
        foreach (var child in Directory.EnumerateFileSystemEntries(_memory).ToList())
        {
            var name = Path.GetFileName(child);
            if (name != MemoryLayout.Cache && !IsRestoreFolder(name))
                _journal.Move(child, Path.Combine(Previous, name));
        }

        foreach (var child in Directory.EnumerateFileSystemEntries(Staging).ToList())
            _journal.Move(child, Path.Combine(_memory, Path.GetFileName(child)));
    }

    private void SwapConfigAndPrompts(RestoreArchive archive)
    {
        var previous = Path.Combine(Work, "previous");
        Directory.CreateDirectory(previous);
        var stagedConfig = Path.Combine(Work, "config.yaml");
        var stagedPrompts = Path.Combine(Work, "prompts");
        archive.ExtractConfig(stagedConfig);
        archive.ExtractPrompts(stagedPrompts);

        var configFile = Path.Combine(options.TacitHome, "config.yaml");
        if (File.Exists(configFile))
            _journal.Move(configFile, Path.Combine(previous, "config.yaml"));
        _journal.Move(stagedConfig, configFile);

        var prompts = PromptFiles.Folder(options.TacitHome);
        if (Directory.Exists(prompts))
            _journal.Move(prompts, Path.Combine(previous, "prompts"));
        _journal.Move(stagedPrompts, prompts);
    }

    private void CleanUp(string folder)
    {
        try
        {
            MoveJournal.DeleteTree(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.Record(LogLevel.Warning, LogMessages.TemporaryFolderKept, folder);
        }
    }
}
