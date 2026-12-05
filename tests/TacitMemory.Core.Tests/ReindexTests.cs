using System.Text.RegularExpressions;

namespace TacitMemory.Core.Tests;

public sealed class ReindexTests : CoreTestBase
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(10);
    private readonly CapturingLoggerFactory _logs = new();

    public ReindexTests()
    {
        InitReady(withModels: true);
        OpenService(_logs);
    }

    protected override void DisposeResources() => Models.ReleaseEmbeddings();

    private static string WithoutDates(string text) => Regex.Replace(text, @" \(last changed \d{4}-\d{2}-\d{2}\)", "");

    [Fact]
    public async Task Rebuild_preserves_search_logs_lifecycle_skips_non_utf8_and_sets_section_dates_from_git()
    {
        await CreatePageAsync("my-app/backup", "备份", "每日自动备份到 zip");
        await CreatePageAsync("my-app/restore", "恢复", "从备份恢复记忆仓库");
        var before = await RecallAsync(query: "备份");

        // Committed page gets commit date; uncommitted page gets today; non-UTF8 file is skipped.
        WriteMemoryFile("pages/my-app/old.md", "---\ntitle: 旧页\naliases: [旧坑, 老问题]\n---\n\n## 现状\n每日备份到 zip\n");
        Git("add", "--", "pages/my-app/old.md");
        Git("commit", "-q", "--date=2026-10-20T09:00:00+00:00", "-m", "pages: old");
        WriteMemoryFile("pages/my-app/new.md", "---\ntitle: 新页\naliases: [新坑, 新问题]\n---\n\n## 现状\n每日备份到 zip\n");
        File.WriteAllBytes(PagePath("my-app/gbk"), [0x2D, 0x0A, 0xFF, 0xFE, 0x0A]);

        var result = await Service.Maintenance.ReindexAsync().WaitAsync(Guard);

        Assert.True(result.Files >= 4);
        Assert.True(result.Units > 0);
        Assert.Equal(result.Units, result.Vectors);
        Assert.False(result.VectorsPending);
        Assert.Equal(["pages/my-app/gbk.md"], result.SkippedFiles);
        Assert.Contains("pages/my-app/gbk.md", result.Report);
        Assert.Single(_logs.Entries, e => e.Message.Contains("维护操作开始：reindex", StringComparison.Ordinal));
        Assert.Single(_logs.Entries, e => e.Message.Contains("维护操作结束：reindex", StringComparison.Ordinal));
        Assert.Single(_logs.Entries, e => e.Message.Contains("索引已重建", StringComparison.Ordinal));
        Assert.Contains("(last changed 2026-10-20)", (await RecallAsync(page: "my-app/old")).Text);
        Assert.Contains("(last changed 2026-11-02)", (await RecallAsync(page: "my-app/new")).Text);

        // Removing the extra pages confirms identical search output after rebuild.
        File.Delete(PagePath("my-app/old"));
        File.Delete(PagePath("my-app/new"));
        File.Delete(PagePath("my-app/gbk"));
        var clean = await Service.Maintenance.ReindexAsync().WaitAsync(Guard);
        Assert.Empty(clean.SkippedFiles);
        Assert.Equal(WithoutDates(before.Text), WithoutDates((await RecallAsync(query: "备份")).Text));
    }

    [Fact]
    public async Task Rebuild_empties_judgment_cache_so_consolidation_re_evaluates()
    {
        WriteMemoryFile("persona.md", "## Red lines\n\n## Working rules\n\n## Preferences\n- 沟通：先要结论\n  <!-- 2026-10-20 quote「先要结论」 -->\n\n## Profile\n");
        WriteMemoryFile("candidates.md", "## Candidates\n\n### 回答尽量简短\nBelongs to: Preferences\n- 2026-10-30 quote「回答尽量简短」\n- 2026-10-31 quote「回答尽量简短」\n\n## Rejection list\n");
        Models.Choose = (_, options) => options.ToDictionary(
            o => o.Key,
            o => o.Value.Contains("先要结论", StringComparison.Ordinal) ? 0.95 : o.Key == options.Keys.Last() ? 0.05 : 0.0);

        await Service.Tools.ConsolidationReportAsync().WaitAsync(Guard);
        await Service.SettledAsync().WaitAsync(Guard);
        var asked = Models.DecisionCalls;
        Assert.True(asked > 0);

        await Service.Tools.ConsolidationReportAsync().WaitAsync(Guard);
        await Service.SettledAsync().WaitAsync(Guard);
        Assert.Equal(asked, Models.DecisionCalls);

        await Service.Maintenance.ReindexAsync().WaitAsync(Guard);
        await Service.Tools.ConsolidationReportAsync().WaitAsync(Guard);
        await Service.SettledAsync().WaitAsync(Guard);
        Assert.True(Models.DecisionCalls > asked);
    }

    [Fact]
    public async Task Rebuild_with_embedding_down_keeps_full_text_working_and_marks_vectors_pending()
    {
        await CreatePageAsync("my-app/backup", "备份", "每日自动备份到 zip");
        Models.EmbeddingDown = true;

        var result = await Service.Maintenance.ReindexAsync().WaitAsync(Guard);

        Assert.True(result.VectorsPending);
        Assert.Equal(0, result.Vectors);
        Assert.Contains("向量将在模型恢复后补齐", result.Report);
        var found = await RecallAsync(query: "备份");
        Assert.False(found.IsError);
        Assert.Contains("my-app/backup", found.Text);
    }
}
