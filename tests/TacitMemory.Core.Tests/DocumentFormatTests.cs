using TacitMemory.Core.Documents;
using TacitMemory.Core.Sync;

namespace TacitMemory.Core.Tests;

public sealed class DocumentFormatTests
{
    [Fact]
    public void Persona_reads_every_section_domain_and_tag_prefix_without_loss()
    {
        var rules = string.Concat(Enumerable.Range(1, 45).Select(n => $"- Default rule number {n} with enough words to add up.\n"));
        var persona = PersonaText.Parse(
            $"""
            ## Must
            - Never push to main without asking.
            - {"{workstation,claude|omp}"} Use pwsh 7 for scripts.
            - {"{\"foo\": \"bar\"}"} is how the config example starts.
              It continues on an indented line.

            ## Defaults
            {rules}
            ## About me
            Backend developer who works across two machines.

            ## Capabilities
            - {"{DEV-BOX}"} Docker is available.

            ## Domain: network
            Trigger: Editing firewall or proxy settings
            ### Must
            - Always verify the TLS chain.
            ### Defaults
            - {"{workstation}"} Prefer tailscale ssh.
            """.ReplaceLineEndings("\r\n"));

        Assert.Empty(persona.Problems);
        Assert.Equal(["Must", "Defaults", "About me", "Capabilities"], persona.Sections.Select(section => section.Name));

        var must = persona.Section("Must")!.Rules;
        Assert.Equal(3, must.Count);
        Assert.Null(must[0].Tags);
        Assert.Equal("Use pwsh 7 for scripts.", must[1].Text);
        Assert.Equal("{workstation,claude|omp}", must[1].Tags!.ToString());
        Assert.Null(must[2].Tags);
        Assert.Equal("{\"foo\": \"bar\"} is how the config example starts.\nIt continues on an indented line.", must[2].Text);

        Assert.Equal(45, persona.Section("Defaults")!.Rules.Count);
        Assert.Equal("Backend developer who works across two machines.", persona.Section("About me")!.Body);
        Assert.Equal("{dev-box}", persona.Section("Capabilities")!.Rules[0].Tags!.ToString());

        var network = persona.Domain("network")!;
        Assert.Equal("Editing firewall or proxy settings", network.Trigger);
        Assert.Equal(["Must", "Defaults"], network.Sections.Select(section => section.Name));
        Assert.Equal("Always verify the TLS chain.", network.Sections[0].Rules[0].Text);
        Assert.Equal("{workstation}", network.Sections[1].Rules[0].Tags!.ToString());
    }

    [Theory]
    [InlineData("{workstation,claude|omp}", "workstation", "omp", true)]
    [InlineData("{workstation,claude|omp}", "workstation", "antigravity", false)]
    [InlineData("{workstation,claude|omp}", "dev-box", "claude", false)]
    [InlineData("{workstation}", "dev-box", "claude", false)]
    [InlineData("{workstation|dev-box}", "dev-box", "claude", true)]
    [InlineData("{claude}", "workstation", "claude", true)]
    [InlineData("{dev-box}", "Dev-Box", "claude", true)]
    public void Tag_prefix_joins_commas_with_and_and_bars_with_or(string prefix, string machine, string client, bool applies)
    {
        var (tags, text) = ApplyTags.Split(prefix + " Rule text");

        Assert.Equal("Rule text", text);
        Assert.Equal(applies, tags!.Matches(machine, client));
    }

    [Theory]
    [InlineData("{\"foo\": \"bar\"} text")]
    [InlineData("{a, b} text")]
    [InlineData("{a}text")]
    [InlineData("{} text")]
    [InlineData("{a,} text")]
    public void Text_that_only_looks_like_a_tag_prefix_stays_part_of_the_rule(string text)
    {
        var (tags, rest) = ApplyTags.Split(text);

        Assert.Null(tags);
        Assert.Equal(text, rest);
    }

    [Fact]
    public void Persona_reports_unknown_sections_and_domains_without_trigger()
    {
        var persona = PersonaText.Parse("## Preferences\n- old v1 heading\n\n## Domain: network\n### Must\n- rule\n");

        Assert.Equal(["unknown section", "domain trigger"], persona.Problems.Select(problem => problem.Kind));
        Assert.Equal(1, persona.Problems[0].Line);
    }

    [Fact]
    public void Persona_rule_keeps_its_indented_code_block()
    {
        var persona = PersonaText.Parse("## Must\n- Clean before a release build:\n  ```bash\n  rm -rf build\n\n    echo done\n  ```\n  then rebuild.\n- Next rule.\n");

        Assert.Empty(persona.Problems);
        Assert.Equal(
            ["Clean before a release build:\n```bash\nrm -rf build\n\n  echo done\n```\nthen rebuild.", "Next rule."],
            persona.Section("Must")!.Rules.Select(rule => rule.Text));
    }

    [Fact]
    public void Persona_reports_text_before_the_first_section()
    {
        var persona = PersonaText.Parse("# Persona\n\n- A loose rule\n\n## Must\n- rule\n");

        Assert.Equal([("outside sections", (int?)3)], persona.Problems.Select(problem => (problem.Kind, problem.Line)));
    }

    [Fact]
    public void Candidates_read_section_domain_trigger_tags_and_text()
    {
        var list = CandidateList.Parse(
            """
            - [defaults] {workstation} Prefer pwsh over PowerShell 5.1
            - [must @network] Always verify TLS chain

            - [defaults @db trigger: Touching database migrations] {claude|omp} Run migrations on a copy first
            - [about me] Works on two machines
            not a candidate
            - [wishes] unknown section
            """);

        Assert.Equal(4, list.Items.Count);
        Assert.Equal(new Candidate(1, "Defaults", null, null, list.Items[0].Tags, "Prefer pwsh over PowerShell 5.1", 0), list.Items[0]);
        Assert.Equal("{workstation}", list.Items[0].Tags!.ToString());
        Assert.Equal(new Candidate(2, "Must", "network", null, null, "Always verify TLS chain", 1), list.Items[1]);
        Assert.Equal(("Defaults", "db", "Touching database migrations", "Run migrations on a copy first"),
            (list.Items[2].Section, list.Items[2].Domain, list.Items[2].Trigger, list.Items[2].Text));
        Assert.Equal("{claude|omp}", list.Items[2].Tags!.ToString());
        Assert.Equal(("About me", 4), (list.Items[3].Section, list.Items[3].Number));
        Assert.Equal([6, 7], list.Problems.Select(problem => problem.Line));
    }

    [Fact]
    public void Candidate_lines_appended_in_two_clones_both_survive_a_union_merge()
    {
        using var home = new TestHome();
        var a = home.PathFor("a");
        Directory.CreateDirectory(a);
        TestHome.Git(a, "init", "-q", "-b", "main");
        File.WriteAllText(Path.Combine(a, ".git", "info", "attributes"), Settings.TacitInit.MemoryAttributes);
        File.WriteAllText(Path.Combine(a, "candidates.md"), "- [defaults] Keep replies short\n");
        TestHome.Git(a, "add", "candidates.md");
        TestHome.Git(a, "commit", "-q", "-m", "seed");
        var b = home.PathFor("b");
        TestHome.Git(home.Root, "clone", "-q", a, b);
        File.WriteAllText(Path.Combine(b, ".git", "info", "attributes"), Settings.TacitInit.MemoryAttributes);

        File.AppendAllText(Path.Combine(a, "candidates.md"), "- [must @network] Always verify TLS chain\n");
        TestHome.Git(a, "commit", "-q", "-am", "a");
        File.AppendAllText(Path.Combine(b, "candidates.md"), "- [defaults] {workstation} Prefer pwsh\n");
        TestHome.Git(b, "commit", "-q", "-am", "b");
        TestHome.Git(b, "pull", "-q", "--no-rebase", "--no-edit", "origin", "main");

        var merged = CandidateList.Parse(File.ReadAllText(Path.Combine(b, "candidates.md")));
        Assert.Empty(merged.Problems);
        Assert.Equal(
            ["Always verify TLS chain", "Keep replies short", "Prefer pwsh"],
            merged.Items.Select(item => item.Text).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Workstream_with_template_and_custom_sections_reads_status_and_summary()
    {
        var workstream = WorkstreamText.Parse(
            """
            ---
            status: active
            summary: Move my-app to the new database
            ---

            ## Background
            Repository lives under ~/src/my-app.

            ## State
            Schema migrated. Next: switch reads.

            ## Experiments
            - Tried logical replication.

            ## Log
            - 2026-11-02 workstation: migrated schema
            """);

        Assert.Empty(workstream.Problems);
        Assert.Equal("active", workstream.Status);
        Assert.Equal("Move my-app to the new database", workstream.Summary);
        Assert.Equal(["Background", "State", "Experiments", "Log"], workstream.Sections.Select(section => section.Name));
    }

    [Theory]
    [InlineData("## Background\nWhy.\n\n## State\n- Schema migrated. Next: switch reads.\n", "Schema migrated.")]
    [InlineData("## Now\n迁移完成。下一步切换读流量。\n", "迁移完成。")]
    [InlineData("## Background\n\n## Where\nRepository at ~/src/my-app\n", "Repository at ~/src/my-app")]
    [InlineData("## State\n```bash\nmake test\n```\nTests pass. Next: release.\n", "Tests pass.")]
    public void Workstream_summary_falls_back_to_the_first_sentence(string body, string summary)
    {
        var workstream = WorkstreamText.Parse("---\nstatus: paused\n---\n" + body);

        Assert.Empty(workstream.Problems);
        Assert.Equal(summary, workstream.Summary);
    }

    [Theory]
    [InlineData("---\nsummary: x\n---\n## State\nok\n", "status")]
    [InlineData("---\nstatus: blocked\n---\n## State\nok\n", "status")]
    [InlineData("## State\nok\n", "yaml header")]
    public void Workstream_without_a_valid_status_is_a_format_problem(string text, string kind)
    {
        Assert.Equal([kind], WorkstreamText.Parse(text).Problems.Select(problem => problem.Kind));
    }

    [Fact]
    public void Page_reads_header_wikilinks_outside_code_and_sources()
    {
        var page = PageText.Parse(
            """
            ---
            title: Valkey replaces Redis
            type: decision
            tags: [my-app, cache]
            verified: 2026-11-02
            supersedes: [redis-choice]
            deprecated: false
            ---

            ## Decision
            Use Valkey, see [[incident-a]] and [[guide-b|指南]]. Again [[incident-a]].
            Inline `[[ignored-inline]]` is code.

            ```text
            [[ignored-code]]
            ```

            ## Sources
            - raw:workstation/claude/2026-11/0f3c2a
            - Notes from the vendor call
            """);

        Assert.Empty(page.Problems);
        Assert.Equal(("Valkey replaces Redis", "decision"), (page.Title, page.Type));
        Assert.Equal(["my-app", "cache"], page.Tags);
        Assert.Equal(new DateOnly(2026, 11, 2), page.Verified);
        Assert.Equal(["redis-choice"], page.Supersedes);
        Assert.False(page.Deprecated);
        Assert.Equal(["incident-a", "guide-b"], page.Links);
        Assert.Equal(["raw:workstation/claude/2026-11/0f3c2a", "Notes from the vendor call"], page.Sources);
    }

    [Fact]
    public void Only_the_deprecated_flag_marks_a_page_as_overturned()
    {
        var withSection = PageText.Parse("---\ntitle: T\ntype: lesson\n---\n## Overturned\nNo longer true.\n");
        var flagged = PageText.Parse("---\ntitle: T\ntype: lesson\ndeprecated: true\n---\nBody\n");

        Assert.False(withSection.Deprecated);
        Assert.Empty(withSection.Problems);
        Assert.True(flagged.Deprecated);
    }

    [Fact]
    public void Page_reports_v1_keys_and_invalid_values()
    {
        var page = PageText.Parse("---\ntitle: T\ntype: incident\naliases: [a, b]\nverified: 2026/11/02\ndeprecated: maybe\nsupersedes: [Old_Page]\n---\n");

        Assert.Equal(
            ["unknown key", "type", "verified", "supersedes", "deprecated"],
            page.Problems.Select(problem => problem.Kind));
    }
}
