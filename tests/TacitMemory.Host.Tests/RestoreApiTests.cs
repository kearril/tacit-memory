using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using TacitMemory.Core;
using TacitMemory.Core.Tests;
using TacitMemory.Host.Api;

namespace TacitMemory.Host.Tests;

public sealed class RestoreApiTests : HostTestBase
{
    protected override bool NarrowLoopback => false;
    private protected override ModelDouble CreateModels() => new();

    private string Head => TestHome.Git(Home.DefaultMemory, "rev-parse", "HEAD").Trim();
    private string BackupsDirectory => Path.Combine(Home.TacitHome, "backups");

    [Fact]
    public async Task Preview_returns_manifest_without_mutating_and_execute_restores_with_safety_backup()
    {
        var backup = await Service.Maintenance.BackupAsync(BackupTarget.Local);
        var before = Head;

        using var previewResponse = await PostJsonAsync("/api/restore", new { path = backup.Location, config = false, preview = true });
        Assert.Equal(HttpStatusCode.OK, previewResponse.StatusCode);
        var previewText = await previewResponse.Content.ReadAsStringAsync();
        Assert.Contains("\"memoryHead\":", previewText, StringComparison.Ordinal);
        var preview = JsonSerializer.Deserialize<RestorePreview>(previewText, ManagementApiJson.Options)!;
        Assert.Equal("manual", preview.Kind);
        Assert.Equal(before, preview.MemoryHead);
        Assert.Single(preview.Replaces);
        Assert.Equal(before, Head);
        Assert.False(Directory.Exists(BackupsDirectory) && Directory.GetFiles(BackupsDirectory, "pre-restore-*.zip").Length > 0);

        using var executeResponse = await PostJsonAsync("/api/restore", new { path = backup.Location, config = false, preview = false });
        Assert.Equal(HttpStatusCode.OK, executeResponse.StatusCode);
        var executeText = await executeResponse.Content.ReadAsStringAsync();
        Assert.Contains("\"safetyBackup\":", executeText, StringComparison.Ordinal);
        var result = JsonSerializer.Deserialize<RestoreResult>(executeText, ManagementApiJson.Options)!;
        Assert.True(File.Exists(result.SafetyBackup));
        Assert.StartsWith(Path.Combine(BackupsDirectory, "pre-restore-"), result.SafetyBackup, StringComparison.Ordinal);
        Assert.Equal(Head, result.MemoryHead);
        Assert.True(result.Reindex.Files > 0);
    }

    [Fact]
    public async Task Invalid_archive_returns_409_and_bad_requests_or_non_json_are_refused()
    {
        var zip = Path.Combine(Home.Root, "no-manifest.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        using (var stream = archive.CreateEntry("memory/.git/HEAD").Open())
            stream.Write("ref: refs/heads/main\n"u8);

        using var invalidZip = await PostJsonAsync("/api/restore", new { path = zip, config = false, preview = true });
        Assert.Equal(HttpStatusCode.Conflict, invalidZip.StatusCode);
        var error = await ReadJsonAsync<ApiError>(invalidZip);
        Assert.Equal(TacitError.RestoreInvalid, error.Error);
        Assert.False(string.IsNullOrWhiteSpace(error.Message));

        var backup = await Service.Maintenance.BackupAsync(BackupTarget.Local);
        var before = Head;
        using var noPath = await PostJsonAsync("/api/restore", new { config = false, preview = true });
        using var relative = await PostJsonAsync("/api/restore", new { path = "backups/manual.zip", config = false, preview = true });
        using var noPreview = await PostJsonAsync("/api/restore", new { path = backup.Location, config = false });
        using var nonJson = await Local.PostAsync(Url("/api/restore"), new StringContent("{}", Encoding.UTF8, "text/plain"));

        Assert.Equal(HttpStatusCode.BadRequest, noPath.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, relative.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noPreview.StatusCode);
        Assert.Equal(before, Head);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, nonJson.StatusCode);
    }
}
