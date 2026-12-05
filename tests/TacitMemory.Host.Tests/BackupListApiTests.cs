using TacitMemory.Core;

namespace TacitMemory.Host.Tests;

public sealed class BackupListApiTests : HostTestBase
{
    protected override bool AutoStart => false;

    private string Backups => Path.Combine(Home.TacitHome, "backups");

    private void WriteBackup(string name, int bytes, DateTime at)
    {
        Directory.CreateDirectory(Backups);
        var path = Path.Combine(Backups, name);
        File.WriteAllBytes(path, new byte[bytes]);
        File.SetLastWriteTime(path, at);
    }

    [Fact]
    public async Task Lists_the_three_kinds_newest_first_in_camel_case_and_ignores_other_files()
    {
        await StartAsync();
        if (Directory.Exists(Backups))
            Directory.Delete(Backups, recursive: true);
        WriteBackup("auto-2026-11-01.zip", 10, new DateTime(2026, 11, 1, 9, 0, 0));
        WriteBackup("manual-2026-11-02-101500.zip", 20, new DateTime(2026, 11, 2, 10, 15, 0));
        WriteBackup("pre-restore-2026-10-30-080000.zip", 30, new DateTime(2026, 10, 30, 8, 0, 0));
        WriteBackup("manual-2026-11-02-101500.zip.partial", 5, new DateTime(2026, 11, 3, 0, 0, 0));
        WriteBackup("notes.zip", 5, new DateTime(2026, 11, 3, 0, 0, 0));

        var body = await Local.GetStringAsync(Url("/api/backups"));
        Assert.Contains("\"kind\":\"preRestore\"", body);

        var list = await GetJsonAsync<BackupList>("/api/backups");
        Assert.Equal(
            [
                ("manual-2026-11-02-101500.zip", LocalBackupKind.Manual, 20L),
                ("auto-2026-11-01.zip", LocalBackupKind.Auto, 10L),
                ("pre-restore-2026-10-30-080000.zip", LocalBackupKind.PreRestore, 30L),
            ],
            list.Local.Select(b => (b.Name, b.Kind, b.Bytes)));
        Assert.Equal(new DateTimeOffset(new DateTime(2026, 11, 2, 10, 15, 0)), list.Local[0].At);
        Assert.Equal(Path.GetFullPath(Path.Combine(Backups, "manual-2026-11-02-101500.zip")), list.Local[0].Path);
    }

    [Fact]
    public async Task Without_a_backup_folder_the_list_is_empty_and_cloud_is_not_configured()
    {
        await StartAsync();
        if (Directory.Exists(Backups))
            Directory.Delete(Backups, recursive: true);

        var list = await GetJsonAsync<BackupList>("/api/backups");

        Assert.Empty(list.Local);
        Assert.False(list.RemoteConfigured);
        Assert.Null(list.LastRemote);
    }

    [Fact]
    public async Task Cloud_backup_reads_last_attempt_without_network_and_ignores_unreadable_record()
    {
        Home.EnvironmentVariables["TACIT_WEBDAV_PASSWORD"] = "secret";
        // Port 9 is unused; reading the list must not touch the network.
        await StartAsync("backup:\n  webdav: { url: 'http://127.0.0.1:9/dav/', username: me }\n");
        Directory.CreateDirectory(Backups);
        var recordPath = Path.Combine(Backups, "remote.json");
        File.WriteAllText(recordPath, """{ "at": "2026-11-01T03:00:00+00:00", "succeeded": false, "error": "401 Unauthorized" }""");

        var list = await GetJsonAsync<BackupList>("/api/backups");
        Assert.True(list.RemoteConfigured);
        Assert.Equal(new CloudBackupRecord(DateTimeOffset.Parse("2026-11-01T03:00:00+00:00"), false, "401 Unauthorized"), list.LastRemote);

        File.WriteAllText(recordPath, "not json");
        var damaged = await GetJsonAsync<BackupList>("/api/backups");
        Assert.True(damaged.RemoteConfigured);
        Assert.Null(damaged.LastRemote);
    }
}
