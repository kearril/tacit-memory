using System.Text.RegularExpressions;

namespace TacitMemory.Core.Tests;

public sealed partial class RecallPersonaTests : CoreTestBase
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
        - 系统：Windows 11 x64

        ## Domain: db-migration
        Trigger: 执行数据库迁移时
        ### Working rules
        - 结构变更 → 先在测试库演练迁移脚本
          <!-- 2026-11-06 quote「先在测试库跑一遍」 -->

        ## Workstream: my-app
        ### Working rules
        - 发版 → 先跑全量测试

        ## Domain: backup
        Trigger: 改备份策略时
        ### Preferences
        - 频率：每天一次

        ## Workstream: alpha
        ### Preferences
        - 批量导出：先验收再发版

        """;

    public RecallPersonaTests() => InitReady();

    private string PersonaMd => Path.Combine(Memory, "persona.md");

    [GeneratedRegex(@"\[([0-9a-f]{6}(?:-\d+)?)\] 结构变更")]
    private static partial Regex MigrationRuleCode();

    [GeneratedRegex(@"\[([0-9a-f]{6}(?:-\d+)?)\] 沟通：先要结论")]
    private static partial Regex CommunicationCode();

    [Fact]
    public async Task Persona_lists_sorted_blocks_with_codes_omits_sources_ignores_query_and_codes_work_for_writes()
    {
        WriteMemoryFile("persona.md", Fixture);

        var result = await RecallAsync(kind: ToolValues.RecallKinds.Persona);
        Assert.False(result.IsError, result.Text);
        var order = new[]
        {
            "Red lines, 1 entry:",
            "Working rules, 1 entry:",
            "Preferences, 1 entry:",
            "Profile, 1 entry:",
            "Domain backup, 1 entry. Trigger: 改备份策略时",
            "Domain db-migration, 1 entry. Trigger: 执行数据库迁移时",
            "Workstream alpha, 1 entry:",
            "Workstream my-app, 1 entry:",
        };
        var positions = order.Select(t => result.Text.IndexOf(t, StringComparison.Ordinal)).ToList();
        Assert.All(positions, p => Assert.True(p >= 0, result.Text));
        Assert.Equal(positions.Order(), positions);
        Assert.Matches(@"- \[[0-9a-f]{6}\] 不要删库；改为先备份", result.Text);
        Assert.Matches(@"- \[[0-9a-f]{6}\] 系统：Windows 11 x64", result.Text);
        Assert.Matches(@"- \[[0-9a-f]{6}\] 结构变更 → 先在测试库演练迁移脚本", result.Text);
        Assert.DoesNotContain("原话", result.Text);
        Assert.DoesNotContain("<!--", result.Text);

        // Query is ignored for kind=persona.
        Assert.Equal(result.Text, (await RecallAsync(query: "数据库升级", kind: ToolValues.RecallKinds.Persona)).Text);

        // Returned short code works directly in write_persona op=replace.
        var code = CommunicationCode().Match(result.Text).Groups[1].Value;
        var replaced = await Service.Tools.WritePersonaAsync(new WritePersonaRequest { Op = "replace", Hash = code, Text = "沟通：先要结论，反感客套和铺垫", Source = "先说结论" });
        Assert.False(replaced.IsError, replaced.Text);
        Assert.Contains("沟通：先要结论，反感客套和铺垫", File.ReadAllText(PersonaMd));

        // Empty persona returns plain message.
        WriteMemoryFile("persona.md", "## Red lines\n\n## Working rules\n\n## Preferences\n\n## Profile\n");
        var empty = await RecallAsync(kind: ToolValues.RecallKinds.Persona);
        Assert.False(empty.IsError);
        Assert.Equal("No relevant memory.", empty.Text);
    }

    [Fact]
    public async Task Rules_reads_single_or_all_domains_refuses_unknown_and_supports_delete_by_code()
    {
        WriteMemoryFile("persona.md", Fixture);

        var single = await RecallAsync(kind: ToolValues.RecallKinds.Rules, domain: "db-migration");
        Assert.False(single.IsError, single.Text);
        Assert.Contains("Domain db-migration, 1 entry. Trigger: 执行数据库迁移时", single.Text);
        Assert.Matches(@"- \[[0-9a-f]{6}\] 结构变更 → 先在测试库演练迁移脚本", single.Text);
        Assert.DoesNotContain("Domain backup", single.Text);
        Assert.DoesNotContain("Red lines", single.Text);
        Assert.DoesNotContain("原话", single.Text);

        var all = await RecallAsync(kind: ToolValues.RecallKinds.Rules);
        Assert.False(all.IsError, all.Text);
        var backup = all.Text.IndexOf("Domain backup,", StringComparison.Ordinal);
        var migration = all.Text.IndexOf("Domain db-migration,", StringComparison.Ordinal);
        Assert.True(backup >= 0 && migration > backup, all.Text);
        Assert.DoesNotContain("发版", all.Text);
        Assert.DoesNotContain("批量导出", all.Text);
        Assert.DoesNotContain("Red lines", all.Text);

        var unknown = await RecallAsync(kind: ToolValues.RecallKinds.Rules, domain: "networking");
        Assert.True(unknown.IsError);
        Assert.Contains("networking", unknown.Text);
        Assert.Contains("backup, db-migration", unknown.Text);
        Assert.Contains("Next step:", unknown.Text);

        // Short code from kind=rules deletes domain entry and keeps the domain block.
        var code = MigrationRuleCode().Match(single.Text).Groups[1].Value;
        var deleted = await Service.Tools.WritePersonaAsync(new WritePersonaRequest { Op = "delete", Hash = code });
        Assert.False(deleted.IsError, deleted.Text);
        var after = File.ReadAllText(PersonaMd);
        Assert.DoesNotContain("结构变更", after);
        Assert.Contains("## Domain: db-migration\nTrigger: 执行数据库迁移时", after);

        // No domains returns plain message.
        WriteMemoryFile("persona.md", "## Red lines\n- 不要删库；改为先备份\n\n## Workstream: my-app\n### Working rules\n- 发版 → 先跑全量测试\n");
        var none = await RecallAsync(kind: ToolValues.RecallKinds.Rules);
        Assert.False(none.IsError);
        Assert.Equal("No relevant memory.", none.Text);
    }

    [Theory]
    [InlineData("数据库", null, null, null, null, null, "backup", "Parameter domain applies only to kind=rules.")]
    [InlineData("数据库", "pages", null, null, null, null, "backup", "Parameter domain applies only to kind=rules.")]
    [InlineData("数据库", "activities", null, null, null, null, "backup", "Parameter domain applies only to kind=rules.")]
    [InlineData("数据库", "persona", null, null, null, null, "backup", "Parameter domain applies only to kind=rules.")]
    [InlineData(null, "persona", "my-app/db-upgrade", null, null, null, null, "Parameter page cannot be combined with kind=persona.")]
    [InlineData(null, "rules", "my-app/db-upgrade", null, null, null, "backup", "Refused:")]
    [InlineData(null, "persona", null, "2026-10-01", null, null, null, "Refused:")]
    [InlineData(null, "persona", null, null, "2026-10-31", null, null, "Refused:")]
    [InlineData(null, "persona", null, null, null, "my-app", null, "Refused:")]
    [InlineData(null, "rules", null, "2026-10-01", null, null, "backup", "Refused:")]
    [InlineData("数据库", "events", null, null, null, null, null, "Unknown kind \"events\"; use pages, activities, rules or persona.")]
    public async Task Invalid_kind_and_parameter_combinations_are_refused(
        string? query, string? kind, string? page, string? from, string? to, string? workstream, string? domain, string expected)
    {
        WriteMemoryFile("persona.md", Fixture);

        var result = await RecallAsync(query: query, page: page, workstream: workstream, kind: kind, domain: domain, from: from, to: to);

        Assert.True(result.IsError);
        Assert.Contains(expected, result.Text);
        Assert.Contains("Next step:", result.Text);
    }
}
