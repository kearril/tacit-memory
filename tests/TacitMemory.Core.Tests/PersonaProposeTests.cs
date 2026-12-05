using System.Text.RegularExpressions;

using static TacitMemory.Core.Tests.ShortCodes;

namespace TacitMemory.Core.Tests;

public sealed partial class PersonaProposeTests : CoreTestBase
{
    private static readonly string OpenAiKey = "sk-" + "proj-Abc123def456GHI789jkl012MNO345";
    private const string Today = "2026-11-02";

    public PersonaProposeTests() => Home.UseManualSources();

    private string PersonaMd => Path.Combine(Memory, "persona.md");
    private string CandidatesMd => Path.Combine(Memory, "candidates.md");
    private string AgentsMd => Path.Combine(Home.UserHome, ".omp", "agent", "AGENTS.md");

    private static WritePersonaRequest Propose(string? section, string? text, string? source = "先说结论", bool? confirmNoSecret = null, string? scope = null) => new()
    {
        Op = "propose",
        Section = section,
        Text = text,
        Source = source,
        ConfirmNoSecret = confirmNoSecret,
        Scope = scope,
    };

    [GeneratedRegex(@"\[[0-9a-f]{6}")]
    private static partial Regex ShortCodeInReply();

    private void WriteCandidates(string text) => WriteMemoryFile("candidates.md", text);

    private void CommitBaselineWithStagedNotes()
    {
        Git("add", "candidates.md");
        Git("commit", "-q", "-m", "test: candidates baseline");
        WriteMemoryFile("notes.txt", "staged by the user\n");
        Git("add", "notes.txt");
    }

    [Fact]
    public async Task Propose_appends_candidate_commits_only_candidates_backs_up_and_skips_resident_rerender()
    {
        InitReady();
        _ = Service;
        Home.Bind();
        File.WriteAllText(AgentsMd, File.ReadAllText(AgentsMd).Replace("</user_memory>", "STALE\n</user_memory>", StringComparison.Ordinal));
        WriteCandidates(
            "## Candidates\n\n### 每次提交前都运行全量测试\nBelongs to: Working rules\n- 2026-10-27 quote「跑一下全部测试」\n\n"
            + "## Rejection list\n\n手写的注释\n");
        CommitBaselineWithStagedNotes();
        var personaBefore = File.ReadAllText(PersonaMd);

        var result = await Service.Tools.WritePersonaAsync(Propose("preferences", "沟通：先要结论"));

        Assert.False(result.IsError, result.Text);
        Assert.True(result.Written);
        Assert.Equal(
            "## Candidates\n\n### 每次提交前都运行全量测试\nBelongs to: Working rules\n- 2026-10-27 quote「跑一下全部测试」\n\n"
            + $"### 沟通：先要结论\nBelongs to: Preferences\n- {Today} quote「先说结论」\n\n"
            + "## Rejection list\n\n手写的注释\n",
            File.ReadAllText(CandidatesMd));
        Assert.Equal(personaBefore, File.ReadAllText(PersonaMd));
        Assert.Contains("new candidate", result.Text);
        Assert.Contains("scope: global", result.Text);
        Assert.DoesNotContain("days", result.Text);
        Assert.DoesNotMatch(ShortCodeInReply(), result.Text);
        Assert.Equal($"candidates: propose {ShortOf("沟通：先要结论")}", Git("log", "-1", "--format=%s").Trim());
        Assert.Equal("candidates.md", Git("show", "--name-only", "--format=", "HEAD").Trim());
        Assert.Equal("A  notes.txt", Git("status", "--porcelain").TrimEnd());

        await Service.SettledAsync();
        Assert.True(File.Exists(Path.Combine(Home.TacitHome, "backups", $"auto-{Today}.zip")));
        Assert.Contains("STALE", File.ReadAllText(AgentsMd), StringComparison.Ordinal);

        // Unlike propose, add re-renders the bound resident block.
        Assert.False((await Service.Tools.WritePersonaAsync(new WritePersonaRequest { Op = "add", Section = "profile", Text = "系统：Windows 11", Source = "我用 Windows" })).IsError);
        await Service.SettledAsync();
        Assert.DoesNotContain("STALE", File.ReadAllText(AgentsMd));

        // Uncommitted user edit to candidates is marked in commit subject; arbitrary length/wording accepted.
        WriteCandidates("## Candidates\n\n### 用户手写的一条\nBelongs to: Preferences\n- 2026-10-30 quote「手写」\n\n## Rejection list\n");
        var lengthy = await Service.Tools.WritePersonaAsync(Propose("preferences", "偏好：" + new string('x', 2000)));
        Assert.False(lengthy.IsError, lengthy.Text);
        Assert.Contains("(with user edits)", Git("log", "-1", "--format=%s").Trim());
        Assert.Contains(new string('x', 2000), File.ReadAllText(CandidatesMd));
        Assert.False((await Service.Tools.WritePersonaAsync(Propose("profile", "系统 Windows 11"))).IsError);
    }

    [Theory]
    [InlineData(
        "## Rejection list\n\n### 旧的\nBelongs to: Preferences\n- 2026-10-20 rejected quote「算了」\n",
        "working_rules", "需求不清时 → 先追问", "先追问",
        "## Candidates\n\n### 需求不清时 → 先追问\nBelongs to: Working rules\n- 2026-11-02 quote「先追问」\n\n## Rejection list\n\n### 旧的\nBelongs to: Preferences\n- 2026-10-20 rejected quote「算了」\n")]
    [InlineData(
        "## 其他\n- 手写\n",
        "preferences", "沟通：先要结论", "先要结论",
        "## 其他\n- 手写\n\n## Candidates\n\n### 沟通：先要结论\nBelongs to: Preferences\n- 2026-11-02 quote「先要结论」\n")]
    [InlineData(
        "## Candidates\n\n## Rejection list\n",
        "profile", "系统：Windows 11", "我用 Windows",
        "## Candidates\n\n### 系统：Windows 11\nBelongs to: Profile\n- 2026-11-02 quote「我用 Windows」\n\n## Rejection list\n")]
    public async Task Propose_places_candidate_under_or_restores_candidates_heading(string initial, string section, string text, string source, string expected)
    {
        InitReady();
        WriteCandidates(initial);

        var result = await Service.Tools.WritePersonaAsync(Propose(section, text, source));

        Assert.False(result.IsError, result.Text);
        Assert.Equal(expected, File.ReadAllText(CandidatesMd));
    }

    [Fact]
    public async Task Propose_refuses_red_lines_bad_inputs_secrets_and_non_utf8()
    {
        InitReady();
        WriteCandidates("## Candidates\n\n## Rejection list\n");
        var before = File.ReadAllText(CandidatesMd);

        // Red lines are user-only and cannot be proposed.
        var redLine = await Service.Tools.WritePersonaAsync(Propose("red_lines", "不要删库；改为先备份"));
        Assert.True(redLine.IsError && !redLine.Written);
        Assert.StartsWith("Refused:", redLine.Text);
        Assert.Contains("user", redLine.Text);
        Assert.Contains("op=add", redLine.Text);

        // Multiline, comment-end, missing source, unknown section, bad scope, misplaced trigger.
        var multiText = await Service.Tools.WritePersonaAsync(Propose("preferences", "沟通：\n先要结论"));
        var multiSource = await Service.Tools.WritePersonaAsync(Propose("preferences", "沟通：先要结论", "第一行\n第二行"));
        var commentEnd = await Service.Tools.WritePersonaAsync(Propose("preferences", "沟通：先要结论", "原话 --> 不对"));
        var noSource = await Service.Tools.WritePersonaAsync(Propose("preferences", "沟通：先要结论", source: null));
        var badSection = await Service.Tools.WritePersonaAsync(Propose("Red Lines", "不要删库；改为先备份"));
        var badScope = await Service.Tools.WritePersonaAsync(Propose("preferences", "备份：先写快照再执行", scope: "domain:Bad Name"));
        var withTrigger = await Service.Tools.WritePersonaAsync(Propose("preferences", "备份：先写快照再执行", scope: "domain:db-migration") with { Trigger = "执行迁移时" });

        Assert.All(new[] { multiText, multiSource, commentEnd, noSource, badSection, badScope, withTrigger }, r => Assert.True(r.IsError && !r.Written));
        Assert.Contains("-->", commentEnd.Text);
        Assert.Contains("source", noSource.Text);
        Assert.Contains("red_lines", badSection.Text);
        Assert.Contains("profile", badSection.Text);
        Assert.Contains("domain:<label>", badScope.Text);
        Assert.Contains("op=propose", badScope.Text);
        Assert.Contains("Parameter trigger does not apply to op propose.", withTrigger.Text);
        Assert.Equal(before, File.ReadAllText(CandidatesMd));

        // Secrets in text or source refused until confirmed.
        Assert.True((await Service.Tools.WritePersonaAsync(Propose("profile", $"密钥：{OpenAiKey}", "放心用"))).IsError);
        Assert.True((await Service.Tools.WritePersonaAsync(Propose("profile", "系统：Windows 11", $"密钥是 {OpenAiKey}"))).IsError);
        Assert.DoesNotContain("sk-", File.ReadAllText(CandidatesMd), StringComparison.Ordinal);
        var confirmed = await Service.Tools.WritePersonaAsync(Propose("profile", $"密钥：{OpenAiKey}", "放心用", confirmNoSecret: true));
        Assert.False(confirmed.IsError, confirmed.Text);
        Assert.Contains(OpenAiKey, File.ReadAllText(CandidatesMd));

        // Non-UTF8 candidates.md refused untouched.
        var bytes = new byte[] { 0x23, 0x23, 0x20, 0xFF, 0xFE, 0x0A };
        File.WriteAllBytes(CandidatesMd, bytes);
        var badEncoding = await Service.Tools.WritePersonaAsync(Propose("preferences", "沟通：先要结论"));
        Assert.True(badEncoding.IsError && !badEncoding.Written);
        Assert.Equal(bytes, File.ReadAllBytes(CandidatesMd));
    }

    [Theory]
    [InlineData(MemoryLanguage.Zh, "domain:db-migration", "备份：先写快照再执行", "先写快照再执行")]
    [InlineData(MemoryLanguage.Zh, "workstream:my-app", "备份：先写快照再执行", "先写快照再执行")]
    [InlineData(MemoryLanguage.En, "domain:db-migration", "Backup: snapshot before migration", "snapshot first")]
    public async Task Scoped_proposal_writes_scope_line(MemoryLanguage language, string scope, string text, string source)
    {
        InitReady(language: language);
        WriteCandidates("## Candidates\n\n## Rejection list\n");

        var result = await Service.Tools.WritePersonaAsync(Propose("preferences", text, source, scope: scope));

        Assert.False(result.IsError, result.Text);
        Assert.Contains($"scope: {scope}", result.Text);
        Assert.Equal(
            $"## Candidates\n\n### {text}\nBelongs to: Preferences\nScope: {scope}\n- {Today} quote「{source}」\n\n## Rejection list\n",
            File.ReadAllText(CandidatesMd));
    }
}
