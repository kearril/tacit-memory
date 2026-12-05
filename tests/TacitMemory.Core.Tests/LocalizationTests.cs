using System.Reflection;
using TacitMemory.Core.Localization;
using TacitMemory.Core.Pages;
using TacitMemory.Core.Show;

namespace TacitMemory.Core.Tests;

public sealed class LocalizationTests
{
    public static TheoryData<string> Texts() => [.. LocalizedTexts.In(typeof(Localized).Assembly).Select(entry => entry.Name)];

    private static IEnumerable<string> StructureWordsIn() =>
        typeof(StructureWords).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.Name != nameof(StructureWords.Separator))
            .Select(field => (string)field.GetValue(null)!);

    [Theory]
    [MemberData(nameof(Texts))]
    public void Both_translations_are_present_and_take_the_same_placeholders(string name) =>
        LocalizedTexts.AssertTranslated(LocalizedTexts.In(typeof(Localized).Assembly).Single(entry => entry.Name == name).Text);

    [Fact]
    public void Structure_words_are_distinct_and_page_parser_uses_english_section_names_only()
    {
        var words = StructureWordsIn().Select(word => word.Trim()).ToList();
        Assert.Equal(words.Count, words.Distinct(StringComparer.OrdinalIgnoreCase).Count());

        var english = PageDocument.Parse("## Leftovers\n- a\n\n## overturned\n- b\n", hasBom: false, "page");
        var chinese = PageDocument.Parse("## 遗留\n- a\n\n## 推翻记录\n- b\n", hasBom: false, "page");
        Assert.Equal("Leftovers", english.Leftovers?.Name);
        Assert.Equal("overturned", english.Overturned?.Name);
        Assert.Null(chinese.Leftovers);
        Assert.Null(chinese.Overturned);
    }

    [Theory]
    [InlineData(MemoryLanguage.Zh)]
    [InlineData(MemoryLanguage.En)]
    public async Task Init_headings_criteria_and_resident_machine_label_use_english_structure_words(MemoryLanguage language)
    {
        using var home = new TestHome();
        var result = await home.Tacit().InitAsync(new InitRequest { Language = language });
        var words = StructureWordsIn().ToHashSet();

        var files = new[] { "persona.md", "candidates.md", "workstreams.md" }.Select(name => Path.Combine(result.MemoryPath, name));
        var criteria = (await home.Tacit().ShowAsync(ShowTarget.Rules, useDefault: true)).Report.Split('\n');
        var headings = files.SelectMany(File.ReadLines).Concat(criteria).Where(line => line.StartsWith('#')).ToList();
        Assert.NotEmpty(headings);
        Assert.All(headings, heading => Assert.Contains(heading.TrimStart('#', ' '), words));

        home.Bind();
        var agents = File.ReadAllText(Path.Combine(home.UserHome, ".omp", "agent", "AGENTS.md"));
        Assert.Contains($"<user_memory>\n{StructureWords.Machine}: test-machine\n", agents);
    }
}
