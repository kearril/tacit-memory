namespace TacitMemory.Core.Tests;

public sealed class MemoryWriteTests : CoreTestBase
{
    public MemoryWriteTests() => InitReady();

    private string LockIndex()
    {
        var path = Path.Combine(Memory, ".git", "index.lock");
        File.WriteAllText(path, "");
        return path;
    }

    private string AutomaticBackup => Path.Combine(Home.TacitHome, "backups", $"auto-{TestHome.Today:yyyy-MM-dd}.zip");

    [Fact]
    public async Task Failed_page_commit_saves_indexes_backs_up_notifies_and_commits_on_next_write()
    {
        var head = Git("rev-parse", "HEAD").Trim();
        var lockFile = LockIndex();

        var created = await Service.Tools.WritePageAsync(PageRequest("my-app/db-upgrade"));

        Assert.True(created.IsError);
        Assert.Contains("Created page my-app/db-upgrade.", created.Text);
        Assert.Contains("Not committed: pages/my-app/db-upgrade.md is saved, but git failed (", created.Text);
        Assert.Contains("Nothing to redo: it is committed with the next write to this file.", created.Text);
        Assert.True(File.Exists(PagePath("my-app/db-upgrade")));
        Assert.Equal(head, Git("rev-parse", "HEAD").Trim());
        Assert.Single(Notices, n => n.Contains("git", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("my-app/db-upgrade", (await RecallAsync(query: "PGroonga")).Text);
        await Service.SettledAsync();
        Assert.True(File.Exists(AutomaticBackup));

        // Next write to the same file commits both edits.
        File.Delete(lockFile);
        var updated = await Service.Tools.WritePageAsync(new WritePageRequest { Op = "upsert_section", Page = "my-app/db-upgrade", Section = "修复", Body = "重装 PGroonga 扩展。" });
        Assert.False(updated.IsError, updated.Text);
        Assert.Equal("pages/my-app/db-upgrade.md", Git("show", "--name-only", "--format=", "HEAD").Trim());
        var committed = Git("show", "HEAD:pages/my-app/db-upgrade.md");
        Assert.Contains("PGroonga 扩展没有随升级重装。", committed);
        Assert.Contains("重装 PGroonga 扩展。", committed);
        Assert.Equal("", Git("status", "--porcelain").Trim());

        // Subsequent write on a committed page commits only that file and leaves user-staged files alone.
        WriteMemoryFile("notes.txt", "staged by the user\n");
        Git("add", "notes.txt");
        var second = await Service.Tools.WritePageAsync(new WritePageRequest { Op = "upsert_section", Page = "my-app/db-upgrade", Section = "验证", Body = "中文检索恢复正常。" });
        Assert.False(second.IsError, second.Text);
        Assert.Equal("pages: upsert my-app/db-upgrade 验证", Git("log", "-1", "--format=%s").Trim());
        Assert.Equal("pages/my-app/db-upgrade.md", Git("show", "--name-only", "--format=", "HEAD").Trim());
        Assert.Equal("A  notes.txt", Git("status", "--porcelain").Trim());
    }

    [Fact]
    public async Task Failed_activity_commit_saves_indexes_backs_up_and_notifies()
    {
        var head = Git("rev-parse", "HEAD").Trim();
        LockIndex();

        var result = await Service.Tools.WriteRecentAsync(new WriteRecentRequest { Text = "全文检索换成 PGroonga，因为中文分词更准。" });

        Assert.True(result.IsError);
        Assert.StartsWith("Added activity [", result.Text);
        Assert.Contains($"Not committed: recent/{TestHome.Today:yyyy-MM}.md is saved, but git failed (", result.Text);
        Assert.Contains("Nothing to redo: it is committed with the next write to this file.", result.Text);
        Assert.Contains("PGroonga", File.ReadAllText(Path.Combine(Memory, "recent", $"{TestHome.Today:yyyy-MM}.md")));
        Assert.Equal(head, Git("rev-parse", "HEAD").Trim());
        Assert.Single(Notices, n => n.Contains("git", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("PGroonga", (await RecallAsync(query: "PGroonga", kind: "activities")).Text);
        await Service.SettledAsync();
        Assert.True(File.Exists(AutomaticBackup));
    }

    [Theory]
    [InlineData("add", "persona.md")]
    [InlineData("propose", "candidates.md")]
    public async Task Failed_persona_commit_saves_backs_up_and_notifies(string op, string file)
    {
        var head = Git("rev-parse", "HEAD").Trim();
        LockIndex();

        var result = await Service.Tools.WritePersonaAsync(new WritePersonaRequest
        {
            Op = op,
            Section = "preferences",
            Text = "回答先给结论，再给理由。",
            Source = "先说结论",
        });

        Assert.True(result.IsError);
        Assert.Contains($"Not committed: {file} is saved, but git failed (", result.Text);
        Assert.Contains("Nothing to redo: it is committed with the next write to this file.", result.Text);
        Assert.Contains("回答先给结论，再给理由。", File.ReadAllText(Path.Combine(Memory, file)));
        Assert.Equal(head, Git("rev-parse", "HEAD").Trim());
        Assert.Single(Notices, n => n.Contains("git", StringComparison.OrdinalIgnoreCase));
        await Service.SettledAsync();
        Assert.True(File.Exists(AutomaticBackup));
    }
}
