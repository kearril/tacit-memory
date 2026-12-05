using TacitMemory.Core.Persona;

namespace TacitMemory.Core.Tests;

public sealed class MemoryPersonaTests : CoreTestBase
{
    public MemoryPersonaTests() => InitReady();

    private const string Persona = """
        ## Red lines
        - 不要删库；改为先备份
          <!-- 2026-10-25 quote「别删库」 -->

        ## Working rules
        - 需求不清时 → 先连续追问
          先列出不清楚的点
          <!-- 2026-10-20 quote「先问清楚再动手」 -->
          <!-- 2026-10-28 quote「还是要先问」 -->

        ## Preferences
        - 沟通：先要结论
          正文的一行
          <!-- 2026-10-01 -->
          <!-- QUOTE「conclusion first」 -->
          <!-- 2026-10-02 quote「先说结论」 -->
          <!-- 随手写的注释 -->
          <!-- 2026-10-03 随手写的注释 -->

        ## Profile

        ## Workstream: my-app
        ### Working rules
        - 发版 → 先跑全量测试

        ## Domain: db-migration
        Trigger: 执行数据库迁移时
        ### Preferences
        - 验证：先在测试库演练再上线

        """;

    private const string Candidates = """
        ## Candidates

        ### 回答先给结论
        Belongs to: Preferences
        Scope: workstream:my-app
        - 2026-11-01 quote「先说结论」
        - 2026-11-03 quote「结论放前面」

        ## Rejection list

        ### 每次都跑全量测试
        Belongs to: Working rules
        - 2026-10-30 quote「全量跑一下」
        - 2026-11-02 rejected quote「不用每次全量」

        """;

    [Fact]
    public async Task Browse_reads_blocks_sources_candidates_matching_recall_codes_and_counts_nothing()
    {
        WriteMemoryFile(MemoryLayout.Persona, Persona);
        WriteMemoryFile(MemoryLayout.Candidates, Candidates);
        var pagesBefore = await Service.PageCountsAsync();
        var activitiesBefore = await Service.ActivityCountsAsync(TestHome.Today);

        var report = await Service.Browse.PersonaAsync();

        Assert.Equal([PersonaSection.RedLines, PersonaSection.WorkingRules, PersonaSection.Preferences, PersonaSection.Profile], report.Global.Select(s => s.Section));
        Assert.Empty(report.Global[3].Entries);

        var rule = Assert.Single(report.Global[1].Entries);
        Assert.Equal(("需求不清时 → 先连续追问", 6), (rule.Text, rule.Line));
        Assert.Equal(["先列出不清楚的点"], rule.Lines);
        Assert.Equal([new SourceView("2026-10-20", "先问清楚再动手"), new SourceView("2026-10-28", "还是要先问")], rule.Sources);
        Assert.Matches("^[0-9a-f]{6}$", rule.Code);

        var pref = Assert.Single(report.Global[2].Entries);
        Assert.Equal(["正文的一行"], pref.Lines);
        Assert.Equal([new SourceView("2026-10-01", null), new SourceView(null, "conclusion first"), new SourceView("2026-10-02", "先说结论")], pref.Sources);

        var domain = Assert.Single(report.Domains);
        Assert.Equal(("db-migration", "执行数据库迁移时"), (domain.Name, domain.Trigger));
        Assert.Equal("验证：先在测试库演练再上线", Assert.Single(Assert.Single(domain.Sections).Entries).Text);
        var workstream = Assert.Single(report.Workstreams);
        Assert.Equal(("my-app", PersonaSection.WorkingRules), (workstream.Name, Assert.Single(workstream.Sections).Section));

        var candidate = Assert.Single(report.Candidates);
        Assert.Equal(("回答先给结论", PersonaSection.Preferences, "workstream:my-app"), (candidate.Title, candidate.Section, candidate.Scope));
        Assert.Equal([new CandidateOccurrenceView("2026-11-01", "先说结论", false), new CandidateOccurrenceView("2026-11-03", "结论放前面", false)], candidate.Occurrences);
        var rejected = Assert.Single(report.RejectionList);
        Assert.Equal("global", rejected.Scope);
        Assert.Equal([false, true], rejected.Occurrences.Select(o => o.Rejected));

        Assert.EndsWith("persona.md", report.PersonaFile.Path);
        Assert.EndsWith("candidates.md", report.CandidatesFile.Path);
        Assert.Empty(report.PersonaFile.Problems);
        Assert.Equal(pagesBefore, await Service.PageCountsAsync());
        Assert.Equal(activitiesBefore, await Service.ActivityCountsAsync(TestHome.Today));

        var recalled = await RecallAsync(kind: "persona");
        Assert.Contains($"[{rule.Code}] 需求不清时", recalled.Text);
    }

    [Fact]
    public async Task Missing_files_format_problems_and_non_utf8_files_are_reported_cleanly()
    {
        File.Delete(Path.Combine(Memory, MemoryLayout.Persona));
        File.Delete(Path.Combine(Memory, MemoryLayout.Candidates));
        var empty = await Service.Browse.PersonaAsync();
        Assert.All(empty.Global, s => Assert.Empty(s.Entries));
        Assert.Empty(empty.Domains);
        Assert.Empty(empty.Workstreams);
        Assert.Empty(empty.Candidates);
        Assert.Empty(empty.RejectionList);
        Assert.Empty(empty.PersonaFile.Problems);
        Assert.Empty(empty.CandidatesFile.Problems);

        WriteMemoryFile(MemoryLayout.Persona, "## Red lines\n- 不要删库\n- 不要强推；改为开分支\n\n## Preferences\n随手写的一行\n- 沟通：先要结论\n");
        WriteMemoryFile(MemoryLayout.Candidates, "## Candidates\n\n### 没有归属的候选\n- 2026-11-01 quote「随口一说」\n");
        var withProblems = await Service.Browse.PersonaAsync();
        Assert.DoesNotContain(withProblems.PersonaFile.Problems, p => p.Line == 2);
        Assert.Contains(withProblems.PersonaFile.Problems, p => p.Line == 6 && p.Kind == "Unrecognized content");
        Assert.Equal(2, withProblems.Global[0].Entries.Count);
        var prefs = withProblems.Global[2].Entries;
        Assert.Equal([null, prefs[1].Code], prefs.Select(e => e.Code));
        Assert.Equal("随手写的一行", prefs[0].Text);
        Assert.Empty(withProblems.Candidates);
        Assert.Contains(withProblems.CandidatesFile.Problems, p => p.Line == 3 && p.Kind == "Candidate without section");

        File.WriteAllBytes(Path.Combine(Memory, MemoryLayout.Persona), [0xff, 0xfe, 0x41, 0x80]);
        var binary = await Service.Browse.PersonaAsync();
        Assert.All(binary.Global, s => Assert.Empty(s.Entries));
        var problem = Assert.Single(binary.PersonaFile.Problems);
        Assert.Null(problem.Line);
        Assert.Equal("encoding", problem.Kind);
    }
}
