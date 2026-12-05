using TacitMemory.Core.Show;

namespace TacitMemory.Core.Tests;

public sealed class ShowTests : CoreTestBase
{
    public ShowTests() => InitReady();

    private string Prompts => Path.Combine(Home.TacitHome, "prompts");
    private static ShowPart Part(ShowResult result, string key) => result.Parts.Single(part => part.Key == key);
    private static bool IsCjk(char character) => character is >= '\u4e00' and <= '\u9fff';

    [Fact]
    public async Task Show_instructions_reports_parts_lengths_overrides_defaults_and_recent_activity()
    {
        var tacit = Home.Tacit();
        var initial = await tacit.ShowAsync(ShowTarget.Instructions);

        Assert.Equal(ShowSource.Code, Part(initial, "opening").Source);
        Assert.Equal(ShowSource.BuiltInDefault, Part(initial, "instructions").Source);
        Assert.Equal(ShowSource.Code, Part(initial, "general").Source);
        Assert.Equal(ShowSource.Code, Part(initial, "language").Source);
        Assert.Equal(ShowSource.BuiltInDefault, Part(initial, "criteria").Source);
        Assert.Null(Part(initial, "criteria").Path);
        Assert.Equal(3000, initial.Fixed!.Limit);
        Assert.Equal(4000, initial.Whole!.Limit);
        Assert.True(initial.Fixed.Length <= 2700, $"built-in fixed part is {initial.Fixed.Length} chars");
        Assert.True(initial.Whole.Length >= initial.Fixed.Length && initial.Whole.Length <= initial.Whole.Limit);
        var heading = initial.Report.Split('\n')[0];
        Assert.Contains($"{initial.Fixed.Length}/3000", heading);
        Assert.Contains($"{initial.Whole.Length}/4000", heading);
        Assert.DoesNotContain("## Status", initial.Report);
        Assert.DoesNotContain("Unavailable auxiliary models", initial.Report);

        var defaults = await tacit.ShowAsync(ShowTarget.Instructions, useDefault: true);
        Assert.Equal(defaults.Report, Assert.Single(defaults.Parts).Text);
        Assert.Contains("<!--", defaults.Report);
        Assert.StartsWith("## Using memory", defaults.Report);
        Assert.Null(defaults.Fixed);
        var usingMemory = defaults.Report.IndexOf("## Using memory", StringComparison.Ordinal);
        var recall = defaults.Report.IndexOf("## Recall", StringComparison.Ordinal);
        var write = defaults.Report.IndexOf("## Write", StringComparison.Ordinal);
        Assert.True(0 <= usingMemory && usingMemory < recall && recall < write);

        Directory.CreateDirectory(Prompts);
        var instructionsPath = Path.Combine(Prompts, "instructions.md");
        File.WriteAllText(instructionsPath, defaults.Report);
        var roundTripped = Part(await tacit.ShowAsync(ShowTarget.Instructions), "instructions");
        Assert.Equal(ShowSource.UserFile, roundTripped.Source);
        Assert.Equal(Part(initial, "instructions").Text, roundTripped.Text);

        File.WriteAllText(instructionsPath, "<!-- editor note -->\n## Custom\n- A custom rule.\n");
        File.WriteAllText(Path.Combine(Prompts, "rules.md"), "## Worth recording\n- 自定义的标准\n");
        WriteMemoryFile("recent/2026-11.md", "## 2026-11-02\n- [tacit-memory] 今天的事\n");
        Directory.CreateDirectory(Path.Combine(Memory, "pages", "tacit-memory"));

        var custom = await tacit.ShowAsync(ShowTarget.Instructions);
        var customInst = Part(custom, "instructions");
        Assert.Equal(ShowSource.UserFile, customInst.Source);
        Assert.Equal(instructionsPath, customInst.Path);
        Assert.Contains("## Custom", customInst.Text);
        Assert.DoesNotContain("editor note", custom.Report);
        Assert.Equal(custom.Fixed!.Length, customInst.Text.Length
            + Part(custom, "opening").Text.Length + Part(custom, "general").Text.Length
            + Part(custom, "language").Text.Length + Part(custom, "criteria").Text.Length + 4 * 2);
        var customCriteria = Part(custom, "criteria");
        Assert.Equal(ShowSource.UserFile, customCriteria.Source);
        Assert.Equal(Path.Combine(Prompts, "rules.md"), customCriteria.Path);
        Assert.Contains("- 自定义的标准", customCriteria.Text);
        Assert.StartsWith("<recent_activity days=\"7\">\n- 2026-11-02 [tacit-memory] 今天的事\n</recent_activity>", Part(custom, "recent").Text);
        Assert.DoesNotContain("## Workstreams", custom.Report);
    }

    [Fact]
    public async Task Show_rules_reports_built_in_user_file_and_language_invariant_defaults()
    {
        var tacit = Home.Tacit();
        var builtIn = await tacit.ShowAsync(ShowTarget.Rules);
        var criteria = Part(builtIn, "criteria");
        Assert.Equal(ShowSource.BuiltInDefault, criteria.Source);
        Assert.Null(criteria.Path);
        Assert.StartsWith("## Worth recording\n- The user corrects or interrupts the agent\n", criteria.Text);
        Assert.Contains("\n## Not recorded\n", criteria.Text);
        var heading = builtIn.Report.Split('\n')[0];
        Assert.Contains("内置默认", heading);
        Assert.Contains("5/10", heading);
        Assert.Contains("3/10", heading);
        Assert.EndsWith(criteria.Text, builtIn.Report);

        var defaultZh = await tacit.ShowAsync(ShowTarget.Rules, useDefault: true);
        Assert.StartsWith("## Worth recording\n- The user corrects or interrupts the agent\n", defaultZh.Report);
        Assert.Equal(ShowSource.BuiltInDefault, Part(defaultZh, "text").Source);

        var beforeCriteria = Part(await tacit.ShowAsync(ShowTarget.Instructions), "criteria").Text;
        Directory.CreateDirectory(Prompts);
        var rulesPath = Path.Combine(Prompts, "rules.md");
        File.WriteAllText(rulesPath, defaultZh.Report);
        Assert.Equal(beforeCriteria, Part(await tacit.ShowAsync(ShowTarget.Instructions), "criteria").Text);

        File.WriteAllText(rulesPath, "## Worth recording\n- 自定义的标准\n  续行不算条目\n\n## Not recorded\n- 日常闲聊\n");
        var custom = await tacit.ShowAsync(ShowTarget.Rules);
        var customPart = Part(custom, "criteria");
        Assert.Equal(ShowSource.UserFile, customPart.Source);
        Assert.Equal(rulesPath, customPart.Path);
        Assert.Equal("## Worth recording\n- 自定义的标准\n\n## Not recorded\n- 日常闲聊", customPart.Text);
        Assert.Contains(rulesPath, custom.Report.Split('\n')[0]);
        Assert.Contains("1/10", custom.Report.Split('\n')[0]);

        File.WriteAllText(Path.Combine(Home.TacitHome, "config.yaml"), $"{TestHome.Models}language: en\n");
        Assert.Equal(defaultZh.Report, (await tacit.ShowAsync(ShowTarget.Rules, useDefault: true)).Report);
    }

    [Fact]
    public async Task Show_resident_reports_built_in_round_trip_partial_file_and_raw_length()
    {
        var tacit = Home.Tacit();
        var builtIn = await tacit.ShowAsync(ShowTarget.Resident);
        Assert.Equal(ShowSource.BuiltInDefault, Part(builtIn, "shell").Source);
        foreach (var key in new[] { "red_lines", "preferences", "situational_rules", "workstreams" })
            Assert.False(string.IsNullOrWhiteSpace(Part(builtIn, key).Text));
        Assert.DoesNotContain(builtIn.Parts, part => part.Key is "recent_weeks" or "projects");
        Assert.Equal(1500, builtIn.Whole!.Limit);
        Assert.Equal(builtIn.Whole.Length, builtIn.Report.Split("\n\n", 2)[1].Length);
        Assert.Contains($"{builtIn.Whole.Length}/1500", builtIn.Report.Split('\n')[0]);

        Directory.CreateDirectory(Prompts);
        var path = Path.Combine(Prompts, "resident.md");
        File.WriteAllText(path, (await tacit.ShowAsync(ShowTarget.Resident, useDefault: true)).Report);
        var saved = await tacit.ShowAsync(ShowTarget.Resident);
        Assert.Equal(ShowSource.UserFile, Part(saved, "shell").Source);
        foreach (var key in new[] { "shell", "red_lines", "working_rules", "preferences", "profile" })
            Assert.Equal(Part(builtIn, key).Text, Part(saved, key).Text);
        Assert.Equal(builtIn.Whole.Length, saved.Whole!.Length);

        var raw = "Shell text.\n\n## profile\nFacts only.\n" + new string('\n', 300);
        File.WriteAllText(path, raw);
        var partial = await tacit.ShowAsync(ShowTarget.Resident);
        Assert.Equal("", Part(partial, "red_lines").Text);
        Assert.Equal("Facts only.", Part(partial, "profile").Text);
        Assert.DoesNotContain("## red_lines", partial.Report);
        Assert.Equal(raw.Length, partial.Whole!.Length);
        Assert.Contains($"{raw.Length}/", partial.Report);
    }

    [Fact]
    public async Task Show_skill_reports_system_default_and_user_conventions()
    {
        var tacit = Home.Tacit();
        var full = await tacit.ShowAsync(ShowTarget.Skill);
        var defaults = await tacit.ShowAsync(ShowTarget.Skill, useDefault: true);

        Assert.Equal(["system"], full.Parts.Select(part => part.Key));
        Assert.Contains("\n\n---\nname: tacit-memory\n", full.Report);
        Assert.Matches(@"(?m)^# \S", full.Report);
        Assert.DoesNotContain("## User conventions", full.Report);
        Assert.Equal(Part(full, "system").Text, defaults.Report);
        Assert.DoesNotContain("name: tacit-memory", defaults.Report);

        Directory.CreateDirectory(Prompts);
        var skillPath = Path.Combine(Prompts, "skill.md");
        File.WriteAllText(skillPath, "Use Chinese page titles.");
        var withConventions = await tacit.ShowAsync(ShowTarget.Skill);
        var conventions = Part(withConventions, "conventions");
        Assert.Equal(ShowSource.UserFile, conventions.Source);
        Assert.Equal(skillPath, conventions.Path);
        Assert.Equal(3000, conventions.Limit);
        Assert.Equal("Use Chinese page titles.", conventions.Text);
        Assert.Contains("## User conventions", withConventions.Report);
        Assert.EndsWith("Use Chinese page titles.", withConventions.Report);
    }

    [Fact]
    public async Task Show_enforces_init_supports_uninitialized_defaults_language_labels_and_tools_listing()
    {
        using var fresh = new TestHome();
        var error = await Assert.ThrowsAsync<TacitException>(() => fresh.Tacit().ShowAsync(ShowTarget.Instructions));
        Assert.Equal(TacitError.NotInitialized, error.Error);
        Assert.False(string.IsNullOrEmpty((await fresh.Tacit().ShowAsync(ShowTarget.Instructions, useDefault: true)).Report));
        Assert.False(string.IsNullOrEmpty((await fresh.Tacit().ShowAsync(ShowTarget.Resident, useDefault: true)).Report));

        using var english = new TestHome();
        english.InitReady(language: MemoryLanguage.En);
        var enResult = await english.Tacit().ShowAsync(ShowTarget.Instructions);
        Assert.Contains($"{enResult.Fixed!.Length}/3000", enResult.Report.Split('\n')[0]);
        Assert.Contains($"{enResult.Whole!.Length}/4000", enResult.Report.Split('\n')[0]);
        Assert.DoesNotContain(enResult.Report, IsCjk);
        Assert.Contains((await Home.Tacit().ShowAsync(ShowTarget.Instructions)).Report, IsCjk);

        var tools = new[]
        {
            new ToolDescription("recall", "Search the memory.", [new ParameterDescription("query", "string", "What to look for.")]),
            new ToolDescription("consolidation", "Report on the memory.", []),
        };
        var listed = Home.Tacit().ShowTools(Home.Tacit().LoadConfig(), tools);
        Assert.Contains("2", listed.Report.Split('\n')[0]);
        Assert.Contains("## recall\nSearch the memory.", listed.Report);
        Assert.Contains("- query (string): What to look for.", listed.Report);
        Assert.True(listed.Report.IndexOf("## recall", StringComparison.Ordinal) < listed.Report.IndexOf("## consolidation", StringComparison.Ordinal));
    }
}
