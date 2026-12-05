using System.Text.RegularExpressions;

namespace TacitMemory.Core.Tests;

public sealed partial class RecentSummaryInstructionTests : CoreTestBase
{
    public RecentSummaryInstructionTests()
    {
        Home.UseManualSources();
        InitReady();
    }

    [GeneratedRegex(@"\[[0-9a-f]{6}")]
    private static partial Regex ShortCode();

    [Fact]
    public async Task Empty_repo_omits_recent_block_and_writes_or_manual_edits_update_instructions()
    {
        var empty = await Service.Tools.ServerInstructionsAsync();
        Assert.DoesNotContain("\n## Recent\n", empty);
        Assert.DoesNotContain("Activities from the last 7 days", empty);

        Assert.False((await Service.Tools.WriteRecentAsync(new WriteRecentRequest { Text = "刚写的活动" })).IsError);
        Assert.Contains("刚写的活动", await Service.Tools.ServerInstructionsAsync());

        WriteMemoryFile("recent/2026-11.md", "## 2026-11-02\n- 手改的活动\n");
        Home.Sources!.MemoryChanged("recent/2026-11.md");
        await Service.SettledAsync();
        Assert.Contains("手改的活动", await Service.Tools.ServerInstructionsAsync());
    }

    [Fact]
    public async Task Recent_block_lists_last_7_days_newest_first_with_machine_without_short_codes_or_workstream_list()
    {
        WriteMemoryFile("workstreams.md", "## Workstream\n### alpha\nBackground: 一号主线。\n### beta\nBackground: 二号主线。\n");
        Directory.CreateDirectory(Path.Combine(Memory, "pages", "zeta"));
        var extra = string.Concat(Enumerable.Range(1, 7).Select(i => $"## 2026-11-02\n- 第{i}件事\n"));
        WriteMemoryFile("recent/2026-11.md",
            "## 2026-10-20\n- 太早的事\n## 2026-11-01\n- 昨天的事\n## 2026-11-02\n- [my-app] 今天的事\n  <!-- on dev-box quote「原话」 -->\n" + extra);

        var instructions = await Service.Tools.ServerInstructionsAsync();

        Assert.Contains("<recent_activity days=\"7\">\n", instructions);
        Assert.Contains("- 2026-11-02 (dev-box) [my-app] 今天的事\n- 2026-11-01 昨天的事\n</recent_activity>", instructions);
        Assert.Equal(7, instructions.Split('\n').Count(line => line.StartsWith("- 2026-11-02 第", StringComparison.Ordinal)));
        Assert.DoesNotContain("太早的事", instructions);
        Assert.DoesNotContain("alpha", instructions);
        Assert.DoesNotContain("## Workstreams", instructions);
        Assert.DoesNotContain("\n## Recent\n", instructions);
        Assert.DoesNotMatch(ShortCode(), instructions);
    }

    [Fact]
    public async Task Window_advances_at_midnight_and_truncation_drops_oldest_entries_first()
    {
        WriteMemoryFile("recent/2026-11.md", "## 2026-10-27\n- 七天前的事\n## 2026-10-28\n- 最早保留的事\n");

        var before = await Service.Tools.ServerInstructionsAsync();
        Assert.Contains("- 2026-10-27 七天前的事", before);
        Assert.Contains("- 2026-10-28 最早保留的事", before);

        Home.Clock.Advance(TimeSpan.FromHours(24));
        var after = await Service.Tools.ServerInstructionsAsync();
        Assert.DoesNotContain("七天前的事", after);
        Assert.Contains("- 2026-10-28 最早保留的事", after);

        // Truncation keeps fixed sections whole and drops oldest activities first.
        CloseService();
        var padding = new string('长', 400);
        // Non-empty workstream keeps the consolidation reminder out so activities are last.
        WriteMemoryFile("workstreams.md", "## Workstream\n### alpha\nBackground: 一号主线。\n");
        WriteMemoryFile("recent/2026-11.md", string.Concat(Enumerable.Range(1, 7).Select(i => $"## 2026-11-03\n- {i}{padding}\n")));

        var truncated = await Service.Tools.ServerInstructionsAsync();
        Assert.True(truncated.Length <= 4000, $"length {truncated.Length}");
        Assert.Contains("## Using memory", truncated);
        Assert.Contains("## Write\n", truncated);
        Assert.EndsWith("</recent_activity>", truncated);
        Assert.Contains("- 2026-11-03 7" + padding, truncated);
        Assert.DoesNotContain("- 2026-11-03 1" + padding, truncated);
    }
}
