using System.Globalization;

namespace TacitMemory.Core.Tests;

public sealed class ConsolidationReportTests : CoreTestBase
{
    private string HeadHash() => Git("rev-parse", "--short", "HEAD").Trim();

    private void ClockOn(DateOnly day) =>
        Home.Clock.Advance(new DateTimeOffset(day.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero) - Home.Clock.GetUtcNow());

    private Task<string> ReportAsync() => Service.Tools.ConsolidationReportAsync();

    private async Task<string> SectionAsync(string title) => ReportSection(await ReportAsync(), title);

    private void WritePage(string slug, string title, string body, string? type = "incident", string related = "[]", string workstream = "tacit-memory") =>
        WriteMemoryFile(
            $"pages/{workstream}/{slug}.md",
            $"---\ntitle: {title}\naliases: [{title}, {title}别名]\ndates: {{ first: 2026-10-30, last: 2026-10-30 }}\n"
            + (type is null ? "" : $"type: {type}\n") + $"related: {related}\n---\n\n{body}");

    private void WriteMonth(string month, string text) => WriteMemoryFile($"recent/{month}.md", text);

    private void WriteActivityLog(IEnumerable<(DateOnly Day, string Text)> activities)
    {
        foreach (var month in activities.GroupBy(a => a.Day.ToString("yyyy-MM", CultureInfo.InvariantCulture)))
            WriteMonth(month.Key, string.Concat(month.GroupBy(a => a.Day).Select(day =>
                $"## {day.Key:yyyy-MM-dd}\n" + string.Concat(day.Select(a => $"- {a.Text}\n")) + "\n")));
    }

    private static int CountOf(string text, string part)
    {
        var count = 0;
        for (var i = 0; (i = text.IndexOf(part, i, StringComparison.Ordinal)) >= 0; i += part.Length)
            count++;
        return count;
    }

    [Fact]
    public async Task Report_structure_paths_order_and_empty_sections()
    {
        InitReady();
        var report = await ReportAsync();

        Assert.Contains(Memory, report);
        Assert.Contains($"git -C \"{Memory}\"", report);
        Assert.Contains("Budget: 20 seconds for the model judgments", report);

        string[] headings =
        [
            "## A. Automatic\n", "### Format and rule violations\n", "### Persona candidates to remove\n",
            "### Weeks to summarize\n", "### Months to summarize\n", "### Workstream material\n",
            "## B. For proposals\n", "### Workstream proposal material\n", "### Persona evidence\n",
            "### Incident lessons\n", "### Changed pages\n", "### Suspected duplicate pages\n",
            "### Conflicting persona entries\n", "### Domain hygiene\n", "### Length hints\n",
        ];
        var positions = headings.Select(h => report.IndexOf(h, StringComparison.Ordinal)).ToArray();
        Assert.All(positions, pos => Assert.True(pos >= 0));
        Assert.Equal(positions.Order().ToArray(), positions);

        foreach (var empty in new[] { "Persona candidates to remove", "Suspected duplicate pages", "Domain hygiene", "Length hints", "Workstream proposal material" })
            Assert.Contains("None.", ReportSection(report, empty));
    }

    [Fact]
    public async Task Unestablished_names_topic_prefixes_and_untagged_activities_appear_in_workstream_proposals()
    {
        InitReady();
        WriteMemoryFile("workstreams.md", "## Workstream\n### alpha\nBackground: 已成立的主线。\n");
        WriteMonth("2026-10", "## 2026-10-20\n- 旧的无标签活动\n");
        CommitAll("consolidate: earlier pass");

        WritePage("a1", "甲", "## 现象\n- 内容\n", workstream: "alpha");
        WritePage("n1", "乙", "## 现象\n- 内容\n", workstream: "newone");
        WritePage("n2", "丙", "## 现象\n- 内容\n", workstream: "newone");
        foreach (var slug in new[] { "my-app", "my-app-api", "my-app-api-auth", "cloud-a-x", "cloud-a-y", "cloud-b", "pgroonga", "pgroonga-x" })
            WritePage(slug, slug, "## 现象\n- 内容\n", workstream: "_topics");
        WriteMonth("2026-11", "## 2026-11-03\n- [newone] 新名字的活动\n- [newone] 另一件事\n- [labelonly] 只在活动里出现\n- [alpha] 已成立的活动\n- 新的无标签活动\n");

        var section = await SectionAsync("Workstream proposal material");

        Assert.Contains("newone (unestablished): pages 2, activities 2", section);
        Assert.Contains("labelonly (unestablished): pages 0, activities 1", section);
        Assert.DoesNotContain("alpha", section);
        Assert.Contains("prefix my-app: _topics/my-app, _topics/my-app-api, _topics/my-app-api-auth", section);
        Assert.Contains("prefix cloud: _topics/cloud-a-x, _topics/cloud-a-y, _topics/cloud-b", section);
        Assert.DoesNotContain("pgroonga", section);
        Assert.Contains("新的无标签活动", section);
        Assert.DoesNotContain("旧的无标签活动", section);
    }

    [Fact]
    public async Task Merged_name_and_emptied_page_folder_are_not_listed_as_unestablished()
    {
        InitReady();
        WritePage("a1", "甲", "## 现象\n- 内容\n", workstream: "oldname");
        WriteMonth("2026-11", "## 2026-11-03\n- [oldname] 旧标签的活动\n");
        Assert.Contains("oldname (unestablished)", await SectionAsync("Workstream proposal material"));

        Directory.Move(Path.Combine(Memory, "pages", "oldname"), Path.Combine(Memory, "pages", "target"));
        WriteMemoryFile("workstreams.md", "## Workstream\n### target\nBackground: 合并后的主线。\n");
        CommitAll("consolidate: merge oldname into target");

        WritePage("e1", "乙", "## 现象\n- 内容\n", workstream: "emptied");
        WritePage("n1", "丙", "## 现象\n- 内容\n", workstream: "stillhere");
        var stash = Path.Combine(Memory, "stash");
        Directory.CreateDirectory(stash);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Memory, "pages", "emptied"), "*.md").ToList())
            File.Move(file, Path.Combine(stash, Path.GetFileName(file)));

        var section = await SectionAsync("Workstream proposal material");

        Assert.DoesNotContain("oldname", section);
        Assert.DoesNotContain("emptied", section);
        Assert.Contains("stillhere (unestablished): pages 1, activities 0", section);
    }

    [Theory]
    [InlineData("", 120, false)]
    [InlineData("consolidation: { hintEntryLength: 500 }\n", 300, false)]
    [InlineData("consolidation: { hintEntryLength: 20 }\n", 30, true)]
    public async Task Persona_entry_length_hints_follow_configured_threshold(string config, int length, bool expectedHint)
    {
        InitReady(config);
        WriteMemoryFile("persona.md", "## Preferences\n- 短\n- " + new string('长', length) + "\n");

        var section = await SectionAsync("Length hints");

        if (expectedHint)
        {
            Assert.Contains("persona.md", section);
            Assert.Contains("line 3", section);
            Assert.Contains($"{length} characters", section);
            Assert.DoesNotContain("line 2", section);
        }
        else
        {
            Assert.Contains("None.", section);
        }
    }

    [Fact]
    public async Task Activity_and_resident_length_hints_ignore_older_entries_and_category_counts()
    {
        InitReady("consolidation: { hintEntryLength: 20, hintResidentLength: 100 }\n");
        WriteMonth("2026-11", "## 2026-11-02\n- 旧活动：短\n");
        CommitAll("consolidate: earlier pass");
        WriteMonth("2026-11", "## 2026-11-02\n- 旧活动：短\n- 新的活动" + new string('长', 30) + "\n");
        WriteMemoryFile("persona.md", "## Preferences\n" + string.Concat(Enumerable.Range(1, 15).Select(i => $"- 第{i}条\n")) + "- " + new string('长', 80) + "\n");

        var section = await SectionAsync("Length hints");

        Assert.Contains("recent/2026-11.md", section);
        Assert.Contains("line 3", section);
        Assert.Contains("34 characters", section);
        Assert.DoesNotContain("旧活动", section);
        Assert.Contains("resident block", section);
        Assert.Contains("hint length of 100", section);
    }

    [Fact]
    public async Task Baseline_picks_latest_non_partial_consolidation_or_init_or_never()
    {
        InitReady();
        var init = HeadHash();
        await Service.Tools.WriteRecentAsync(new WriteRecentRequest { Text = "做了一件事" });
        Assert.Contains(init, await ReportAsync());

        CommitAll("consolidate: first pass");
        var first = HeadHash();
        CommitAll("pages: create tacit-memory/db-upgrade");
        WritePage("after-baseline", "基准之后的页", "## 现象\n- 内容\n");
        CommitAll("consolidate(partial): only summaries");

        var partialReport = await ReportAsync();
        Assert.Contains($"commit {first}", partialReport);
        Assert.Contains("tacit-memory/after-baseline", ReportSection(partialReport, "Changed pages"));

        CommitAll("consolidate: second pass");
        var second = HeadHash();
        var secondReport = await ReportAsync();
        Assert.Contains(second, secondReport);
        Assert.DoesNotContain(first, secondReport);
    }

    [Fact]
    public async Task Without_consolidation_or_init_commit_repository_has_never_been_checked()
    {
        InitReady();
        var root = HeadHash();
        Git("commit", "--amend", "--allow-empty", "-m", "setup memory");

        var prompt = await ReportAsync();

        Assert.Contains("Last consolidate: never", prompt);
        Assert.DoesNotContain(root, prompt);
    }

    [Fact]
    public async Task Untyped_page_persists_across_baseline_and_non_baseline_categories_cap_at_twenty()
    {
        InitReady();
        WritePage("untyped", "无类型的页", "## 要点\n- 内容\n", type: null);
        CommitAll("consolidate: earlier pass");
        WriteActivityLog(Enumerable.Range(0, 21).Select(week => (new DateOnly(2026, 1, 5).AddDays(7 * week), "每周一件事")));
        ClockOn(new DateOnly(2026, 6, 1));

        var report = await ReportAsync();
        var violations = ReportSection(report, "Format and rule violations");
        var weeks = ReportSection(report, "Weeks to summarize");

        Assert.Contains("untyped.md", violations);
        Assert.Contains("page type", violations);
        Assert.Contains("2026-W02", weeks);
        Assert.Contains("2026-W21", weeks);
        Assert.DoesNotContain("2026-W22", weeks);
        Assert.Contains("1 more not listed", weeks);
        Assert.Contains("tacit-consolidate", weeks);
        Assert.Contains("Complete: no; Weeks to summarize lists only 20 findings.", report);
        Assert.Contains("consolidate(partial):", report);
    }

    [Fact]
    public async Task Cancelled_request_throws_and_writes_nothing()
    {
        InitReady();
        var before = Git("status", "--porcelain");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service.Tools.ConsolidationReportAsync(cancelled.Token));

        Assert.Equal(before, Git("status", "--porcelain"));
    }

    [Fact]
    public async Task Persona_evidence_incident_lessons_changed_pages_and_domain_hygiene_render_expected_details()
    {
        InitReady();
        WriteMemoryFile("candidates.md", "## Candidates\n\n### 回答尽量简短\nBelongs to: Preferences\nScope: workstream:tacit-memory\n- 2026-10-30 quote「别写那么长」\n- 2026-10-31 quote「直接说结论」\n\n## Rejection list\n");
        WriteMonth("2026-10", "## 2026-10-20\n- [tacit-memory] 旧活动\n  <!-- quote「旧原话」 -->\n");
        WritePage("old-incident", "旧的故障", "## Lesson\n- 旧教训\n");
        WritePage("unchanged-page", "没有变化的页", "## 现象\n- 旧内容\n");
        CommitAll("consolidate: earlier pass");

        WriteMonth("2026-10", "## 2026-10-20\n- [tacit-memory] 旧活动\n  <!-- quote「旧原话」 -->\n\n## 2026-10-31\n- [tacit-memory] 新的做法\n  <!-- on dev-box quote「新原话二」 -->\n\n## 2026-10-29\n- 无项目的活动\n  <!-- quote「新原话一」 -->\n");
        WritePage("new-incident", "新的故障", "## 现象\n- 出错了\n\n## Lesson\n- 先看日志再改配置\n");
        WritePage("chinese-incident", "中文小节的故障", "## 教训\n- 写成中文小节名的教训\n");
        WritePage("changed-page", "变化的页", "## 现象\n- 正文不应出现在报告里\n\n## 根因\n- 原因\n", related: "[tacit-memory/other-page]");
        WritePage("untyped-page", "没有类型的页", "## 要点\n- 内容\n", type: null);
        for (var i = 0; i < 20; i++)
            WritePage($"page-{i:00}", $"页 {i:00}", "## 现象\n- 内容\n");
        WriteMemoryFile("persona.md", "## Red lines\n- 不要删库\n\n## Domain: db-migration\nTrigger: 迁移\n\n### Working rules\n- 先验证\n- 再备份\n\n## Domain: lonely\nTrigger: 只有一条\n\n### Working rules\n- 唯一的一条\n");

        var report = await ReportAsync();

        var evidence = ReportSection(report, "Persona evidence");
        Assert.Contains("回答尽量简短", evidence);
        Assert.Contains("workstream:tacit-memory", evidence);
        Assert.Contains("Preferences", evidence);
        Assert.Contains("2026-10-30", evidence);
        Assert.Contains("别写那么长", evidence);
        Assert.DoesNotContain("旧原话", evidence);
        Assert.Contains("新原话一", evidence);
        Assert.Contains("新原话二", evidence);
        Assert.DoesNotContain("dev-box", evidence);
        Assert.True(evidence.IndexOf("新原话一", StringComparison.Ordinal) < evidence.IndexOf("新原话二", StringComparison.Ordinal));

        var lessons = ReportSection(report, "Incident lessons");
        Assert.Contains("tacit-memory/new-incident", lessons);
        Assert.Contains("先看日志再改配置", lessons);
        Assert.DoesNotContain("旧教训", lessons);
        Assert.DoesNotContain("写成中文小节名的教训", lessons);

        var pages = ReportSection(report, "Changed pages");
        Assert.DoesNotContain("unchanged-page", pages);
        Assert.Contains("tacit-memory/changed-page", pages);
        Assert.Contains("pages/tacit-memory/changed-page.md", pages);
        Assert.Contains("type: incident", pages);
        Assert.Contains("related: [tacit-memory/other-page]", pages);
        Assert.Contains("uses: 0", pages);
        Assert.DoesNotContain("正文不应出现在报告里", pages);
        Assert.Contains("untyped-page", pages);
        Assert.Contains("type: untyped;", pages);
        Assert.Contains("tacit-memory/page-19", pages);
        Assert.DoesNotContain("more not listed", pages);
        Assert.DoesNotContain("only 20 findings", report);

        var hygiene = ReportSection(report, "Domain hygiene");
        Assert.Contains("domain:lonely", hygiene);
        Assert.DoesNotContain("domain:db-migration", hygiene);
    }

    [Fact]
    public async Task Weeks_to_summarize_groups_by_workstream_and_skips_summarized_and_current_weeks()
    {
        InitReady();
        // 2026-W44 runs Mon 10-26 to Sun 11-01; its Thursday is 10-29, so it files into October.
        WriteMonth("2026-10", "## 2026-10-27\n- [tacit-memory] 整理了报告骨架\n");
        WriteMonth("2026-11", "## 2026-11-01\n- 临时记录的一件事\n## 2026-11-04\n- [my-app] 发布准备\n## 2026-11-09\n- 本周一的活动\n");
        ClockOn(new DateOnly(2026, 11, 9));

        var section = await SectionAsync("Weeks to summarize");

        Assert.Contains("2026-W44", section);
        Assert.Contains("recent/2026-10.md", section);
        Assert.Contains("tacit-memory", section);
        Assert.Contains("整理了报告骨架", section);
        Assert.Contains("  - Other:", section);
        Assert.Contains("临时记录的一件事", section);
        Assert.DoesNotContain("2026-W46", section);
        Assert.DoesNotContain("本周一的活动", section);
        Assert.Equal(1, CountOf(section, "2026-W44"));
        Assert.True(section.IndexOf("2026-W44", StringComparison.Ordinal) < section.IndexOf("2026-W45", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Weeks_to_summarize_handles_sparse_days_untagged_only_and_summarized_weeks()
    {
        InitReady();
        WriteMonth("2026-10", "## 2026-10-27\n- 已经汇总的活动\n\n## Summary\n- 2026-W44：这一周已经汇总\n");
        WriteMonth("2026-11", "## 2026-11-03\n- 周二的活动\n## 2026-11-05\n- 周四的活动\n");
        ClockOn(new DateOnly(2026, 11, 9));

        var section = await SectionAsync("Weeks to summarize");

        Assert.DoesNotContain("2026-W42", section);
        Assert.DoesNotContain("2026-W44", section);
        Assert.Contains("2026-W45", section);
        Assert.Contains("  - Other:", section);
        Assert.DoesNotContain("[", section);
        Assert.Contains("2026-11-03", section);
        Assert.Contains("2026-11-05", section);
        Assert.DoesNotContain("2026-11-04", section);
    }

    [Fact]
    public async Task Iso_week_across_year_boundary_takes_only_its_own_days()
    {
        InitReady();
        WriteMonth("2026-12", "## 2026-12-31\n- 跨年的活动\n");
        WriteMonth("2027-01", "## 2027-01-01\n- 元旦的活动\n## 2027-01-04\n- 新一周的活动\n");
        ClockOn(new DateOnly(2027, 1, 11));

        var section = await SectionAsync("Weeks to summarize");
        var second = section.IndexOf("2027-W01", StringComparison.Ordinal);
        Assert.True(second > 0, section);
        var firstWeek = section[..second];

        Assert.Contains("2026-W53", firstWeek);
        Assert.Contains("跨年的活动", firstWeek);
        Assert.Contains("元旦的活动", firstWeek);
        Assert.Contains("recent/2026-12.md", firstWeek);
        Assert.DoesNotContain("新一周的活动", firstWeek);
        Assert.Contains("新一周的活动", section[second..]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Months_to_summarize_lists_only_unsummarized_completed_months(bool alreadySummarized)
    {
        InitReady();
        WriteMonth("2026-10", alreadySummarized
            ? "## 2026-10-06\n- 十月的活动\n\n## Summary\n- 2026-10：十月已经汇总\n"
            : "## 2026-10-06\n- 十月初的活动\n## 2026-10-27\n- 十月底的活动\n\n## Summary\n- 2026-W41：第二周的总结\n");
        WriteMonth("2026-11", "## 2026-11-03\n- 本月的活动\n");
        ClockOn(new DateOnly(2026, 11, 9));

        var section = await SectionAsync("Months to summarize");

        if (alreadySummarized)
        {
            Assert.DoesNotContain("十月已经汇总", section);
            Assert.Contains("None.", section);
        }
        else
        {
            Assert.Contains("2026-10", section);
            Assert.Contains("2026-W41：第二周的总结", section);
            Assert.DoesNotContain("2026-11", section);
        }
    }

    [Fact]
    public async Task Workstream_material_lists_only_workstreams_with_activity_since_baseline()
    {
        InitReady();
        WriteMemoryFile("workstreams.md", "## Workstream\n### alpha\nBackground: 一号主线。\nRecent: 正在收敛。\n### beta\nBackground: 二号主线。\n### gamma\nBackground: 三号主线，没有新活动。\n");
        WriteMonth("2026-10", "## 2026-10-20\n- [alpha] 整理之前的活动\n");
        CommitAll("consolidate: earlier pass");
        WriteMonth("2026-11", "## 2026-11-09\n- [alpha] 本周的新活动\n- [beta] 贝塔的新活动\n");
        ClockOn(new DateOnly(2026, 11, 9));

        var section = await SectionAsync("Workstream material");

        Assert.Contains("alpha", section);
        Assert.Contains("一号主线。", section);
        Assert.Contains("正在收敛。", section);
        Assert.Contains("本周的新活动", section);
        Assert.Contains("beta", section);
        Assert.Contains("二号主线。", section);
        Assert.Contains("贝塔的新活动", section);
        Assert.DoesNotContain("gamma", section);
        Assert.DoesNotContain("三号主线", section);
        Assert.DoesNotContain("整理之前的活动", section);
        Assert.DoesNotContain("Latest weekly", section);
    }

    [Theory]
    [InlineData("consolidation")]
    [InlineData("init")]
    [InlineData("none")]
    public async Task Workstream_material_respects_each_baseline_kind(string baseline)
    {
        InitReady();
        WriteMemoryFile("workstreams.md", "## Workstream\n### alpha\nBackground: 一号主线。\n");
        if (baseline == "consolidation")
        {
            WriteMonth("2026-11", "## 2026-11-02\n- [alpha] 整理之前的活动\n");
            CommitAll("consolidate: earlier pass");
        }
        else if (baseline == "none")
        {
            Git("commit", "--amend", "--allow-empty", "-m", "setup memory");
        }

        WriteMonth("2026-11", "## 2026-11-02\n- [alpha] 整理之前的活动\n\n## 2026-11-09\n- [alpha] 之后的活动\n");
        ClockOn(new DateOnly(2026, 11, 9));

        var section = await SectionAsync("Workstream material");

        Assert.Contains("之后的活动", section);
        if (baseline == "consolidation")
            Assert.DoesNotContain("整理之前的活动", section);
        else
            Assert.Contains("整理之前的活动", section);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Workstream_material_handles_empty_or_idle_workstreams(bool hasEstablished)
    {
        InitReady();
        WriteMemoryFile("workstreams.md", hasEstablished ? "## Workstream\n### alpha\nBackground: 没有新活动的主线。\n" : "## Workstream\n");
        if (!hasEstablished)
            WriteMonth("2026-10", "## Summary\n- 2026-W44：第五周\n");
        ClockOn(new DateOnly(2026, 11, 9));

        var section = await SectionAsync("Workstream material");

        if (hasEstablished)
        {
            Assert.DoesNotContain("alpha", section);
            Assert.Contains("None.", section);
        }
        else
        {
            Assert.Contains("No workstream is established", section);
            Assert.DoesNotContain("2026-W44", section);
        }
    }
}
