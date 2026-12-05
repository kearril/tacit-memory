namespace TacitMemory.Core.Tests;

public sealed class ServiceTests : CoreTestBase
{
    public ServiceTests() => InitReady();

    private string AgentsMd => Path.Combine(Home.UserHome, ".omp", "agent", "AGENTS.md");
    private string Pages => Path.Combine(Memory, "pages");
    private string RulesMd => Path.Combine(Home.TacitHome, "prompts", "rules.md");
    private string ConfigYaml => Path.Combine(Home.TacitHome, "config.yaml");

    [Fact]
    public async Task Server_instructions_include_rules_language_criteria_non_utf8_status_and_omit_workstreams()
    {
        Directory.CreateDirectory(Path.Combine(Pages, "tacit-memory"));
        Directory.CreateDirectory(Path.Combine(Pages, "my-app"));
        Directory.CreateDirectory(Path.Combine(Pages, "_topics"));
        Directory.CreateDirectory(Path.Combine(Pages, "demo"));
        File.WriteAllBytes(Path.Combine(Pages, "demo", "gbk.md"), [0xD6, 0xD0, 0xCE, 0xC4, 0xFF, 0xFE]);
        File.WriteAllText(RulesMd, "## Worth recording\n- 用户说「记住这个」时\n- 部署事故的根因\n\n## Not recorded\n- 日常闲聊\n");

        var instructions = await Service.Tools.ServerInstructionsAsync();

        Assert.Contains("<user_memory>", instructions);
        Assert.Contains("## Using memory", instructions);
        Assert.Contains("## Write\n", instructions);
        Assert.Contains("## Recall", instructions);
        Assert.Contains("Memory is written in Chinese.", instructions);
        Assert.Contains("Write `recall` queries in Chinese too.", instructions);
        Assert.Contains("## Worth recording\n- 用户说「记住这个」时\n- 部署事故的根因\n\n## Not recorded\n- 日常闲聊", instructions);
        Assert.Contains("- Files not searchable because they are not UTF-8: pages/demo/gbk.md.", instructions);
        Assert.DoesNotContain("## Workstreams", instructions);
        Assert.DoesNotContain("my-app", instructions);
        Assert.DoesNotContain("_topics", instructions);

        using var english = new TestHome();
        english.InitReady(language: MemoryLanguage.En);
        using var enSvc = english.Tacit().OpenService(_ => { }, NullLoggerFactory.Instance);
        var enInstructions = await enSvc.Tools.ServerInstructionsAsync();
        Assert.Contains("## Worth recording", enInstructions);
        Assert.Contains("Memory is written in English.", enInstructions);
    }

    [Fact]
    public async Task Model_failure_appears_in_status_until_recovery_and_is_absent_when_healthy()
    {
        File.WriteAllText(ConfigYaml, Models.ModelsYaml(decisionKey: "key").ReplaceLineEndings("\n"));
        Assert.DoesNotContain("## Status", await Service.Tools.ServerInstructionsAsync());

        Models.EmbeddingDown = true;
        await RecallAsync(query: "部署");
        Assert.Contains("## Status\n- Unavailable auxiliary models: embedding.", await Service.Tools.ServerInstructionsAsync());

        Models.EmbeddingDown = false;
        Home.Clock.Advance(TimeSpan.FromMinutes(1));
        await RecallAsync(query: "部署");
        Assert.DoesNotContain("## Status", await Service.Tools.ServerInstructionsAsync());
    }

    [Fact]
    public async Task Prompt_live_reloads_enforce_limits_isolate_bad_skill_and_preserve_previous_valid_text()
    {
        File.WriteAllText(RulesMd, "## Worth recording\n" + string.Concat(Enumerable.Repeat($"- {new string('长', 200)}\n", 10)) + "## Not recorded\n- 日常闲聊\n");
        var startErr = Assert.Throws<TacitException>(() => OpenService());
        Assert.Equal(TacitError.PromptInvalid, startErr.Error);
        Assert.Contains("rules.md", startErr.Message);
        Assert.Matches(@"超出 \d+ 字符", startErr.Message);

        File.Delete(RulesMd);
        File.WriteAllText(Path.Combine(Home.TacitHome, "prompts", "instructions.md"), "## 核心\n- 旧的核心规则\n");
        Home.UseManualSources();
        var service = OpenService();
        Assert.DoesNotContain("新加的一条", await service.Tools.ServerInstructionsAsync());

        File.WriteAllText(Path.Combine(Home.TacitHome, "prompts", "skill.md"), new string('长', 3001));
        File.WriteAllText(RulesMd, "## Worth recording\n- 新加的一条\n\n## Not recorded\n- 日常闲聊\n");
        Home.Sources!.PromptsChanged();
        await service.SettledAsync();
        Assert.Contains("- 新加的一条", await service.Tools.ServerInstructionsAsync());
        Assert.Contains(Notices, notice => notice.Contains("skill.md", StringComparison.Ordinal));

        var valid = await service.Tools.ServerInstructionsAsync();
        File.WriteAllText(Path.Combine(Home.TacitHome, "prompts", "instructions.md"), "## 核心\n" + new string('核', 2000) + "\n");
        File.WriteAllText(RulesMd, "## Worth recording\n" + string.Concat(Enumerable.Repeat($"- {new string('长', 90)}\n", 8)) + "## Not recorded\n- 日常闲聊\n");
        Home.Sources.PromptsChanged();
        await service.SettledAsync();
        Assert.Contains(Notices, notice => notice.Contains("rules.md", StringComparison.Ordinal));
        Assert.Equal(valid, await service.Tools.ServerInstructionsAsync());
    }

    [Fact]
    public async Task Startup_and_live_watchers_render_shared_bindings_recover_deleted_prompts_and_survive_broken_bindings()
    {
        Home.Bind();
        Home.Bind("beta");
        File.WriteAllText(Path.Combine(Memory, "persona.md"), "## Preferences\n- 沟通：先要结论\n");

        Assert.Equal(BlockState.Written, Assert.Single(Service.StartupRender).State);
        var agents = File.ReadAllText(AgentsMd);
        Assert.Contains("- 沟通：先要结论\n", agents);
        Assert.Equal(1, agents.Split("<!-- tacit:begin").Length - 1);

        File.WriteAllText(Path.Combine(Memory, "persona.md"), "## Profile\n- 系统：Windows 11\n");
        await Watchers.Eventually(Service, () => File.ReadAllText(AgentsMd).Contains("- 系统：Windows 11\n"));
        await Watchers.Eventually(Service, () => Notices.Any(notice => notice.Contains("已写入常驻区块")));

        Directory.Delete(Path.Combine(Home.TacitHome, "prompts"), recursive: true);
        await Watchers.Eventually(Service, () => Directory.Exists(Path.Combine(Home.TacitHome, "prompts")));
        File.WriteAllText(Path.Combine(Home.TacitHome, "prompts", "skill.md"), "Use Chinese page titles.");
        var skill = Path.Combine(Home.TacitHome, "skills", "tacit-memory", "SKILL.md");
        await Watchers.Eventually(Service, () => File.ReadAllText(skill).Contains("Use Chinese page titles.", StringComparison.Ordinal));

        CloseService();
        Home.UseManualSources();
        var manualSvc = OpenService();
        File.WriteAllText(Path.Combine(Home.TacitHome, "bindings.json"), "{ not json");
        File.WriteAllText(Path.Combine(Memory, "persona.md"), "## Profile\n- 系统：Linux\n");
        Home.Sources!.MemoryChanged("persona.md");
        await manualSvc.SettledAsync();
        Assert.Contains(Notices, notice => notice.Contains("bindings.json"));
        File.Delete(Path.Combine(Home.TacitHome, "bindings.json"));
        Assert.Contains("Memory is written in Chinese.", await manualSvc.Tools.ServerInstructionsAsync());
    }
}
