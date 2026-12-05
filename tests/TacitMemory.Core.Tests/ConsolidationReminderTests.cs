using System.Diagnostics;
using System.Globalization;
using TacitMemory.Core.Show;

namespace TacitMemory.Core.Tests;

public sealed class ConsolidationReminderTests : CoreTestBase
{
    private const string Heading = "## Consolidation reminder";
    private const string TwoDayCandidate = "## Candidates\n\n### 回答尽量简短\nBelongs to: Preferences\n- 2026-10-30 quote「别写那么长」\n- 2026-10-31 quote「直接说结论」\n\n## Rejection list\n";

    public ConsolidationReminderTests() => Home.UseManualSources();

    private DateOnly InitDay => DateOnly.ParseExact(Git("log", "-1", "--format=%as").Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private void Ready(string extraConfig = "")
    {
        InitReady(extraConfig, withModels: true);
        WriteMemoryFile("workstreams.md", "## Workstream\n### alpha\nBackground: 有背景的主线。\n");
    }

    private void ClockOn(DateOnly day) =>
        Home.Clock.Advance(new DateTimeOffset(day.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero) - Home.Clock.GetUtcNow());

    private void CommitOn(DateOnly day, string message)
    {
        var date = $"{day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}T10:00:00+00:00";
        var start = new ProcessStartInfo("git") { WorkingDirectory = Memory, UseShellExecute = false };
        foreach (var arg in new[] { "-c", "user.name=tacit", "-c", "user.email=tacit@localhost", "commit", "--allow-empty", "-m", message })
            start.ArgumentList.Add(arg);
        start.Environment["GIT_AUTHOR_DATE"] = date;
        start.Environment["GIT_COMMITTER_DATE"] = date;
        using var process = Process.Start(start)!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    private static string CandidateBlock(string title, DateOnly day) =>
        $"\n### {title}\nBelongs to: Preferences\n- {day:yyyy-MM-dd} quote「{title}」\n";

    [Theory]
    [InlineData("", 2, 3)]
    [InlineData("consolidation:\n  remindAfterDays: 5\n", 4, 5)]
    public async Task Reminder_and_due_flag_appear_after_configured_days(string config, int beforeDays, int dueDays)
    {
        Ready(config);
        Assert.DoesNotContain(Heading, await Service.Tools.ServerInstructionsAsync());
        Assert.False((await Service.Reports.ConsolidationDueAsync()).Due);

        ClockOn(InitDay.AddDays(beforeDays));
        Assert.DoesNotContain(Heading, await Service.Tools.ServerInstructionsAsync());

        ClockOn(InitDay.AddDays(dueDays));
        Assert.True((await Service.Reports.ConsolidationDueAsync()).Due);
        var instructions = await Service.Tools.ServerInstructionsAsync();
        Assert.Contains($"{Heading}\nNo consolidation has been run yet; the repository was set up {dueDays} days ago, on {InitDay:yyyy-MM-dd}.", instructions);
        if (dueDays == 3)
        {
            foreach (var absent in new[] { "- Weeks to summarize:", "- Persona candidates:", "- Format and rule problems:", "- Workstream:" })
                Assert.DoesNotContain(absent, instructions);
            Assert.EndsWith("suggest it when the moment fits, and do not start one unasked.", instructions);
        }
    }

    [Fact]
    public async Task Unreadable_git_refuses_consolidation_due_and_omits_reminder_from_instructions()
    {
        Ready();
        _ = Service;
        var initDay = InitDay;
        Directory.Move(Path.Combine(Memory, ".git"), Path.Combine(Memory, ".git-away"));
        ClockOn(initDay.AddDays(7));

        var error = await Assert.ThrowsAsync<TacitException>(() => Service.Reports.ConsolidationDueAsync());
        Assert.Equal(TacitError.GitFailed, error.Error);

        var instructions = await Service.Tools.ServerInstructionsAsync();
        Assert.DoesNotContain(Heading, instructions);
        Assert.Contains("Memory is written in Chinese.", instructions);
    }

    [Theory]
    [InlineData("", 1, false)]
    [InlineData("consolidation:\n  remindCandidates: 3\n", 3, true)]
    [InlineData("consolidation:\n  remindCandidates: 1\n", 1, true)]
    public async Task Candidate_count_threshold_controls_reminder(string config, int count, bool expectedDue)
    {
        Ready(config);
        var extra = count == 3 ? CandidateBlock("先给结论", new(2026, 10, 31)) + CandidateBlock("少用比喻", new(2026, 10, 31)) : "";
        WriteMemoryFile("candidates.md", TwoDayCandidate.Replace("\n## Rejection list", extra + "\n## Rejection list"));

        var instructions = await Service.Tools.ServerInstructionsAsync();

        if (!expectedDue)
        {
            Assert.DoesNotContain(Heading, instructions);
            return;
        }
        Assert.Contains(Heading, instructions);
        Assert.Contains($"- Persona candidates: {count}.", instructions);
        if (count == 1)
            Assert.Contains("No consolidation has been run yet", instructions);
    }

    [Fact]
    public async Task Left_in_place_candidates_retrigger_only_on_new_occurrences()
    {
        Ready();
        var seen = CandidateBlock("先给结论", InitDay) + CandidateBlock("少用比喻", InitDay);
        WriteMemoryFile("candidates.md", "## Candidates\n" + seen + "\n## Rejection list\n");
        CommitOn(InitDay, "consolidate: pass");
        ClockOn(InitDay.AddDays(1));
        Assert.DoesNotContain(Heading, await Service.Tools.ServerInstructionsAsync());

        WriteMemoryFile("candidates.md", "## Candidates\n" + seen + $"- {InitDay.AddDays(1):yyyy-MM-dd} quote「再说一次」\n"
            + CandidateBlock("先列清单", InitDay.AddDays(1)) + "\n## Rejection list\n");
        Home.Sources!.MemoryChanged("candidates.md");
        await Service.SettledAsync();

        Assert.Contains("- Persona candidates: 3, 2 with new occurrences since the last consolidation.", await Service.Tools.ServerInstructionsAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Unsummarized_week_or_empty_workstream_triggers_reminder(bool weekTrigger)
    {
        Ready();
        CommitOn(InitDay, "consolidate: pass");
        if (weekTrigger)
        {
            var lastWeek = TestHome.Today.AddDays(-14);
            WriteMemoryFile($"recent/{lastWeek:yyyy-MM}.md", $"## {lastWeek:yyyy-MM-dd}\n- 做了一件事\n");
        }
        else
        {
            WriteMemoryFile("workstreams.md", "## Workstream\n");
        }

        var instructions = await Service.Tools.ServerInstructionsAsync();

        Assert.Contains(Heading, instructions);
        Assert.Contains(weekTrigger ? "- Weeks to summarize: 1." : "- Workstream: empty.", instructions);
    }

    [Fact]
    public async Task Candidate_written_while_running_triggers_reminder_and_commit_clears_it()
    {
        Ready("consolidation:\n  remindCandidates: 1\n");
        Assert.DoesNotContain(Heading, await Service.Tools.ServerInstructionsAsync());

        WriteMemoryFile("candidates.md", TwoDayCandidate);
        Home.Sources!.MemoryChanged("candidates.md");
        await Service.SettledAsync();
        Assert.Contains("- Persona candidates: 1.", await Service.Tools.ServerInstructionsAsync());

        CommitOn(InitDay, "consolidate: no changes");
        Home.Sources!.MemoryChanged(".git/logs/HEAD");
        await Service.SettledAsync();
        Assert.DoesNotContain(Heading, await Service.Tools.ServerInstructionsAsync());
    }

    [Fact]
    public async Task Format_problems_alone_do_not_trigger_reminder_and_building_reminder_calls_no_model()
    {
        Ready("consolidation:\n  remindCandidates: 1\n");
        WriteMemoryFile("persona.md", "## Red lines\n- 不要删库\n\n## Preferences\n随手写的一行\n- 沟通：先要结论\n");
        Assert.DoesNotContain(Heading, await Service.Tools.ServerInstructionsAsync());
        Assert.DoesNotContain("None.", ReportSection(await Service.Tools.ConsolidationReportAsync(), "Format and rule violations"));

        WriteMemoryFile("candidates.md", TwoDayCandidate);
        Home.Sources!.MemoryChanged("candidates.md");
        await Service.SettledAsync();
        var embeddings = Models.EmbeddingCalls;
        var decisions = Models.DecisionCalls;

        Assert.Contains(Heading, await Service.Tools.ServerInstructionsAsync());
        ClockOn(InitDay.AddDays(1));
        Assert.Contains(Heading, await Service.Tools.ServerInstructionsAsync());

        Assert.Equal(embeddings, Models.EmbeddingCalls);
        Assert.Equal(decisions, Models.DecisionCalls);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(7, true)]
    public async Task Show_instructions_include_reminder_only_when_due(int daysElapsed, bool expectedIncluded)
    {
        Ready();
        if (daysElapsed > 0)
            ClockOn(InitDay.AddDays(daysElapsed));

        var result = await Home.Tacit().ShowAsync(ShowTarget.Instructions);

        if (expectedIncluded)
        {
            Assert.Contains(Heading, result.Report);
            Assert.Contains(result.Parts, part => part.Key == "consolidation");
        }
        else
        {
            Assert.DoesNotContain(Heading, result.Report);
            Assert.DoesNotContain(result.Parts, part => part.Key == "consolidation");
        }
    }
}
