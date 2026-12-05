using System.IO.Compression;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace TacitMemory.Core.Tests;

public sealed class BackupTests : CoreTestBase
{
    private const string FirstStamp = "2026-11-02-100000";

    public BackupTests() => InitReady();

    private string BackupsDirectory => Path.Combine(Home.TacitHome, "backups");
    private static string AutoZip(string home, DateOnly day) => Path.Combine(home, "backups", $"auto-{day:yyyy-MM-dd}.zip");

    private static string[] AutomaticBackups(string directory) =>
        Directory.Exists(directory)
            ? Directory.GetFiles(directory, "auto-*.zip").Select(path => Path.GetFileName(path) ?? "").Order(StringComparer.Ordinal).ToArray()
            : [];

    private static JsonElement ReadManifest(ZipArchive zip)
    {
        using var stream = zip.GetEntry("manifest.json")!.Open();
        using var doc = JsonDocument.Parse(stream);
        return doc.RootElement.Clone();
    }

    [Fact]
    public async Task Automatic_backup_runs_once_per_day_excludes_cache_and_records_manifest()
    {
        Directory.CreateDirectory(Path.Combine(Memory, ".cache"));
        File.WriteAllText(Path.Combine(Memory, ".cache", "scratch.bin"), "cache");

        await CreatePageAsync("tacit-memory/db-upgrade");
        await Service.SettledAsync();

        var path = AutoZip(Home.TacitHome, TestHome.Today);
        using (var zip = ZipFile.OpenRead(path))
        {
            var names = zip.Entries.Select(entry => entry.FullName).ToArray();
            Assert.Contains("memory/.git/HEAD", names);
            Assert.Contains("memory/pages/tacit-memory/db-upgrade.md", names);
            Assert.Contains("config.yaml", names);
            Assert.Contains("manifest.json", names);
            Assert.DoesNotContain(names, name => name.StartsWith("memory/.cache/", StringComparison.Ordinal));

            var root = ReadManifest(zip);
            Assert.Equal("auto", root.GetProperty("kind").GetString());
            Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("generatedAt").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("tacitVersion").GetString()));
            Assert.Equal(Git("rev-parse", "HEAD").Trim(), root.GetProperty("memoryHead").GetString());
            Assert.Equal(Git("log", "-1", "--format=%s", "HEAD").Trim(), root.GetProperty("memoryHeadSubject").GetString());
            Assert.Contains("memory/pages/tacit-memory/db-upgrade.md",
                root.GetProperty("files").EnumerateArray().Select(file => file.GetString()));
        }

        Home.Clock.Advance(TimeSpan.FromHours(8));
        await CreatePageAsync("tacit-memory/second");
        await Service.SettledAsync();

        using var after = ZipFile.OpenRead(path);
        Assert.StartsWith("2026-11-02T10:00:00", ReadManifest(after).GetProperty("generatedAt").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Automatic_retention_prunes_old_auto_backups_never_manual_and_keep_zero_disables_auto()
    {
        InitReady("backup:\n  keep: 2\n");
        var manual = await Service.Maintenance.BackupAsync(BackupTarget.Local);
        for (var day = 0; day < 3; day++)
        {
            await CreatePageAsync($"tacit-memory/day-{day}");
            await Service.SettledAsync();
            Home.Clock.Advance(TimeSpan.FromDays(1));
        }
        Assert.Equal(["auto-2026-11-03.zip", "auto-2026-11-04.zip"], AutomaticBackups(BackupsDirectory));
        Assert.True(File.Exists(manual.Location));

        CloseService();
        using var zero = new TestHome();
        zero.InitReady("backup:\n  keep: 0\n");
        using var zeroSvc = zero.Tacit().OpenService(_ => { }, NullLoggerFactory.Instance);
        await zeroSvc.Tools.WritePageAsync(PageRequest("tacit-memory/no-auto"));
        await zeroSvc.SettledAsync();
        var manualWithZero = await zeroSvc.Maintenance.BackupAsync(BackupTarget.Local);
        Assert.Empty(AutomaticBackups(Path.Combine(zero.TacitHome, "backups")));
        Assert.True(File.Exists(manualWithZero.Location));
    }

    [Theory]
    [InlineData("config-decision", true)]
    [InlineData("env-overrides-config-decision", true)]
    [InlineData("config-embedding", true)]
    [InlineData("env-only-decision", false)]
    [InlineData("config-webdav", true)]
    public async Task Plaintext_secret_notice_matches_whether_any_secret_is_in_config_file(string scenario, bool expectNotice)
    {
        var configPath = Path.Combine(Home.TacitHome, "config.yaml");
        switch (scenario)
        {
            case "env-overrides-config-decision":
                Home.EnvironmentVariables["TACIT_DECISION_API_KEY"] = "env-key";
                break;
            case "config-embedding":
                File.WriteAllText(configPath, ("language: zh\n" + ModelDouble.Quiet.ModelsYaml(embeddingKey: "emb-plain-key", decisionKey: string.Empty)).ReplaceLineEndings("\n"));
                break;
            case "env-only-decision":
                File.WriteAllText(configPath, File.ReadAllText(configPath).Replace(", apiKey: test-key", ""));
                Home.EnvironmentVariables["TACIT_DECISION_API_KEY"] = "env-key";
                break;
            case "config-webdav":
                File.WriteAllText(configPath, File.ReadAllText(configPath).Replace(", apiKey: test-key", "") + "backup: { webdav: { url: 'https://dav.example/tacit/', username: me, password: pw } }\n");
                Home.EnvironmentVariables["TACIT_DECISION_API_KEY"] = "env-key";
                break;
        }

        await CreatePageAsync("tacit-memory/plain-key");
        await Service.SettledAsync();
        var manual = await Service.Maintenance.BackupAsync(BackupTarget.Local);

        if (expectNotice)
        {
            Assert.Contains(Notices, notice => notice.Contains("明文密钥", StringComparison.Ordinal));
            Assert.NotNull(manual.Notice);
            Assert.Contains("明文密钥", manual.Notice, StringComparison.Ordinal);
        }
        else
        {
            Assert.DoesNotContain(Notices, notice => notice.Contains("明文密钥", StringComparison.Ordinal));
            Assert.Null(manual.Notice);
        }
    }

    [Fact]
    public async Task A_failed_automatic_backup_only_notifies_and_the_write_stands()
    {
        File.WriteAllText(BackupsDirectory, "not a directory");

        var result = await CreatePageAsync("tacit-memory/backup-fails");
        await Service.SettledAsync();

        Assert.False(result.IsError);
        Assert.Contains(Notices, notice => notice.Contains("自动备份失败", StringComparison.Ordinal));
        Assert.False((await RecallAsync(page: "tacit-memory/backup-fails")).IsError);
    }

    [Fact]
    public async Task Manual_backup_packs_queued_writes_logs_handles_target_dir_and_refuses_collisions_or_relative_paths()
    {
        var logs = new CapturingLoggerFactory();
        var service = OpenService(logs);
        Directory.CreateDirectory(Path.Combine(Memory, ".cache"));
        File.WriteAllText(Path.Combine(Memory, ".cache", "scratch.bin"), "cache");

        var write = CreatePageAsync("tacit-memory/manual-page");
        var backupTask = service.Maintenance.BackupAsync(BackupTarget.Local);
        await write;
        var result = await backupTask;

        var expected = Path.Combine(BackupsDirectory, $"manual-{FirstStamp}.zip");
        Assert.Equal(expected, result.Location);
        Assert.Equal(new FileInfo(expected).Length, result.Bytes);
        Assert.Contains(expected, result.Report, StringComparison.Ordinal);
        var logLine = Assert.Single(logs.Entries, entry => entry.Level == LogLevel.Information && entry.Message.Contains("手动备份已写入", StringComparison.Ordinal));
        Assert.Contains(result.Location, logLine.Message, StringComparison.Ordinal);

        using (var zip = ZipFile.OpenRead(expected))
        {
            var names = zip.Entries.Select(entry => entry.FullName).ToArray();
            Assert.Contains("memory/.git/HEAD", names);
            Assert.Contains("memory/pages/tacit-memory/manual-page.md", names);
            Assert.Contains("config.yaml", names);
            Assert.DoesNotContain(names, name => name.StartsWith("memory/.cache/", StringComparison.Ordinal));
            var manifest = ReadManifest(zip);
            Assert.Equal("manual", manifest.GetProperty("kind").GetString());
            Assert.Equal(Git("rev-parse", "HEAD").Trim(), manifest.GetProperty("memoryHead").GetString());
            Assert.Equal(Git("log", "-1", "--format=%s", "HEAD").Trim(), manifest.GetProperty("memoryHeadSubject").GetString());
        }

        var before = File.ReadAllBytes(expected);
        var collision = await Assert.ThrowsAsync<TacitException>(() => service.Maintenance.BackupAsync(BackupTarget.Local));
        Assert.Equal(TacitError.BackupExists, collision.Error);
        Assert.Equal(before, File.ReadAllBytes(expected));
        Assert.Single(Directory.GetFiles(BackupsDirectory, "manual-*"));

        Home.Clock.Advance(TimeSpan.FromSeconds(1));
        var later = await service.Maintenance.BackupAsync(BackupTarget.Local);
        Assert.Equal(Path.Combine(BackupsDirectory, "manual-2026-11-02-100001.zip"), later.Location);

        var customDir = Path.Combine(Home.Root, "usb", "nested");
        var custom = await service.Maintenance.BackupAsync(BackupTarget.Local, customDir);
        Assert.Equal(Path.Combine(customDir, "manual-2026-11-02-100001.zip"), custom.Location);
        Assert.True(File.Exists(custom.Location));

        var relative = await Assert.ThrowsAsync<TacitException>(() => service.Maintenance.BackupAsync(BackupTarget.Local, "backups"));
        Assert.Equal(TacitError.RequestInvalid, relative.Error);
    }

    [Fact]
    public async Task A_write_that_arrives_while_the_backup_packs_waits_for_it_to_finish()
    {
        var guard = TimeSpan.FromSeconds(10);
        var window = TimeSpan.FromMilliseconds(500);
        var packing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var service = new Tacit(Home.Options() with
        {
            BeforeBackupPack = () =>
            {
                packing.TrySetResult();
                return release.Task;
            },
        }).OpenService(_ => { }, NullLoggerFactory.Instance);
        try
        {
            // First write schedules the automatic backup, which pauses inside BeforeBackupPack.
            var first = await service.Tools.WritePageAsync(PageRequest("tacit-memory/first")).WaitAsync(guard);
            Assert.False(first.IsError, first.Text);
            await packing.Task.WaitAsync(guard);

            var second = service.Tools.WritePageAsync(PageRequest("tacit-memory/second"));
            var finished = await Task.WhenAny(second, Task.Delay(window));

            Assert.False(ReferenceEquals(finished, second), "The write finished while the backup was still packing.");
            release.SetResult();
            var result = await second.WaitAsync(guard);
            Assert.False(result.IsError, result.Text);
            await service.SettledAsync().WaitAsync(guard);
        }
        finally
        {
            release.TrySetResult();
        }
    }
}
