namespace TacitMemory.Core.Tests;

public sealed class FormatViolationTests : CoreTestBase
{
    private const string Category = "Format and rule violations";

    private static void AssertListed(string section, string file, string location) => Assert.Contains($"- {file}, {location} (", section);
    private static void AssertNotListed(string section, string file) => Assert.DoesNotContain($"- {file}, ", section);

    private static string Page(string title = "数据库升级", string aliases = "[数据库升级, db upgrade]", string related = "", string body = "## 要点\n- 内容\n") =>
        $"---\ntitle: {title}\naliases: {aliases}\n{(related.Length > 0 ? related + "\n" : "")}dates: {{ first: 2026-10-30, last: 2026-10-30 }}\ntype: work\n---\n\n{body}";

    private async Task<string> ViolationsAsync() => ReportSection(await Service.Tools.ConsolidationReportAsync(), Category);

    [Fact]
    public async Task Clean_memory_and_removed_limits_report_none_without_cap_messages()
    {
        InitReady();
        var clean = await Service.Tools.ConsolidationReportAsync();
        Assert.Contains("## A. Automatic\n", clean);
        Assert.Contains("## B. For proposals\n", clean);
        Assert.Contains("None.", ReportSection(clean, Category));
        Assert.DoesNotContain("No problems found", clean);

        WriteMemoryFile("pages/tacit-memory/long.md", Page(title: new string('长', 300), aliases: $"[数据库升级, {new string('a', 300)}]"));
        WriteMemoryFile("persona.md",
            "## Red lines\n- 不要发布版本\n## Working rules\n- 遇到问题时先查日志\n"
            + "## Preferences\n" + string.Concat(Enumerable.Range(1, 15).Select(i => $"- 第{i}条\n")) + "- " + new string('字', 400) + "\n"
            + "## Domain: db-migration\nTrigger: " + new string('改', 200) + "\n### Red lines\n- 不要直接改生产库\n### Preferences\n- 第一条\n- 第二条\n"
            + "## Domain: writing\nTrigger: 写文章时\n### Preferences\n- 写作\n");
        WriteMemoryFile("workstreams.md", "## Workstream\n" + string.Concat(Enumerable.Range(1, 12).Select(i => $"### w{i}\nBackground: 第{i}条。\n")));

        var report = await Service.Tools.ConsolidationReportAsync();
        Assert.Contains("None.", ReportSection(report, Category));
        foreach (var removed in new[] { "Section over limit", "Domain over limit", "Too many domains", "Trigger too long" })
            Assert.DoesNotContain(removed, report);
    }

    public static TheoryData<string, string, string, string?> BadPageCases => new()
    {
        { "pages/tacit-memory/one-alias.md", Page(aliases: "[只有一个]"), "line 3", null },
        { "pages/tacit-memory/untyped.md", Page().Replace("type: work\n", ""), "YAML header", "(page type)" },
        { "pages/tacit-memory/odd-type.md", Page().Replace("type: work", "type: note"), "line 5", null },
        { "pages/tacit-memory/dup.md", Page(body: "## 要点\n- 内容\n\n## 要点\n- 另一条\n"), "line 11", null },
        { "pages/tacit-memory/broken.md", "---\ntitle: [未闭合\naliases: [a, b]\n---\n\n## 要点\n- 内容\n", "YAML header", null },
    };

    [Theory]
    [MemberData(nameof(BadPageCases))]
    public async Task Bad_page_is_listed_at_location_and_disappears_when_fixed(string file, string badContent, string location, string? detail)
    {
        InitReady();
        WriteMemoryFile(file, badContent);

        var section = await ViolationsAsync();
        AssertListed(section, file, location);
        if (detail is not null)
            Assert.Contains(detail, section.Split('\n').Single(l => l.StartsWith($"- {file}, ", StringComparison.Ordinal)));

        WriteMemoryFile(file, Page());
        AssertNotListed(await ViolationsAsync(), file);
    }

    [Fact]
    public async Task Missing_type_persists_across_baseline_and_broken_links_non_utf8_and_bad_names_disappear_when_fixed()
    {
        InitReady();
        WriteMemoryFile("pages/tacit-memory/untyped.md", Page().Replace("type: work\n", ""));
        CommitAll("consolidate: baseline");
        WriteMemoryFile("pages/tacit-memory/linked.md", Page(related: "related: [tacit-memory/missing]"));
        WriteMemoryFile("pages/tacit-memory/Bad_Name.md", Page(aliases: "[只有一个]"));
        File.WriteAllBytes(Path.Combine(Memory, "pages", "tacit-memory", "gbk.md"), [0xFF, 0xFE, 0x41]);

        var before = await ViolationsAsync();
        AssertListed(before, "pages/tacit-memory/untyped.md", "YAML header");
        AssertListed(before, "pages/tacit-memory/linked.md", "line 4");
        AssertListed(before, "pages/tacit-memory/gbk.md", "file");
        AssertListed(before, "pages/tacit-memory/Bad_Name.md", "file name");
        AssertListed(before, "pages/tacit-memory/Bad_Name.md", "line 3");

        WriteMemoryFile("pages/tacit-memory/missing.md", Page(title: "缺失的页"));
        WriteMemoryFile("pages/tacit-memory/gbk.md", Page());
        WriteMemoryFile("pages/tacit-memory/Bad_Name.md", Page());
        File.Move(Path.Combine(Memory, "pages/tacit-memory/Bad_Name.md"), Path.Combine(Memory, "pages/tacit-memory/bad-name.md"));

        var after = await ViolationsAsync();
        AssertNotListed(after, "pages/tacit-memory/linked.md");
        AssertNotListed(after, "pages/tacit-memory/gbk.md");
        AssertNotListed(after, "pages/tacit-memory/Bad_Name.md");
        AssertNotListed(after, "pages/tacit-memory/bad-name.md");
    }

    [Fact]
    public async Task Category_lists_at_most_twenty_findings_and_counts_the_rest()
    {
        InitReady();
        foreach (var n in Enumerable.Range(1, 21))
            WriteMemoryFile($"pages/tacit-memory/long-{n:00}.md", Page(aliases: "[只有一个]"));

        var section = await ViolationsAsync();

        AssertListed(section, "pages/tacit-memory/long-20.md", "line 3");
        AssertNotListed(section, "pages/tacit-memory/long-21.md");
        Assert.Contains("1 more not listed", section);
    }

    [Fact]
    public async Task Summary_sections_accept_valid_year_boundary_weeks_and_flag_errors_until_fixed()
    {
        InitReady();
        // 2026-W53 Thursday is 2026-12-31; 2027-W01 Thursday is 2027-01-07.
        WriteMemoryFile("recent/2026-11.md", "## 2026-11-02\n- 一件事\n\n## Summary\n- 2026-W45：本周\n- 2026-11：本月\n");
        WriteMemoryFile("recent/2026-12.md", "## Summary\n- 2026-W53：跨年的一周\n");
        WriteMemoryFile("recent/2027-01.md", "## Summary\n- 2027-W01：新年第一周\n");
        Assert.Contains("None.", await ViolationsAsync());

        WriteMemoryFile("recent/2026-10.md", "## Summary\n- 2026-W45：写错了文件\n");
        var wrongMonth = await ViolationsAsync();
        AssertListed(wrongMonth, "recent/2026-10.md", "line 2");
        Assert.Contains("Summary in the wrong file", wrongMonth);
        WriteMemoryFile("recent/2026-10.md", "## Summary\n- 2026-W42：放回正确的文件\n");
        Assert.Contains("None.", await ViolationsAsync());

        // 2026 has 53 ISO weeks and 2027 has 52.
        WriteMemoryFile("recent/2026-12.md", "## Summary\n- 2026-W54：没有这一周\n");
        WriteMemoryFile("recent/2027-01.md", "## Summary\n- 2026-W53：这一周的周四在 2026-12-31\n- 2027-W53：也没有这一周\n");
        WriteMemoryFile("recent/2026-11.md", "## Summary\n- 2026-11-05：日期不是汇总\n- 2026-11：\n- 2026-13：不存在的月份\n");

        var errors = await ViolationsAsync();
        foreach (var loc in new[] { ("recent/2026-12.md", "line 2"), ("recent/2027-01.md", "line 2"), ("recent/2027-01.md", "line 3"), ("recent/2026-11.md", "line 2"), ("recent/2026-11.md", "line 3"), ("recent/2026-11.md", "line 4") })
            AssertListed(errors, loc.Item1, loc.Item2);
        foreach (var msg in new[] { "Summary in the wrong file", "Week number error", "Unrecognized summary line", "Month number error" })
            Assert.Contains(msg, errors);
    }

    [Theory]
    [InlineData("workstreams.md", "## Workstream\n### alpha\nRecent: 没有背景。\n", "## Workstream\n### alpha\nBackground: 有背景了。\n", "Missing background", "Fix directly.")]
    [InlineData("persona.md", "## Preferences\n- 沟通：先要结论\n\n## Domain: db-migration\n### Preferences\n- 验证：先在测试库演练\n", "## Domain: db-migration\nTrigger: 执行迁移时\n### Preferences\n- 验证：先在测试库演练\n", "Domain without trigger", "line 4")]
    public async Task Missing_background_or_trigger_is_reported_and_disappears_when_fixed(
        string file, string bad, string fixedContent, string expectedError, string extraExpected)
    {
        InitReady();
        WriteMemoryFile(file, bad);

        var before = await ViolationsAsync();
        Assert.Contains(file, before);
        Assert.Contains(expectedError, before);
        Assert.Contains(extraExpected, before);
        if (file == "persona.md")
            Assert.DoesNotContain("line 6", before);

        WriteMemoryFile(file, fixedContent);
        Assert.DoesNotContain(expectedError, await ViolationsAsync());
    }

    public static TheoryData<string, string, string, string> StructuralViolationCases => new()
    {
        { "persona.md", "## Preferences\n- 有效条目\n随手写的一行\n## 其他\n- 不认识的节\n", "Unrecognized content|line 3|Unrecognized section|section \"其他\"", "" },
        { "persona.md", "## 红线\n- 不要删库\n", "Unrecognized section|section \"红线\"", "" },
        { "persona.md", "## Domain: db-migration\nTrigger: 执行迁移时\n### Preferences\n- 验证\n### 其他\n- 不认识的节\n", "Unrecognized section|section \"其他\"", "" },
        { "persona.md", "## Domain: Migration\nTrigger: 执行迁移时\n### Preferences\n- 验证：先在测试库演练\n", "Invalid scope name", "" },
        { "candidates.md", "## Candidates\n### 先说结论\n- 2026-10-28 quote「先说结论」\n", "candidates.md|line 2|Candidate without section", "" },
        { "candidates.md", "## Candidates\n### 先说结论\nBelongs to: Preferences\n- 2026-10-28 quote「先说结论」\n- 随便写的\n", "line 5|Unrecognized occurrence line", "line 4" },
        { "candidates.md", "## Candidates\n### 先说结论\nBelongs to: Preferences\nScope: domain:Bad Name\n- 2026-10-28 quote「先说结论」\n### 再说结论\nBelongs to: Preferences\nScope: domain:db-migration\n- 2026-10-28 quote「再说结论」\n", "Invalid scope|line 4", "line 8|Unrecognized occurrence line" },
        { "recent/2026-10.md", "- 没有日期标题的条目\n## 随便的标题\n- 落在随便标题下\n## 2026-10-5\n- 日期格式错\n## 2026-10-28\n- 正常条目\n", "recent/2026-10.md|Entry outside a date heading|Unrecognized date heading|Date format error|line 1|line 2|line 4", "line 6|line 7" },
        { "recent/2026-10.md", "## 2026-10-28\n- 标对的\n  <!-- on dev-box -->\n- 标错的\n  <!-- on Dev_Box quote「原话」 -->\n- 没有标记的\n", "line 5 (Invalid machine)", "line 3|line 6" },
        { "workstreams.md", "## Workstream\n随便写的一行\n### Bad-Name\nBackground: 不合规。\n### dup\nBackground: 一。\n### dup\nBackground: 二。\n", "Unrecognized line|Workstream name|Duplicate workstream", "" },
    };

    [Theory]
    [MemberData(nameof(StructuralViolationCases))]
    public async Task Persona_candidates_recent_and_workstreams_format_errors_are_reported(string file, string content, string expected, string unexpected)
    {
        InitReady();
        WriteMemoryFile(file, content);

        var violations = await ViolationsAsync();

        foreach (var fragment in expected.Split('|', StringSplitOptions.RemoveEmptyEntries))
            Assert.Contains(fragment, violations);
        foreach (var fragment in unexpected.Split('|', StringSplitOptions.RemoveEmptyEntries))
            Assert.DoesNotContain(fragment, violations);
    }
}
