using System.Text.RegularExpressions;

using static TacitMemory.Core.Tests.ShortCodes;

namespace TacitMemory.Core.Tests;

public sealed partial class RecentActivityTests : CoreTestBase
{
    private const string Mark = "  <!-- on test-machine -->";
    private static readonly string OpenAiKey = "sk-" + "proj-Abc123def456GHI789jkl012MNO345";

    public RecentActivityTests() => InitReady();

    private string MonthFile => Path.Combine(Memory, "recent", "2026-11.md");

    private static WriteRecentRequest Add(string text, string? workstream = null, string? source = null, bool? confirmNoSecret = null) =>
        new() { Text = text, Workstream = workstream, Source = source, ConfirmNoSecret = confirmNoSecret };

    [GeneratedRegex(@"\[([0-9a-f]{6}(?:-\d+)?)\]")]
    private static partial Regex CodeInReply();

    private static string CodeOf(ToolResult result) => CodeInReply().Match(result.Text).Groups[1].Value;

    [Fact]
    public async Task Add_writes_month_file_commits_only_it_handles_workstreams_sources_codes_and_backup()
    {
        WriteMemoryFile("workstreams.md", "## Workstream\n### alpha\nBackground: 一号主线。\n");
        CommitAll("test: seed workstreams");
        WriteMemoryFile("notes.txt", "staged by the user\n");
        Git("add", "notes.txt");

        var first = await Service.Tools.WriteRecentAsync(Add("想清楚了画像里缺的是人的倾向"));
        Assert.False(first.IsError, first.Text);
        Assert.StartsWith($"Added activity [{ShortOf("想清楚了画像里缺的是人的倾向")}].", first.Text, StringComparison.Ordinal);
        Assert.Equal($"## 2026-11-02\n- 想清楚了画像里缺的是人的倾向\n{Mark}\n", File.ReadAllText(MonthFile));
        Assert.Equal($"recent: add {ShortOf("想清楚了画像里缺的是人的倾向")}", Git("log", "-1", "--format=%s").Trim());
        Assert.Equal("recent/2026-11.md", Git("show", "--name-only", "--format=", "HEAD").Trim());
        Assert.Equal("A  notes.txt", Git("status", "--porcelain").TrimEnd());
        Assert.Equal("## Workstream\n### alpha\nBackground: 一号主线。\n", File.ReadAllText(Path.Combine(Memory, "workstreams.md")));
        await Service.SettledAsync();
        Assert.True(File.Exists(Path.Combine(Home.TacitHome, "backups", "auto-2026-11-02.zip")));

        // Workstream lowercased & unestablished accepted; code includes workstream and excludes source; duplicate gets -2; long text accepted.
        var ws = await Service.Tools.WriteRecentAsync(Add("决定先不做同主题判断", workstream: "My-App"));
        var unestablished = await Service.Tools.WriteRecentAsync(Add("第一条", workstream: "brand-new.workstream"));
        var sourced = await Service.Tools.WriteRecentAsync(Add("记忆库本身就是项目", source: "其实可以直接把记忆库当成项目"));
        var dup1 = await Service.Tools.WriteRecentAsync(Add("反复出现的一句"));
        var dup2 = await Service.Tools.WriteRecentAsync(Add("反复出现的一句"));
        var longText = new string('字', 1500);
        var lengthy = await Service.Tools.WriteRecentAsync(Add(longText, workstream: "my-app", source: new string('源', 150)));

        Assert.All(new[] { ws, unestablished, sourced, dup1, dup2, lengthy }, r => Assert.False(r.IsError, r.Text));
        Assert.Equal(ShortOf("[my-app] 决定先不做同主题判断"), CodeOf(ws));
        Assert.Equal(ShortOf("记忆库本身就是项目"), CodeOf(sourced));
        Assert.Equal(ShortOf("反复出现的一句"), CodeOf(dup1));
        Assert.Equal($"{ShortOf("反复出现的一句")}-2", CodeOf(dup2));
        var content = File.ReadAllText(MonthFile);
        Assert.Contains("- [my-app] 决定先不做同主题判断\n", content);
        Assert.Contains("- [brand-new.workstream] 第一条\n", content);
        Assert.Contains("- 记忆库本身就是项目\n  <!-- on test-machine quote「其实可以直接把记忆库当成项目」 -->\n", content);
        Assert.Contains($"- [my-app] {longText}", content);
    }

    [Theory]
    [InlineData(
        "## 2026-11-01\n- 昨天的事\n",
        "## 2026-11-01\n- 昨天的事\n## 2026-11-02\n- 今天的事\n  <!-- on test-machine -->\n")]
    [InlineData(
        "## 2026-11-02\n- 早上的事\n\n手写备注  \n## 2026-11-01\n- 昨天的事\n",
        "## 2026-11-02\n- 早上的事\n\n手写备注  \n- 今天的事\n  <!-- on test-machine -->\n## 2026-11-01\n- 昨天的事\n")]
    [InlineData(
        "## 2026-11-02\n- 第一段\n## 2026-11-01\n- 昨天\n## 2026-11-02\n- 第二段\n",
        "## 2026-11-02\n- 第一段\n- 今天的事\n  <!-- on test-machine -->\n## 2026-11-01\n- 昨天\n## 2026-11-02\n- 第二段\n")]
    public async Task Add_places_entry_under_first_matching_day_preserving_other_bytes(string initial, string expected)
    {
        WriteMemoryFile("recent/2026-11.md", initial);

        await Service.Tools.WriteRecentAsync(Add("今天的事"));

        Assert.Equal(expected, File.ReadAllText(MonthFile));
    }

    [Fact]
    public async Task Uncommitted_user_edit_in_month_file_is_committed_and_noted()
    {
        WriteMemoryFile("recent/2026-11.md", "## 2026-11-02\n- 早上的事\n");
        Git("add", "recent/2026-11.md");
        Git("commit", "-m", "chore: seed month file");
        File.AppendAllText(MonthFile, "- 手动补的一条\n");

        var result = await Service.Tools.WriteRecentAsync(Add("下午的事"));

        Assert.False(result.IsError, result.Text);
        Assert.Equal($"recent: add {ShortOf("下午的事")} (with user edits)", Git("log", "-1", "--format=%s").Trim());
        Assert.Contains("- 手动补的一条", Git("show", "HEAD:recent/2026-11.md"));
        Assert.Empty(Git("status", "--porcelain").Trim());
    }

    [Fact]
    public async Task Replace_rewrites_in_place_updates_source_workstream_machine_and_skips_noop()
    {
        await Service.Tools.WriteRecentAsync(Add("先做的事", workstream: "my-app", source: "原话一"));
        await Service.Tools.WriteRecentAsync(Add("第二件事"));

        // In-place rewrite preserves source when omitted, updates commit & reply.
        var replaced = await Service.Tools.WriteRecentAsync(new WriteRecentRequest
        {
            Text = "改写后的先做的事",
            Workstream = "my-app",
            Replaces = ShortOf("[my-app] 先做的事"),
        });
        Assert.False(replaced.IsError, replaced.Text);
        Assert.StartsWith($"Replaced activity [{ShortOf("[my-app] 改写后的先做的事")}].", replaced.Text, StringComparison.Ordinal);
        Assert.Equal($"## 2026-11-02\n- [my-app] 改写后的先做的事\n  <!-- on test-machine quote「原话一」 -->\n- 第二件事\n{Mark}\n", File.ReadAllText(MonthFile));
        Assert.Equal($"recent: replace {ShortOf("[my-app] 改写后的先做的事")}", Git("log", "-1", "--format=%s").Trim());

        // Replacing with new source updates comment; omitting source keeps it; workstream changes from new call; identical rewrite is a no-op.
        await Service.Tools.WriteRecentAsync(new WriteRecentRequest { Text = "改写后的先做的事", Workstream = "new-ws", Replaces = CodeOf(replaced), Source = "新话" });
        Assert.Contains("- [new-ws] 改写后的先做的事\n  <!-- on test-machine quote「新话」 -->\n", File.ReadAllText(MonthFile));

        var commits = Git("rev-list", "--count", "HEAD");
        var noop = await Service.Tools.WriteRecentAsync(new WriteRecentRequest { Text = "改写后的先做的事", Workstream = "new-ws", Replaces = ShortOf("[new-ws] 改写后的先做的事") });
        Assert.False(noop.IsError, noop.Text);
        Assert.Equal(commits, Git("rev-list", "--count", "HEAD"));

        // Rewriting another machine's or unmarked entry stamps current machine and preserves quote.
        WriteMemoryFile("recent/2026-11.md", "## 2026-11-02\n- 另一台上写的\n  <!-- on other-box quote「旧话」 -->\n- 没有标记的旧活动\n");
        Assert.False((await Service.Tools.WriteRecentAsync(new WriteRecentRequest { Text = "这台上改写的", Replaces = ShortOf("另一台上写的") })).IsError);
        Assert.False((await Service.Tools.WriteRecentAsync(new WriteRecentRequest { Text = "改写的旧活动", Replaces = ShortOf("没有标记的旧活动") })).IsError);
        Assert.Equal($"## 2026-11-02\n- 这台上改写的\n  <!-- on test-machine quote「旧话」 -->\n- 改写的旧活动\n{Mark}\n", File.ReadAllText(MonthFile));
    }

    [Fact]
    public async Task Replace_refuses_empty_day_other_day_expired_code_and_secrets()
    {
        var emptyDay = await Service.Tools.WriteRecentAsync(new WriteRecentRequest { Text = "一件事", Replaces = "abc123" });
        Assert.True(emptyDay.IsError);
        Assert.Contains("No activities are recorded for 2026-11-02.", emptyDay.Text);
        Assert.False(File.Exists(MonthFile));

        WriteMemoryFile("recent/2026-11.md", "## 2026-11-01\n- 昨天的事\n");
        var today = await Service.Tools.WriteRecentAsync(Add("今天的事"));
        var before = File.ReadAllText(MonthFile);

        var otherDay = await Service.Tools.WriteRecentAsync(new WriteRecentRequest { Text = "误改昨天", Replaces = ShortOf("昨天的事") });
        Assert.True(otherDay.IsError);
        Assert.Contains("Parameter replaces does not match an activity from 2026-11-02.", otherDay.Text);
        Assert.Contains($"[{CodeOf(today)}] 今天的事", otherDay.Text);
        Assert.DoesNotContain("昨天的事", otherDay.Text);
        Assert.Equal(before, File.ReadAllText(MonthFile));

        var secretReplace = await Service.Tools.WriteRecentAsync(new WriteRecentRequest { Text = $"用的 key 是 {OpenAiKey}", Replaces = CodeOf(today) });
        Assert.True(secretReplace.IsError);
        Assert.Contains("confirm_no_secret=true", secretReplace.Text);
        Assert.Equal(before, File.ReadAllText(MonthFile));

        // Optimistic concurrency: stale code after rewrite is refused and lists current activities.
        await Service.Tools.WriteRecentAsync(new WriteRecentRequest { Text = "新的说法", Replaces = CodeOf(today) });
        var expired = await Service.Tools.WriteRecentAsync(new WriteRecentRequest { Text = "又改一次", Replaces = CodeOf(today) });
        Assert.True(expired.IsError);
        Assert.Contains($"[{ShortOf("新的说法")}] 新的说法", expired.Text);
        Assert.Contains("- 新的说法\n", File.ReadAllText(MonthFile));
    }

    [Theory]
    [InlineData("my app")]
    [InlineData(".hidden")]
    [InlineData("_topics")]
    [InlineData("_private")]
    public async Task Invalid_workstreams_are_refused(string workstream)
    {
        var result = await Service.Tools.WriteRecentAsync(Add("一件事", workstream: workstream));
        Assert.True(result.IsError);
        Assert.StartsWith("Refused:", result.Text);
        Assert.Contains("Next step:", result.Text);
        Assert.False(File.Exists(MonthFile));
    }

    [Fact]
    public async Task Validation_refuses_bracket_prefix_missing_text_secrets_unknown_params_and_non_utf8()
    {
        var bracket = await Service.Tools.WriteRecentAsync(Add("[my-app] 已经标注过了"));
        Assert.True(bracket.IsError);
        Assert.Contains("Next step: Call write_recent again with the workstream parameter instead of a [workstream] prefix in text.", bracket.Text);

        var missing = await Service.Tools.WriteRecentAsync(new WriteRecentRequest());
        Assert.True(missing.IsError);
        Assert.StartsWith("Refused: Missing parameter text.\nNext step: ", missing.Text);

        var removed = await Service.Tools.WriteRecentAsync(new WriteRecentRequest { Text = "一件事", UnknownParameters = ["op", "items", "hash"] });
        Assert.StartsWith(
            "Refused:\n- Unknown parameter op.\n- Unknown parameter items.\n- Unknown parameter hash.\n"
            + "Next step: Call write_recent again with only these parameters: text, workstream, source, replaces, confirm_no_secret. "
            + "The workstream list is maintained by the tacit-consolidate skill.",
            removed.Text);

        var unknownContent = await Service.Tools.WriteRecentAsync(Add("一件事") with { UnknownParameters = ["content"] });
        var unknownProject = await Service.Tools.WriteRecentAsync(Add("一件事") with { UnknownParameters = ["project"] });
        var unknownBeforeMissing = await Service.Tools.WriteRecentAsync(new WriteRecentRequest { UnknownParameters = ["content"] });
        Assert.StartsWith("Refused: Unknown parameter content.\nNext step: Call write_recent again with only these parameters: text, workstream, source, replaces, confirm_no_secret.", unknownContent.Text);
        Assert.StartsWith("Refused: Unknown parameter project.\nNext step: Call write_recent again with only these parameters: text, workstream, source, replaces, confirm_no_secret.", unknownProject.Text);
        Assert.DoesNotContain("Missing parameter text", unknownBeforeMissing.Text);

        var secretText = await Service.Tools.WriteRecentAsync(Add($"用的 key 是 {OpenAiKey}"));
        var secretSource = await Service.Tools.WriteRecentAsync(Add("普通的一句", source: $"我说过 {OpenAiKey}"));
        Assert.True(secretText.IsError && secretSource.IsError);
        Assert.Contains("sk-pro", secretText.Text);
        Assert.Contains("confirm_no_secret=true", secretText.Text);
        Assert.Contains("sk-pro", secretSource.Text);
        Assert.False(File.Exists(MonthFile));

        var confirmed = await Service.Tools.WriteRecentAsync(Add($"示例 {OpenAiKey}", confirmNoSecret: true));
        Assert.False(confirmed.IsError, confirmed.Text);
        Assert.Contains($"- 示例 {OpenAiKey}", File.ReadAllText(MonthFile));

        var bytes = new byte[] { 0x23, 0x23, 0xFF, 0xFE, 0x0A };
        File.WriteAllBytes(MonthFile, bytes);
        Assert.True((await Service.Tools.WriteRecentAsync(Add("一件事"))).IsError);
        Assert.Equal(bytes, File.ReadAllBytes(MonthFile));
    }

    [Fact]
    public async Task Concurrent_writes_are_serialized_and_both_land()
    {
        var results = await Task.WhenAll(Service.Tools.WriteRecentAsync(Add("甲")), Service.Tools.WriteRecentAsync(Add("乙")));
        Assert.All(results, r => Assert.False(r.IsError, r.Text));
        Assert.Equal($"## 2026-11-02\n- 甲\n{Mark}\n- 乙\n{Mark}\n", File.ReadAllText(MonthFile));
    }
}
