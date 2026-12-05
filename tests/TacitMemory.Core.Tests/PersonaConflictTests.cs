using System.Text.RegularExpressions;

namespace TacitMemory.Core.Tests;

public sealed class PersonaConflictTests : CoreTestBase
{
    private const string Fixture = """
        ## Red lines
        - 不要删库；改为先备份
          <!-- 2026-10-25 quote「别删库」 -->

        ## Working rules
        - 需求不清时 → 先连续追问
          <!-- 2026-10-20 quote「先问清楚再动手」 -->

        ## Preferences
        - 沟通：先要结论
          <!-- 2026-10-21 quote「先说结论」 -->

        ## Profile
        - 主力语言：C#
          <!-- 2026-10-01 quote「我用 C#」 -->

        """;

    private const string DomainBlocks = """
        ## Domain: db-migration
        Trigger: 执行数据库迁移时
        ### Preferences
        - 沟通：先展示迁移检查结果
          <!-- 2026-10-22 quote「先看检查结果」 -->

        ## Domain: release
        Trigger: 发版时
        ### Working rules
        - 发版前 → 先跑全量测试
          <!-- 2026-10-23 quote「发版先测」 -->

        """;

    private string PersonaMd => Path.Combine(Memory, "persona.md");
    private string Commits => Git("rev-list", "--count", "HEAD").Trim();

    private Task<ToolResult> Add(string section, string text, string? scope = null) =>
        Service.Tools.WritePersonaAsync(new WritePersonaRequest { Op = "add", Section = section, Text = text, Source = "这是原话", Scope = scope });

    private Task<ToolResult> Replace(string hash, string text) =>
        Service.Tools.WritePersonaAsync(new WritePersonaRequest { Op = "replace", Hash = hash, Text = text, Source = "这是新原话" });

    private void PickNone() =>
        Models.Choose = (_, options) => options.Keys.ToDictionary(k => k, k => k == options.Keys.Last() ? 1.0 : 0.0);

    private void Pick(string needle, double probability) =>
        Models.Choose = (_, options) => options.ToDictionary(
            option => option.Key,
            option => option.Key != options.Keys.Last() && option.Value.Contains(needle, StringComparison.Ordinal) ? probability : 0.0);

    private static List<string> Offered(ModelDouble models) =>
        models.LastDecision!.Value.Body["questions"]!.AsObject().Single().Value!["criteria"]!.AsObject()
            .Select(o => o.Value!.GetValue<string>()).ToList();

    private async Task<string> CodeOf(string line)
    {
        var listing = await RecallAsync(kind: ToolValues.RecallKinds.Persona);
        return Regex.Match(listing.Text, @"- \[([0-9a-f]{6})\] " + Regex.Escape(line)).Groups[1].Value;
    }

    [Fact]
    public async Task Certain_conflict_refuses_add_and_replace_while_following_writes_see_latest_persona()
    {
        InitReady(withModels: true);
        WriteMemoryFile("persona.md", Fixture);
        Pick("先要结论", 0.95);
        var commits = Commits;

        var refusedAdd = await Add("preferences", "沟通：先展开讲解，最后再给结论");
        Assert.True(refusedAdd.IsError);
        Assert.StartsWith("Refused: The new entry conflicts with, duplicates or supersedes an existing persona entry.", refusedAdd.Text);
        Assert.Contains("op=replace, hash=", refusedAdd.Text);
        Assert.Matches(@"Preferences section:\n- \[[0-9a-f]{6}\] 沟通：先要结论", refusedAdd.Text);
        Assert.Equal(Fixture.ReplaceLineEndings("\n"), File.ReadAllText(PersonaMd));
        Assert.Equal(commits, Commits);

        var hash = await CodeOf("沟通：先要结论");
        Pick("先连续追问", 0.95);
        var refusedReplace = await Replace(hash, "需求不清时直接动手");
        Assert.True(refusedReplace.IsError);
        Assert.Matches(@"Working rules section:\n- \[[0-9a-f]{6}\] 需求不清时 → 先连续追问", refusedReplace.Text);
        Assert.Contains("沟通：先要结论", File.ReadAllText(PersonaMd));

        // Immediately following write is judged against the entry just added.
        PickNone();
        Assert.False((await Add("preferences", "回复要带时间戳")).IsError);
        Pick("回复要带时间戳", 0.95);
        var duplicateOfNew = await Add("preferences", "回复一律带时间戳");
        Assert.True(duplicateOfNew.IsError);
        Assert.Matches(@"Preferences section:\n- \[[0-9a-f]{6}\] 回复要带时间戳", duplicateOfNew.Text);
    }

    [Theory]
    [InlineData(0.5, "")]
    [InlineData(0.2, "")]
    [InlineData(0.95, "decision:\n  ruleConflict: { certain: 0.99, unlikely: 0.1 }\n")]
    public async Task Uncertain_or_below_configured_threshold_conflict_is_written(double probability, string extraConfig)
    {
        InitReady(extraConfig, withModels: true);
        WriteMemoryFile("persona.md", Fixture);
        Pick("先要结论", probability);

        var result = await Add("preferences", "沟通：先展开讲解，最后再给结论");

        Assert.False(result.IsError, result.Text);
        Assert.Contains("沟通：先展开讲解，最后再给结论", File.ReadAllText(PersonaMd));
    }

    [Fact]
    public async Task Candidates_cover_all_sections_exclude_self_on_replace_and_skip_when_alone()
    {
        InitReady(withModels: true);
        WriteMemoryFile("persona.md", Fixture);
        var addResult = await Add("preferences", "先说明影响范围");
        Assert.False(addResult.IsError, addResult.Text);
        var (body, authorization) = Models.LastDecision!.Value;
        Assert.Equal("Bearer test-key", authorization);
        var question = body["questions"]!.AsObject().Single().Value!;
        Assert.Equal("choice", question["type"]!.GetValue<string>());
        Assert.StartsWith("The state is a new entry for the user's persona file", question["instructions"]!.GetValue<string>());
        Assert.Contains("[Preferences] 先说明影响范围", body["state"]!.GetValue<string>());

        var addOffered = Offered(Models);
        Assert.Contains(addOffered, o => o.Contains("需求不清时 → 先连续追问", StringComparison.Ordinal));
        Assert.Contains(addOffered, o => o.Contains("不要删库；改为先备份", StringComparison.Ordinal));
        Assert.Contains(addOffered, o => o.Contains("主力语言：C#", StringComparison.Ordinal));

        // Replace never offers the entry being replaced.
        var hash = await CodeOf("沟通：先要结论");
        var replaced = await Replace(hash, "沟通：先要结论并附依据");
        Assert.False(replaced.IsError, replaced.Text);
        Assert.DoesNotContain(Offered(Models), o => o.Contains("沟通：先要结论", StringComparison.Ordinal));
        Assert.Contains("沟通：先要结论并附依据", File.ReadAllText(PersonaMd));

        // Empty or sole entry skips the decision model.
        CloseService();
        var callsBefore = Models.DecisionCalls;
        WriteMemoryFile("persona.md", "## Preferences\n\n## Profile\n");
        Assert.False((await Add("preferences", "唯一一条")).IsError);
        Assert.Equal(callsBefore, Models.DecisionCalls);
        Assert.False((await Replace(await CodeOf("唯一一条"), "唯一一条改写")).IsError);
        Assert.Equal(callsBefore, Models.DecisionCalls);
    }

    [Theory]
    [InlineData(true, false, "the decision model is unavailable")]
    [InlineData(false, true, "the embedding model is unavailable")]
    public async Task Unavailable_model_still_writes_and_notes_the_reason(bool decisionDown, bool embeddingDown, string expectedNote)
    {
        InitReady(withModels: true);
        WriteMemoryFile("persona.md", Fixture);
        Models.DecisionDown = decisionDown;
        Models.EmbeddingDown = embeddingDown;

        var result = await Add("preferences", "沟通：先展开讲解");

        Assert.False(result.IsError, result.Text);
        Assert.Contains("沟通：先展开讲解", File.ReadAllText(PersonaMd));
        Assert.Contains(expectedNote, result.Text);
        if (embeddingDown)
            Assert.Equal(0, Models.DecisionCalls);
    }

    [Fact]
    public async Task English_memory_question_does_not_mention_chinese()
    {
        InitReady(withModels: true, language: MemoryLanguage.En);
        WriteMemoryFile("persona.md", Fixture);

        await Add("preferences", "沟通：先展开讲解");

        var question = Models.LastDecision!.Value.Body["questions"]!.AsObject().Single().Value!;
        Assert.DoesNotContain("Chinese", question["instructions"]!.GetValue<string>());
    }

    [Fact]
    public async Task Conflict_candidates_and_refusals_respect_global_and_domain_scopes()
    {
        InitReady(withModels: true);
        WriteMemoryFile("persona.md", Fixture + DomainBlocks);

        // Global entry judged only against global entries.
        Assert.False((await Add("preferences", "沟通：先展开讲解")).IsError);
        var globalOffered = Offered(Models);
        Assert.Contains(globalOffered, o => o.Contains("先要结论", StringComparison.Ordinal));
        Assert.DoesNotContain(globalOffered, o => o.Contains("先展示迁移检查结果", StringComparison.Ordinal));
        Assert.DoesNotContain(globalOffered, o => o.Contains("发版前", StringComparison.Ordinal));

        // Domain entry judged against global + own domain only.
        Assert.False((await Add("preferences", "沟通：先给数据再给结论", "domain:db-migration")).IsError);
        var domainOffered = Offered(Models);
        Assert.Contains(domainOffered, o => o.Contains("先要结论", StringComparison.Ordinal));
        Assert.Contains(domainOffered, o => o.Contains("先展示迁移检查结果", StringComparison.Ordinal));
        Assert.DoesNotContain(domainOffered, o => o.Contains("发版前", StringComparison.Ordinal));

        // Conflict with a domain entry names that domain.
        Pick("先展示迁移检查结果", 0.95);
        var conflict = await Add("preferences", "沟通：先给结论再看检查结果", "domain:db-migration");
        Assert.True(conflict.IsError);
        Assert.Contains("Preferences section of domain db-migration:", conflict.Text);
        Assert.Matches(@"- \[[0-9a-f]{6}\] 沟通：先展示迁移检查结果", conflict.Text);

        // Replace of a domain entry stays in its domain and excludes self.
        PickNone();
        var hash = await CodeOf("沟通：先展示迁移检查结果");
        var replaced = await Replace(hash, "沟通：先展示迁移检查结果并附依据");
        Assert.False(replaced.IsError, replaced.Text);
        var replaceOffered = Offered(Models);
        Assert.DoesNotContain(replaceOffered, o => o.Contains("先展示迁移检查结果", StringComparison.Ordinal));
        Assert.Contains(replaceOffered, o => o.Contains("先要结论", StringComparison.Ordinal));
        Assert.DoesNotContain(replaceOffered, o => o.Contains("发版前", StringComparison.Ordinal));
        var text = File.ReadAllText(PersonaMd);
        Assert.True(
            text.IndexOf("## Domain: db-migration", StringComparison.Ordinal) < text.IndexOf("- 沟通：先展示迁移检查结果并附依据", StringComparison.Ordinal)
            && text.IndexOf("- 沟通：先展示迁移检查结果并附依据", StringComparison.Ordinal) < text.IndexOf("## Domain: release", StringComparison.Ordinal),
            text);
    }
}
