using TacitMemory.Core.Upkeep;

namespace TacitMemory.Core.Tests;

public sealed class PromptSaveTests : CoreTestBase
{
    public PromptSaveTests() => InitReady();

    private string Prompts => Path.Combine(Home.TacitHome, "prompts");
    private string FileOf(string name) => Path.Combine(Prompts, name);
    private string SkillMd => Path.Combine(Home.TacitHome, "skills", "tacit-memory", "SKILL.md");
    private PromptDocumentView Document(PromptName name) => Service.Settings.Prompts().Documents.Single(d => d.Name == name);
    private string Hash(PromptName name) => Document(name).Hash!;

    [Fact]
    public async Task Save_and_restore_apply_immediately_normalize_lf_enforce_hash_and_check_prompt_names()
    {
        Home.Bind();
        var context = Path.Combine(Home.UserHome, ".omp", "agent", "AGENTS.md");

        var savedInst = await Service.Settings.SavePromptAsync(PromptName.Instructions, null, "## 核心\r\n- 新写的核心规则\r\n");
        Assert.Equal("## 核心\n- 新写的核心规则\n", File.ReadAllText(FileOf("instructions.md")));
        Assert.False(savedInst.Document.BuiltIn);
        Assert.Equal("## 核心\n- 新写的核心规则\n", savedInst.Document.Text);
        Assert.Equal(Hash(PromptName.Instructions), savedInst.Document.Hash);
        Assert.Empty(savedInst.Notices);
        Assert.Contains("- 新写的核心规则", await Service.Tools.ServerInstructionsAsync());

        await Service.Settings.SavePromptAsync(PromptName.Skill, null, "页面标题用中文。\n");
        Assert.Contains("页面标题用中文。", File.ReadAllText(SkillMd));

        var savedRes = await Service.Settings.SavePromptAsync(PromptName.Resident, null, "外壳的第一段，自定义。\n\n## red_lines\n红线的引导语。\n");
        Assert.Empty(savedRes.Notices);
        Assert.Contains("外壳的第一段，自定义。", File.ReadAllText(context));
        Home.Clock.Elapse(DerivedUpkeep.Debounce);
        await Service.SettledAsync();
        Assert.Empty(Notices);

        var unseen = await Assert.ThrowsAsync<TacitException>(() => Service.Settings.SavePromptAsync(PromptName.Skill, null, "页面上的约定。\n"));
        var currentHash = Hash(PromptName.Skill);
        File.WriteAllText(FileOf("skill.md"), "又改了一次。\n");
        var stale = await Assert.ThrowsAsync<TacitException>(() => Service.Settings.SavePromptAsync(PromptName.Skill, currentHash, "页面上的约定。\n"));
        Assert.Equal(TacitError.PromptChanged, unseen.Error);
        Assert.Equal(TacitError.PromptChanged, stale.Error);
        Assert.Contains("skill.md", stale.Message);
        Assert.Equal("又改了一次。\n", File.ReadAllText(FileOf("skill.md")));

        var updated = await Service.Settings.SavePromptAsync(PromptName.Skill, Hash(PromptName.Skill), "页面上的约定。\n");
        Assert.Equal("页面上的约定。\n", File.ReadAllText(FileOf("skill.md")));
        Assert.Equal(Hash(PromptName.Skill), updated.Document.Hash);

        var restored = await Service.Settings.RestorePromptDefaultAsync(PromptName.Instructions);
        Assert.False(File.Exists(FileOf("instructions.md")));
        Assert.True(restored.Document.BuiltIn);
        Assert.Null(restored.Document.Hash);
        var instructions = await Service.Tools.ServerInstructionsAsync();
        Assert.DoesNotContain("- 新写的核心规则", instructions);
        Assert.Contains("## Recall", instructions);

        var noop = await Service.Settings.RestorePromptDefaultAsync(PromptName.Rules);
        Assert.True(noop.Document.BuiltIn);
        Assert.Empty(noop.Notices);
        Assert.False(File.Exists(FileOf("rules.md")));

        await Service.Settings.SavePromptAsync(PromptName.Rules, null, "## Worth recording\n- 短\n");
        await Service.Settings.SavePromptAsync(PromptName.Instructions, null, "## 核心\n" + new string('核', 2394));
        var restoreRefused = await Assert.ThrowsAsync<TacitException>(() => Service.Settings.RestorePromptDefaultAsync(PromptName.Rules));
        Assert.Equal(TacitError.PromptRejected, restoreRefused.Error);
        Assert.True(File.Exists(FileOf("rules.md")));

        Assert.Equal(PromptName.Resident, Service.Settings.PromptNamed("resident"));
        Assert.Equal(TacitError.PromptUnknown, Assert.Throws<TacitException>(() => Service.Settings.PromptNamed("tools")).Error);
        Assert.Throws<TacitException>(() => Service.Settings.PromptNamed("Resident"));
    }

    [Fact]
    public async Task On_windows_saving_the_resident_document_while_a_context_file_is_held_returns_the_failed_render()
    {
        if (!OperatingSystem.IsWindows())
            return;
        Home.Bind();
        var context = Path.Combine(Home.UserHome, ".omp", "agent", "AGENTS.md");

        PromptSaved saved;
        using (new FileStream(context, FileMode.Open, FileAccess.Read, FileShare.Read))
            saved = await Service.Settings.SavePromptAsync(PromptName.Resident, null, "外壳，自定义。\n");

        Assert.Contains(saved.Notices, notice => notice.StartsWith("渲染常驻区块失败", StringComparison.Ordinal));
        Assert.DoesNotContain("外壳，自定义。", File.ReadAllText(context));
    }

    [Fact]
    public async Task CheckPrompt_measures_all_documents_strips_comments_and_writes_no_file()
    {
        var instructions = Document(PromptName.Instructions).Measure;
        var rules = Document(PromptName.Rules).Measure;
        Assert.Equal(instructions.Length, rules.Length);
        Assert.Equal(3000, instructions.Limit);
        Assert.Equal(4000 - instructions.Length, instructions.ActivityRoom);
        Assert.Null(instructions.Items);
        Assert.Equal(new PromptItems(5, 3, 10), rules.Items);

        var resident = Document(PromptName.Resident);
        Assert.Equal(new PromptMeasure(resident.Text.Length, 1500, null, null), resident.Measure);
        Assert.Equal(new PromptMeasure(0, 3000, null, null), Document(PromptName.Skill).Measure);
        Assert.Equal(new PromptMeasure(6, 3000, null, null), Service.Settings.CheckPrompt(PromptName.Skill, "第一行\r\n第二").Measure);

        var plainInst = Service.Settings.CheckPrompt(PromptName.Instructions, "## 核心\n- 规则\n").Measure;
        var commentedInst = Service.Settings.CheckPrompt(PromptName.Instructions, "## 核心\n<!-- 给编辑者的说明 -->\n- 规则\n").Measure;
        Assert.Equal(plainInst.Length, commentedInst.Length);

        var plainRules = Service.Settings.CheckPrompt(PromptName.Rules, "## Worth recording\n- 一条\n").Measure;
        var looseRules = Service.Settings.CheckPrompt(PromptName.Rules, "前言\n## Worth recording\n- 一条   \n  续行\n## 其他\n- 不算\n").Measure;
        Assert.Equal(plainRules.Length, looseRules.Length);
        Assert.Equal(new PromptItems(1, 0, 10), looseRules.Items);

        var over = Service.Settings.CheckPrompt(PromptName.Instructions, "## 核心\n" + new string('核', 3000));
        Assert.True(over.Measure.Length > 3000);
        Assert.Equal(4000 - over.Measure.Length, over.Measure.ActivityRoom);
        Assert.True(over.Measure.ActivityRoom < 1000);
        Assert.Matches(@"超出 \d+ 字符", Assert.Single(over.Problems));

        var items = string.Concat(Enumerable.Range(1, 11).Select(i => $"- 条目 {i}\n"));
        var overBoth = Service.Settings.CheckPrompt(PromptName.Rules, "## Worth recording\n" + items + "## Not recorded\n" + items + "- 第十二条\n");
        Assert.Equal(new PromptItems(11, 12, 10), overBoth.Measure.Items);
        Assert.Equal(2, overBoth.Problems.Count);
        Assert.Contains("多出 1 条", overBoth.Problems[0]);
        Assert.Contains("多出 2 条", overBoth.Problems[1]);

        var ok = Service.Settings.CheckPrompt(PromptName.Skill, "页面标题用中文。\n");
        Assert.Empty(ok.Problems);
        Assert.False(File.Exists(FileOf("skill.md")));

        await Service.Settings.SavePromptAsync(PromptName.Rules, null, "## Worth recording\n- 短\n");
        var after = Service.Settings.CheckPrompt(PromptName.Instructions, "## 核心\n- 规则\n").Measure.Length;
        Assert.True(after < plainInst.Length);
        Assert.Equal(Document(PromptName.Instructions).Measure.Length, Document(PromptName.Rules).Measure.Length);
    }

    public static TheoryData<PromptName, string, string> Broken => new()
    {
        { PromptName.Instructions, "## 核心\n" + new string('核', 2600), "instructions.md" },
        { PromptName.Rules, "## Worth recording\n" + string.Concat(Enumerable.Range(1, 11).Select(i => $"- 条目 {i}\n")), "rules.md" },
        { PromptName.Resident, "外壳\n\n## mainline\n旧节名\n", "resident.md" },
        { PromptName.Resident, new string('长', 1501), "resident.md" },
        { PromptName.Skill, "---\nname: mine\n---\n", "skill.md" },
        { PromptName.Skill, new string('写', 3001), "skill.md" },
    };

    [Theory]
    [MemberData(nameof(Broken))]
    public async Task Every_refusal_of_a_save_matches_check_and_writes_no_file(PromptName name, string text, string fileName)
    {
        var check = Service.Settings.CheckPrompt(name, text);

        var error = await Assert.ThrowsAsync<TacitException>(() => Service.Settings.SavePromptAsync(name, null, text));

        Assert.Equal(TacitError.PromptRejected, error.Error);
        Assert.NotEmpty(check.Problems);
        Assert.Equal(error.Problems!.Select(problem => problem.Message), check.Problems);
        Assert.All(error.Problems!, problem => Assert.Equal(fileName, problem.Path));
        Assert.False(File.Exists(FileOf(fileName)));
    }
}
