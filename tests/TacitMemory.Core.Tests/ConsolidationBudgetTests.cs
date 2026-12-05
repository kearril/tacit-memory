namespace TacitMemory.Core.Tests;

public sealed class ConsolidationBudgetTests : CoreTestBase
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(30);

    // Distinct from model retry pauses (0.5, 1, 2, 4s) because FixedTime matches waiters by duration.
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(3);
    private const string Removal = "Persona candidates to remove";
    private const string PersonaWithPreference = "## Red lines\n\n## Working rules\n\n## Preferences\n- 沟通：先要结论\n  <!-- 2026-10-20 quote「先要结论」 -->\n\n## Profile\n";

    private void Configure(string extra = "")
    {
        Home.ModelClock = new FixedTime(Home.Clock.GetUtcNow());
        InitReady(extra, withModels: true);
    }

    private void WriteCandidates(params string[] titles)
    {
        WriteMemoryFile("persona.md", PersonaWithPreference);
        var blocks = string.Concat(titles.Select(t => $"### {t}\nBelongs to: Preferences\n- 2026-10-30 quote「{t}」\n- 2026-10-31 quote「{t}」\n\n"));
        WriteMemoryFile("candidates.md", "## Candidates\n\n" + blocks + "## Rejection list\n");
    }

    private void PickPreference() =>
        Models.Choose = (_, options) => PickOption(options, text => text.Contains("先要结论", StringComparison.Ordinal), 0.95);

    private async Task<Task<string>> StartConsolidationAsync()
    {
        var report = Service.Tools.ConsolidationReportAsync().WaitAsync(Guard);
        await Home.Clock.NextTimerAsync(Budget).WaitAsync(Guard);
        return report;
    }

    [Fact]
    public async Task Moving_consolidation_clock_does_not_timeout_model_and_caches_in_flight_judgments()
    {
        Configure($"consolidation:\n  budgetSeconds: {Budget.TotalSeconds}\n");
        WriteCandidates("回答尽量简短", "回复别太长");
        PickPreference();
        Models.HoldDecisions();
        var report = await StartConsolidationAsync();
        await Models.DecisionRequestsReached(2).WaitAsync(Guard);

        // Well past both the model client's timeout and the consolidation budget; ModelClock stays untouched.
        Home.Clock.Elapse(TimeSpan.FromMinutes(1));
        var timedOut = await report;
        Assert.Contains("not checked yet", ReportSection(timedOut, Removal));
        Assert.Contains("consolidation", ReportSection(timedOut, Removal));

        Models.ReleaseDecisions();
        await Service.SettledAsync().WaitAsync(Guard);
        var complete = await Service.Tools.ConsolidationReportAsync().WaitAsync(Guard);

        Assert.Equal(2, Models.DecisionCalls);
        Assert.DoesNotContain("not checked yet", ReportSection(complete, Removal));
        Assert.Contains("回答尽量简短", ReportSection(complete, Removal));
        Assert.Contains("回复别太长", ReportSection(complete, Removal));
    }

    [Fact]
    public async Task Concurrent_in_flight_judgments_finish_and_unissued_ones_are_never_sent()
    {
        Configure($"consolidation:\n  budgetSeconds: {Budget.TotalSeconds}\n  maxConcurrency: 1\n");
        WriteCandidates("回答尽量简短", "回复别太长", "别绕弯子");
        PickPreference();
        Models.HoldDecisions();
        var report = await StartConsolidationAsync();
        await Models.DecisionRequestsReached(1).WaitAsync(Guard);

        Home.Clock.Elapse(Budget);
        var text = await report;
        Models.ReleaseDecisions();
        await Service.SettledAsync().WaitAsync(Guard);

        Assert.Equal(1, Models.DecisionCalls);
        Assert.Contains("not checked yet", ReportSection(text, Removal));
    }

    [Fact]
    public async Task Concurrency_does_not_exceed_configured_max_concurrency()
    {
        Configure("consolidation:\n  maxConcurrency: 2\n");
        WriteCandidates("回答尽量简短", "回复别太长", "别绕弯子", "少用表情", "别客套");
        PickPreference();
        Models.HoldDecisions();
        var report = Service.Tools.ConsolidationReportAsync().WaitAsync(Guard);

        await Models.DecisionRequestsReached(2).WaitAsync(Guard);
        Models.ReleaseDecisions();
        await report;

        Assert.Equal(5, Models.DecisionCalls);
        Assert.InRange(Models.PeakDecisionConcurrency, 1, 2);
    }

    [Fact]
    public async Task Cooldown_skips_queued_judgments_and_resumes_after_cooldown_expires()
    {
        Configure("consolidation:\n  maxConcurrency: 1\n");
        WriteCandidates("回答尽量简短", "回复别太长", "别绕弯子");
        PickPreference();
        Models.ScriptDecision(ModelReply.Status(ModelDouble.DownStatus));

        var cooling = await Service.Tools.ConsolidationReportAsync().WaitAsync(Guard);
        Assert.Equal(1, Models.DecisionCalls);
        Assert.Contains("Not checked", ReportSection(cooling, Removal));
        Assert.Contains("Complete: no; a model was unavailable, so some judgments were not made.", cooling);

        Home.ModelClock!.Elapse(TimeSpan.FromSeconds(30));
        var resumed = await Service.Tools.ConsolidationReportAsync().WaitAsync(Guard);
        Assert.True(Models.DecisionCalls > 1);
        Assert.DoesNotContain("Not checked", ReportSection(resumed, Removal));
    }

    [Fact]
    public async Task Later_category_is_not_starved_when_earlier_category_exhausts_budget()
    {
        Configure($"consolidation:\n  budgetSeconds: {Budget.TotalSeconds}\n");
        WriteCandidates("回答尽量简短");
        Assert.False((await CreatePageAsync("tacit-memory/alpha", "数据库升级", "内容一")).IsError);
        Assert.False((await CreatePageAsync("tacit-memory/beta", "数据库迁移", "内容二")).IsError);
        PickPreference();
        await (await StartConsolidationAsync());

        File.WriteAllText(PagePath("tacit-memory/alpha"), File.ReadAllText(PagePath("tacit-memory/alpha")).Replace("内容一", "内容三", StringComparison.Ordinal));
        File.WriteAllText(PagePath("tacit-memory/beta"), File.ReadAllText(PagePath("tacit-memory/beta")).Replace("内容二", "内容四", StringComparison.Ordinal));
        var asked = Models.DecisionCalls + 2;
        var embedded = Models.EmbeddingCalls + 3;
        Models.HoldDecisions();
        var report = await StartConsolidationAsync();
        await Models.DecisionRequestsReached(asked).WaitAsync(Guard);
        await Models.EmbeddingRequestsReached(embedded).WaitAsync(Guard);
        Home.Clock.Elapse(Budget);
        var text = await report;

        Assert.Contains("2 changed page(s) not checked yet", ReportSection(text, "Suspected duplicate pages"));
        Assert.Contains("they ran out before all of them finished", text);
        Assert.Contains("Complete: no; the budget ran out before every judgment finished.", text);

        Models.ReleaseDecisions();
        await Service.SettledAsync().WaitAsync(Guard);
        var complete = await Service.Tools.ConsolidationReportAsync().WaitAsync(Guard);

        Assert.Contains("回答尽量简短", ReportSection(complete, Removal));
        Assert.DoesNotContain("not checked yet", ReportSection(complete, Removal));
        Assert.Contains("Complete: yes.", complete);
    }
}
