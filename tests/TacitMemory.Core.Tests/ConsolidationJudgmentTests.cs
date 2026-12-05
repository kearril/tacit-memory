using static TacitMemory.Core.Tests.ShortCodes;

namespace TacitMemory.Core.Tests;

public sealed class ConsolidationJudgmentTests : CoreTestBase
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(2);

    private const string DuplicateSection = "Suspected duplicate pages";
    private const string RemovalSection = "Persona candidates to remove";
    private const string ConflictSection = "Conflicting persona entries";

    private const string Db = "数据库升级后扩展丢失";
    private const string Pg = "升级后搜不到中文";
    private const string Deploy = "部署超时";
    private const string OtherPage = "部署回滚方案";

    private const string PersonaWithPreference =
        "## Red lines\n\n## Working rules\n\n## Preferences\n- 沟通：先要结论\n  <!-- 2026-10-20 quote「先要结论」 -->\n\n## Profile\n";

    private const string EmptyPersona = "## Red lines\n\n## Working rules\n\n## Preferences\n\n## Profile\n";
    private const string CandidateTitle = "回答尽量简短";

    private const string ConflictBaseline =
        "## Red lines\n\n## Working rules\n\n## Preferences\n- 沟通：先要结论\n- 回复别太长\n\n## Profile\n";

    private const string ConflictOld = "沟通：先要结论";
    private const string ConflictOther = "回复别太长";
    private const string ConflictChanged = "沟通：先说结论，再讲依据";
    private const string ConflictTerse = "少用表情";

    private readonly List<(string Page, string Neighbour, double Probability)> _pageAnswers = [];
    private int _callsAtCheckpoint;

    public ConsolidationJudgmentTests() => Models.Choose = AnswerPage;

    private int AskedSinceCheckpoint => Models.DecisionCalls - _callsAtCheckpoint;

    private IReadOnlyDictionary<string, double> AnswerPage(string state, IReadOnlyDictionary<string, string> options)
    {
        var none = options.Keys.Last();
        var answer = _pageAnswers.FirstOrDefault(a => state.Contains($"Title: {a.Page}\n", StringComparison.Ordinal));
        return options.Keys.ToDictionary(key => key, key =>
            answer.Page is null ? (key == none ? 1.0 : 0.0)
            : key == none ? 1 - answer.Probability
            : options[key].Contains(answer.Neighbour, StringComparison.Ordinal) ? answer.Probability : 0.0);
    }

    private void PickMatch(string contains, double probability, double? noneProbability = null) =>
        Models.Choose = (_, options) => options.ToDictionary(
            option => option.Key,
            option => option.Value.Contains(contains, StringComparison.Ordinal) ? probability
                : option.Key == options.Keys.Last() ? noneProbability ?? (1 - probability) : 0.0);

    private void EditPage(string page, string from, string to) =>
        File.WriteAllText(PagePath(page), File.ReadAllText(PagePath(page)).Replace(from, to, StringComparison.Ordinal));

    private void CheckpointCommit(string message)
    {
        CommitAll(message);
        _callsAtCheckpoint = Models.DecisionCalls;
    }

    private Task<string> ConsolidationAsync() => Service.Tools.ConsolidationReportAsync().WaitAsync(Guard);

    private static string[] FindingsOf(string report, string section) =>
        ReportSection(report, section).Split('\n').Where(line => line.StartsWith("- ", StringComparison.Ordinal)).ToArray();

    private static int CountOf(string text, string needle)
    {
        var count = 0;
        for (var at = text.IndexOf(needle, StringComparison.Ordinal); at >= 0; at = text.IndexOf(needle, at + needle.Length, StringComparison.Ordinal))
            count++;
        return count;
    }

    private async Task CreateDbPgAndDeployAsync()
    {
        InitReady(withModels: true);
        await CreatePageAsync("tacit-memory/db-upgrade", Db);
        await CreatePageAsync("tacit-memory/pg-search", Pg, body: "PGroonga 没装。");
        await CreatePageAsync("tacit-memory/deploy", Deploy, body: "部署后检查健康状况。");
    }

    private void SetupCandidate(string persona = PersonaWithPreference, string? candidates = null)
    {
        WriteMemoryFile("persona.md", persona);
        WriteMemoryFile("candidates.md", candidates ?? CandidatesDoc(CandidateBlock(CandidateTitle, "2026-10-30", "2026-10-31")));
    }

    private static string CandidatesDoc(params string[] blocks) => "## Candidates\n\n" + string.Concat(blocks) + "## Rejection list\n";

    private static string CandidateBlock(string title, params string[] days) =>
        $"### {title}\nBelongs to: Preferences\n" + string.Concat(days.Select(day => $"- {day} quote「{day}的话」\n")) + "\n";

    private void WriteConflictBaseline(string persona = ConflictBaseline)
    {
        WriteMemoryFile("persona.md", persona);
        CommitAll("consolidate: baseline");
    }

    private void AddConflictEntries(params string[] added) =>
        WriteMemoryFile("persona.md", ConflictBaseline.Replace("- 回复别太长\n", "- 回复别太长\n" + string.Concat(added.Select(t => $"- {t}\n"))));

    [Fact]
    public async Task Duplicate_pages_judge_only_changed_pages_and_skip_until_changed_again()
    {
        await CreateDbPgAndDeployAsync();
        CheckpointCommit("consolidate: first pass");
        _pageAnswers.Add((Deploy, Db, 0.95));

        EditPage("tacit-memory/deploy", "部署后检查健康状况。", "部署后先看日志再重启。");
        var report = await ConsolidationAsync();

        Assert.Equal(1, AskedSinceCheckpoint);
        var findings = FindingsOf(report, DuplicateSection);
        Assert.Single(findings);
        Assert.Contains("tacit-memory/deploy", findings[0]);
        Assert.Contains("tacit-memory/db-upgrade", findings[0]);

        CheckpointCommit("consolidate: second pass");
        var unchanged = await ConsolidationAsync();

        Assert.Empty(FindingsOf(unchanged, DuplicateSection));
        Assert.Contains("None.", ReportSection(unchanged, DuplicateSection));
        Assert.Equal(0, AskedSinceCheckpoint);

        EditPage("tacit-memory/deploy", "部署后先看日志再重启。", "部署后先看日志，再看指标。");
        var changedAgain = FindingsOf(await ConsolidationAsync(), DuplicateSection);
        Assert.Single(changedAgain);
        Assert.Contains("tacit-memory/deploy", changedAgain[0]);
    }

    [Fact]
    public async Task Duplicate_pair_of_two_changed_pages_is_listed_once()
    {
        await CreateDbPgAndDeployAsync();
        _pageAnswers.Add((Db, Pg, 0.95));
        _pageAnswers.Add((Pg, Db, 0.95));
        EditPage("tacit-memory/db-upgrade", "升级后中文搜索没有结果。", "升级后中文搜索没有结果，扩展丢失。");
        EditPage("tacit-memory/pg-search", "PGroonga 没装。", "PGroonga 没有随升级重装。");

        var findings = FindingsOf(await ConsolidationAsync(), DuplicateSection);

        Assert.Single(findings);
        Assert.Contains("tacit-memory/db-upgrade", findings[0]);
        Assert.Contains("tacit-memory/pg-search", findings[0]);
    }

    [Fact]
    public async Task Duplicate_pages_report_certain_and_uncertain_tiers_and_omit_rejections()
    {
        InitReady(withModels: true);
        await CreatePageAsync("tacit-memory/db-upgrade", Db);
        await CreatePageAsync("tacit-memory/pg-search", Pg);
        await CreatePageAsync("tacit-memory/deploy", Deploy, body: "部署后检查健康状况。");
        await CreatePageAsync("tacit-memory/rollback", OtherPage);
        CheckpointCommit("consolidate: first pass");
        _pageAnswers.Add((Db, Pg, 0.95));
        _pageAnswers.Add((Deploy, OtherPage, 0.6));
        _pageAnswers.Add((OtherPage, Db, 0.1));
        EditPage("tacit-memory/db-upgrade", "升级后中文搜索没有结果。", "升级后中文搜索没有结果，扩展丢失。");
        EditPage("tacit-memory/deploy", "部署后检查健康状况。", "部署后先看日志再重启。");
        EditPage("tacit-memory/rollback", "升级后中文搜索没有结果。", "回滚前先备份。");

        var findings = FindingsOf(await ConsolidationAsync(), DuplicateSection);

        Assert.Equal(3, AskedSinceCheckpoint);
        Assert.Equal(2, findings.Length);
        var sure = Assert.Single(findings, l => l.Contains("tacit-memory/db-upgrade", StringComparison.Ordinal));
        Assert.Contains("tacit-memory/pg-search", sure);
        Assert.DoesNotContain("uncertain", sure);
        var unsure = Assert.Single(findings, l => l.Contains("tacit-memory/deploy", StringComparison.Ordinal));
        Assert.Contains("tacit-memory/rollback", unsure);
        Assert.Contains("uncertain", unsure);
        Assert.DoesNotContain("tacit-memory/rollback", string.Join('\n', findings.Where(l => l != unsure)));
    }

    [Fact]
    public async Task Duplicate_pages_do_not_query_other_workstreams_or_deleted_pages()
    {
        InitReady(withModels: true);
        await CreatePageAsync("other-app/db-upgrade", Db);
        await CreatePageAsync("tacit-memory/pg-search", Pg);
        CheckpointCommit("consolidate: first pass");
        _pageAnswers.Add((Pg, Db, 0.95));
        EditPage("tacit-memory/pg-search", "升级后中文搜索没有结果。", "升级后中文搜索没有结果，扩展丢失。");

        var crossWorkstream = await ConsolidationAsync();
        Assert.Equal(0, AskedSinceCheckpoint);
        Assert.Contains("None.", ReportSection(crossWorkstream, DuplicateSection));

        await CreatePageAsync("tacit-memory/db-upgrade", Db);
        await CreatePageAsync("tacit-memory/deploy", Deploy, body: "部署后检查健康状况。");
        CheckpointCommit("consolidate: second pass");
        _pageAnswers.Clear();
        _pageAnswers.Add((Deploy, Db, 0.95));
        File.Delete(PagePath("tacit-memory/db-upgrade"));
        File.Delete(PagePath("tacit-memory/pg-search"));
        EditPage("tacit-memory/deploy", "部署后检查健康状况。", "部署后先看日志再重启。");

        var deleted = await ConsolidationAsync();
        Assert.Equal(0, AskedSinceCheckpoint);
        Assert.Empty(FindingsOf(deleted, DuplicateSection));
    }

    [Fact]
    public async Task Without_baseline_commit_every_page_counts_as_changed()
    {
        InitReady(withModels: true);
        Git("commit", "--amend", "--allow-empty", "-m", "setup memory");
        await CreatePageAsync("tacit-memory/db-upgrade", Db);
        await CreatePageAsync("tacit-memory/pg-search", Pg);
        _pageAnswers.Add((Db, Pg, 0.95));

        var findings = FindingsOf(await ConsolidationAsync(), DuplicateSection);

        Assert.Single(findings);
        Assert.Contains("tacit-memory/db-upgrade", findings[0]);
        Assert.Contains("tacit-memory/pg-search", findings[0]);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Duplicate_pages_and_candidates_report_not_checked_when_model_is_down(bool decisionDown, bool embeddingDown)
    {
        await CreateDbPgAndDeployAsync();
        SetupCandidate();
        CheckpointCommit("consolidate: first pass");
        EditPage("tacit-memory/deploy", "部署后检查健康状况。", "部署后先看日志再重启。");
        Models.DecisionDown = decisionDown;
        Models.EmbeddingDown = embeddingDown;

        var report = await ConsolidationAsync();

        if (embeddingDown)
            Assert.Equal(0, AskedSinceCheckpoint);
        Assert.Contains("Not checked", ReportSection(report, DuplicateSection));
        Assert.Empty(FindingsOf(report, DuplicateSection));
        Assert.Contains("Not checked", ReportSection(report, RemovalSection));
    }

    [Fact]
    public async Task Duplicate_pages_report_not_checked_yet_when_budget_expires()
    {
        Home.ModelClock = new FixedTime(Home.Clock.GetUtcNow());
        InitReady($"consolidation:\n  budgetSeconds: {Budget.TotalSeconds}\n", withModels: true);
        await CreatePageAsync("tacit-memory/db-upgrade", Db);
        await CreatePageAsync("tacit-memory/pg-search", Pg);
        CheckpointCommit("consolidate: first pass");
        EditPage("tacit-memory/db-upgrade", "升级后中文搜索没有结果。", "升级后中文搜索没有结果，扩展丢失。");
        Models.HoldDecisions();

        var report = ConsolidationAsync();
        await Home.Clock.NextTimerAsync(Budget).WaitAsync(Guard);
        await Models.DecisionRequestsReached(_callsAtCheckpoint + 1).WaitAsync(Guard);
        Home.Clock.Elapse(Budget);
        var text = await report;

        Assert.Contains("not checked yet", ReportSection(text, DuplicateSection));
        Assert.Empty(FindingsOf(text, DuplicateSection));
    }

    [Fact]
    public async Task Candidate_matching_persona_or_rejected_entry_is_listed_for_removal()
    {
        InitReady(withModels: true);
        SetupCandidate();
        PickMatch("先要结论", 0.95);

        var personaSection = ReportSection(await ConsolidationAsync(), RemovalSection);
        Assert.Contains(CandidateTitle, personaSection);
        Assert.Contains($"[{ShortOf("沟通：先要结论")}]", personaSection);

        SetupCandidate(EmptyPersona, "## Candidates\n\n" + CandidateBlock(CandidateTitle, "2026-10-31")
            + "## Rejection list\n\n" + CandidateBlock(CandidateTitle, "2026-10-20").Replace("quote", "rejected quote", StringComparison.Ordinal));
        PickMatch(CandidateTitle, 0.95);

        var rejectedSection = ReportSection(await ConsolidationAsync(), RemovalSection);
        Assert.Contains(CandidateTitle, rejectedSection);
        Assert.Contains("rejected", rejectedSection);
    }

    [Theory]
    [InlineData(0.5, 0.1)]
    [InlineData(0.2, 0.8)]
    public async Task Unsure_or_rejected_candidate_match_is_not_listed_for_removal(double matchProbability, double noneProbability)
    {
        InitReady(withModels: true);
        SetupCandidate();
        PickMatch("先要结论", matchProbability, noneProbability);

        Assert.DoesNotContain(CandidateTitle, ReportSection(await ConsolidationAsync(), RemovalSection));
    }

    [Fact]
    public async Task Candidate_cleanup_offers_only_persona_and_rejected_entries_and_skips_when_none_exist()
    {
        InitReady(withModels: true);
        SetupCandidate(EmptyPersona);

        var emptyReport = await ConsolidationAsync();
        Assert.Equal(0, Models.DecisionCalls);
        Assert.Contains("None.", ReportSection(emptyReport, RemovalSection));

        SetupCandidate(PersonaWithPreference, "## Candidates\n\n" + CandidateBlock(CandidateTitle, "2026-10-30", "2026-10-31")
            + CandidateBlock("另一个候选", "2026-10-30")
            + "## Rejection list\n\n" + CandidateBlock("被拒的偏好", "2026-10-20").Replace("quote", "rejected quote", StringComparison.Ordinal));
        await ConsolidationAsync();

        var offered = Models.LastDecision!.Value.Body["questions"]!.AsObject().Single().Value!["criteria"]!.AsObject()
            .Where(o => o.Key != "none").Select(o => o.Value!.GetValue<string>()).ToList();
        Assert.NotEmpty(offered);
        Assert.All(offered, text => Assert.True(
            text.StartsWith("[persona |", StringComparison.Ordinal) || text.StartsWith("[rejected |", StringComparison.Ordinal), text));
    }

    [Fact]
    public async Task Candidate_cache_reuses_unchanged_reasks_on_persona_change_reclassifies_on_threshold_and_clears_on_reindex()
    {
        InitReady(withModels: true);
        SetupCandidate();
        PickMatch("沟通：", 0.95);

        var first = await ConsolidationAsync();
        var second = await ConsolidationAsync();
        Assert.Equal(1, Models.DecisionCalls);
        Assert.Contains(CandidateTitle, ReportSection(first, RemovalSection));
        Assert.Contains(CandidateTitle, ReportSection(second, RemovalSection));

        CloseService();
        InitReady("decision:\n  samePreference: { certain: 0.99, unlikely: 0.1 }\n", withModels: true);
        var reclassified = await ConsolidationAsync();
        Assert.Equal(1, Models.DecisionCalls);
        Assert.DoesNotContain(CandidateTitle, ReportSection(reclassified, RemovalSection));

        CloseService();
        InitReady(withModels: true);
        WriteMemoryFile("persona.md", PersonaWithPreference.Replace("先要结论", "先给结论", StringComparison.Ordinal));
        await ConsolidationAsync();
        Assert.Equal(2, Models.DecisionCalls);

        CloseService();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
            File.Delete(Path.Combine(Memory, ".cache", "index.db" + suffix));
        var afterReindex = await ConsolidationAsync();
        Assert.Equal(3, Models.DecisionCalls);
        Assert.Contains(CandidateTitle, ReportSection(afterReindex, RemovalSection));
    }

    [Fact]
    public async Task Hand_edited_entry_while_running_is_judged_without_change_notice()
    {
        Home.UseManualSources();
        InitReady(withModels: true);
        WriteConflictBaseline();
        _ = Service;
        AddConflictEntries(ConflictChanged, ConflictTerse);
        PickMatch(ConflictTerse, 0.95);

        var section = ReportSection(await ConsolidationAsync(), ConflictSection);

        Assert.Contains($"[{ShortOf(ConflictChanged)}]", section);
        Assert.Contains($"[{ShortOf(ConflictTerse)}]", section);
    }

    [Fact]
    public async Task Only_changed_entry_is_judged_and_conflict_lists_sections_texts_codes_and_tier()
    {
        InitReady(withModels: true);
        WriteConflictBaseline();
        WriteMemoryFile("persona.md", ConflictBaseline.Replace("## Red lines\n\n", $"## Red lines\n- {ConflictChanged}\n\n"));
        PickMatch(ConflictOld, 0.95);

        var section = ReportSection(await ConsolidationAsync(), ConflictSection);

        Assert.Equal(1, Models.DecisionCalls);
        Assert.Contains($"Certain: [{ShortOf(ConflictChanged)}] \"{ConflictChanged}\" in section Red lines", section);
        Assert.Contains($"[{ShortOf(ConflictOld)}] \"{ConflictOld}\" in section Preferences", section);
        Assert.DoesNotContain($"[{ShortOf(ConflictOther)}]", section);
    }

    [Fact]
    public async Task Conflict_pair_judged_from_both_sides_is_listed_once()
    {
        InitReady(withModels: true);
        WriteConflictBaseline("## Red lines\n\n## Working rules\n\n## Preferences\n- 回复别太长\n\n## Profile\n");
        WriteMemoryFile("persona.md", $"## Red lines\n\n## Working rules\n\n## Preferences\n- 回复别太长\n- {ConflictOld}\n- {ConflictChanged}\n\n## Profile\n");
        Models.Choose = (_, options) => options.ToDictionary(
            option => option.Key,
            option => option.Value.Contains(ConflictOld, StringComparison.Ordinal) || option.Value.Contains(ConflictChanged, StringComparison.Ordinal) ? 0.95
                : option.Key == options.Keys.Last() ? 0.05 : 0.0);

        var section = ReportSection(await ConsolidationAsync(), ConflictSection);

        Assert.Equal(1, CountOf(section, "- Certain:"));
        Assert.Equal(2, Models.DecisionCalls);
    }

    [Fact]
    public async Task Conflict_lists_certain_and_unsure_tiers_and_omits_rejections()
    {
        InitReady(withModels: true);
        WriteConflictBaseline();
        AddConflictEntries(ConflictChanged, ConflictTerse);
        Models.Choose = (state, options) => options.ToDictionary(
            option => option.Key,
            option => state.Contains(ConflictChanged, StringComparison.Ordinal)
                ? (option.Value.Contains(ConflictOld, StringComparison.Ordinal) ? 0.95 : 0.0)
                : state.Contains(ConflictTerse, StringComparison.Ordinal)
                    ? (option.Value.Contains(ConflictOther, StringComparison.Ordinal) ? 0.5 : option.Key == options.Keys.Last() ? 0.1 : 0.0)
                    : (option.Key == options.Keys.Last() ? 1.0 : 0.0));

        var section = ReportSection(await ConsolidationAsync(), ConflictSection);
        Assert.Contains($"- Certain: [{ShortOf(ConflictChanged)}]", section);
        Assert.Contains($"- Unsure: [{ShortOf(ConflictTerse)}]", section);
        Assert.Contains($"[{ShortOf(ConflictOther)}]", section);

        WriteConflictBaseline();
        AddConflictEntries(ConflictChanged);
        PickMatch(ConflictOld, 0.05);
        var callsBefore = Models.DecisionCalls;

        var rejected = ReportSection(await ConsolidationAsync(), ConflictSection);
        Assert.Equal(callsBefore + 1, Models.DecisionCalls);
        Assert.DoesNotContain("- Certain:", rejected);
        Assert.DoesNotContain("- Unsure:", rejected);
    }

    [Fact]
    public async Task Conflict_skips_when_alone_and_reports_not_checked_when_decision_down()
    {
        InitReady(withModels: true);
        WriteConflictBaseline(EmptyPersona);
        WriteMemoryFile("persona.md", $"## Red lines\n\n## Working rules\n\n## Preferences\n- {ConflictChanged}\n\n## Profile\n");

        var alone = ReportSection(await ConsolidationAsync(), ConflictSection);
        Assert.Equal(0, Models.DecisionCalls);
        Assert.Contains("None.", alone);

        WriteConflictBaseline();
        AddConflictEntries(ConflictChanged);
        Models.DecisionDown = true;

        var report = await ConsolidationAsync();
        var section = ReportSection(report, ConflictSection);
        Assert.Contains("Not checked", section);
        Assert.DoesNotContain("- Certain:", section);
        Assert.Contains(RemovalSection, report);
    }
}
