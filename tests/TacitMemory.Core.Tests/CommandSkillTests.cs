using System.Reflection;
using System.Text.RegularExpressions;
using TacitMemory.Core.Consolidation;
using TacitMemory.Core.Show;

namespace TacitMemory.Core.Tests;

public sealed class CommandSkillTests : CoreTestBase
{
    public CommandSkillTests() => InitReady();

    private string SkillFile(string name) => Path.Combine(Home.TacitHome, "skills", name, "SKILL.md");

    [Theory]
    [InlineData("tacit-remember")]
    [InlineData("tacit-consolidate")]
    public void Generation_writes_a_memory_command_the_model_may_not_invoke_on_its_own(string name)
    {
        var result = Home.Tacit().GenerateSkills();

        Assert.True(Assert.Single(result.Skills, skill => skill.Name == name).Written);
        var text = File.ReadAllText(SkillFile(name));
        Assert.StartsWith("---\n", text, StringComparison.Ordinal);
        var frontmatter = text[4..text.IndexOf("\n---\n", 4, StringComparison.Ordinal)];
        Assert.Contains($"name: {name}\n", frontmatter + "\n", StringComparison.Ordinal);
        Assert.Contains("disable-model-invocation: true", frontmatter, StringComparison.Ordinal);
        var description = Regex.Match(frontmatter, "^description: \"(.*)\"$", RegexOptions.Multiline).Groups[1].Value;
        Assert.InRange(description.Length, 1, 160);
    }

    [Fact]
    public async Task Startup_writes_all_skills_skips_unchanged_rewrites_and_ignores_memory_content()
    {
        var service = Service;
        Assert.True(File.Exists(SkillFile("tacit-memory")));
        Assert.True(File.Exists(SkillFile("tacit-remember")));
        Assert.True(File.Exists(SkillFile("tacit-consolidate")));

        var tacit = Home.Tacit();
        var old = new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        foreach (var name in new[] { "tacit-memory", "tacit-remember", "tacit-consolidate" })
            File.SetLastWriteTimeUtc(SkillFile(name), old);

        var again = tacit.GenerateSkills();
        Assert.All(again.Skills, skill =>
        {
            Assert.False(skill.Written);
            Assert.Equal(old, File.GetLastWriteTimeUtc(skill.Path));
        });

        var before = File.ReadAllText(SkillFile("tacit-remember"));
        await service.Tools.WriteRecentAsync(new WriteRecentRequest { Text = "写了一条今天的活动" });
        tacit.GenerateSkills();
        Assert.Equal(before, File.ReadAllText(SkillFile("tacit-remember")));
        Assert.DoesNotContain("写了一条今天的活动", before, StringComparison.Ordinal);
    }

    [Fact]
    public void Command_skills_preserve_steps_structure_words_titles_and_language_invariance()
    {
        Home.Tacit().GenerateSkills();
        var remember = File.ReadAllText(SkillFile("tacit-remember"));
        Assert.Contains("\n5. List what you wrote, one line each", remember, StringComparison.Ordinal);
        Assert.DoesNotContain("\n6. ", remember, StringComparison.Ordinal);
        Assert.DoesNotContain("workstreams.md", remember, StringComparison.OrdinalIgnoreCase);

        var consolidate = File.ReadAllText(SkillFile("tacit-consolidate"));
        var resource = consolidate.IndexOf("tacit://consolidation-report", StringComparison.Ordinal);
        Assert.True(resource >= 0 && resource < consolidate.IndexOf("## Steps\n", StringComparison.Ordinal));
        Assert.Contains("tacit serve", consolidate, StringComparison.Ordinal);

        var position = 0;
        for (var step = 1; step <= 6; step++)
        {
            var found = consolidate.IndexOf($"\n{step}. ", position, StringComparison.Ordinal);
            Assert.True(found >= 0, $"step {step} is missing or out of order");
            position = found;
        }
        Assert.DoesNotContain("\n7. ", consolidate, StringComparison.Ordinal);
        Assert.Contains("consolidate:", consolidate, StringComparison.Ordinal);
        Assert.Contains("--allow-empty", consolidate, StringComparison.Ordinal);
        Assert.Contains("YYYY-Www", consolidate, StringComparison.Ordinal);
        Assert.DoesNotMatch(new Regex(@"\b\d{4}-\d{2}-\d{2}\b"), consolidate);
        Assert.DoesNotMatch(new Regex(@"\b\d{4}-W\d{2}\b"), consolidate);

        var titles = typeof(ConsolidationTitles).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.FieldType == typeof(string))
            .Select(field => (string)field.GetValue(null)!)
            .ToList();
        Assert.Equal(16, titles.Count);
        foreach (var title in titles)
            Assert.Contains(title, consolidate, StringComparison.Ordinal);

        foreach (var marker in new[]
        {
            "## Domain:", "\nTrigger: ", "## Candidates\n", "Belongs to:", "\nScope:",
            "## Rejection list\n", "rejected quote「", "## Workstream\n", "\nBackground:",
            "\nRecent:", "## Summary\n- YYYY-Www：",
        })
            Assert.Contains(marker, consolidate, StringComparison.Ordinal);

        using var english = new TestHome();
        english.InitReady(language: MemoryLanguage.En);
        english.Tacit().GenerateSkills();
        foreach (var name in new[] { "tacit-memory", "tacit-consolidate" })
            Assert.Equal(File.ReadAllText(SkillFile(name)), File.ReadAllText(Path.Combine(english.TacitHome, "skills", name, "SKILL.md")));
        Assert.Contains("## Lesson\n", File.ReadAllText(SkillFile("tacit-memory")), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ShowTarget.Remember, "tacit-remember")]
    [InlineData(ShowTarget.Consolidation, "tacit-consolidate")]
    public async Task Show_prints_a_memory_command_as_written_and_has_no_built_in_default(ShowTarget target, string name)
    {
        var tacit = Home.Tacit();
        tacit.GenerateSkills();

        var result = await tacit.ShowAsync(target);

        var part = Assert.Single(result.Parts);
        Assert.Equal(ShowSource.Code, part.Source);
        Assert.Equal(File.ReadAllText(SkillFile(name)).TrimEnd('\n'), part.Text);
        var refused = await Assert.ThrowsAsync<TacitException>(() => tacit.ShowAsync(target, useDefault: true));
        Assert.Equal(TacitError.NoBuiltInText, refused.Error);
    }
}
