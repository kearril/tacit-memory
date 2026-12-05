using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;

namespace TacitMemory.Core.Tests;

public sealed class RestoreTests : CoreTestBase
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(10);
    private readonly CapturingLoggerFactory _logs = new();

    public RestoreTests()
    {
        InitReady(withModels: true);
        OpenService(_logs);
    }

    private string BackupsDirectory => Path.Combine(Home.TacitHome, "backups");
    private string AgentsMd => Path.Combine(Home.UserHome, ".omp", "agent", "AGENTS.md");
    private string PersonaMd => Path.Combine(Memory, "persona.md");
    private string ConfigYaml => Path.Combine(Home.TacitHome, "config.yaml");
    private string BindingsJson => Path.Combine(Home.TacitHome, "bindings.json");
    private string PromptsFolder => Path.Combine(Home.TacitHome, "prompts");
    private string Head() => Git("rev-parse", "HEAD").Trim();
    private string[] PreRestoreBackups() => Directory.Exists(BackupsDirectory) ? Directory.GetFiles(BackupsDirectory, "pre-restore-*.zip") : [];

    private static string PersonaWith(string pref) =>
        $"## Red lines\n- 不要自行发布版本；改为先请用户确认（理由：影响外部）\n  <!-- 2026-10-25 quote「发布前必须问我」 -->\n\n## Working rules\n- 需求不清时 → 先连续追问\n\n## Preferences\n- {pref}\n  <!-- 2026-10-25 quote「{pref}」 -->\n\n## Profile\n- 系统：Windows 11 x64\n";

    private static Dictionary<string, byte[]> ReadEntries(string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        return zip.Entries.Where(e => !e.FullName.EndsWith('/')).ToDictionary(e => e.FullName, e =>
        {
            using var s = e.Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return ms.ToArray();
        }, StringComparer.Ordinal);
    }

    private static void WriteEntries(string zipPath, IReadOnlyDictionary<string, byte[]> entries)
    {
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        foreach (var (name, bytes) in entries)
        {
            using var s = zip.CreateEntry(name).Open();
            s.Write(bytes);
        }
    }

    private string Derive(string backup, Action<Dictionary<string, byte[]>> change)
    {
        var entries = ReadEntries(backup);
        change(entries);
        var path = Path.Combine(Home.Root, $"derived-{Guid.NewGuid():N}.zip");
        WriteEntries(path, entries);
        return path;
    }

    private static void EditManifest(Dictionary<string, byte[]> entries, Action<JsonObject> edit)
    {
        var manifest = JsonNode.Parse(entries["manifest.json"])!.AsObject();
        edit(manifest);
        entries["manifest.json"] = Encoding.UTF8.GetBytes(manifest.ToJsonString());
    }

    [Fact]
    public async Task Preview_reports_manifest_replaces_optional_fields_invalid_config_and_rejects_bad_arguments()
    {
        await CreatePageAsync("tacit-memory/preview-page", "预览页面", "预览内容");
        var backup = await Service.Maintenance.BackupAsync(BackupTarget.Local);
        await CreatePageAsync("tacit-memory/later-page", "之后页面", "之后内容");

        var preview = await Service.Maintenance.PreviewRestoreAsync(backup.Location, config: false);
        var manifest = JsonNode.Parse(ReadEntries(backup.Location)["manifest.json"])!.AsObject();
        Assert.Equal(backup.Location, preview.Path);
        Assert.NotNull(preview.GeneratedAt);
        Assert.Equal("manual", preview.Kind);
        Assert.Equal(manifest["memoryHead"]!.GetValue<string>(), preview.MemoryHead);
        Assert.Equal(Git("log", "-1", "--format=%s", manifest["memoryHead"]!.GetValue<string>()).Trim(), preview.MemoryHeadSubject);
        Assert.Equal(manifest["files"]!.AsArray().Count, preview.FileCount);
        Assert.False(preview.Config);
        Assert.Single(preview.Replaces);
        Assert.Contains(Head()[..7], preview.Report, StringComparison.Ordinal);
        Assert.Equal(preview.Replaces, preview.ReportLines.Where(l => l.Replaces).Select(l => l.Text));

        var withConfig = await Service.Maintenance.PreviewRestoreAsync(backup.Location, config: true);
        Assert.True(withConfig.Config);
        Assert.Equal(3, withConfig.Replaces.Count);

        var bare = Derive(backup.Location, e => EditManifest(e, m => { m.Remove("kind"); m.Remove("memoryHeadSubject"); }));
        var barePreview = await Service.Maintenance.PreviewRestoreAsync(bare, config: false);
        Assert.Null(barePreview.Kind);
        Assert.Null(barePreview.MemoryHeadSubject);
        Assert.Equal(manifest["memoryHead"]!.GetValue<string>(), barePreview.MemoryHead);

        File.AppendAllText(ConfigYaml, "apiKeyEnv: ''\n");
        Home.Clock.Advance(TimeSpan.FromSeconds(1));
        var badBackup = await Service.Maintenance.BackupAsync(BackupTarget.Local);
        var headBefore = Head();
        Assert.Contains("apiKeyEnv", (await Service.Maintenance.PreviewRestoreAsync(badBackup.Location, config: true)).Report, StringComparison.Ordinal);
        Assert.Equal(headBefore, Head());

        Assert.Equal(TacitError.RequestInvalid, (await Assert.ThrowsAsync<TacitException>(() => Service.Maintenance.RestoreAsync(null, remote: true))).Error);
        Assert.Equal(TacitError.RequestInvalid, (await Assert.ThrowsAsync<TacitException>(() => Service.Maintenance.PreviewRestoreAsync(null))).Error);
        Assert.Equal(TacitError.RequestInvalid, (await Assert.ThrowsAsync<TacitException>(() => Service.Maintenance.PreviewRestoreAsync(backup.Location, remote: true))).Error);
        Assert.Equal(TacitError.RequestInvalid, (await Assert.ThrowsAsync<TacitException>(() => Service.Maintenance.RestoreAsync(backup.Location, remote: true))).Error);
    }

    [Theory]
    [InlineData("no-manifest")]
    [InlineData("missing-file")]
    [InlineData("unlisted-file")]
    [InlineData("memory/../escape.md")]
    [InlineData("../escape.md")]
    [InlineData("/escape.md")]
    [InlineData("other/escape.md")]
    [InlineData("memory/pages/../../../escape.md")]
    public async Task Invalid_or_escaping_archive_is_refused_without_changing_anything(string scenario)
    {
        await CreatePageAsync("tacit-memory/keep-page", "保留页面", "保留内容");
        var backup = await Service.Maintenance.BackupAsync(BackupTarget.Local);
        var before = Head();

        string target;
        if (scenario == "no-manifest")
        {
            target = Path.Combine(Home.Root, "no-manifest.zip");
            WriteEntries(target, new Dictionary<string, byte[]> { ["memory/.git/HEAD"] = "ref: refs/heads/main\n"u8.ToArray() });
        }
        else if (scenario == "missing-file")
            target = Derive(backup.Location, e => EditManifest(e, m => m["files"]!.AsArray().Add("memory/pages/ghost.md")));
        else if (scenario == "unlisted-file")
            target = Derive(backup.Location, e => e["memory/pages/unlisted.md"] = "未列入清单"u8.ToArray());
        else
            target = Derive(backup.Location, e => e[scenario] = "越界"u8.ToArray());

        var error = await Assert.ThrowsAsync<TacitException>(() => Service.Maintenance.RestoreAsync(target, config: false));
        Assert.Equal(TacitError.RestoreInvalid, error.Error);
        Assert.Equal(before, Head());
        Assert.True(File.Exists(PagePath("tacit-memory/keep-page")));
        Assert.False(File.Exists(Path.Combine(Home.Root, "escape.md")));
        Assert.False(File.Exists(Path.Combine(Memory, "escape.md")));
        Assert.Empty(PreRestoreBackups());
    }

    [Fact]
    public async Task Restore_without_config_replaces_only_memory_writes_safety_backup_and_leaves_no_staging()
    {
        await CreatePageAsync("tacit-memory/old-page", "旧页面", "旧内容");
        var backup = await Service.Maintenance.BackupAsync(BackupTarget.Local);
        await CreatePageAsync("tacit-memory/new-page", "新页面", "新内容");
        var before = Head();
        var running = Service.Config;
        File.AppendAllText(ConfigYaml, "retrieval:\n  topK: 7\n# edited after the backup\n");
        File.WriteAllText(Path.Combine(PromptsFolder, "rules.md"), "# 之后改动的规则\n");

        var result = await Service.Maintenance.RestoreAsync(backup.Location, config: false);

        Assert.True(File.Exists(PagePath("tacit-memory/old-page")));
        Assert.False(File.Exists(PagePath("tacit-memory/new-page")));
        Assert.Contains("# edited after the backup", File.ReadAllText(ConfigYaml));
        Assert.Equal("# 之后改动的规则\n", File.ReadAllText(Path.Combine(PromptsFolder, "rules.md")));
        Assert.Equal(Head(), result.MemoryHead);
        Assert.Same(running, Service.Config);
        Assert.Empty(result.Restart);
        Assert.DoesNotContain(result.Notices, n => n.Contains("tacit serve", StringComparison.Ordinal));
        Assert.Empty(Directory.GetFileSystemEntries(Memory, ".tacit-*"));
        Assert.StartsWith(Path.Combine(BackupsDirectory, "pre-restore-"), result.SafetyBackup, StringComparison.Ordinal);
        var safetyEntries = ReadEntries(result.SafetyBackup);
        Assert.Equal("pre-restore", JsonNode.Parse(safetyEntries["manifest.json"])!["kind"]!.GetValue<string>());
        Assert.Equal(before, JsonNode.Parse(safetyEntries["manifest.json"])!["memoryHead"]!.GetValue<string>());
        Assert.True(safetyEntries.ContainsKey("memory/pages/tacit-memory/new-page.md"));
        Assert.Contains(_logs.Entries, e => e.Message.Contains(result.SafetyBackup, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Restore_with_config_replaces_prompts_keeps_bindings_reloads_and_handles_invalid_config()
    {
        Home.Bind();
        File.WriteAllText(Path.Combine(PromptsFolder, "rules.md"), "## Worth recording\n- 备份时的规则\n");
        File.AppendAllText(ConfigYaml, "retrieval:\n  topK: 7\nlimits:\n  page:\n    minAliases: 4\n");
        var validBackup = await Service.Maintenance.BackupAsync(BackupTarget.Local);
        var backedUpConfig = ReadEntries(validBackup.Location)["config.yaml"];
        var backedUpRules = ReadEntries(validBackup.Location)["prompts/rules.md"];

        Home.Unbind();
        var currentBindings = File.ReadAllBytes(BindingsJson);
        File.AppendAllText(ConfigYaml, "# edited after the backup\n");
        File.WriteAllText(Path.Combine(PromptsFolder, "extra.md"), "# 多出的提示词\n");
        File.WriteAllText(Path.Combine(PromptsFolder, "rules.md"), "# 之后改动的规则\n");

        var restored = await Service.Maintenance.RestoreAsync(validBackup.Location, config: true);
        Assert.Equal(backedUpConfig, File.ReadAllBytes(ConfigYaml));
        Assert.Equal(backedUpRules, File.ReadAllBytes(Path.Combine(PromptsFolder, "rules.md")));
        Assert.False(File.Exists(Path.Combine(PromptsFolder, "extra.md")));
        Assert.Equal(currentBindings, File.ReadAllBytes(BindingsJson));
        Assert.Equal(7, Service.Config.Retrieval.TopK);
        Assert.Equal(2, Service.Config.Limits.Page.MinAliases);
        Assert.Equal([new RestartChange(ConfigKeyPath.LimitsPageMinAliases, "2", "4")], restored.Restart);
        Assert.Contains(restored.Notices, n => n.Contains("limits.page.minAliases", StringComparison.Ordinal));
        Assert.DoesNotContain(restored.Notices, n => n.Contains("重启后生效", StringComparison.Ordinal));

        var running = Service.Config;
        var validText = File.ReadAllText(ConfigYaml);
        File.AppendAllText(ConfigYaml, "apiKeyEnv: ''\n");
        Home.Clock.Advance(TimeSpan.FromSeconds(1));
        var badBackup = await Service.Maintenance.BackupAsync(BackupTarget.Local);
        File.WriteAllText(ConfigYaml, validText);
        await CreatePageAsync("tacit-memory/after-bad-backup", "之后页面", "之后内容");

        var badResult = await Service.Maintenance.RestoreAsync(badBackup.Location, config: true);
        Assert.Same(running, Service.Config);
        Assert.Empty(badResult.Restart);
        Assert.False(File.Exists(PagePath("tacit-memory/after-bad-backup")));
        Assert.Contains("apiKeyEnv", File.ReadAllText(ConfigYaml), StringComparison.Ordinal);
        Assert.Contains(badResult.Notices, n => n.StartsWith("恢复的 config.yaml 存在错误", StringComparison.Ordinal) && n.Contains("apiKeyEnv", StringComparison.Ordinal) && n.Contains("tacit serve", StringComparison.Ordinal));
    }

    [Fact]
    public async Task After_restore_recall_and_resident_blocks_reflect_backup_pages_workstreams_and_persona()
    {
        File.WriteAllText(PersonaMd, PersonaWith("偏好甲"));
        Home.Bind();
        File.WriteAllText(Path.Combine(Memory, "workstreams.md"), "## Workstream\n### old-workstream\nBackground: 旧的主线。\n");
        await CreatePageAsync("old-workstream/old-page", "旧版本记录", "旧版本内容");
        var backup = await Service.Maintenance.BackupAsync(BackupTarget.Local);

        File.WriteAllText(PersonaMd, PersonaWith("偏好乙"));
        File.WriteAllText(Path.Combine(Memory, "workstreams.md"), "## Workstream\n### old-workstream\nBackground: 旧的主线。\n### new-workstream\nBackground: 新的主线。\n");
        await CreatePageAsync("new-workstream/new-page", "新版本记录", "新版本内容");
        await Watchers.Eventually(Service, () => File.Exists(AgentsMd) && File.ReadAllText(AgentsMd).Contains("new-workstream", StringComparison.Ordinal) && File.ReadAllText(AgentsMd).Contains("偏好乙", StringComparison.Ordinal));

        await Service.Maintenance.RestoreAsync(backup.Location, config: false);

        Assert.Contains("old-workstream/old-page", (await RecallAsync(query: "旧版本记录")).Text, StringComparison.Ordinal);
        Assert.DoesNotContain("new-workstream/new-page", (await RecallAsync(query: "新版本记录")).Text, StringComparison.Ordinal);
        await Watchers.Eventually(Service, () => File.ReadAllText(AgentsMd) is var b && !b.Contains("new-workstream", StringComparison.Ordinal) && b.Contains("偏好甲", StringComparison.Ordinal));
        var finalBlock = File.ReadAllText(AgentsMd);
        Assert.Contains("old-workstream", finalBlock, StringComparison.Ordinal);
        Assert.DoesNotContain("偏好乙", finalBlock, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_restored_config_with_another_memory_path_is_reported_and_the_repository_goes_to_the_current_one()
    {
        await CreatePageAsync("tacit-memory/moved-page", "迁移页面", "迁移内容");
        var backup = await Service.Maintenance.BackupAsync(BackupTarget.Local);
        var backedUpHead = Head();

        var other = Home.PathFor("other-memory");
        Directory.CreateDirectory(other);
        TestHome.Git(other, "init", "--quiet");
        TestHome.Git(other, "commit", "--quiet", "--allow-empty", "-m", "init: other");
        File.AppendAllText(ConfigYaml, $"memory:\n  path: '{other}'\n");
        OpenService(_logs);

        var result = await Service.Maintenance.RestoreAsync(backup.Location, config: true);
        Assert.Equal(backedUpHead, TestHome.Git(other, "rev-parse", "HEAD").Trim());
        Assert.True(File.Exists(Path.Combine(other, "pages", "tacit-memory", "moved-page.md")));
        var notice = Assert.Single(result.Notices, text => text.Contains("重启后会指向", StringComparison.Ordinal));
        Assert.Contains(Memory, notice, StringComparison.Ordinal);
        Assert.Contains(other, notice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task On_windows_a_swap_that_cannot_finish_puts_the_repository_back_and_names_the_safety_backup()
    {
        if (!OperatingSystem.IsWindows()) return;
        await CreatePageAsync("tacit-memory/before-backup", "备份前页面", "备份前内容");
        var backup = await Service.Maintenance.BackupAsync(BackupTarget.Local);
        await CreatePageAsync("tacit-memory/after-backup", "备份后页面", "备份后内容");
        var before = Head();
        var parent = Path.GetDirectoryName(Memory)!;
        var siblingsBefore = Directory.GetFileSystemEntries(parent).Order(StringComparer.Ordinal).ToArray();

        using var locked = new FileStream(PersonaMd, FileMode.Open, FileAccess.Read, FileShare.Read);
        var error = await Assert.ThrowsAsync<TacitException>(() => Service.Maintenance.RestoreAsync(backup.Location, config: false));
        Assert.Equal(TacitError.RestoreFailed, error.Error);
        var safety = Assert.Single(PreRestoreBackups());
        Assert.Contains(safety, error.Message, StringComparison.Ordinal);
        locked.Dispose();
        Assert.Equal(before, Head());
        Assert.True(File.Exists(PagePath("tacit-memory/after-backup")));
        Assert.True(File.Exists(PagePath("tacit-memory/before-backup")));
        Assert.Equal(siblingsBefore, Directory.GetFileSystemEntries(parent).Order(StringComparer.Ordinal).ToArray());
        Assert.Contains("tacit-memory/after-backup", (await RecallAsync(query: "备份后页面")).Text, StringComparison.Ordinal);
        Assert.False((await CreatePageAsync("tacit-memory/after-failure", "失败之后", "失败之后内容")).IsError);
    }

    [Fact]
    public async Task A_write_that_arrives_during_the_restore_lands_in_the_restored_repository()
    {
        await CreatePageAsync("tacit-memory/before-backup", "备份前页面", "备份前内容");
        var backup = await Service.Maintenance.BackupAsync(BackupTarget.Local);

        var reached = Models.EmbeddingCalls + 1;
        Models.HoldEmbeddings();
        var restore = Service.Maintenance.RestoreAsync(backup.Location, config: false);
        await Models.EmbeddingRequestsReached(reached).WaitAsync(Guard);

        var write = CreatePageAsync("tacit-memory/during-restore", "恢复期间页面", "恢复期间内容");
        Models.ReleaseEmbeddings();
        var result = await restore.WaitAsync(Guard);
        var written = await write.WaitAsync(Guard);
        Assert.False(written.IsError, written.Text);
        Assert.True(File.Exists(PagePath("tacit-memory/before-backup")));
        Assert.True(File.Exists(PagePath("tacit-memory/during-restore")));
        Assert.NotEqual(result.MemoryHead, Head());
    }
}
