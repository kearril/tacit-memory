using System.Net;
using System.Text.Json;
using TacitMemory.Core;
using TacitMemory.Core.Tests;
using TacitMemory.Host.Api;

namespace TacitMemory.Host.Tests;

public abstract class WebDavHostTestBase : HostTestBase
{
    protected const string DavUser = "tacit";
    protected const string DavPassword = "api-pw-dav";

    internal WebDavDouble Dav { get; private set; } = null!;

    protected override bool NarrowLoopback => false;
    protected override string ExtraConfig => $"backup:\n  keep: 7\n  webdav: {{ url: '{new Uri(Dav.Address, "dav/tacit/").AbsoluteUri}', username: {DavUser} }}\n";

    protected override void ConfigureHome()
    {
        Dav = Track(new WebDavDouble());
        Dav.RequireBasic(DavUser, DavPassword);
        Dav.CreateCollection("/dav/tacit/");
        Home.EnvironmentVariables["TACIT_WEBDAV_PASSWORD"] = DavPassword;
    }
}

public sealed class RemoteBackupApiTests : WebDavHostTestBase
{
    private protected override ModelDouble CreateModels() => new() { EmbeddingDown = true, RerankDown = true };

    [Fact]
    public async Task Remote_backup_uploads_returns_json_and_never_echoes_password()
    {
        using var response = await PostJsonAsync("/api/backup", new BackupBody { Target = BackupTarget.Cloud });
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("\"location\":", text);
        var result = JsonSerializer.Deserialize<BackupResult>(text, ManagementApiJson.Options)!;
        Assert.Equal(new Uri(Dav.Address, "dav/tacit/tacit-backup.zip").AbsoluteUri, result.Location);
        Assert.Equal(Dav.FileAt("/dav/tacit/tacit-backup.zip")!.Length, result.Bytes);
        Assert.DoesNotContain(DavPassword, text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Directory_with_remote_target_returns_400_and_upload_failure_returns_500()
    {
        using var badTarget = await PostJsonAsync("/api/backup", new BackupBody { Target = BackupTarget.Cloud, To = Path.Combine(Home.Root, "usb") });
        Assert.Equal(HttpStatusCode.BadRequest, badTarget.StatusCode);
        var badError = await ReadJsonAsync<ApiError>(badTarget);
        Assert.Equal(TacitError.RequestInvalid, badError.Error);
        Assert.False(string.IsNullOrWhiteSpace(badError.Message));

        Dav.Answer("PUT", 500);
        using var failed = await PostJsonAsync("/api/backup", new BackupBody { Target = BackupTarget.Cloud });
        var text = await failed.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        var error = ReadError(text);
        Assert.Equal(TacitError.CloudBackupFailed, error.Error);
        Assert.Contains("HTTP 500", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(DavPassword, text, StringComparison.Ordinal);
    }
}

public sealed class RemoteRestoreApiTests : WebDavHostTestBase
{
    private protected override ModelDouble CreateModels() => new();

    private string Head => TestHome.Git(Home.DefaultMemory, "rev-parse", "HEAD").Trim();
    private string DownloadFile => Path.Combine(Home.TacitHome, "backups", ".download", "tacit-backup.zip");

    [Fact]
    public async Task Remote_preview_downloads_backup_and_returns_local_path()
    {
        await Service.Maintenance.BackupAsync(BackupTarget.Cloud);

        using var response = await PostJsonAsync("/api/restore", new { remote = true, config = false, preview = true });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var preview = await ReadJsonAsync<RestorePreview>(response);
        Assert.Equal(DownloadFile, preview.Path);
        Assert.Equal("remote", preview.Kind);
        Assert.True(File.Exists(DownloadFile));
    }

    [Fact]
    public async Task Remote_restore_rejects_path_combination_and_non_preview_before_downloading()
    {
        await Service.Maintenance.BackupAsync(BackupTarget.Cloud);
        var before = Head;

        using var withPath = await PostJsonAsync("/api/restore", new { remote = true, path = Path.Combine(Home.Root, "other.zip"), config = false, preview = true });
        Assert.Equal(HttpStatusCode.BadRequest, withPath.StatusCode);
        Assert.Equal(TacitError.RequestInvalid, (await ReadJsonAsync<ApiError>(withPath)).Error);

        using var execute = await PostJsonAsync("/api/restore", new { remote = true, config = false, preview = false });
        Assert.Equal(HttpStatusCode.BadRequest, execute.StatusCode);
        Assert.Equal(TacitError.RequestInvalid, (await ReadJsonAsync<ApiError>(execute)).Error);

        Assert.False(File.Exists(DownloadFile));
        Assert.Equal(before, Head);
    }

    [Fact]
    public async Task Missing_cloud_backup_returns_500_without_leaking_password()
    {
        using var response = await PostJsonAsync("/api/restore", new { remote = true, config = false, preview = true });

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var error = await ReadJsonAsync<ApiError>(response);
        Assert.Equal(TacitError.CloudBackupFailed, error.Error);
        Assert.Contains("远端没有云端备份", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(DavPassword, error.Message, StringComparison.Ordinal);
    }
}
