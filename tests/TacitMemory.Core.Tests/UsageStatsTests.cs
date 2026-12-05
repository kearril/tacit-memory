using System.Text.RegularExpressions;

namespace TacitMemory.Core.Tests;

public sealed class UsageStatsTests : CoreTestBase
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(10);

    public UsageStatsTests() => InitReady();

    private void Hand(string slug, string title, string body, string aliases = "[别名一, 别名二]") =>
        WriteMemoryFile($"pages/my-app/{slug}.md", $"---\ntitle: {title}\naliases: {aliases}\n---\n\n{body.ReplaceLineEndings("\n")}\n");

    private Task<BriefPage> Usage(string page) => Service.PageUsageAsync(page);

    [Fact]
    public async Task Page_usage_counts_whole_reads_section_hits_alias_hits_edits_clock_advance_and_reindex_reset()
    {
        Hand("backup", "脚本", "## 要点\n每日备份到 zip\n\n## 恢复\n从 zip 恢复\n");
        Hand("alias-only", "代号页", "## 要点\n普通内容\n\n## 恢复\n另一段内容\n", aliases: "[专有代号, 另一代号]");

        // Never returned: 0 uses, null last day.
        var initial = await Usage("my-app/backup");
        Assert.Equal((0L, (string?)null), (initial.Uses, initial.LastUse));

        // Alias match counts the clue unit once.
        var aliasHit = await RecallAsync(query: "专有代号");
        Assert.Contains("### 要点 [", aliasHit.Text);
        Assert.Equal(1L, (await Usage("my-app/alias-only")).Uses);

        // Whole-page read counts each section once (not title).
        var read = await RecallAsync(page: "my-app/backup");
        var afterRead = await Usage("my-app/backup");
        Assert.Equal((2L, TestHome.Today.Written()), (afterRead.Uses, afterRead.LastUse));

        // Editing a section preserves counts across all sections of the page.
        var code = Regex.Match(read.Text, @"## 恢复 \[([0-9a-f]{6}(?:-\d+)?)\]").Groups[1].Value;
        var edit = await Service.Tools.WritePageAsync(new WritePageRequest { Op = "upsert_section", Page = "my-app/backup", Section = "恢复", Body = "从 zip 恢复，先停服务。", Hash = code }).WaitAsync(Guard);
        Assert.False(edit.IsError, edit.Text);
        var afterEdit = await Usage("my-app/backup");
        Assert.Equal((2L, TestHome.Today.Written()), (afterEdit.Uses, afterEdit.LastUse));

        // Search counts the matched section once per recall and advances LastUse with clock.
        Home.Clock.Advance(TimeSpan.FromDays(2));
        await RecallAsync(query: "每日备份到");
        await RecallAsync(query: "每日备份到");
        var afterSearch = await Usage("my-app/backup");
        Assert.Equal((4L, TestHome.Today.AddDays(2).Written()), (afterSearch.Uses, afterSearch.LastUse));

        // Reindex resets every count.
        await Service.Maintenance.ReindexAsync().WaitAsync(Guard);
        var afterReindex = await Usage("my-app/backup");
        Assert.Equal((0L, (string?)null), (afterReindex.Uses, afterReindex.LastUse));
    }

    [Fact]
    public async Task Adding_another_activity_in_the_same_month_preserves_existing_activity_counts()
    {
        var first = await Service.Tools.WriteRecentAsync(new WriteRecentRequest { Text = "核对恢复演练的备份清单" });
        Assert.False(first.IsError, first.Text);
        var code = Regex.Match(first.Text, @"\[([0-9a-f]{6}(?:-\d+)?)\]").Groups[1].Value;

        await RecallAsync(query: "恢复演练的备份清单");
        Assert.Equal(1, (await Service.ActivityCountsAsync(TestHome.Today))[code]);

        Assert.False((await Service.Tools.WriteRecentAsync(new WriteRecentRequest { Text = "改写备份脚本的超时设置" })).IsError);
        Assert.Equal(1, (await Service.ActivityCountsAsync(TestHome.Today))[code]);
    }
}
