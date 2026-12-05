using System.Text.RegularExpressions;

using static TacitMemory.Core.Tests.ShortCodes;

namespace TacitMemory.Core.Tests;

public sealed partial class PersonaAddTests : CoreTestBase
{
    // Secret-shaped sample assembled at runtime so scanners do not flag this file.
    private static readonly string OpenAiKey = "sk-" + "proj-Abc123def456GHI789jkl012MNO345";
    private const string Today = "2026-11-02";

    public PersonaAddTests()
    {
        Home.UseManualSources();
        InitReady();
    }

    private string PersonaMd => Path.Combine(Memory, "persona.md");
    private string AgentsMd => Path.Combine(Home.UserHome, ".omp", "agent", "AGENTS.md");

    private static WritePersonaRequest Add(string? section, string? text, string? source = "发布前必须问我", bool? confirmNoSecret = null) => new()
    {
        Op = "add",
        Section = section,
        Text = text,
        Source = source,
        ConfirmNoSecret = confirmNoSecret,
    };

    private static WritePersonaRequest InScope(WritePersonaRequest request, string scope, string? trigger = null) =>
        request with { Scope = scope, Trigger = trigger };

    [GeneratedRegex(@"\[([0-9a-f]{6}(?:-\d+)?)\]")]
    private static partial Regex CodeInReply();

    private static string CodeOf(ToolResult result) => CodeInReply().Match(result.Text).Groups[1].Value;

    private void WritePersona(string text) => WriteMemoryFile("persona.md", text);

    [Fact]
    public async Task Add_appends_entry_commits_only_persona_re_renders_resident_and_backs_up()
    {
        Home.Bind();
        WritePersona("## Red lines\n- 不要删库；改为先备份（理由：不可逆）\n  <!-- 2026-10-25 quote「别删库」 -->\n\n## Working rules\n\n## Preferences\n\n## Profile\n- 系统：Windows 11 x64\n");
        Git("add", "persona.md");
        Git("commit", "-q", "-m", "test: persona baseline");
        WriteMemoryFile("notes.txt", "staged by the user\n");
        Git("add", "notes.txt");

        var redLine = await Service.Tools.WritePersonaAsync(Add("red_lines", "不要自行发布版本；改为先请用户确认"));

        Assert.False(redLine.IsError, redLine.Text);
        Assert.True(redLine.Written);
        Assert.Equal(
            "## Red lines\n- 不要删库；改为先备份（理由：不可逆）\n  <!-- 2026-10-25 quote「别删库」 -->\n"
            + $"- 不要自行发布版本；改为先请用户确认\n  <!-- {Today} quote「发布前必须问我」 -->\n\n## Working rules\n\n## Preferences\n\n## Profile\n- 系统：Windows 11 x64\n",
            File.ReadAllText(PersonaMd));
        Assert.Equal(ShortOf("不要自行发布版本；改为先请用户确认"), CodeOf(redLine));
        Assert.Contains("The section now has 2 entries.", redLine.Text);
        Assert.Equal($"persona: add {ShortOf("不要自行发布版本；改为先请用户确认")}", Git("log", "-1", "--format=%s").Trim());
        Assert.Equal("persona.md", Git("show", "--name-only", "--format=", "HEAD").Trim());
        Assert.Equal("A  notes.txt", Git("status", "--porcelain").TrimEnd());

        await Service.SettledAsync();
        Assert.True(File.Exists(Path.Combine(Home.TacitHome, "backups", $"auto-{Today}.zip")));
        Assert.Contains("- 不要自行发布版本；改为先请用户确认\n", File.ReadAllText(AgentsMd));
        Assert.DoesNotContain(ShortOf("不要自行发布版本；改为先请用户确认"), File.ReadAllText(AgentsMd));

        // Other sections accept arbitrary wording, long single-line text, duplicate text gets -2 suffix.
        Assert.False((await Service.Tools.WritePersonaAsync(Add("profile", "主力语言：C#", "我主要写 C#"))).IsError);
        Assert.False((await Service.Tools.WritePersonaAsync(Add("working_rules", "需求不清时先追问"))).IsError);
        var pref1 = await Service.Tools.WritePersonaAsync(Add("preferences", "沟通：先要结论", "先要结论"));
        var pref2 = await Service.Tools.WritePersonaAsync(Add("preferences", "沟通：先要结论", "再说一遍"));
        var lengthy = await Service.Tools.WritePersonaAsync(Add("preferences", "偏好：" + new string('x', 2000)));
        Assert.False(lengthy.IsError, lengthy.Text);
        Assert.Equal(ShortOf("沟通：先要结论"), CodeOf(pref1));
        Assert.Equal($"{ShortOf("沟通：先要结论")}-2", CodeOf(pref2));
        var persona = File.ReadAllText(PersonaMd);
        Assert.Contains($"- 主力语言：C#\n  <!-- {Today} quote「我主要写 C#」 -->\n", persona);
        Assert.Contains("- 需求不清时先追问\n", persona);
        Assert.Contains(new string('x', 2000), persona);
    }

    [Fact]
    public async Task Add_accepts_unlimited_entries_domains_and_english_headings()
    {
        WritePersona("## Red lines\n- Don't delete the database; instead back it up first\n"
            + string.Concat(Enumerable.Range(1, 6).Select(i => $"- 不要做{i}；改为做{i}\n"))
            + "\n## Working rules\n\n## Preferences\n\n## Profile\n");

        var red = await Service.Tools.WritePersonaAsync(Add("red_lines", "Don't publish without asking; instead ask the user", "ask me first"));
        Assert.False(red.IsError, red.Text);
        Assert.Contains("The section now has 8 entries.", red.Text);
        Assert.Contains($"- Don't publish without asking; instead ask the user\n  <!-- {Today} quote「ask me first」 -->\n\n## Working rules", File.ReadAllText(PersonaMd));

        for (var i = 1; i <= 12; i++)
            Assert.False((await Service.Tools.WritePersonaAsync(Add("preferences", $"节奏{i}：短句优先"))).IsError);
        for (var i = 1; i <= 11; i++)
            Assert.False((await Service.Tools.WritePersonaAsync(InScope(Add("preferences", $"验证{i}：先走测试库", "先走测试库"), $"domain:area{i}", "执行迁移时"))).IsError);

        var persona = File.ReadAllText(PersonaMd);
        for (var i = 1; i <= 11; i++)
            Assert.Contains($"## Domain: area{i}", persona);
    }

    [Theory]
    [InlineData(
        "## Red lines\n- 不要删库；改为先备份\n\n## Working rules\n- 需求不清时 → 先追问\n\n## Profile\n- 系统：Windows 11 x64\n",
        "preferences", "沟通：先要结论", "先要结论",
        "## Red lines\n- 不要删库；改为先备份\n\n## Working rules\n- 需求不清时 → 先追问\n\n## Preferences\n- 沟通：先要结论\n  <!-- 2026-11-02 quote「先要结论」 -->\n\n## Profile\n- 系统：Windows 11 x64\n")]
    [InlineData(
        "## Preferences\n- 沟通：先要结论\n\n## Profile\n- 系统：Windows 11 x64\n",
        "red_lines", "不要删库；改为先备份", "别删库",
        "## Red lines\n- 不要删库；改为先备份\n  <!-- 2026-11-02 quote「别删库」 -->\n\n## Preferences\n- 沟通：先要结论\n\n## Profile\n- 系统：Windows 11 x64\n")]
    [InlineData(
        "## 其他\n- 临时记录的一条\n",
        "profile", "系统：Windows 11 x64", "发布前必须问我",
        "## 其他\n- 临时记录的一条\n\n## Profile\n- 系统：Windows 11 x64\n  <!-- 2026-11-02 quote「发布前必须问我」 -->\n")]
    public async Task Missing_global_section_heading_is_restored_in_canonical_position(string initial, string section, string text, string source, string expected)
    {
        WritePersona(initial);

        var result = await Service.Tools.WritePersonaAsync(Add(section, text, source));

        Assert.False(result.IsError, result.Text);
        Assert.Equal(expected, File.ReadAllText(PersonaMd));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\u2028")]
    [InlineData("\u2029")]
    [InlineData("\u0085")]
    public async Task Line_breaks_in_text_or_source_are_refused(string br)
    {
        WritePersona("## Preferences\n- 沟通：先要结论\n\n## Profile\n- 系统：Windows 11 x64\n");
        var before = File.ReadAllText(PersonaMd);

        var inText = await Service.Tools.WritePersonaAsync(Add("preferences", $"沟通：先说结论{br}再附依据"));
        var inSource = await Service.Tools.WritePersonaAsync(Add("preferences", "沟通：少用表格", $"少用表格{br}再说"));
        var inReplace = await Service.Tools.WritePersonaAsync(new WritePersonaRequest
        {
            Op = "replace",
            Hash = ShortOf("沟通：先要结论"),
            Text = $"沟通：多用{br}列表",
            Source = "多用列表",
        });

        Assert.True(inText.IsError, inText.Text);
        Assert.Contains("one line", inText.Text);
        Assert.True(inSource.IsError, inSource.Text);
        Assert.True(inReplace.IsError, inReplace.Text);
        Assert.Equal(before, File.ReadAllText(PersonaMd));
    }

    [Fact]
    public async Task Comment_end_secrets_non_utf8_and_uncommitted_user_edits_are_handled()
    {
        var commentEnd = await Service.Tools.WritePersonaAsync(Add("preferences", "沟通：先要结论", "原话 --> 不对"));
        Assert.True(commentEnd.IsError);
        Assert.Contains("-->", commentEnd.Text);

        var inText = await Service.Tools.WritePersonaAsync(Add("profile", $"密钥：{OpenAiKey}", "放心用"));
        var inSource = await Service.Tools.WritePersonaAsync(Add("profile", "系统：Windows 11", $"密钥是 {OpenAiKey}"));
        var inTrigger = await Service.Tools.WritePersonaAsync(InScope(Add("preferences", "验证：先在测试库演练"), "domain:db-migration", $"密钥 {OpenAiKey}"));
        Assert.All(new[] { inText, inSource, inTrigger }, r => { Assert.True(r.IsError); Assert.Contains("confirm_no_secret", r.Text); });
        Assert.DoesNotContain("sk-", File.ReadAllText(PersonaMd), StringComparison.Ordinal);

        var confirmed = await Service.Tools.WritePersonaAsync(Add("profile", $"密钥：{OpenAiKey}", "放心用", confirmNoSecret: true));
        Assert.False(confirmed.IsError, confirmed.Text);
        Assert.Contains(OpenAiKey, File.ReadAllText(PersonaMd));

        // Uncommitted user edit is committed with (with user edits) marker.
        WritePersona("## Red lines\n\n## Working rules\n\n## Preferences\n- 用户手写的一条\n\n## Profile\n");
        var withEdits = await Service.Tools.WritePersonaAsync(Add("preferences", "沟通：先要结论", "先要结论"));
        Assert.False(withEdits.IsError, withEdits.Text);
        Assert.Equal($"persona: add {ShortOf("沟通：先要结论")} (with user edits)", Git("log", "-1", "--format=%s").Trim());
        Assert.Empty(Git("status", "--porcelain").Trim());

        // Non-UTF8 file is refused and left untouched.
        var bytes = new byte[] { 0x23, 0x23, 0x20, 0xFF, 0xFE, 0x0A };
        File.WriteAllBytes(PersonaMd, bytes);
        var badEncoding = await Service.Tools.WritePersonaAsync(Add("profile", "系统：Windows 11"));
        Assert.True(badEncoding.IsError);
        Assert.False(badEncoding.Written);
        Assert.Equal(bytes, File.ReadAllBytes(PersonaMd));
    }

    [Fact]
    public async Task Invalid_ops_sections_missing_unknown_and_misplaced_parameters_are_refused()
    {
        var before = File.ReadAllText(PersonaMd);
        var commits = Git("rev-list", "--count", "HEAD").Trim();

        var missingParams = await Service.Tools.WritePersonaAsync(Add(null, null, null));
        Assert.True(missingParams.IsError);
        Assert.Contains("persona_section", missingParams.Text);
        Assert.Contains("text", missingParams.Text);
        Assert.Contains("source", missingParams.Text);
        Assert.Contains("Next step:", missingParams.Text);

        var badSection = await Service.Tools.WritePersonaAsync(Add("Red Lines", "不要删库；改为先备份"));
        Assert.True(badSection.IsError);
        Assert.Contains("red_lines", badSection.Text);
        Assert.Contains("working_rules", badSection.Text);
        Assert.Contains("preferences", badSection.Text);
        Assert.Contains("profile", badSection.Text);

        var misplacedHash = await Service.Tools.WritePersonaAsync(Add("profile", "系统：Windows 11") with { Hash = "a3f9c2" });
        Assert.True(misplacedHash.IsError);
        Assert.Contains("hash", misplacedHash.Text);

        var unknownOp = await Service.Tools.WritePersonaAsync(new WritePersonaRequest { Op = "rewrite" });
        var missingOp = await Service.Tools.WritePersonaAsync(new WritePersonaRequest());
        Assert.True(unknownOp.IsError);
        Assert.Contains("add, propose, replace, delete", unknownOp.Text);
        Assert.True(missingOp.IsError);
        Assert.Contains("op", missingOp.Text);

        var unknownParam = await Service.Tools.WritePersonaAsync(Add("preferences", "沟通：先要结论") with { UnknownParameters = ["content"] });
        Assert.StartsWith("Refused: Unknown parameter content.\nNext step: Call write_persona again with only the parameters for op add: persona_section, text, source, scope, trigger, confirm_no_secret.", unknownParam.Text);

        var unknownWithMissingOp = await Service.Tools.WritePersonaAsync(new WritePersonaRequest { Section = "preferences", Text = "沟通：先要结论", UnknownParameters = ["content", "limit"] });
        var unknownWithMisplaced = await Service.Tools.WritePersonaAsync(new WritePersonaRequest { Op = "delete", Text = "沟通：先要结论", UnknownParameters = ["content"] });
        Assert.StartsWith("Refused:\n- Unknown parameter content.\n- Unknown parameter limit.\n- Missing parameter op.\nNext step: Call write_persona again with op set to one of: add, propose, replace, delete; its parameters are: op, persona_section, text, source, scope, trigger, confirm_no_secret, hash.", unknownWithMissingOp.Text);
        Assert.StartsWith("Refused:\n- Unknown parameter content.\n- Parameter text does not apply to op delete.\nNext step: Call write_persona again with only the parameters for op delete: hash.", unknownWithMisplaced.Text);

        Assert.Equal(before, File.ReadAllText(PersonaMd));
        Assert.Equal(commits, Git("rev-list", "--count", "HEAD").Trim());
    }

    [Fact]
    public async Task Scoped_add_creates_orders_and_restores_domain_and_workstream_blocks()
    {
        WritePersona("## Red lines\n- 不要删库；改为先备份\n\n## Working rules\n\n## Preferences\n\n## Profile\n- 系统：Windows 11 x64\n");
        Git("add", "persona.md");
        Git("commit", "-q", "-m", "test: persona baseline");

        // New domain creates block with trigger after global sections.
        var created = await Service.Tools.WritePersonaAsync(InScope(Add("working_rules", "结构变更 → 先在测试库演练", "先在测试库演练"), "domain:db-migration", "执行数据库迁移时"));
        Assert.False(created.IsError, created.Text);
        Assert.Equal(
            "## Red lines\n- 不要删库；改为先备份\n\n## Working rules\n\n## Preferences\n\n## Profile\n- 系统：Windows 11 x64\n\n"
            + $"## Domain: db-migration\nTrigger: 执行数据库迁移时\n### Working rules\n- 结构变更 → 先在测试库演练\n  <!-- {Today} quote「先在测试库演练」 -->\n",
            File.ReadAllText(PersonaMd));
        Assert.Equal(ShortOf("结构变更 → 先在测试库演练"), CodeOf(created));
        Assert.Contains("domain db-migration", created.Text);
        Assert.Contains("created", created.Text);
        Assert.Equal($"persona: add {ShortOf("结构变更 → 先在测试库演练")}", Git("log", "-1", "--format=%s").Trim());

        // Existing domain ignores a repeat trigger, restores missing Red lines before Working rules and Preferences after.
        var redLine = await Service.Tools.WritePersonaAsync(InScope(Add("red_lines", "不要直接改生产库；改为先走测试库", "别直接改生产"), "domain:db-migration", "完全不同的触发"));
        var pref = await Service.Tools.WritePersonaAsync(InScope(Add("preferences", "验证：先在测试库演练", "先走测试库"), "domain:db-migration"));
        Assert.False(redLine.IsError, redLine.Text);
        Assert.False(pref.IsError, pref.Text);
        Assert.Contains("The domain has 3 entries.", pref.Text);
        var domainText = File.ReadAllText(PersonaMd);
        Assert.DoesNotContain("完全不同的触发", domainText);
        Assert.True(domainText.IndexOf("### Red lines", StringComparison.Ordinal) < domainText.IndexOf("### Working rules", StringComparison.Ordinal));
        Assert.True(domainText.IndexOf("### Working rules", StringComparison.Ordinal) < domainText.IndexOf("### Preferences", StringComparison.Ordinal));

        // Workstream needs no trigger; domains come before workstreams, each sorted by name.
        Assert.False((await Service.Tools.WritePersonaAsync(InScope(Add("working_rules", "发版 → 先问我", "发版前问我"), "workstream:my-app"))).IsError);
        Assert.False((await Service.Tools.WritePersonaAsync(InScope(Add("preferences", "记录：先写结论", "先写结论"), "domain:alpha", "写记录时"))).IsError);
        Assert.False((await Service.Tools.WritePersonaAsync(InScope(Add("preferences", "日志：少打印", "少打印"), "workstream:alpha"))).IsError);

        var text = File.ReadAllText(PersonaMd);
        var positions = new[] { "\n## Preferences", "\n## Domain: alpha", "\n## Domain: db-migration", "\n## Workstream: alpha", "\n## Workstream: my-app" }
            .Select(h => text.IndexOf(h, StringComparison.Ordinal)).ToArray();
        Assert.All(positions, p => Assert.True(p >= 0, text));
        Assert.Equal(positions.Order().ToArray(), positions);
    }

    [Theory]
    [InlineData("area:migration", "global, workstream:<name> or domain:<label>")]
    [InlineData("domain:Migration", "global, workstream:<name> or domain:<label>")]
    [InlineData("domain:", "global, workstream:<name> or domain:<label>")]
    [InlineData("workstream:.hidden", "global, workstream:<name> or domain:<label>")]
    [InlineData("domain", "global, workstream:<name> or domain:<label>")]
    [InlineData("project:alpha", "workstream:<name>")]
    public async Task Invalid_scopes_are_refused(string scope, string expectedHint)
    {
        var result = await Service.Tools.WritePersonaAsync(InScope(Add("preferences", "验证：先在测试库演练"), scope, "执行迁移时"));
        Assert.True(result.IsError);
        Assert.False(result.Written);
        Assert.Contains(expectedHint, result.Text);
        Assert.Contains("Next step:", result.Text);
    }

    [Fact]
    public async Task New_domain_trigger_validation_requires_one_line_with_no_length_limit()
    {
        WritePersona("## Preferences\n- 沟通：先要结论\n");
        var before = File.ReadAllText(PersonaMd);
        var req = InScope(Add("preferences", "验证：先在测试库演练"), "domain:db-migration");

        var missing = await Service.Tools.WritePersonaAsync(req);
        var twoLines = await Service.Tools.WritePersonaAsync(req with { Trigger = "执行迁移\n验证" });
        Assert.True(missing.IsError);
        Assert.Contains("trigger", missing.Text);
        Assert.Contains("Next step:", missing.Text);
        Assert.True(twoLines.IsError);
        Assert.Contains("one line", twoLines.Text);
        Assert.Equal(before, File.ReadAllText(PersonaMd));

        var lengthy = await Service.Tools.WritePersonaAsync(req with { Trigger = new string('改', 300) + "时" });
        Assert.False(lengthy.IsError, lengthy.Text);
    }

    [Fact]
    public async Task Domain_entry_repeating_global_text_gets_suffixed_code_after_model_judges_distinct()
    {
        // Models are enabled so duplicate judgment runs; default "none" means distinct and write succeeds.
        InitReady(withModels: true);
        OpenService();
        Assert.False((await Service.Tools.WritePersonaAsync(Add("preferences", "沟通：先要结论", "先要结论"))).IsError);

        var result = await Service.Tools.WritePersonaAsync(InScope(Add("preferences", "沟通：先要结论", "再说一遍"), "domain:writing", "写文章时"));

        Assert.False(result.IsError, result.Text);
        Assert.True(Models.DecisionCalls >= 1, "the duplicate judgment did not run");
        Assert.Equal($"{ShortOf("沟通：先要结论")}-2", CodeOf(result));
        Assert.Contains("再说一遍", File.ReadAllText(PersonaMd));

        var replaced = await Service.Tools.WritePersonaAsync(new WritePersonaRequest
        {
            Op = "replace",
            Hash = $"{ShortOf("沟通：先要结论")}-2",
            Text = "沟通：写文章先给提纲",
            Source = "写文章先给提纲",
        });
        Assert.False(replaced.IsError, replaced.Text);
        Assert.DoesNotContain("再说一遍", File.ReadAllText(PersonaMd));
        Assert.Contains("沟通：写文章先给提纲", File.ReadAllText(PersonaMd));

        var deleted = await Service.Tools.WritePersonaAsync(new WritePersonaRequest { Op = "delete", Hash = ShortOf("沟通：写文章先给提纲") });
        Assert.False(deleted.IsError, deleted.Text);
        Assert.DoesNotContain("沟通：写文章先给提纲", File.ReadAllText(PersonaMd));
        Assert.Contains("沟通：先要结论", File.ReadAllText(PersonaMd));
    }
}
