using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using TacitMemory.Core.Configuration;
using TacitMemory.Core.Localization;
using TacitMemory.Core.Logging;
using TacitMemory.Core.Maintenance;

namespace TacitMemory.Core.Backup;

internal sealed partial class AutomaticBackup(TacitOptions options, TacitConfig config, ServiceLog log, MaintenanceGate gate)
{
    private readonly string _directory = Path.Combine(options.TacitHome, "backups");

    private readonly BackupArchive _archive = new(options, config);

    private Task _completion = Task.CompletedTask;

    internal Task Completion => _completion;

    public void ScheduleIfDue()
    {
        if (config.Backup.Keep == 0)
            return;
        _completion = _completion.ContinueWith(_ => RunIfDueAsync(), TaskScheduler.Default).Unwrap();
    }

    // Never let exceptions escape; nobody awaits this background run except tests.
    private async Task RunIfDueAsync()
    {
        try
        {
            // Holds the write slot from the check to the end of the pack, so no write replaces a file while it is read.
            using var hold = await gate.WriteAsync(CancellationToken.None);
            var target = Path.Combine(_directory, FileNameFor(options.Today));
            if (File.Exists(target))
                return;

            if (options.BeforeBackupPack is { } beforePack)
                await beforePack();
            await _archive.WriteAsync(BackupKind.Auto, target, CancellationToken.None);
            Prune();
            log.Record(LogLevel.Information, LogMessages.BackupWritten, target);
            if (config.HoldsPlaintextSecret)
                log.Notify(LogLevel.Information, BackupMessages.BackupPlaintextKey, Path.Combine(options.TacitHome, "config.yaml"));
        }
        catch (ObjectDisposedException)
        {
            // The service is shutting down; the run is simply not needed.
        }
        catch (Exception e)
        {
            log.Notify(LogLevel.Warning, BackupMessages.BackupFailed, e.Message);
        }
    }

    private void Prune()
    {
        var backups = Directory.EnumerateFiles(_directory)
            .Where(path => AutomaticName().IsMatch(Path.GetFileName(path)))
            .Order(StringComparer.Ordinal)
            .ToList();
        foreach (var stale in backups.Take(Math.Max(0, backups.Count - config.Backup.Keep)))
            File.Delete(stale);
    }

    private static string FileNameFor(DateOnly day) => $"auto-{day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.zip";

    [GeneratedRegex(@"^auto-\d{4}-\d{2}-\d{2}\.zip$")]
    private static partial Regex AutomaticName();
}
