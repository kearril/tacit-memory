using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text.RegularExpressions;
using TacitMemory.Core.Show;

namespace TacitMemory.Core.Tests;

public sealed class PromptDocumentTests : IDisposable
{
    private const int FixedLimit = 3000;
    private static readonly Uri Endpoint = new("http://127.0.0.1:18888/mcp");

    private readonly TestHome _home = TestHome.WithManualSources();
    private readonly ConcurrentQueue<string> _notices = new();

    public PromptDocumentTests() => _home.InitReady();

    public void Dispose() => _home.Dispose();

    private string Prompts => Path.Combine(_home.TacitHome, "prompts");
    private string FileOf(string name) => Path.Combine(Prompts, name);
    private string InstructionsMd => FileOf("instructions.md");

    private MemoryService Open() => _home.Tacit().OpenService(_notices.Enqueue, NullLoggerFactory.Instance);
    private static int Count(string text, string value) => Regex.Matches(text, Regex.Escape(value)).Count;

    [Fact]
    public async Task Init_writes_no_prompt_files_ignores_legacy_rules_and_uses_built_in_defaults()
    {
        using var fresh = new TestHome();
        await fresh.Tacit().InitAsync(new InitRequest { Language = MemoryLanguage.Zh });
        Assert.True(Directory.Exists(Path.Combine(fresh.TacitHome, "prompts")));
        Assert.False(File.Exists(Path.Combine(fresh.TacitHome, "prompts", "rules.md")));
        Assert.False(File.Exists(Path.Combine(fresh.TacitHome, "rules.md")));
        Assert.False(File.Exists(Path.Combine(fresh.TacitHome, "prompts", "instructions.md")));

        File.WriteAllText(Path.Combine(_home.TacitHome, "rules.md"), "## Worth recording\n- 旧位置的条目\n");
        Assert.Null(_home.Tacit().LoadConfig().Prompts.Rules);

        foreach (var language in new[] { MemoryLanguage.Zh, MemoryLanguage.En })
        {
            using var langHome = new TestHome();
            langHome.InitReady(language: language);
            using var langSvc = langHome.Tacit().OpenService(_ => { }, NullLoggerFactory.Instance);
            var text = await langSvc.Tools.ServerInstructionsAsync();

            Assert.Contains("## Worth recording\n- The user corrects or interrupts the agent\n", text);
            Assert.Contains("## Not recorded\n- Routine coding, typo fixes and log reading\n", text);
            Assert.DoesNotContain("<!--", text);
            Assert.False(File.Exists(Path.Combine(langHome.TacitHome, "prompts", "rules.md")));
            var core = text.IndexOf("## Write\n", StringComparison.Ordinal);
            var general = text.IndexOf("read the `tacit-memory` skill", StringComparison.Ordinal);
            var lang = text.IndexOf("## Language", StringComparison.Ordinal);
            Assert.True(core >= 0 && core < general && general < lang, text);
            Assert.Equal(1, Count(text, "tacit-memory"));
        }
    }

    [Fact]
    public async Task Instructions_md_replaces_policy_strips_full_line_comments_and_ignores_language()
    {
        Directory.CreateDirectory(Prompts);
        File.WriteAllText(InstructionsMd,
            "## 核心规则\n<!-- 给改写者看的注释 -->\n- 可见的规则一条\n<!--\n多行的注释\n-->\n<!-- n --> - 规则甲\n- 规则乙\n<!-- x -->\n- 规则丙\n");
        using var service = Open();
        var text = await service.Tools.ServerInstructionsAsync();

        Assert.StartsWith("TacitMemory is the user's personal memory across sessions.", text);
        Assert.Contains("## 核心规则\n- 可见的规则一条\n", text);
        Assert.Contains("- 规则甲\n- 规则乙\n- 规则丙\n", text);
        Assert.DoesNotContain("## Recall", text);
        Assert.DoesNotContain("## Write\n", text);
        Assert.DoesNotContain("给改写者看的注释", text);
        Assert.DoesNotContain("多行的注释", text);
        Assert.DoesNotContain("<!-- x -->", text);
        Assert.Contains("tacit-memory", text);
        Assert.Contains("## Language", text);
        Assert.Contains("## Worth recording", text);

        using var english = new TestHome();
        english.InitReady(language: MemoryLanguage.En);
        Directory.CreateDirectory(Path.Combine(english.TacitHome, "prompts"));
        File.WriteAllText(Path.Combine(english.TacitHome, "prompts", "instructions.md"), "## 核心\n- 用中文写的规则\n");
        using var enSvc = english.Tacit().OpenService(_ => { }, NullLoggerFactory.Instance);
        Assert.Contains("- 用中文写的规则", await enSvc.Tools.ServerInstructionsAsync());
    }

    [Fact]
    public void Over_limit_prompt_refuses_startup_naming_only_existing_files()
    {
        Directory.CreateDirectory(Prompts);
        File.WriteAllText(InstructionsMd, "## 核心\n" + new string('长', 2600) + "\n");
        var instErr = Assert.Throws<TacitException>(() => Open());
        Assert.Equal(TacitError.PromptInvalid, instErr.Error);
        Assert.Contains(InstructionsMd, instErr.Message);
        Assert.DoesNotContain("rules.md", instErr.Message);
        var match = Regex.Match(instErr.Message, @"共 (\d+) 字符.*超出 (\d+) 字符");
        Assert.True(match.Success, instErr.Message);
        Assert.Equal(int.Parse(match.Groups[1].Value) - FixedLimit, int.Parse(match.Groups[2].Value));

        File.Delete(InstructionsMd);
        File.WriteAllText(FileOf("rules.md"), "## Worth recording\n" + string.Concat(Enumerable.Repeat($"- {new string('长', 200)}\n", 10)));
        var rulesErr = Assert.Throws<TacitException>(() => Open());
        Assert.Contains(FileOf("rules.md"), rulesErr.Message);
        Assert.DoesNotContain("instructions.md", rulesErr.Message);
    }

    [Fact]
    public async Task Live_prompt_lifecycle_views_hashes_unrelated_files_and_backup_inclusion()
    {
        using var service = Open();
        var initialDocs = service.Settings.Prompts().Documents;
        Assert.Equal((await _home.Tacit().ShowAsync(ShowTarget.Instructions, useDefault: true)).Report, initialDocs[0].Text);
        Assert.Equal((await _home.Tacit().ShowAsync(ShowTarget.Rules, useDefault: true)).Report, initialDocs[1].Text);
        Assert.Equal((await _home.Tacit().ShowAsync(ShowTarget.Resident, useDefault: true)).Report, initialDocs[2].Text);
        Assert.Equal("", initialDocs[3].Text);
        Assert.True(initialDocs[1].BuiltIn);
        Assert.Null(initialDocs[1].Hash);

        var cachedBefore = await service.Tools.ServerInstructionsAsync();
        File.WriteAllText(Path.Combine(_home.TacitHome, "unrelated.txt"), "not a prompt");
        await Task.Delay(700);
        Assert.Same(cachedBefore, await service.Tools.ServerInstructionsAsync());

        Directory.CreateDirectory(Prompts);
        File.WriteAllText(InstructionsMd, "## 核心\n- 新写的核心规则\n");
        File.WriteAllText(FileOf("rules.md"), "## Worth recording\n- 自定义的标准\n");
        _home.Sources!.PromptsChanged();
        await service.SettledAsync();
        var updated = await service.Tools.ServerInstructionsAsync();
        Assert.Contains("- 新写的核心规则", updated);
        Assert.Contains("- 自定义的标准", updated);

        var firstRules = service.Settings.Prompts().Documents.Single(d => d.Name == PromptName.Rules);
        File.WriteAllText(FileOf("rules.md"), "## Worth recording\n- 改过的标准\n");
        var secondRules = service.Settings.Prompts().Documents.Single(d => d.Name == PromptName.Rules);
        Assert.False(firstRules.BuiltIn);
        Assert.NotNull(firstRules.Hash);
        Assert.NotEqual(firstRules.Hash, secondRules.Hash);

        await service.Tools.WritePageAsync(new WritePageRequest
        {
            Op = "create",
            Type = ToolValues.PageTypes.Work,
            Page = "tacit-memory/prompt-backup",
            Title = "提示词备份",
            Aliases = ["提示词备份别名一", "提示词备份别名二"],
            Sections = [new("现象", "用于检查备份内容。")],
        });
        await service.SettledAsync();
        using (var archive = ZipFile.OpenRead(Path.Combine(_home.TacitHome, "backups", $"auto-{TestHome.Today:yyyy-MM-dd}.zip")))
            Assert.Contains("prompts/instructions.md", archive.Entries.Select(e => e.FullName));

        var beforeBroken = await service.Tools.ServerInstructionsAsync();
        File.WriteAllText(InstructionsMd, "## 核心\n" + new string('长', 2600) + "\n");
        _home.Sources.PromptsChanged();
        await service.SettledAsync();
        Assert.Contains(_notices, notice => notice.Contains("instructions.md", StringComparison.Ordinal));
        Assert.Equal(beforeBroken, await service.Tools.ServerInstructionsAsync());

        File.Delete(InstructionsMd);
        File.Delete(FileOf("rules.md"));
        _home.Sources.PromptsChanged();
        await service.SettledAsync();
        var restored = await service.Tools.ServerInstructionsAsync();
        Assert.Contains("## Recall", restored);
        Assert.Contains("- The user corrects or interrupts the agent", restored);
        Assert.False(File.Exists(FileOf("rules.md")));
    }

    [Fact]
    public async Task Broken_prompt_while_running_reports_problem_in_view_and_status_and_clears_on_fix_save_or_restore()
    {
        using var service = Open();
        string? ProblemOf(PromptName name) => service.Settings.Prompts().Documents.Single(d => d.Name == name).Problem;

        Assert.Null((await service.Reports.StatusAsync(Endpoint)).Prompts);

        File.WriteAllText(FileOf("resident.md"), "外壳\n\n## mainline\n旧节名\n");
        _home.Sources!.PromptsChanged();
        await service.SettledAsync();
        var resident = service.Settings.Prompts().Documents.Single(d => d.Name == PromptName.Resident);
        Assert.Contains("mainline", resident.Problem);
        Assert.Equal("外壳\n\n## mainline\n旧节名\n", resident.Text);
        Assert.Null(ProblemOf(PromptName.Skill));

        var promptsStatus = Assert.IsType<PromptsStatus>((await service.Reports.StatusAsync(Endpoint)).Prompts);
        Assert.Equal("提示词文档有误", promptsStatus.Title);
        Assert.Equal(PromptName.Resident, Assert.Single(promptsStatus.Items).Name);
        Assert.StartsWith("prompts/resident.md 有误，服务正在使用上一版：", Assert.Single(promptsStatus.Lines));
        Assert.Equal([StatusLevel.Attention], ((IStatusColumn)promptsStatus).LineLevels());

        var restored = await service.Settings.RestorePromptDefaultAsync(PromptName.Resident);
        Assert.Null(restored.Document.Problem);
        Assert.Null(ProblemOf(PromptName.Resident));

        File.WriteAllText(InstructionsMd, "## 核心\n" + new string('核', 3000));
        _home.Sources.PromptsChanged();
        await service.SettledAsync();
        Assert.NotNull(ProblemOf(PromptName.Instructions));
        Assert.Equal(ProblemOf(PromptName.Instructions), ProblemOf(PromptName.Rules));
        Assert.Matches(@"超出 \d+ 字符", ProblemOf(PromptName.Rules));
        Assert.Contains("## Recall", await service.Tools.ServerInstructionsAsync());
        File.Delete(InstructionsMd);
        _home.Sources.PromptsChanged();
        await service.SettledAsync();

        File.WriteAllText(FileOf("skill.md"), "---\nname: mine\n---\n");
        _home.Sources.PromptsChanged();
        await service.SettledAsync();
        Assert.NotNull(ProblemOf(PromptName.Skill));
        File.WriteAllText(FileOf("skill.md"), "页面标题用中文。\n");
        _home.Sources.PromptsChanged();
        await service.SettledAsync();
        Assert.Null(ProblemOf(PromptName.Skill));

        File.WriteAllText(FileOf("skill.md"), "---\nname: mine\n---\n");
        _home.Sources.PromptsChanged();
        await service.SettledAsync();
        var hash = service.Settings.Prompts().Documents.Single(d => d.Name == PromptName.Skill).Hash;
        var saved = await service.Settings.SavePromptAsync(PromptName.Skill, hash, "页面标题用中文。\n");
        Assert.Null(saved.Document.Problem);
        Assert.Null(ProblemOf(PromptName.Skill));
    }
}
