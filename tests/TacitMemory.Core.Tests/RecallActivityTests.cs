using System.Text.RegularExpressions;

namespace TacitMemory.Core.Tests;

public sealed class RecallActivityTests : CoreTestBase
{
    private static readonly float[] Travel = Axis(0);
    private static readonly float[] Elsewhere = Axis(1);

    public RecallActivityTests()
    {
        Home.UseManualSources();
        Models.Embed = text => text.Contains("差旅", StringComparison.Ordinal) || text.Contains("出差", StringComparison.Ordinal) ? Travel : Elsewhere;
        InitReady(withModels: true);
    }

    private string MonthPath(string month = "2026-11") => Path.Combine(Memory, "recent", month + ".md");
    private void WriteMonth(string text, string month = "2026-11") => WriteMemoryFile($"recent/{month}.md", text);
    private Task<ToolResult> Write(string text, string? workstream = null) => Service.Tools.WriteRecentAsync(new WriteRecentRequest { Text = text, Workstream = workstream });
    private static string CodeOf(ToolResult result) => Regex.Match(result.Text, @"\[([0-9a-f]{6}(?:-\d+)?)\]").Groups[1].Value;

    private static float[] Axis(int index)
    {
        var v = new float[8];
        v[index] = 1f;
        return v;
    }

    [Fact]
    public async Task Activities_recall_with_metadata_kind_filters_workstream_label_and_single_listing()
    {
        var added = await Write("数据库升级后画像扩展又没有结果", workstream: "my-app");

        // Written activity is listed once and found by workstream label alone.
        var byWorkstream = await RecallAsync(query: "my-app", kind: "activities");
        Assert.Contains("[1] activity 2026-11-02", byWorkstream.Text);
        Assert.DoesNotContain("[2] ", byWorkstream.Text);
        Assert.Contains("数据库升级后画像扩展又没有结果", byWorkstream.Text);

        await CreatePageAsync("my-app/db-upgrade", "数据库升级后扩展丢失", body: "PGroonga 扩展没有随升级重装。");
        WriteMonth(File.ReadAllText(MonthPath()) + "- 没有机器标记的旧画像活动\n");
        await Write("另一件事");

        var byKind = await RecallAsync(query: "画像", kind: "activities");
        Assert.False(byKind.IsError, byKind.Text);
        Assert.Contains($"activity 2026-11-02 (test-machine) [{CodeOf(added)}], workstream my-app\n", byKind.Text);
        Assert.Contains($"activity 2026-11-02 [{ShortCodes.ShortOf("没有机器标记的旧画像活动")}]\n", byKind.Text);
        Assert.DoesNotContain("my-app/db-upgrade", byKind.Text);

        // No kind returns pages + activities; kind=pages excludes activities.
        var combined = await RecallAsync(query: "数据库升级");
        Assert.Contains("my-app/db-upgrade", combined.Text);
        Assert.Contains("activity 2026-11-02", combined.Text);
        Assert.Contains("数据库升级后画像扩展又没有结果", combined.Text);

        var pagesOnly = await RecallAsync(query: "数据库升级", kind: "pages");
        Assert.Contains("my-app/db-upgrade", pagesOnly.Text);
        Assert.DoesNotContain("activity 2026-11-02", pagesOnly.Text);
    }

    [Fact]
    public async Task Date_range_workstream_filter_non_activity_files_and_malformed_lines_are_handled()
    {
        WriteMemoryFile("workstreams.md", "- 部署失败 主线内容\n");
        WriteMonth("## 2026-10-03\n- 部署失败在十月初\n## 2026-10-25\n- 部署失败在十月底\n", "2026-10");
        WriteMonth("- 没有日期的部署失败\n## 不是日期的标题\n- 不该被索引的部署失败\n## 2026-11-02\n- [my-app] 部署失败的根因在缓存\n- 部署失败另一个没有标签的活动\n## 2026-11-03\n- 有效的部署失败\n");

        var ranged = await RecallAsync(query: "部署失败", kind: "activities", from: "2026-10-20", to: "2026-10-31");
        Assert.Contains("部署失败在十月底", ranged.Text);
        Assert.DoesNotContain("部署失败在十月初", ranged.Text);
        Assert.DoesNotContain("根因在缓存", ranged.Text);

        var byWorkstream = await RecallAsync(query: "部署失败", kind: "activities", workstream: "my-app");
        Assert.Contains("部署失败的根因在缓存", byWorkstream.Text);
        Assert.DoesNotContain("没有标签的活动", byWorkstream.Text);

        var all = await RecallAsync(query: "部署失败", kind: "activities");
        Assert.Contains("有效的部署失败", all.Text);
        Assert.DoesNotContain("没有日期的部署失败", all.Text);
        Assert.DoesNotContain("不该被索引的部署失败", all.Text);
        Assert.DoesNotContain("主线内容", all.Text);
    }

    [Fact]
    public async Task Live_and_offline_activity_edits_sync_into_search()
    {
        WriteMonth("## 2026-11-02\n- 旧的活动内容\n");
        Assert.Contains("旧的活动内容", (await RecallAsync(query: "旧的活动", kind: "activities")).Text);

        WriteMonth("## 2026-11-02\n- 新的活动关于证书过期\n");
        Home.Sources!.MemoryChanged("recent/2026-11.md");
        await Service.SettledAsync();
        Assert.Contains("新的活动关于证书过期", (await RecallAsync(query: "证书过期", kind: "activities")).Text);

        File.Delete(MonthPath());
        Home.Sources!.MemoryChanged("recent/2026-11.md");
        await Service.SettledAsync();
        Assert.StartsWith("No relevant memory.", (await RecallAsync(query: "证书过期", kind: "activities")).Text);

        await Write("旧的活动会被删掉");
        CloseService();
        WriteMonth("## 2026-11-02\n- 停服期间写入的活动关于证书\n");
        Assert.DoesNotContain("旧的活动会被删掉", (await RecallAsync(query: "旧的活动", kind: "activities")).Text);
        Assert.Contains("停服期间写入的活动", (await RecallAsync(query: "证书", kind: "activities")).Text);
    }

    [Fact]
    public async Task Without_embedding_model_activities_use_full_text_until_vectors_backfill_on_recovery()
    {
        Models.EmbeddingDown = true;

        var written = await Write("差旅票据丢了，补办要找财务");
        var byWords = await RecallAsync(query: "票据丢了", kind: "activities");
        var bySense = await RecallAsync(query: "出差的钱怎么拿回来", kind: "activities");
        Assert.False(written.IsError, written.Text);
        Assert.Contains("embedding model is unavailable", written.Text);
        Assert.Contains("差旅票据丢了", byWords.Text);
        Assert.DoesNotContain("差旅票据丢了", bySense.Text);

        Models.EmbeddingDown = false;
        Home.Clock.Advance(TimeSpan.FromMinutes(1));
        await RecallAsync(query: "随便查一下");
        await Service.SettledAsync();
        Assert.Contains("差旅票据丢了", (await RecallAsync(query: "出差的钱怎么拿回来", kind: "activities")).Text);
    }
}
