using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace TacitMemory.Core.Tests;

public sealed class RemoteBackupTests : CoreTestBase
{
    private const string User = "tacit";
    private const string Password = "pw-for-tests-9f3";
    private const string RemoteFile = "/dav/tacit/tacit-backup.zip";
    private const string PartFile = "/dav/tacit/tacit-backup.zip.part";

    private readonly WebDavDouble _dav = new();
    private readonly CapturingLoggerFactory _logs = new();

    public RemoteBackupTests() => Home.EnvironmentVariables["TACIT_WEBDAV_PASSWORD"] = Password;

    protected override void DisposeResources() => _dav.Dispose();

    private string FolderUrl => new Uri(_dav.Address, "dav/tacit/").AbsoluteUri;
    private string BackupsDirectory => Path.Combine(Home.TacitHome, "backups");
    private string RecordPath => Path.Combine(BackupsDirectory, "remote.json");

    private MemoryService Start(string? backupSection = null)
    {
        CloseService();
        InitReady($"backup:\n  keep: 7\n{backupSection ?? $"  webdav: {{ url: '{FolderUrl}', username: {User} }}"}\n");
        return OpenService(_logs);
    }

    private static JsonElement ManifestOf(byte[] zip)
    {
        using var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
        using var stream = archive.GetEntry("manifest.json")!.Open();
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.Clone();
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    [Fact]
    public async Task Upload_uses_part_and_move_with_basic_auth_logs_safely_keeps_no_local_zip_and_replaces_remote()
    {
        _dav.RequireBasic(User, Password);
        _dav.CreateCollection("/dav/tacit/");
        var service = Start();

        var result = await service.Maintenance.BackupAsync(BackupTarget.Cloud);

        var sent = _dav.Requests.ToList();
        Assert.Equal(["PUT", "MOVE"], sent.Select(request => request.Method));
        Assert.Equal(PartFile, sent[0].Path);
        Assert.Equal(PartFile, sent[1].Path);
        Assert.All(sent, request => Assert.Equal(WebDavDouble.BasicAuthorization(User, Password), request.Authorization));
        Assert.Equal(new Uri(_dav.Address, "dav/tacit/tacit-backup.zip").AbsoluteUri, sent[1].Destination);
        Assert.Equal("T", sent[1].Overwrite);
        Assert.Null(_dav.FileAt(PartFile));
        var first = _dav.FileAt(RemoteFile)!;
        Assert.Equal(first.Length, result.Bytes);
        Assert.Equal("remote", ManifestOf(first).GetProperty("kind").GetString());
        Assert.Equal(new Uri(_dav.Address, "dav/tacit/tacit-backup.zip").AbsoluteUri, result.Location);
        Assert.Empty(Directory.Exists(BackupsDirectory) ? Directory.GetFiles(BackupsDirectory, "*.zip") : []);
        Assert.Contains(_logs.Entries, entry => entry.Level == LogLevel.Information && entry.Message.Contains("云端备份已上传", StringComparison.Ordinal));
        Assert.DoesNotContain(Password, _logs.AllText, StringComparison.Ordinal);

        await CreatePageAsync("tacit-memory/written-after-first-upload");
        await service.Maintenance.BackupAsync(BackupTarget.Cloud);
        var second = _dav.FileAt(RemoteFile)!;
        Assert.NotEqual(first, second);
        Assert.Contains(ManifestOf(second).GetProperty("files").EnumerateArray().Select(entry => entry.GetString()),
            name => name!.Contains("written-after-first-upload", StringComparison.Ordinal));
        Assert.Equal(["PUT", "MOVE", "PUT", "MOVE"], _dav.Requests.Select(request => request.Method));
    }

    [Fact]
    public async Task Upload_creates_missing_collection_supports_custom_file_and_anonymous_access()
    {
        var service = Start();
        await service.Maintenance.BackupAsync(BackupTarget.Cloud);
        var sent = _dav.Requests.ToList();
        Assert.Equal(["PUT", "MKCOL", "PUT", "MOVE"], sent.Select(request => request.Method));
        Assert.Equal("/dav/tacit/", sent[1].Path);
        Assert.NotNull(_dav.FileAt(RemoteFile));

        _dav.PutFile(RemoteFile, [1, 2, 3]);
        var customSvc = Start($"  webdav: {{ url: '{FolderUrl}', username: {User}, file: workstation.zip }}");
        var custom = await customSvc.Maintenance.BackupAsync(BackupTarget.Cloud);
        Assert.NotNull(_dav.FileAt("/dav/tacit/workstation.zip"));
        Assert.Equal([1, 2, 3], _dav.FileAt(RemoteFile));
        Assert.Equal(new Uri(_dav.Address, "dav/tacit/workstation.zip").AbsoluteUri, custom.Location);

        var anonSvc = Start($"  webdav: {{ url: '{FolderUrl}' }}");
        var beforeAnon = _dav.Requests.Count;
        await anonSvc.Maintenance.BackupAsync(BackupTarget.Cloud);
        Assert.All(_dav.Requests.Skip(beforeAnon), request => Assert.Null(request.Authorization));
    }

    [Fact]
    public async Task Unsupported_move_and_cut_short_upload_preserve_existing_remote_backup()
    {
        _dav.CreateCollection("/dav/tacit/");
        var service = Start();
        await service.Maintenance.BackupAsync(BackupTarget.Cloud);
        var before = _dav.FileAt(RemoteFile)!;

        await CreatePageAsync("tacit-memory/unsupported-replace");
        _dav.MoveSupported = false;
        var noMove = await Assert.ThrowsAsync<TacitException>(() => service.Maintenance.BackupAsync(BackupTarget.Cloud));
        Assert.Equal(TacitError.CloudBackupFailed, noMove.Error);
        Assert.Contains("替换", noMove.Message, StringComparison.Ordinal);
        Assert.Contains("不支持原子替换", noMove.Message, StringComparison.Ordinal);
        Assert.Contains("405", noMove.Message, StringComparison.Ordinal);
        Assert.Equal(before, _dav.FileAt(RemoteFile));
        Assert.Null(_dav.FileAt(PartFile));
        Assert.Contains(_dav.Requests, request => request.Method == "DELETE" && request.Path == PartFile);

        _dav.MoveSupported = true;
        _dav.DropNextPutAfter(64);
        var cut = await Assert.ThrowsAsync<TacitException>(() => service.Maintenance.BackupAsync(BackupTarget.Cloud));
        Assert.Equal(TacitError.CloudBackupFailed, cut.Error);
        Assert.Contains("上传", cut.Message, StringComparison.Ordinal);
        Assert.Equal(before, _dav.FileAt(RemoteFile));
    }

    [Fact]
    public async Task Authentication_and_connection_failures_report_their_stage_and_redact_password()
    {
        _dav.RequireBasic(User, Password);
        _dav.CreateCollection("/dav/tacit/");
        const string wrong = "wrong-password-7c1";
        Home.EnvironmentVariables["TACIT_WEBDAV_PASSWORD"] = wrong;
        var service = Start();

        var authErr = await Assert.ThrowsAsync<TacitException>(() => service.Maintenance.BackupAsync(BackupTarget.Cloud));
        Assert.Contains("认证", authErr.Message, StringComparison.Ordinal);
        Assert.Contains("401", authErr.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(wrong, authErr.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(wrong, _logs.AllText, StringComparison.Ordinal);
        Assert.DoesNotContain(wrong, File.ReadAllText(RecordPath), StringComparison.Ordinal);
        Assert.Null(_dav.FileAt(RemoteFile));

        var unreachable = Start($"  webdav: {{ url: 'http://127.0.0.1:{FreePort()}/dav/tacit/', username: {User} }}");
        var connErr = await Assert.ThrowsAsync<TacitException>(() => unreachable.Maintenance.BackupAsync(BackupTarget.Cloud));
        Assert.Equal(TacitError.CloudBackupFailed, connErr.Error);
        Assert.Contains("连接", connErr.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("上传", connErr.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Remote_status_recording_refusals_and_plaintext_password_notice_work_as_documented()
    {
        var unconfigured = Start("");
        var notConfigured = await Assert.ThrowsAsync<TacitException>(() => unconfigured.Maintenance.BackupAsync(BackupTarget.Cloud));
        Assert.Equal(TacitError.CloudBackupNotConfigured, notConfigured.Error);
        Assert.Contains("未配置云端备份", notConfigured.Message, StringComparison.Ordinal);
        Assert.Empty(_dav.Requests);
        Assert.False(File.Exists(RecordPath));

        _dav.CreateCollection("/dav/tacit/");
        Home.EnvironmentVariables.Remove("TACIT_WEBDAV_PASSWORD");
        var service = Start($"  webdav: {{ url: '{FolderUrl}', username: {User}, password: '{Password}' }}");

        var refused = await Assert.ThrowsAsync<TacitException>(() => service.Maintenance.BackupAsync(BackupTarget.Cloud, Path.Combine(Home.Root, "usb")));
        Assert.Equal(TacitError.RequestInvalid, refused.Error);
        Assert.Empty(_dav.Requests);

        var uploaded = await service.Maintenance.BackupAsync(BackupTarget.Cloud);
        Assert.NotNull(uploaded.Notice);
        Assert.Contains("明文密钥", uploaded.Notice, StringComparison.Ordinal);
        Assert.Contains(_logs.Entries, entry => entry.Level == LogLevel.Information && entry.Message.Contains("明文密钥", StringComparison.Ordinal));
        Assert.DoesNotContain(Password, _logs.AllText, StringComparison.Ordinal);

        var config = Home.Tacit().LoadConfig();
        var requestsBefore = _dav.Requests.Count;
        var okStatus = await Home.Tacit().OfflineStatus(config);
        Assert.Equal(requestsBefore, _dav.Requests.Count);
        Assert.True(okStatus.Backups!.LastRemote!.Succeeded);
        Assert.Single(okStatus.Backups.Lines.Where(line => line.StartsWith("云端备份", StringComparison.Ordinal)), line => line.Contains("成功", StringComparison.Ordinal));

        _dav.Answer("MOVE", 500);
        await Assert.ThrowsAsync<TacitException>(() => service.Maintenance.BackupAsync(BackupTarget.Cloud));
        var failStatus = await Home.Tacit().OfflineStatus(config);
        var failedLine = failStatus.Backups!.Lines.Single(line => line.StartsWith("云端备份", StringComparison.Ordinal));
        Assert.Contains("失败", failedLine, StringComparison.Ordinal);
        Assert.Contains("HTTP 500", failedLine, StringComparison.Ordinal);
        Assert.False(failStatus.Backups.LastRemote!.Succeeded);
        Assert.Contains("HTTP 500", failStatus.Backups.LastRemote.Error, StringComparison.Ordinal);
    }
}
