using Microsoft.Extensions.Logging;
using TacitMemory.Core.Configuration;
using TacitMemory.Core.Localization;
using TacitMemory.Core.Logging;

namespace TacitMemory.Core.Backup;

internal sealed class CloudDownload(TacitOptions options, TacitConfig config, ServiceLog log)
{
    private const string FolderName = ".download";

    public static string FileOf(TacitOptions options, WebDavConfig webDav) => Path.Combine(FolderOf(options), webDav.File);

    public static bool IsDownload(TacitOptions options, string path) =>
        string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFullPath(FolderOf(options)), StringComparison.OrdinalIgnoreCase);

    private static string FolderOf(TacitOptions options) => Path.Combine(options.TacitHome, "backups", FolderName);

    public async Task<string> FetchAsync(CancellationToken cancellationToken)
    {
        var webDav = config.Backup.WebDav
            ?? throw new TacitException(TacitError.CloudBackupNotConfigured, BackupMessages.CloudBackupNotConfigured.In(config.Language));
        var file = FileOf(options, webDav);
        var folder = Directory.CreateDirectory(FolderOf(options));
        foreach (var earlier in folder.EnumerateFiles())
            Discard(earlier.FullName);
        using (var client = new WebDavClient(webDav, config.Language))
            await client.DownloadAsync(file, cancellationToken);

        log.Record(LogLevel.Information, LogMessages.CloudBackupDownloaded, file, new FileInfo(file).Length);
        return file;
    }

    public static void Discard(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Left in place; the next download clears it.
        }
    }
}
