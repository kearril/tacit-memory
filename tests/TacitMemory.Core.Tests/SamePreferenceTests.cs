using static TacitMemory.Core.Tests.ShortCodes;

namespace TacitMemory.Core.Tests;

public sealed class SamePreferenceTests : CoreTestBase
{
    private const string WorkingRuleCandidate =
        "## Candidates\n\n### 每次提交前都运行全量测试\nBelongs to: Working rules\n- 2026-10-27 quote「跑一下全部测试」\n\n## Rejection list\n";

    private const string DomainCandidate =
        "## Candidates\n\n### 每次提交前都运行全量测试\nBelongs to: Working rules\nScope: domain:db-migration\n- 2026-10-27 quote「跑一下全部测试」\n\n## Rejection list\n";

    private const string DomainPersona =
        "## Red lines\n\n## Working rules\n\n## Preferences\n\n## Profile\n\n"
        + "## Domain: db-migration\nTrigger: 执行数据库迁移时\n### Working rules\n- 提交前 → 先运行测试\n  <!-- 2026-10-20 quote「先跑测试」 -->\n";

    private const string ExpectedInstructions =
        "The state is a new preference or working rule proposed from a conversation, with its section in brackets. "
        + "Each option is an existing entry, with its source and section in brackets: candidate (a pending preference not yet confirmed), "
        + "rejected (a preference the user declined), or persona (a confirmed entry of the user's persona file). "
        + "Entries are kept as written, in whatever language they are in. "
        + "Choose the option if it states the same preference or rule as the new one: the same thing asked for, even if phrased differently. "
        + "Entries on the same topic that ask for different things are different, and so are opposite preferences. "
        + "If no option states the same preference or rule, choose the none option. Answer with the option key only.";

    public SamePreferenceTests() => InitReady(withModels: true);

    private string CandidatesMd => Path.Combine(Memory, "candidates.md");

    private void Baseline(string candidates, string? persona = null)
    {
        WriteMemoryFile("candidates.md", candidates);
        if (persona is not null)
            WriteMemoryFile("persona.md", persona);
        Git("add", "candidates.md", "persona.md");
        Git("commit", "-q", "--allow-empty", "-m", "test: baseline");
    }

    private Task<ToolResult> ProposeAsync(string section, string text, string source = "先要结论") =>
        Service.Tools.WritePersonaAsync(new WritePersonaRequest { Op = "propose", Section = section, Text = text, Source = source });

    private Task<ToolResult> ProposeRuleAsync() => ProposeAsync("working_rules", "提交前 → 先运行测试", "提交前跑全量测试");
    private Task<ToolResult> ProposePrefAsync() => ProposeAsync("preferences", "沟通：先要结论");

    private void Pick(string contains, double probability) =>
        Models.Choose = (_, options) => PickOption(options, text => text.Contains(contains, StringComparison.Ordinal), probability);

    [Fact]
    public async Task Certain_candidate_match_merges_and_commits_keeping_surrounding_bytes()
    {
        var handwritten = "# 手写标题\n<!-- 我的注释 -->\n\n" + WorkingRuleCandidate.Replace("## Rejection list\n", "手写的段落\n\n## Rejection list\n\n尾部注释\n");
        Baseline(handwritten);
        Pick("全量测试", 0.95);

        var result = await ProposeRuleAsync();

        Assert.False(result.IsError, result.Text);
        Assert.True(result.Written);
        Assert.Contains("scope: global", result.Text);
        Assert.DoesNotContain("consolidation", result.Text);
        Assert.DoesNotContain("days", result.Text);
        Assert.Equal(
            handwritten.Replace("- 2026-10-27 quote「跑一下全部测试」\n", "- 2026-10-27 quote「跑一下全部测试」\n- 2026-11-02 quote「提交前跑全量测试」\n", StringComparison.Ordinal),
            File.ReadAllText(CandidatesMd));
        Assert.Equal($"candidates: merge {ShortOf("每次提交前都运行全量测试")}", Git("log", "-1", "--format=%s").Trim());
        Assert.Equal("candidates.md", Git("show", "--name-only", "--format=", "HEAD").Trim());
    }

    [Fact]
    public async Task Candidate_already_recorded_today_is_not_written_or_committed()
    {
        Baseline("## Candidates\n\n### 每次提交前都运行全量测试\nBelongs to: Working rules\n- 2026-10-27 quote「跑一下全部测试」\n- 2026-11-02 quote「先跑全量」\n\n## Rejection list\n");
        var before = File.ReadAllText(CandidatesMd);
        var head = Git("rev-parse", "HEAD");
        Pick("全量测试", 0.95);

        var result = await ProposeRuleAsync();

        Assert.False(result.IsError, result.Text);
        Assert.False(result.Written);
        Assert.Contains("Already recorded today", result.Text);
        Assert.DoesNotContain("consolidation", result.Text);
        Assert.Equal(before, File.ReadAllText(CandidatesMd));
        Assert.Equal(head, Git("rev-parse", "HEAD"));
    }

    [Fact]
    public async Task Proposal_matching_rejected_or_persona_entry_is_not_written()
    {
        Baseline("## Candidates\n\n## Rejection list\n\n### 每次提交前都运行全量测试\nBelongs to: Working rules\n- 2026-10-20 rejected quote「算了，别跑了」\n");
        var before = File.ReadAllText(CandidatesMd);
        var head = Git("rev-parse", "HEAD");
        Pick("全量测试", 0.95);

        var rejected = await ProposeRuleAsync();
        Assert.False(rejected.IsError, rejected.Text);
        Assert.False(rejected.Written);
        Assert.Contains("每次提交前都运行全量测试", rejected.Text);
        Assert.Contains("2026-10-20", rejected.Text);
        Assert.Contains("算了，别跑了", rejected.Text);
        Assert.Contains("Next step", rejected.Text);
        Assert.Equal(before, File.ReadAllText(CandidatesMd));
        Assert.Equal(head, Git("rev-parse", "HEAD"));

        Baseline("## Candidates\n\n## Rejection list\n", "## Red lines\n\n## Working rules\n\n## Preferences\n- 沟通：先要结论\n  <!-- 2026-10-20 quote「先要结论」 -->\n\n## Profile\n");
        Pick("先要结论", 0.95);
        var persona = await ProposePrefAsync();
        Assert.False(persona.IsError, persona.Text);
        Assert.False(persona.Written);
        Assert.Contains($"[{ShortOf("沟通：先要结论")}]", persona.Text);
    }

    [Fact]
    public async Task Manual_edit_to_persona_md_is_seen_immediately()
    {
        Baseline("## Candidates\n\n## Rejection list\n");
        _ = Service;
        WriteMemoryFile("persona.md", "## Preferences\n- 沟通：先要结论\n  <!-- 2026-10-20 quote「先要结论」 -->\n");
        Pick("先要结论", 0.95);

        var result = await ProposePrefAsync();

        Assert.False(result.IsError, result.Text);
        Assert.False(result.Written);
        Assert.Contains($"[{ShortOf("沟通：先要结论")}]", result.Text);
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(0.2)]
    [InlineData(0.0)]
    public async Task Unsure_rejected_or_none_judgment_records_new_candidate(double probability)
    {
        Baseline(WorkingRuleCandidate);
        Pick("全量测试", probability);

        var result = await ProposePrefAsync();

        Assert.False(result.IsError, result.Text);
        Assert.True(result.Written);
        Assert.Contains("### 沟通：先要结论", File.ReadAllText(CandidatesMd));
        Assert.Contains("每次提交前都运行全量测试", File.ReadAllText(CandidatesMd));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Model_down_records_new_candidate_with_unavailable_note(bool decisionDown, bool embeddingDown)
    {
        Baseline(WorkingRuleCandidate);
        Models.DecisionDown = decisionDown;
        Models.EmbeddingDown = embeddingDown;

        var result = await ProposePrefAsync();

        Assert.False(result.IsError, result.Text);
        Assert.True(result.Written);
        Assert.Contains("### 沟通：先要结论", File.ReadAllText(CandidatesMd));
        Assert.Contains("unavailable", result.Text);
        if (embeddingDown)
            Assert.Equal(0, Models.DecisionCalls);
    }

    [Fact]
    public async Task Empty_candidates_rejection_and_persona_skips_decision_model()
    {
        Baseline("## Candidates\n\n## Rejection list\n", "## Red lines\n\n## Working rules\n\n## Preferences\n\n## Profile\n");

        var result = await ProposePrefAsync();

        Assert.False(result.IsError, result.Text);
        Assert.True(result.Written);
        Assert.Contains("### 沟通：先要结论", File.ReadAllText(CandidatesMd));
        Assert.Equal(0, Models.DecisionCalls);
    }

    [Fact]
    public async Task Question_caps_at_nine_nearest_entries_and_none_and_respects_configured_threshold()
    {
        var entries = string.Concat(Enumerable.Range(0, 12).Select(i => $"### 偏好 {i}\nBelongs to: Preferences\n- 2026-10-2{i % 9} quote「第{i}条」\n\n"));
        Baseline($"## Candidates\n\n{entries}## 拒绝列表\n");
        IReadOnlyDictionary<string, string>? offered = null;
        Models.Choose = (_, options) =>
        {
            offered = options;
            return options.Keys.ToDictionary(key => key, key => key == options.Keys.Last() ? 1.0 : 0.0);
        };
        Assert.False((await ProposePrefAsync()).IsError);
        Assert.Equal(10, offered!.Count);

        CloseService();
        InitReady("decision:\n  samePreference: { certain: 0.99, unlikely: 0.1 }\n", withModels: true);
        Baseline(WorkingRuleCandidate);
        Pick("全量测试", 0.95);
        var thresholded = await ProposeRuleAsync();
        Assert.False(thresholded.IsError, thresholded.Text);
        Assert.True(thresholded.Written);
        Assert.Contains("### 提交前 → 先运行测试", File.ReadAllText(CandidatesMd));
    }

    [Fact]
    public async Task English_memory_omits_chinese_instruction_and_reads_english_scope_line()
    {
        using var home = new TestHome();
        home.InitReady(models: Models, language: MemoryLanguage.En);
        var candidates = Path.Combine(home.DefaultMemory, "candidates.md");
        File.WriteAllText(candidates, "## Candidates\n\n### Run the full tests before committing\nBelongs to: Working rules\nScope: domain:db-migration\n- 2026-10-27 quote「run all tests」\n\n## Rejection list\n");
        Pick("full tests", 0.95);
        using var service = home.Tacit().OpenService(_ => { }, NullLoggerFactory.Instance);

        var result = await service.Tools.WritePersonaAsync(new WritePersonaRequest { Op = "propose", Section = "working_rules", Text = "Before committing → run the tests", Source = "run all of them" });

        var question = Models.LastDecision!.Value.Body["questions"]!.AsObject().Single().Value!;
        Assert.DoesNotContain("Chinese", question["instructions"]!.GetValue<string>());
        Assert.False(result.IsError, result.Text);
        Assert.Contains("domain:db-migration", result.Text);
        Assert.Contains("- 2026-10-27 quote「run all tests」\n- ", File.ReadAllText(candidates));
    }

    [Fact]
    public async Task Domain_scope_candidates_persona_and_rejections_preserve_scope_and_wording()
    {
        Baseline(DomainCandidate, DomainPersona);

        Assert.False((await ProposePrefAsync()).IsError);
        var question = Models.LastDecision!.Value.Body["questions"]!.AsObject().Single().Value!;
        var criteria = question["criteria"]!.AsObject();
        var offered = criteria.Select(o => o.Value!.GetValue<string>()).ToList();
        Assert.Contains(offered, o => o.StartsWith("[candidate | Working rules | domain:db-migration]", StringComparison.Ordinal));
        Assert.Contains(offered, o => o.StartsWith("[persona | Working rules | domain:db-migration]", StringComparison.Ordinal));
        Assert.Equal(ExpectedInstructions, question["instructions"]!.GetValue<string>());
        Assert.Equal("None of the options states the same preference or rule as the new one.", criteria.Single(o => o.Key == "none").Value!.GetValue<string>());

        Pick("全量测试", 0.95);
        var merged = await ProposeRuleAsync();
        Assert.True(merged.Written);
        Assert.Contains("domain:db-migration", merged.Text);

        Baseline("## Candidates\n\n## Rejection list\n", DomainPersona);
        Pick("先运行测试", 0.95);
        var personaMatch = await ProposeAsync("working_rules", "提交前 → 先运行测试", "先跑测试");
        Assert.False(personaMatch.Written);
        Assert.Contains($"[{ShortOf("提交前 → 先运行测试")}]", personaMatch.Text);

        Baseline("## Candidates\n\n## Rejection list\n\n### 每次提交前都运行全量测试\nBelongs to: Working rules\nScope: domain:db-migration\n- 2026-10-20 rejected quote「算了，别跑了」\n");
        Pick("全量测试", 0.95);
        var rejectedMatch = await ProposeRuleAsync();
        Assert.False(rejectedMatch.Written);
        Assert.Contains("算了，别跑了", rejectedMatch.Text);
    }
}
