namespace TacitMemory.Core.Tests;

public sealed class RemoteRestoreTests : CoreTestBase
{
    private const string User = "tacit";
    private const string Password = "pw-for-restore-7c1";
    private const string RemoteFile = "/dav/tacit/tacit-backup.zip";

    private readonly WebDavDouble _dav = new();

    public RemoteRestoreTests() => Home.EnvironmentVariables["TACIT_WEBDAV_PASSWORD"] = Password;

    protected override void DisposeResources() => _dav.Dispose();

    private string FolderUrl => new Uri(_dav.Address, "dav/tacit/").AbsoluteUri;
    private string BackupsDirectory => Path.Combine(Home.TacitHome, "backups");
    private string DownloadFile => Path.Combine(BackupsDirectory, ".download", "tacit-backup.zip");
    private string Head() => Git("rev-parse", "HEAD").Trim();

    private MemoryService Start(string? backupSection = null)
    {
        CloseService();
        InitReady($"backup:\n  keep: 7\n{backupSection ?? $"  webdav: {{ url: '{FolderUrl}', username: {User} }}"}\n", withModels: true);
        return OpenService();
    }

    private async Task<string> UploadBackupThenWriteAsync(MemoryService service)
    {
        _dav.CreateCollection("/dav/tacit/");
        await CreatePageAsync("tacit-memory/remote-a");
        await service.Maintenance.BackupAsync(BackupTarget.Cloud);
        var remoteHead = Head();
        await CreatePageAsync("tacit-memory/remote-b");
        return remoteHead;
    }

    [Fact]
    public async Task Remote_preview_and_restore_downloads_replaces_memory_writes_safety_backup_and_cleans_download()
    {
        var service = Start();
        var remoteHead = await UploadBackupThenWriteAsync(service);
        var localHead = Head();

        var preview = await service.Maintenance.PreviewRestoreAsync(null, remote: true);
        Assert.Equal(Path.GetFullPath(DownloadFile), Path.GetFullPath(preview.Path), StringComparer.OrdinalIgnoreCase);
        Assert.Equal("remote", preview.Kind);
        Assert.Equal(remoteHead, preview.MemoryHead);
        Assert.Equal(_dav.FileAt(RemoteFile), File.ReadAllBytes(DownloadFile));
        Assert.Equal(localHead, Head());

        await service.SettledAsync();
        var status = await Home.Tacit().OfflineStatus(Home.Tacit().LoadConfig());
        Assert.StartsWith("auto-", status.Backups!.Latest, StringComparison.Ordinal);

        var result = await service.Maintenance.RestoreAsync(preview.Path, config: false);
        Assert.Equal(remoteHead, Head());
        Assert.Equal(remoteHead, result.MemoryHead);
        Assert.True(File.Exists(PagePath("tacit-memory/remote-a")));
        Assert.False(File.Exists(PagePath("tacit-memory/remote-b")));
        Assert.True(File.Exists(result.SafetyBackup));
        Assert.StartsWith(Path.Combine(BackupsDirectory, "pre-restore-"), result.SafetyBackup, StringComparison.Ordinal);
        Assert.False(File.Exists(DownloadFile));
    }

    [Fact]
    public async Task Configured_file_name_downloads_replaces_earlier_download_and_cleans_up_on_restore()
    {
        var service = Start($"  webdav: {{ url: '{FolderUrl}', username: {User}, file: server-box.zip }}");
        var remoteHead = await UploadBackupThenWriteAsync(service);
        _dav.PutFile(RemoteFile, [1, 2, 3]);
        var download = Path.Combine(BackupsDirectory, ".download", "server-box.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(DownloadFile)!);
        File.WriteAllBytes(DownloadFile, [9]);

        var preview = await service.Maintenance.PreviewRestoreAsync(null, remote: true);
        Assert.Equal(Path.GetFullPath(download), Path.GetFullPath(preview.Path), StringComparer.OrdinalIgnoreCase);
        Assert.Equal(_dav.FileAt("/dav/tacit/server-box.zip"), File.ReadAllBytes(download));
        Assert.False(File.Exists(DownloadFile));

        await service.Maintenance.RestoreAsync(preview.Path, config: false);
        Assert.Equal(remoteHead, Head());
        Assert.False(File.Exists(download));
    }

    [Fact]
    public async Task Remote_preview_refuses_missing_unauthorized_corrupt_and_unconfigured_backups()
    {
        var unconfigured = Start(backupSection: "");
        Assert.Equal(TacitError.CloudBackupNotConfigured, (await Assert.ThrowsAsync<TacitException>(() => unconfigured.Maintenance.PreviewRestoreAsync(null, remote: true))).Error);
        Assert.False(File.Exists(DownloadFile));

        var service = Start();
        _dav.CreateCollection("/dav/tacit/");
        var before = Head();

        var missing = await Assert.ThrowsAsync<TacitException>(() => service.Maintenance.PreviewRestoreAsync(null, remote: true));
        Assert.Equal(TacitError.CloudBackupFailed, missing.Error);
        Assert.Contains("远端没有云端备份", missing.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(DownloadFile));
        Assert.Equal(before, Head());

        _dav.PutFile(RemoteFile, "not a zip"u8.ToArray());
        var corrupt = await Assert.ThrowsAsync<TacitException>(() => service.Maintenance.PreviewRestoreAsync(null, remote: true));
        Assert.Equal(TacitError.RestoreInvalid, corrupt.Error);
        Assert.True(File.Exists(DownloadFile));
        Assert.Equal(before, Head());

        _dav.RequireBasic(User, Password);
        Home.EnvironmentVariables["TACIT_WEBDAV_PASSWORD"] = "wrong-pw-7c1";
        var authSvc = Start();
        var authErr = await Assert.ThrowsAsync<TacitException>(() => authSvc.Maintenance.PreviewRestoreAsync(null, remote: true));
        Assert.Equal(TacitError.CloudBackupFailed, authErr.Error);
        Assert.Contains("认证阶段", authErr.Message, StringComparison.Ordinal);
        Assert.Contains("HTTP 401", authErr.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("wrong-pw-7c1", authErr.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Password, authErr.Message, StringComparison.Ordinal);
    }
}
