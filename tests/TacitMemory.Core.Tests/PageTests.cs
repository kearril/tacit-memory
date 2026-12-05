using System.Text.RegularExpressions;

namespace TacitMemory.Core.Tests;

public sealed partial class PageTests : CoreTestBase
{
    public PageTests() => InitReady();

    private string PageText(string page) => File.ReadAllText(PagePath(page));

    private async Task<string> CodeOf(string page, string section)
    {
        var read = await RecallAsync(page: page);
        var code = Regex.Match(read.Text, $@"## {Regex.Escape(section)} \[([0-9a-f]{{6}}(?:-\d+)?)\]").Groups[1].Value;
        Assert.Matches(@"^[0-9a-f]{6}(-\d+)?$", code);
        return code;
    }

    private static WritePageRequest Upsert(string page, string section, string body, string? hash = null) =>
        new() { Op = "upsert_section", Page = page, Section = section, Body = body, Hash = hash };

    private static WritePageRequest Delete(string page, string section, string? hash = null) =>
        new() { Op = "delete_section", Page = page, Section = section, Hash = hash };

    private static WritePageRequest Header(string page, string? title = null, string[]? addAliases = null, string[]? related = null) =>
        new() { Op = "update_header", Page = page, Title = title, AddAliases = addAliases, Related = related };

    private void MoveClockTo(DateOnly day) =>
        Home.Clock.Advance(new DateTimeOffset(day.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero) - Home.Clock.GetUtcNow());

    [Fact]
    public async Task Create_writes_commits_only_that_file_and_reads_back_with_codes()
    {
        WriteMemoryFile("notes.txt", "staged by the user\n");
        Git("add", "notes.txt");

        var created = await Service.Tools.WritePageAsync(PageRequest("my-app/db-upgrade"));

        Assert.False(created.IsError, created.Text);
        Assert.Equal(
            """
            ---
            title: 数据库升级后扩展丢失
            aliases: [全文检索插件失效, 升级后搜索不到中文]
            dates: { first: 2026-11-02, last: 2026-11-02 }
            type: incident
            ---

            ## 现象
            升级后中文搜索没有结果。

            ## 根因
            PGroonga 扩展没有随升级重装。

            """.ReplaceLineEndings("\n"),
            PageText("my-app/db-upgrade"));
        Assert.Equal("pages: create my-app/db-upgrade", Git("log", "-1", "--format=%s").Trim());
        Assert.Equal("tacit <tacit@localhost>", Git("log", "-1", "--format=%an <%ae>").Trim());
        Assert.Equal("pages/my-app/db-upgrade.md", Git("show", "--name-only", "--format=", "HEAD").Trim());
        Assert.Equal("A  notes.txt", Git("status", "--porcelain").Trim());

        var codes = CodePattern().Matches(created.Text).Select(m => m.Groups[1].Value).ToList();
        var read = await RecallAsync(page: "my-app/db-upgrade");
        Assert.False(read.IsError, read.Text);
        Assert.Equal(2, codes.Count);
        Assert.Contains("# my-app/db-upgrade: 数据库升级后扩展丢失", read.Text);
        Assert.Contains("Aliases: 全文检索插件失效; 升级后搜索不到中文", read.Text);
        Assert.Contains("Dates: 2026-11-02 to 2026-11-02", read.Text);
        Assert.Contains($"## 现象 [{codes[0]}] (last changed 2026-11-02)\n升级后中文搜索没有结果。", read.Text);
        Assert.Contains($"## 根因 [{codes[1]}] (last changed 2026-11-02)\nPGroonga 扩展没有随升级重装。", read.Text);
    }

    [Fact]
    public async Task Create_handles_quoting_related_case_folding_and_topics()
    {
        Assert.False((await Service.Tools.WritePageAsync(PageRequest("My-App/quoting", title: "升级: 坑 #1", aliases: ["a, b", "\"引号\"", "- dash"]))).IsError);
        Assert.False((await Service.Tools.WritePageAsync(PageRequest("_topics/pgroonga"))).IsError);
        Assert.False((await Service.Tools.WritePageAsync(PageRequest("my-app/db-upgrade", related: ["_topics/pgroonga"]))).IsError);

        Assert.True(File.Exists(PagePath("my-app/quoting")));
        Assert.True(File.Exists(PagePath("_topics/pgroonga")));
        Assert.Contains("related: [_topics/pgroonga]\n", PageText("my-app/db-upgrade"));

        var read = await RecallAsync(page: "my-app/quoting");
        Assert.Contains("# my-app/quoting: 升级: 坑 #1\n", read.Text);
        Assert.Contains("Aliases: a, b; \"引号\"; - dash\n", read.Text);
    }

    [Theory]
    [InlineData(ToolValues.PageTypes.Incident)]
    [InlineData(ToolValues.PageTypes.Decision)]
    [InlineData(ToolValues.PageTypes.Entity)]
    [InlineData(ToolValues.PageTypes.Work)]
    public async Task Create_writes_given_page_type(string type)
    {
        var result = await Service.Tools.WritePageAsync(PageRequest("my-app/typed", type: type));
        Assert.False(result.IsError, result.Text);
        Assert.Contains($"\ntype: {type}\n---\n", PageText("my-app/typed"));
    }

    [Theory]
    [InlineData(null, "Missing parameter type.", "incident, decision, entity, work")]
    [InlineData("note", "Type \"note\" is not one of: incident, decision, entity, work.", "")]
    public async Task Create_refuses_missing_or_unknown_type(string? type, string expected, string extra)
    {
        var result = await Service.Tools.WritePageAsync(PageRequest("my-app/bad-type") with { Type = type });
        Assert.True(result.IsError);
        Assert.Contains(expected, result.Text);
        if (extra.Length > 0)
            Assert.Contains(extra, result.Text);
        Assert.False(File.Exists(PagePath("my-app/bad-type")));
    }

    [Theory]
    [InlineData("db-upgrade", "must be <workstream>/<slug>")]
    [InlineData("my-app/DB_Upgrade", "for example db-upgrade")]
    [InlineData("_private/db-upgrade", "must not start with '.' or '_'")]
    [InlineData(".hidden/db-upgrade", "must not start with '.' or '_'")]
    public async Task Malformed_page_ids_are_refused(string page, string expected)
    {
        var result = await Service.Tools.WritePageAsync(PageRequest(page));
        Assert.True(result.IsError);
        Assert.Contains(expected, result.Text);
    }

    [Fact]
    public async Task Create_validation_reports_all_problems_and_protects_existing_and_headings()
    {
        var before = Git("rev-parse", "HEAD");
        var bad = await Service.Tools.WritePageAsync(PageRequest(
            "my-app/db-upgrade",
            title: new string('长', 51),
            aliases: ["只有一个"],
            sections: [new("现象", "a"), new("现象", "b")],
            related: ["my-app/missing"]));

        Assert.True(bad.IsError);
        Assert.StartsWith("Refused:\n", bad.Text);
        Assert.DoesNotMatch(@"the limit is \d+", bad.Text);
        Assert.Contains("at least 2 distinct aliases", bad.Text);
        Assert.Contains("\"现象\" is used more than once", bad.Text);
        Assert.Contains("page my-app/missing does not exist", bad.Text);
        Assert.Contains("\nNext step: ", bad.Text);
        Assert.False(File.Exists(PagePath("my-app/db-upgrade")));
        Assert.Equal(before, Git("rev-parse", "HEAD"));

        await Service.Tools.WritePageAsync(PageRequest("my-app/db-upgrade"));
        var dup = await Service.Tools.WritePageAsync(PageRequest("my-app/db-upgrade", sections: [new("别的", "内容")]));
        Assert.True(dup.IsError);
        Assert.Contains("Page my-app/db-upgrade already exists.", dup.Text);
        Assert.Matches(@"Related:\n- 现象 \[[0-9a-f]{6}\]\n- 根因 \[[0-9a-f]{6}\]", dup.Text);

        var split = await Service.Tools.WritePageAsync(PageRequest("my-app/split", sections: [new("现象", "前文\n## 新节\n后文")]));
        var fenced = await Service.Tools.WritePageAsync(PageRequest("my-app/fenced", sections: [new("脚本", "```bash\n# comment\n## also comment\n```\n### 细节")]));
        Assert.True(split.IsError);
        Assert.Contains("'#' or '##' heading", split.Text);
        Assert.False(fenced.IsError, fenced.Text);

        var missing = await RecallAsync(page: "my-app/nothing");
        Assert.True(missing.IsError);
        Assert.StartsWith("Refused: Page my-app/nothing does not exist.", missing.Text);
    }

    [Fact]
    public async Task Broken_header_is_readable_but_refuses_all_writes()
    {
        const string page = "my-app/broken";
        WriteMemoryFile("pages/my-app/broken.md", "---\ntitle: [unclosed\n---\n\n## 现象\n内容\n");
        var before = PageText(page);

        var read = await RecallAsync(page: page);
        Assert.False(read.IsError, read.Text);
        Assert.Contains("# my-app/broken: broken\n", read.Text);
        Assert.Contains("header cannot be read", read.Text);
        Assert.Matches(@"## 现象 \[[0-9a-f]{6}\] \(last changed \d{4}-\d{2}-\d{2}\)\n内容", read.Text);

        var section = await Service.Tools.WritePageAsync(Upsert(page, "现象", "改。", "000000"));
        var header = await Service.Tools.WritePageAsync(Header(page, title: "新标题"));
        Assert.True(section.IsError);
        Assert.Contains("cannot be read", section.Text);
        Assert.Contains("\nNext step: Ask the user to fix the YAML header", section.Text);
        Assert.True(header.IsError);
        Assert.Contains("\nNext step: Ask the user to fix the YAML header", header.Text);
        Assert.Equal(before, PageText(page));
    }

    [Theory]
    [InlineData(null, "Missing parameter op.")]
    [InlineData("rewrite", "Unknown op \"rewrite\".")]
    public async Task Missing_or_unknown_op_is_refused(string? op, string expected)
    {
        var result = await Service.Tools.WritePageAsync(PageRequest("my-app/db-upgrade") with { Op = op });
        Assert.True(result.IsError);
        Assert.StartsWith($"Refused: {expected}", result.Text);
    }

    [Fact]
    public async Task Unknown_and_misplaced_parameters_are_refused_with_next_step_hints()
    {
        const string page = "my-app/db-upgrade";
        await Service.Tools.WritePageAsync(PageRequest(page));
        var before = PageText(page);
        var commits = Git("rev-list", "--count", "HEAD").Trim();

        var unknown = await Service.Tools.WritePageAsync(Upsert(page, "根因", "新的根因。") with { UnknownParameters = ["content"] });
        var renamed = await Service.Tools.WritePageAsync(Upsert(page, "根因", "新的根因。") with { UnknownParameters = ["project"] });
        var withoutOp = await Service.Tools.WritePageAsync(new WritePageRequest { Page = page, UnknownParameters = ["content"] });
        var invalidOp = await Service.Tools.WritePageAsync(new WritePageRequest { Op = "rewrite", Page = page, UnknownParameters = ["content", "limit"] });
        var misplacedSection = await Service.Tools.WritePageAsync(PageRequest(page) with { Section = "根因", UnknownParameters = ["content"] });
        var misplacedType = await Service.Tools.WritePageAsync(Upsert(page, "根因", "x") with { Type = "decision" });

        Assert.True(unknown.IsError);
        Assert.StartsWith("Refused: Unknown parameter content.\nNext step: ", unknown.Text);
        Assert.Contains("Call write_page again with only the parameters for op upsert_section: page, section, body, hash, confirm_no_secret.", unknown.Text);

        Assert.StartsWith("Refused: Unknown parameter project.\nNext step: ", renamed.Text);
        Assert.Contains("The workstream is the first part of the page ID, as in workstream/slug.", renamed.Text);

        Assert.Contains("Call write_page again with op set to one of: create, upsert_section, delete_section, update_header; its parameters are: op, page, title, type, aliases, sections, related, supersedes, confirm_no_secret, section, body, hash, add_aliases.", withoutOp.Text);
        Assert.StartsWith("Refused:\n- Unknown parameter content.\n- Unknown parameter limit.\n- Unknown op \"rewrite\".\nNext step: ", invalidOp.Text);
        Assert.StartsWith("Refused:\n- Unknown parameter content.\n- Parameter section does not apply to op create.\nNext step: ", misplacedSection.Text);
        Assert.True(misplacedType.IsError);
        Assert.Contains("Parameter type does not apply to op upsert_section.", misplacedType.Text);

        Assert.Equal(before, PageText(page));
        Assert.Equal(commits, Git("rev-list", "--count", "HEAD").Trim());
        Assert.Empty(Git("status", "--porcelain").Trim());
    }

    [Fact]
    public async Task Writes_arriving_together_run_sequentially()
    {
        var results = await Task.WhenAll(Enumerable.Range(1, 5).Select(n => Service.Tools.WritePageAsync(PageRequest($"my-app/page-{n}"))));
        Assert.All(results, r => Assert.False(r.IsError, r.Text));
        Assert.Equal("6", Git("rev-list", "--count", "HEAD").Trim());
    }

    [Fact]
    public async Task Upsert_section_lifecycle_hash_concurrency_append_noop_and_dates()
    {
        const string page = "my-app/db-upgrade";
        await Service.Tools.WritePageAsync(PageRequest(page, type: ToolValues.PageTypes.Decision));
        var initial = PageText(page);
        var symptomCode = await CodeOf(page, "现象");
        var rootCode = await CodeOf(page, "根因");

        // Missing or stale hash refused, showing current section and code.
        var noHash = await Service.Tools.WritePageAsync(Upsert(page, "现象", "覆盖。"));
        var stale = await Service.Tools.WritePageAsync(Upsert(page, "现象", "覆盖。", "000000"));
        Assert.True(noHash.IsError);
        Assert.Contains("Section 现象 exists; give its hash to replace it.", noHash.Text);
        Assert.Contains($"Related:\n## 现象 [{symptomCode}]\n升级后中文搜索没有结果。", noHash.Text);
        Assert.True(stale.IsError);
        Assert.Contains("The hash for section 现象 does not match: it changed since it was read.", stale.Text);
        Assert.Contains($"Related:\n## 现象 [{symptomCode}]\n升级后中文搜索没有结果。", stale.Text);
        Assert.Equal(initial, PageText(page));

        // Identical text is a no-op with no commit.
        var head = Git("rev-parse", "HEAD");
        var noop = await Service.Tools.WritePageAsync(Upsert(page, "现象", "升级后中文搜索没有结果。", symptomCode));
        Assert.False(noop.IsError, noop.Text);
        Assert.Contains("Nothing changed", noop.Text);
        Assert.Equal(head, Git("rev-parse", "HEAD"));

        // Replace on later day updates only that section, rotates code, advances dates.last, keeps type.
        MoveClockTo(new DateOnly(2026, 11, 5));
        var replaced = await Service.Tools.WritePageAsync(Upsert(page, "根因", "新的根因。", rootCode));
        Assert.False(replaced.IsError, replaced.Text);
        Assert.Equal(
            initial.Replace("last: 2026-11-02", "last: 2026-11-05").Replace("PGroonga 扩展没有随升级重装。", "新的根因。"),
            PageText(page));
        var newCode = await CodeOf(page, "根因");
        Assert.NotEqual(rootCode, newCode);
        Assert.Contains($"Replaced section 根因 [{newCode}].", replaced.Text);
        Assert.Equal("pages: upsert my-app/db-upgrade 根因", Git("log", "-1", "--format=%s").Trim());
        Assert.Empty(Git("status", "--porcelain").Trim());

        // Missing section is appended at the end and preserves type.
        var beforeAppend = PageText(page);
        var added = await Service.Tools.WritePageAsync(Upsert(page, "后续", "待办。"));
        Assert.False(added.IsError, added.Text);
        Assert.Equal(beforeAppend + "\n## 后续\n待办。\n", PageText(page));
        Assert.Contains($"Added section 后续 [{await CodeOf(page, "后续")}].", added.Text);
        Assert.Contains("\ntype: decision\n---\n", PageText(page));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Short_code_given_as_section_name_is_refused_for_upsert_and_delete(bool withHash)
    {
        const string page = "my-app/db-upgrade";
        await Service.Tools.WritePageAsync(PageRequest(page));
        var before = PageText(page);
        var head = Git("rev-parse", "HEAD");
        var rootCode = await CodeOf(page, "根因");
        var symCode = await CodeOf(page, "现象");

        var upsert = await Service.Tools.WritePageAsync(Upsert(page, rootCode, "覆盖。", withHash ? rootCode : null));
        var del = await Service.Tools.WritePageAsync(Delete(page, symCode, withHash ? symCode : null));

        Assert.True(upsert.IsError);
        Assert.Contains($"Parameter section \"{rootCode}\" is the short code of section 根因, not a section name.", upsert.Text);
        Assert.Contains($"Call write_page op=upsert_section again with section set to the name 根因 and hash set to the short code {rootCode}.", upsert.Text);

        Assert.True(del.IsError);
        Assert.Contains("is the short code of section 现象, not a section name.", del.Text);
        Assert.Contains($"Call write_page op=delete_section again with section set to the name 现象 and hash set to the short code {symCode}.", del.Text);

        Assert.Equal(before, PageText(page));
        Assert.Equal(head, Git("rev-parse", "HEAD"));
    }

    [Fact]
    public async Task Short_code_section_name_edge_cases_body_order_casing_and_literal_codes()
    {
        const string page = "my-app/db-upgrade";
        await Service.Tools.WritePageAsync(PageRequest(page));
        var before = PageText(page);
        var head = Git("rev-parse", "HEAD");
        var code = await CodeOf(page, "根因");

        // Checked before body validation, and recognised with uppercase/padding.
        foreach (var body in (string[])["", "## 另一节\n内容。"])
        {
            var r = await Service.Tools.WritePageAsync(Upsert(page, code, body));
            Assert.True(r.IsError);
            Assert.StartsWith($"Refused: Parameter section \"{code}\" is the short code of section 根因, not a section name.", r.Text);
        }

        var upperUpsert = await Service.Tools.WritePageAsync(Upsert(page, "  " + code.ToUpperInvariant() + " ", "覆盖。"));
        var upperDelete = await Service.Tools.WritePageAsync(Delete(page, code.ToUpperInvariant()));
        Assert.Contains("is the short code of section 根因, not a section name.", upperUpsert.Text);
        Assert.Contains("is the short code of section 根因, not a section name.", upperDelete.Text);
        Assert.Equal(before, PageText(page));
        Assert.Equal(head, Git("rev-parse", "HEAD"));

        // Unused code-shaped string is treated as a normal section name.
        var added = await Service.Tools.WritePageAsync(Upsert(page, "a1b2c3", "待办。"));
        var missingDel = await Service.Tools.WritePageAsync(Delete(page, "fedcba"));
        Assert.False(added.IsError, added.Text);
        Assert.Contains("Added section a1b2c3", added.Text);
        Assert.True(missingDel.IsError);
        Assert.Contains("Section \"fedcba\" does not exist on page", missingDel.Text);

        // A section actually named like another section's code is rewritten by its name.
        const string other = "my-app/code-named";
        await Service.Tools.WritePageAsync(PageRequest(other, sections: [new("根因", "PGroonga 扩展没有随升级重装。"), new(code, "旧内容。")]));
        var renamed = await Service.Tools.WritePageAsync(Upsert(other, code, "新内容。", await CodeOf(other, code)));
        Assert.False(renamed.IsError, renamed.Text);
        Assert.Contains("新内容。", PageText(other));
        Assert.DoesNotContain("旧内容。", PageText(other));
    }

    [Fact]
    public async Task Delete_section_removes_middle_and_last_cleanly_and_enforces_hash()
    {
        const string page = "my-app/db-upgrade";
        await Service.Tools.WritePageAsync(PageRequest(page, sections: [new("现象", "升级后中文搜索没有结果。"), new("根因", "PGroonga 扩展没有随升级重装。"), new("方案", "重装扩展。")]));
        var before = PageText(page);
        var rootCode = await CodeOf(page, "根因");

        var noHash = await Service.Tools.WritePageAsync(Delete(page, "根因"));
        var stale = await Service.Tools.WritePageAsync(Delete(page, "根因", "000000"));
        var missing = await Service.Tools.WritePageAsync(Delete(page, "别的", "000000"));

        Assert.True(noHash.IsError);
        Assert.Contains("Section 根因 exists; give its hash to delete it.", noHash.Text);
        Assert.Contains($"Related:\n## 根因 [{rootCode}]\nPGroonga 扩展没有随升级重装。", noHash.Text);
        Assert.True(stale.IsError);
        Assert.Contains("The hash for section 根因 does not match", stale.Text);
        Assert.True(missing.IsError);
        Assert.Contains("Section \"别的\" does not exist on page my-app/db-upgrade.", missing.Text);
        Assert.Matches(@"Related:\n- 现象 \[[0-9a-f]{6}\]\n- 根因 \[[0-9a-f]{6}\]", missing.Text);
        Assert.Equal(before, PageText(page));

        // Middle section removes its trailing separator line.
        var delMiddle = await Service.Tools.WritePageAsync(Delete(page, "根因", rootCode));
        Assert.False(delMiddle.IsError, delMiddle.Text);
        var afterMiddle = before.Replace("## 根因\nPGroonga 扩展没有随升级重装。\n\n", "");
        Assert.Equal(afterMiddle, PageText(page));

        // Last section removes the preceding separator line.
        var delLast = await Service.Tools.WritePageAsync(Delete(page, "方案", await CodeOf(page, "方案")));
        Assert.False(delLast.IsError, delLast.Text);
        Assert.Equal(afterMiddle.Replace("\n## 方案\n重装扩展。\n", ""), PageText(page));
    }

    [Fact]
    public async Task Update_header_changes_fields_types_related_dates_and_refuses_invalid_inputs()
    {
        const string page = "my-app/db-upgrade";
        await Service.Tools.WritePageAsync(PageRequest("my-app/pgroonga"));
        await Service.Tools.WritePageAsync(PageRequest("my-app/other"));
        await Service.Tools.WritePageAsync(PageRequest(page));
        var initial = PageText(page);

        // Refusals leave page untouched.
        var empty = await Service.Tools.WritePageAsync(Header(page));
        var replaceAliases = await Service.Tools.WritePageAsync(Header(page) with { Aliases = ["别名一", "别名二"] });
        var badType = await Service.Tools.WritePageAsync(Header(page) with { Type = "note" });
        Assert.True(empty.IsError);
        Assert.Contains("Give at least one of title, type, add_aliases, related or supersedes.", empty.Text);
        Assert.True(replaceAliases.IsError);
        Assert.Contains("update_header does not replace aliases; pass add_aliases to add some.", replaceAliases.Text);
        Assert.True(badType.IsError);
        Assert.Contains("is not one of: incident, decision, entity, work.", badType.Text);
        Assert.Equal(initial, PageText(page));

        // Same type is a no-op; different type changes only the type line.
        Assert.StartsWith("Nothing changed: the page already has this content.",
            (await Service.Tools.WritePageAsync(Header(page) with { Type = ToolValues.PageTypes.Incident })).Text);
        var retyped = await Service.Tools.WritePageAsync(Header(page) with { Type = ToolValues.PageTypes.Decision });
        Assert.False(retyped.IsError, retyped.Text);
        Assert.Equal(initial.Replace("type: incident\n", "type: decision\n"), PageText(page));
        Assert.Equal("pages: header my-app/db-upgrade", Git("log", "-1", "--format=%s").Trim());

        // Title, deduplicated add_aliases, and related; later day advances dates.last while keeping dates.first.
        Home.Clock.Advance(TimeSpan.FromDays(1));
        var updated = await Service.Tools.WritePageAsync(Header(page, title: "升级后扩展丢失", addAliases: ["升级后搜索不到中文", "pgroonga 失效"], related: ["my-app/pgroonga"]));
        Assert.False(updated.IsError, updated.Text);
        var read = await RecallAsync(page: page);
        Assert.Contains("# my-app/db-upgrade: 升级后扩展丢失\n", read.Text);
        Assert.Contains("Aliases: 全文检索插件失效; 升级后搜索不到中文; pgroonga 失效\n", read.Text);
        Assert.Contains("Related: my-app/pgroonga\n", read.Text);
        Assert.Contains("first: 2026-11-02", PageText(page));
        Assert.Contains("last: 2026-11-03", PageText(page));

        // Unchanged title on another day keeps dates.last.
        Home.Clock.Advance(TimeSpan.FromDays(1));
        var sameTitle = await Service.Tools.WritePageAsync(Header(page, title: "升级后扩展丢失"));
        Assert.StartsWith("Nothing changed: the page already has this content.", sameTitle.Text);
        Assert.Contains("last: 2026-11-03", PageText(page));

        // Related replaces whole list and empty list removes it; long title/aliases accepted.
        await Service.Tools.WritePageAsync(Header(page, related: ["my-app/other"]));
        Assert.Contains("related: [my-app/other]\n", PageText(page));
        Assert.DoesNotContain("my-app/pgroonga", PageText(page));
        await Service.Tools.WritePageAsync(Header(page, related: []));
        Assert.DoesNotContain("related:", PageText(page));

        var longHeader = await Service.Tools.WritePageAsync(Header(page, title: new string('长', 300), addAliases: [new string('a', 300)]));
        Assert.False(longHeader.IsError, longHeader.Text);
        Assert.Contains(new string('长', 300), PageText(page));
        Assert.Contains(new string('a', 300), PageText(page));

        // Legacy page without type accepts type and adds the line.
        WriteMemoryFile("pages/my-app/legacy.md", "---\ntitle: 旧页\naliases: [旧页, legacy]\ndates: { first: 2026-10-01, last: 2026-10-01 }\n---\n\n## 要点\n- 内容\n");
        var legacy = await Service.Tools.WritePageAsync(Header("my-app/legacy") with { Type = ToolValues.PageTypes.Entity });
        Assert.False(legacy.IsError, legacy.Text);
        Assert.Contains("\ntype: entity\n---\n\n## 要点\n- 内容\n", PageText("my-app/legacy"));
    }

    [Fact]
    public async Task Non_owned_lines_stay_byte_identical_and_user_edits_are_marked_in_commit()
    {
        const string page = "my-app/hand";
        var original = """
            ---
            title: 手写标题
            status: draft
            aliases: [a1, a2]
            dates: { first: 2026-10-01, last: 2026-10-01 }
            # 手写的页头注释
            ---

            前言：人工写的段落。

            ## 现象
            ```bash
            ## 不是小节
            ```

            ## 根因
            内容。
            """.ReplaceLineEndings("\n") + "\n";
        WriteMemoryFile("pages/my-app/hand.md", original);

        var result = await Service.Tools.WritePageAsync(Header(page, addAliases: ["新别名"]));

        Assert.False(result.IsError, result.Text);
        Assert.Equal(
            original.Replace("aliases: [a1, a2]", "aliases: [a1, a2, 新别名]").Replace("last: 2026-10-01", "last: 2026-11-02"),
            PageText(page));
        Assert.Equal("pages: header my-app/hand (with user edits)", Git("log", "-1", "--format=%s").Trim());
        Assert.Empty(Git("status", "--porcelain").Trim());
    }

    [GeneratedRegex(@"\[([0-9a-f]{6})\]")]
    private static partial Regex CodePattern();
}
