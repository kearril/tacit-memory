using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text.RegularExpressions;
using TacitMemory.Core.Skills;
using TacitMemory.Core.Upkeep;

namespace TacitMemory.Core.Tests;

public sealed class MemorySkillTests : IDisposable
{
    private const int PromptLimit = 3000;

    private readonly TestHome _home = TestHome.WithManualSources();
    private readonly ConcurrentQueue<string> _notices = new();

    public MemorySkillTests() => _home.InitReady();

    public void Dispose() => _home.Dispose();

    private string Prompts => Path.Combine(_home.TacitHome, "prompts");
    private string SkillPrompt => Path.Combine(Prompts, "skill.md");
    private string SkillFile => Path.Combine(_home.TacitHome, "skills", "tacit-memory", "SKILL.md");

    private MemoryService Open() => _home.Tacit().OpenService(_notices.Enqueue, NullLoggerFactory.Instance);
    private static GeneratedSkill Memory(SkillResult result) => Assert.Single(result.Skills, skill => skill.Name == "tacit-memory");
    private static int Count(string text, string value) => Regex.Matches(text, Regex.Escape(value)).Count;

    [Fact]
    public void Startup_generates_memory_skill_with_frontmatter_examples_and_activity_pairs()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SkillFile)!);
        File.WriteAllText(SkillFile, "stale content\n");

        using var service = Open();
        var text = File.ReadAllText(SkillFile);

        Assert.DoesNotContain("stale content", text, StringComparison.Ordinal);
        Assert.StartsWith("---\nname: tacit-memory\n", text, StringComparison.Ordinal);
        var frontmatterEnd = text.IndexOf("\n---\n", 4, StringComparison.Ordinal);
        Assert.True(frontmatterEnd > 0);
        Assert.Contains("<!--", text[(frontmatterEnd + 5)..], StringComparison.Ordinal);

        var description = Regex.Match(text, "^description: \"(.*)\"$", RegexOptions.Multiline).Groups[1].Value;
        Assert.True(description.Length <= 160, $"description is {description.Length} characters");
        Assert.Contains("write_", description[..Math.Min(100, description.Length)], StringComparison.Ordinal);

        Assert.Equal(4, Count(text, "<example type="));
        Assert.Equal(4, Count(text, "</example>"));
        foreach (var type in new[] { "incident", "decision", "entity", "work" })
            Assert.Contains($"<example type=\"{type}\">", text, StringComparison.Ordinal);

        foreach (var language in new[] { "zh", "en" })
            Assert.Equal(1, Count(text, $"<pair language=\"{language}\">"));
        Assert.Equal(2, Count(text, "</pair>"));
        Assert.Equal(2, Count(text, "\nBad: "));
        Assert.Equal(2, Count(text, "\nGood: "));
        Assert.DoesNotContain("## User conventions", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Skill_prompt_appends_user_conventions_skips_blank_and_accepts_limit()
    {
        var tacit = _home.Tacit();
        Assert.True(Memory(tacit.GenerateSkills()).Written);
        File.Delete(SkillFile);
        Assert.True(Memory(tacit.GenerateSkills()).Written);

        Directory.CreateDirectory(Prompts);
        File.WriteAllText(SkillPrompt, "  \n\n");
        tacit.GenerateSkills();
        Assert.DoesNotContain("## User conventions", File.ReadAllText(SkillFile), StringComparison.Ordinal);

        File.WriteAllText(SkillPrompt, "- 页面标题统一用中文\n");
        Assert.True(Memory(tacit.GenerateSkills()).Written);
        var text = File.ReadAllText(SkillFile);
        Assert.Equal(1, Count(text, "## User conventions"));
        Assert.True(text.IndexOf("## User conventions", StringComparison.Ordinal) < text.IndexOf("- 页面标题统一用中文", StringComparison.Ordinal));
        Assert.EndsWith("- 页面标题统一用中文\n", text, StringComparison.Ordinal);

        File.WriteAllText(SkillPrompt, new string('长', PromptLimit));
        Assert.True(Memory(tacit.GenerateSkills()).Written);
    }

    [Theory]
    [InlineData("---\nname: 别的名字\ndescription: 别的描述\n---\n- 规则\n")]
    [InlineData("OVER_LIMIT")]
    public void Invalid_skill_prompt_refuses_config_load_and_startup(string content)
    {
        Directory.CreateDirectory(Prompts);
        File.WriteAllText(SkillPrompt, content == "OVER_LIMIT" ? new string('长', PromptLimit + 1) : content);

        var error = Assert.Throws<TacitException>(() => _home.Tacit().LoadConfig());

        Assert.Equal(TacitError.PromptInvalid, error.Error);
        Assert.Contains("skill.md", error.Message, StringComparison.Ordinal);
        Assert.Throws<TacitException>(() => Open());
    }

    [Fact]
    public async Task Live_skill_prompt_edit_regenerates_keeps_previous_on_invalid_and_retries_locked_file()
    {
        Directory.CreateDirectory(Prompts);
        File.WriteAllText(SkillPrompt, "- 旧的约定\n");
        using var service = Open();

        // Reload replacement is refused while a reader holds SKILL.md open.
        using (new FileStream(SkillFile, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            File.WriteAllText(SkillPrompt, "- 锁定期间的新约定\n");
            _home.Sources!.PromptsChanged();
            await service.SettledAsync();
        }
        _home.Clock.Elapse(DerivedUpkeep.Debounce);
        await service.SettledAsync();
        Assert.Contains("- 锁定期间的新约定", File.ReadAllText(SkillFile));

        File.WriteAllText(SkillPrompt, "- 新的写法约定\n");
        _home.Sources!.PromptsChanged();
        await service.SettledAsync();
        Assert.Contains("- 新的写法约定", File.ReadAllText(SkillFile));

        File.WriteAllText(SkillPrompt, "---\nname: 别的名字\n---\n- 不可用\n");
        _home.Sources!.PromptsChanged();
        await service.SettledAsync();
        Assert.Contains(_notices, notice => notice.Contains("skill.md", StringComparison.Ordinal));
        var kept = File.ReadAllText(SkillFile);
        Assert.Contains("- 新的写法约定", kept, StringComparison.Ordinal);
        Assert.DoesNotContain("- 不可用", kept, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_backup_zip_does_not_hold_the_generated_skill()
    {
        using var service = Open();
        Assert.True(File.Exists(SkillFile));

        await service.Tools.WritePageAsync(new WritePageRequest
        {
            Op = "create",
            Type = ToolValues.PageTypes.Work,
            Page = "tacit-memory/skill-backup",
            Title = "技能备份",
            Aliases = ["技能备份别名一", "技能备份别名二"],
            Sections = [new("现象", "用于检查备份内容。")],
        });
        await service.SettledAsync();

        var backup = Path.Combine(_home.TacitHome, "backups", $"auto-{TestHome.Today:yyyy-MM-dd}.zip");
        using var archive = ZipFile.OpenRead(backup);
        Assert.DoesNotContain(archive.Entries.Select(entry => entry.FullName), name => name.StartsWith("skills/", StringComparison.Ordinal));
    }
}
