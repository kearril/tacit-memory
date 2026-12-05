using System.Text.RegularExpressions;

using static TacitMemory.Core.Tests.ShortCodes;

namespace TacitMemory.Core.Tests;

public sealed class PersonaReplaceDeleteTests : CoreTestBase
{
    private static readonly string OpenAiKey = "sk-" + "proj-Abc123def456GHI789jkl012MNO345";
    private const string Today = "2026-11-02";

    // Includes unknown section, hand-written comment, and continuation line that rewrites must preserve byte-for-byte.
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
        - 反感客套和铺垫

        ## 备注
        <!-- 手写的说明 -->
        - 这一节不是四节之一

        ## Profile
        - 系统：Windows 11 x64
          另有 WSL 环境
          <!-- 2026-10-01 quote「我用 Windows」 -->
        - 主力语言：C#

        """;

    public PersonaReplaceDeleteTests()
    {
        Home.UseManualSources();
        InitReady();
    }

    private string PersonaMd => Path.Combine(Memory, "persona.md");
    private string AgentsMd => Path.Combine(Home.UserHome, ".omp", "agent", "AGENTS.md");
    private static string Lf(string text) => text.ReplaceLineEndings("\n");

    private void CommitPersona(string text)
    {
        WriteMemoryFile("persona.md", text);
        Git("add", "persona.md");
        Git("commit", "-q", "-m", "test: persona baseline");
    }

    private static WritePersonaRequest Replace(string? hash, string? text, string? source = "先说结论", bool? confirmNoSecret = null) => new()
    {
        Op = "replace",
        Hash = hash,
        Text = text,
        Source = source,
        ConfirmNoSecret = confirmNoSecret,
    };

    private static WritePersonaRequest Delete(string? hash) => new() { Op = "delete", Hash = hash };

    [Fact]
    public async Task Replace_rewrites_in_place_handles_missing_quote_noop_resident_sync_and_user_edits()
    {
        Home.Bind();
        CommitPersona(Fixture);
        WriteMemoryFile("notes.txt", "staged by the user\n");
        Git("add", "notes.txt");
        var newCode = ShortOf("沟通：先说结论，再讲依据");

        var replaced = await Service.Tools.WritePersonaAsync(Replace(ShortOf("沟通：先要结论"), "沟通：先说结论，再讲依据"));
        Assert.False(replaced.IsError, replaced.Text);
        Assert.True(replaced.Written);
        Assert.Contains($"[{newCode}]", replaced.Text);
        var afterFirst = Lf(Fixture).Replace(
            "- 沟通：先要结论\n  <!-- 2026-10-21 quote「先说结论」 -->\n",
            $"- 沟通：先说结论，再讲依据\n  <!-- {Today} quote「先说结论」 -->\n");
        Assert.Equal(afterFirst, File.ReadAllText(PersonaMd));
        Assert.Equal($"persona: replace {newCode}", Git("log", "-1", "--format=%s").Trim());
        Assert.Equal("persona.md", Git("show", "--name-only", "--format=", "HEAD").Trim());
        Assert.Equal("A  notes.txt", Git("status", "--porcelain").TrimEnd());

        await Service.SettledAsync();
        Assert.Contains("- 沟通：先说结论，再讲依据\n", File.ReadAllText(AgentsMd));
        Assert.DoesNotContain("- 沟通：先要结论\n", File.ReadAllText(AgentsMd));

        // Identical text and source is a no-op with no commit.
        var head = Git("rev-parse", "HEAD").Trim();
        var noop = await Service.Tools.WritePersonaAsync(Replace(newCode, "沟通：先说结论，再讲依据", "先说结论"));
        Assert.False(noop.IsError, noop.Text);
        Assert.False(noop.Written);
        Assert.Equal(head, Git("rev-parse", "HEAD").Trim());

        // Entry without quote gets today's quote; red lines & working rules take any wording.
        var addedQuote = await Service.Tools.WritePersonaAsync(Replace(ShortOf("反感客套和铺垫"), "反感客套、铺垫和寒暄", "别绕弯子"));
        Assert.False(addedQuote.IsError, addedQuote.Text);
        Assert.Equal(
            afterFirst.Replace("- 反感客套和铺垫\n", $"- 反感客套、铺垫和寒暄\n  <!-- {Today} quote「别绕弯子」 -->\n"),
            File.ReadAllText(PersonaMd));
        Assert.False((await Service.Tools.WritePersonaAsync(Replace(ShortOf("不要删库；改为先备份"), "不要删库"))).IsError);
        Assert.False((await Service.Tools.WritePersonaAsync(Replace(ShortOf("需求不清时 → 先连续追问"), "需求不清时先追问"))).IsError);

        // Uncommitted user edit is committed with (with user edits).
        WriteMemoryFile("persona.md", File.ReadAllText(PersonaMd).Replace("- 主力语言：C#\n", "- 主力语言：C# 与 Python\n"));
        var withEdits = await Service.Tools.WritePersonaAsync(Replace(ShortOf("反感客套、铺垫和寒暄"), "反感客套", "别客套"));
        Assert.False(withEdits.IsError, withEdits.Text);
        Assert.Equal($"persona: replace {ShortOf("反感客套")} (with user edits)", Git("log", "-1", "--format=%s").Trim());
    }

    [Fact]
    public async Task Delete_removes_entry_with_continuation_and_quote_keeps_heading_and_backs_up()
    {
        CommitPersona(Fixture);
        var code = ShortOf("系统：Windows 11 x64\n另有 WSL 环境");

        var deleted = await Service.Tools.WritePersonaAsync(Delete(code));

        Assert.False(deleted.IsError, deleted.Text);
        Assert.True(deleted.Written);
        Assert.Contains("系统：Windows 11 x64", deleted.Text);
        Assert.Contains("另有 WSL 环境", deleted.Text);
        Assert.Equal(
            Lf(Fixture).Replace("- 系统：Windows 11 x64\n  另有 WSL 环境\n  <!-- 2026-10-01 quote「我用 Windows」 -->\n", ""),
            File.ReadAllText(PersonaMd));
        Assert.Equal($"persona: delete {code}", Git("log", "-1", "--format=%s").Trim());
        Assert.Equal("persona.md", Git("show", "--name-only", "--format=", "HEAD").Trim());
        await Service.SettledAsync();
        Assert.True(File.Exists(Path.Combine(Home.TacitHome, "backups", $"auto-{Today}.zip")));

        // Deleting last entry keeps the section heading.
        CommitPersona("## Red lines\n\n## Working rules\n\n## Preferences\n- 沟通：先要结论\n\n## Profile\n");
        Assert.False((await Service.Tools.WritePersonaAsync(Delete(ShortOf("沟通：先要结论")))).IsError);
        Assert.Equal("## Red lines\n\n## Working rules\n\n## Preferences\n\n## Profile\n", File.ReadAllText(PersonaMd));
    }

    [Fact]
    public async Task Over_limit_sections_and_duplicate_suffixed_codes_support_replace_and_delete()
    {
        var red = string.Concat(Enumerable.Range(1, 6).Select(i => $"- 不要做{i}；改为做{i}\n"));
        var profile = string.Concat(Enumerable.Range(1, 11).Select(i => $"- 字段{i}：事实{i}\n"));
        CommitPersona("## Red lines\n" + red + "\n## Working rules\n\n## Preferences\n- 重复项\n- 重复项\n\n## Profile\n" + profile);

        Assert.False((await Service.Tools.WritePersonaAsync(Replace(ShortOf("不要做6；改为做6"), "不要做六；改为做六"))).IsError);
        Assert.False((await Service.Tools.WritePersonaAsync(Delete(ShortOf("不要做5；改为做5")))).IsError);
        Assert.False((await Service.Tools.WritePersonaAsync(Delete(ShortOf("字段11：事实11")))).IsError);
        Assert.False((await Service.Tools.WritePersonaAsync(Delete(ShortOf("重复项") + "-2"))).IsError);

        var text = File.ReadAllText(PersonaMd);
        Assert.Contains("不要做六；改为做六", text);
        Assert.DoesNotContain("不要做5", text);
        Assert.DoesNotContain("字段11", text);
        Assert.Contains("字段10：事实10", text);
        Assert.Single(Regex.Matches(text, "重复项"));
    }

    [Fact]
    public async Task Replace_and_delete_preserve_domain_and_workstream_blocks()
    {
        CommitPersona(
            "## Preferences\n- 沟通：先要结论\n\n## Domain: db-migration\nTrigger: 执行迁移时\n### Working rules\n- 变更结构 → 先备份\n  <!-- 2026-10-25 quote「先备份」 -->\n\n"
            + "## Workstream: my-app\n### Working rules\n- 发版 → 先问我\n  <!-- 2026-10-25 quote「发版前问我」 -->\n");

        var replaced = await Service.Tools.WritePersonaAsync(Replace(ShortOf("变更结构 → 先备份"), "变更结构 → 先检查锁表风险", "先检查锁表"));
        var deleted = await Service.Tools.WritePersonaAsync(Delete(ShortOf("发版 → 先问我")));

        Assert.False(replaced.IsError, replaced.Text);
        Assert.Contains("of domain db-migration", replaced.Text);
        Assert.False(deleted.IsError, deleted.Text);
        Assert.Contains("of workstream my-app", deleted.Text);
        Assert.Equal(
            $"## Preferences\n- 沟通：先要结论\n\n## Domain: db-migration\nTrigger: 执行迁移时\n### Working rules\n- 变更结构 → 先检查锁表风险\n  <!-- {Today} quote「先检查锁表」 -->\n\n"
            + "## Workstream: my-app\n### Working rules\n",
            File.ReadAllText(PersonaMd));
    }

    [Fact]
    public async Task Missing_stale_and_unknown_hashes_are_refused_pointing_to_recall()
    {
        CommitPersona(Fixture + "\n## Domain: db-migration\nTrigger: 执行迁移时\n### Working rules\n- 变更结构 → 先备份\n");
        var before = File.ReadAllText(PersonaMd);
        var head = Git("rev-parse", "HEAD").Trim();

        var missingReplace = await Service.Tools.WritePersonaAsync(Replace(null, "沟通：先说结论", "先说结论"));
        var missingDelete = await Service.Tools.WritePersonaAsync(Delete(null));
        var unknownDelete = await Service.Tools.WritePersonaAsync(Delete("ffffff"));

        foreach (var refusal in new[] { missingReplace, missingDelete, unknownDelete })
        {
            Assert.True(refusal.IsError);
            Assert.False(refusal.Written);
            Assert.StartsWith("Refused:", refusal.Text);
            Assert.Contains("Next step: Call recall with kind=persona to read the short codes", refusal.Text);
            Assert.DoesNotContain("Related:", refusal.Text);
            Assert.DoesNotContain($"[{ShortOf("沟通：先要结论")}]", refusal.Text);
            Assert.DoesNotContain($"[{ShortOf("变更结构 → 先备份")}]", refusal.Text);
            Assert.DoesNotContain("Domain db-migration", refusal.Text);
        }
        Assert.Equal(before, File.ReadAllText(PersonaMd));
        Assert.Equal(head, Git("rev-parse", "HEAD").Trim());

        // Optimistic concurrency: hand edit expires the old short code.
        var staleCode = ShortOf("反感客套和铺垫");
        WriteMemoryFile("persona.md", before.Replace("反感客套和铺垫", "反感客套、铺垫和寒暄"));
        var stale = await Service.Tools.WritePersonaAsync(Replace(staleCode, "反感客套、铺垫和寒暄", "别绕弯子"));
        Assert.True(stale.IsError);
        Assert.False(stale.Written);
        Assert.Contains("Next step: Call recall with kind=persona to read the short codes", stale.Text);
        Assert.DoesNotContain("Related:", stale.Text);
        Assert.DoesNotContain($"[{staleCode}]", stale.Text);
    }

    [Fact]
    public async Task Replace_and_delete_refuse_invalid_parameters_secrets_and_non_utf8()
    {
        CommitPersona(Fixture);
        var before = File.ReadAllText(PersonaMd);
        var code = ShortOf("反感客套和铺垫");

        var refusals = new (Task<ToolResult> Call, string Mention)[]
        {
            (Service.Tools.WritePersonaAsync(Replace(code, "反感客套和铺垫", "别绕弯子") with { Section = "preferences" }), "persona_section"),
            (Service.Tools.WritePersonaAsync(Replace(code, null, "别绕弯子")), "text"),
            (Service.Tools.WritePersonaAsync(Replace(code, "反感客套和铺垫", null)), "source"),
            (Service.Tools.WritePersonaAsync(Delete(code) with { Text = "反感客套和铺垫" }), "text"),
            (Service.Tools.WritePersonaAsync(Delete(code) with { Source = "别绕弯子" }), "source"),
            (Service.Tools.WritePersonaAsync(Delete(code) with { ConfirmNoSecret = true }), "confirm_no_secret"),
        };
        foreach (var (call, mention) in refusals)
        {
            var r = await call;
            Assert.True(r.IsError);
            Assert.Contains(mention, r.Text);
        }
        Assert.Equal(before, File.ReadAllText(PersonaMd));

        // Secrets in replace text or source require confirm_no_secret.
        Assert.True((await Service.Tools.WritePersonaAsync(Replace(code, $"密钥：{OpenAiKey}", "放心用"))).IsError);
        Assert.True((await Service.Tools.WritePersonaAsync(Replace(code, "反感客套和铺垫", $"密钥是 {OpenAiKey}"))).IsError);
        Assert.DoesNotContain("sk-", File.ReadAllText(PersonaMd), StringComparison.Ordinal);
        var confirmed = await Service.Tools.WritePersonaAsync(Replace(code, $"密钥：{OpenAiKey}", "放心用", confirmNoSecret: true));
        Assert.False(confirmed.IsError, confirmed.Text);
        Assert.Contains(OpenAiKey, File.ReadAllText(PersonaMd));

        // Non-UTF8 persona file refused for both ops.
        var bytes = new byte[] { 0x23, 0x23, 0x20, 0xFF, 0xFE, 0x0A };
        File.WriteAllBytes(PersonaMd, bytes);
        var badReplace = await Service.Tools.WritePersonaAsync(Replace("abc123", "反感客套和铺垫", "别绕弯子"));
        var badDelete = await Service.Tools.WritePersonaAsync(Delete("abc123"));
        Assert.True(badReplace.IsError && !badReplace.Written);
        Assert.True(badDelete.IsError && !badDelete.Written);
        Assert.Equal(bytes, File.ReadAllBytes(PersonaMd));
    }
}
