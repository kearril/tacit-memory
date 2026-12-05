using System.Text.RegularExpressions;

namespace TacitMemory.Core.Tests;

public sealed class SameTopicTests : CoreTestBase
{
    private const string NoneText = "None of the earlier activity notes is about the same thing as the new note.";
    private static readonly Regex ReplyCode = new(@"\[([0-9a-f]{6}(?:-\d+)?)\]");

    public SameTopicTests() => InitReady(withModels: true);

    private string MonthFile => Path.Combine(Memory, "recent", "2026-11.md");

    private static WriteRecentRequest Add(string text, string? workstream = null, string? replaces = null) =>
        new() { Text = text, Workstream = workstream, Replaces = replaces };

    private static string CodeOf(ToolResult result) => ReplyCode.Match(result.Text).Groups[1].Value;

    private int EntryCount() => File.ReadAllLines(MonthFile).Count(line => line.StartsWith("- ", StringComparison.Ordinal));

    private void Match(string text, double probability) => Models.Choose = (_, options) => options.ToDictionary(
        option => option.Key,
        option => option.Key != options.Keys.Last() && option.Value.Contains(text, StringComparison.Ordinal) ? probability : 0.0);

    private async Task<(string State, IReadOnlyDictionary<string, string> Options)> AskedForAsync(string text, string? workstream = null)
    {
        string? state = null;
        IReadOnlyDictionary<string, string>? options = null;
        Models.Choose = (asked, offered) =>
        {
            state = asked;
            options = offered;
            return offered.Keys.ToDictionary(key => key, key => key == offered.Keys.Last() ? 1.0 : 0.0);
        };
        await Service.Tools.WriteRecentAsync(Add(text, workstream));
        return (state ?? throw new InvalidOperationException("Decision model was not asked."),
            options ?? throw new InvalidOperationException("Decision model was not asked."));
    }

    [Fact]
    public async Task Same_topic_repeat_is_refused_without_file_commit_or_backup_changes()
    {
        var backup = Path.Combine(Home.TacitHome, "backups", "auto-2026-11-02.zip");
        var first = await Service.Tools.WriteRecentAsync(Add("先查了索引"));
        await Service.SettledAsync();
        File.Delete(backup);
        var code = CodeOf(first);
        var before = File.ReadAllText(MonthFile);
        var head = Git("rev-parse", "HEAD");
        Match("先查了索引", 0.95);

        var result = await Service.Tools.WriteRecentAsync(Add("索引查完了，问题在分词器"));
        await Service.SettledAsync();

        Assert.False(result.IsError, result.Text);
        Assert.Contains($"[{code}]", result.Text);
        Assert.Contains("先查了索引", result.Text);
        Assert.Contains("one merged sentence", result.Text);
        Assert.Contains($"replaces set to {code}", result.Text);
        Assert.Equal(before, File.ReadAllText(MonthFile));
        Assert.Equal(head, Git("rev-parse", "HEAD"));
        Assert.False(File.Exists(backup));
    }

    [Theory]
    [InlineData(0.2, false)]
    [InlineData(0.6, false)]
    [InlineData(0.85, true)]
    [InlineData(0.95, true)]
    public async Task Only_certain_match_is_refused(double probability, bool refused)
    {
        await Service.Tools.WriteRecentAsync(Add("先查了索引"));
        Match("先查了索引", probability);

        var result = await Service.Tools.WriteRecentAsync(Add("索引之外的另一件事"));

        Assert.False(result.IsError, result.Text);
        Assert.Equal(refused ? 1 : 2, EntryCount());
    }

    [Fact]
    public async Task Model_is_asked_only_after_first_activity_and_prompt_keeps_state_workstream_and_latest_nine()
    {
        await Service.Tools.WriteRecentAsync(Add("先查了索引", workstream: "alpha"));
        Assert.Equal(0, Models.DecisionCalls);

        var (state, options) = await AskedForAsync("另一件事", workstream: "beta");
        Assert.Equal(1, Models.DecisionCalls);
        Assert.Equal("[beta] 另一件事", state);
        Assert.Equal(2, options.Count);
        Assert.Contains("[alpha] 先查了索引", options.Values);
        Assert.Equal(NoneText, options.Values.Last());

        for (var i = 0; i < 10; i++)
            await Service.Tools.WriteRecentAsync(Add($"第 {i} 件事"));

        var (_, capped) = await AskedForAsync("再一件事");
        Assert.Equal(10, capped.Count);
        Assert.DoesNotContain("第 0 件事", capped.Values);
        Assert.Contains("第 9 件事", capped.Values);
    }

    [Fact]
    public async Task Replacing_activity_skips_same_topic_check()
    {
        var first = await Service.Tools.WriteRecentAsync(Add("先查了索引"));
        Match("先查了索引", 0.95);

        var result = await Service.Tools.WriteRecentAsync(Add("索引查完了，问题在分词器", replaces: CodeOf(first)));

        Assert.False(result.IsError, result.Text);
        Assert.StartsWith("Replaced activity [", result.Text);
        Assert.Equal(0, Models.DecisionCalls);
    }

    [Fact]
    public async Task Decision_down_still_writes_activity_and_notes_skipped_check()
    {
        await Service.Tools.WriteRecentAsync(Add("先查了索引"));
        Models.DecisionDown = true;

        var result = await Service.Tools.WriteRecentAsync(Add("先查了索引，结论是分词器"));

        Assert.False(result.IsError, result.Text);
        Assert.True(result.Written, result.Text);
        Assert.StartsWith("Added activity [", result.Text);
        Assert.Contains("the decision model is unavailable, so whether this activity is about the same thing", result.Text);
        Assert.Contains("was not checked", result.Text);
        Assert.Equal(2, EntryCount());
    }

    [Fact]
    public async Task Configured_same_topic_threshold_replaces_default()
    {
        InitReady("decision:\n  sameTopic: { certain: 0.5, unlikely: 0.1 }\n", withModels: true);
        await Service.Tools.WriteRecentAsync(Add("先查了索引"));
        Match("先查了索引", 0.6);

        var result = await Service.Tools.WriteRecentAsync(Add("索引之外的另一件事"));

        Assert.False(result.IsError, result.Text);
        Assert.StartsWith("Not added:", result.Text);
        Assert.Equal(1, EntryCount());
    }
}
