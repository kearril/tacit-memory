using System.Collections.Concurrent;
using TacitMemory.Core.Upkeep;

namespace TacitMemory.Core.Tests;

public sealed class ResidentDocumentTests : IDisposable
{
    private const string FullPersona = "## Red lines\n- r1\n\n## Working rules\n- w1\n\n## Preferences\n- p1\n\n## Profile\n- f1\n";
    private const string ScopedPersona = FullPersona + "\n## Domain: db-migration\nTrigger: 执行数据库迁移时\n### Working rules\n- 域内规则XYZ\n\n## Workstream: alpha\n### Working rules\n- 项目规则QRS\n";

    private readonly TestHome _home = TestHome.WithManualSources();
    private readonly ConcurrentQueue<string> _notices = new();

    public ResidentDocumentTests() => _home.InitReady();

    public void Dispose() => _home.Dispose();

    private string Prompts => Path.Combine(_home.TacitHome, "prompts");
    private string ResidentMd => Path.Combine(Prompts, "resident.md");
    private string AgentsMd => Path.Combine(_home.UserHome, ".omp", "agent", "AGENTS.md");
    private string PersonaMd => Path.Combine(_home.DefaultMemory, "persona.md");
    private string WorkstreamsMd => Path.Combine(_home.DefaultMemory, "workstreams.md");
    private string Pages => Path.Combine(_home.DefaultMemory, "pages");

    private MemoryService Open() => _home.Tacit().OpenService(_notices.Enqueue, NullLoggerFactory.Instance);
    private static WritePersonaRequest AddProfile(string text) => new() { Op = "add", Section = "profile", Text = text, Source = text };
    private void WriteFullPersona() => File.WriteAllText(PersonaMd, FullPersona);
    private void WriteScopedPersona() => File.WriteAllText(PersonaMd, ScopedPersona);

    private void WriteMonth(string month, string text)
    {
        Directory.CreateDirectory(Path.Combine(_home.DefaultMemory, "recent"));
        File.WriteAllText(Path.Combine(_home.DefaultMemory, "recent", $"{month}.md"), text.ReplaceLineEndings("\n"));
    }

    private string Agents()
    {
        using var stream = new FileStream(AgentsMd, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static void AssertInOrder(string text, params string[] parts)
    {
        var position = -1;
        foreach (var part in parts)
        {
            var found = text.IndexOf(part, position + 1, StringComparison.Ordinal);
            Assert.True(found > position, $"\"{part}\" is missing or out of order in:\n{text}");
            position = found;
        }
    }

    [Fact]
    public void Built_in_block_renders_global_sections_omits_empty_ones_and_indexes_domains_and_workstreams()
    {
        WriteFullPersona();
        _home.Bind();
        var plain = Agents();
        foreach (var expected in new[] { "<user_memory>\n", "## Red lines\n", "## Working rules\n", "- w1\n", "## Preferences\n", "- p1\n", "## Profile\n- f1\n" })
            Assert.Contains(expected, plain);
        foreach (var omitted in new[] { "## Situational rules", "## Recent weeks", "## Workstreams" })
            Assert.DoesNotContain(omitted, plain);

        WriteScopedPersona();
        File.WriteAllText(WorkstreamsMd, "## Workstream\n### alpha\nBackground: 一号主线。\nRecent: 在收敛。\n");
        WriteMonth("2026-11", "## 2026-11-02\n- [alpha] 今天的事\n");
        _home.Tacit().RenderBlocks();
        var scoped = Agents();
        AssertInOrder(scoped, "- f1\n\n## Situational rules\n", "- db-migration: 执行数据库迁移时 (1 entry)\n", "- alpha: 一号主线。 Recent: 在收敛。\n", "</user_memory>");
        foreach (var hidden in new[] { "域内规则XYZ", "项目规则QRS", "## Domain:", "## Workstream:", "## Recent weeks" })
            Assert.DoesNotContain(hidden, scoped);

        File.WriteAllText(PersonaMd, "## Domain: dom-a\nTrigger: A时\n### Preferences\n- a1\n\n## Domain: dom-b\nTrigger: B时\n### Preferences\n- b1\n\n## Domain: dom-c\nTrigger: C时\n### Preferences\n- c1\n");
        _home.Tacit().RenderBlocks();
        var multiDomain = Agents();
        foreach (var row in new[] { "- dom-a: A时 (1 entry)", "- dom-b: B时 (1 entry)", "- dom-c: C时 (1 entry)" })
            Assert.Contains(row, multiDomain);
    }

    [Fact]
    public void Custom_resident_md_replaces_shell_and_guidance_supports_partial_chinese_and_exact_limit()
    {
        File.WriteAllText(ResidentMd, "SHELL-CUSTOM paragraph.\n\n## red_lines\nRED-CUSTOM\n\n## working_rules\nWORK-CUSTOM\n\n## preferences\nPREF-CUSTOM\n\n## profile\nPROF-CUSTOM\n\n## situational_rules\nRULES-GUIDE\n\n## workstreams\nWORKSTREAMS-GUIDE\n");
        WriteScopedPersona();
        File.WriteAllText(WorkstreamsMd, "## Workstream\n### alpha\nBackground: 一号主线。\n");

        _home.Bind();
        var full = Agents();
        Assert.Contains("<!-- tacit:begin", full);
        Assert.Contains("<user_memory>\nMachine: test-machine\n\nSHELL-CUSTOM paragraph.\n\n## Red lines\nRED-CUSTOM\n- r1\n", full);
        Assert.Contains("## Working rules\nWORK-CUSTOM\n- w1\n", full);
        Assert.Contains("## Preferences\nPREF-CUSTOM\n- p1\n", full);
        Assert.Contains("## Profile\nPROF-CUSTOM\n- f1\n", full);
        AssertInOrder(full, "## Situational rules\nRULES-GUIDE\n- db-migration", "## Workstreams\nWORKSTREAMS-GUIDE\n- alpha: 一号主线。\n</user_memory>\n<!-- tacit:end -->");
        Assert.DoesNotContain("Background on the user from earlier sessions.", full);

        File.WriteAllText(ResidentMd, "外壳用中文写。\n\n## red_lines\n红线的分量最重。\n");
        WriteFullPersona();
        _home.Tacit().RenderBlocks();
        var partial = Agents();
        Assert.Contains("外壳用中文写。", partial);
        Assert.Contains("## Red lines\n红线的分量最重。\n- r1\n", partial);
        Assert.Contains("## Preferences\n- p1\n", partial);
        Assert.Contains("## Profile\n- f1\n", partial);

        var maxLen = new string('x', 1500);
        File.WriteAllText(ResidentMd, maxLen);
        using var service = Open();
        Assert.Contains(maxLen, Agents());
    }

    [Theory]
    [InlineData("SHELL\n\n## red_line\nX\n", @"(第 3 行|line 3)")]
    [InlineData("SHELL\n\n## profile\nA\n\n## profile\nB\n", @"(第 6 行|line 6)")]
    [InlineData("SHELL-OK\n\n## projects\nX\n", "projects")]
    [InlineData("OVER_LIMIT", @"共 1501 字符.*超出 1 字符")]
    public void Invalid_resident_md_refuses_startup_and_connect(string content, string pattern)
    {
        File.WriteAllText(ResidentMd, content == "OVER_LIMIT" ? new string('x', 1501) : content);

        var error = Assert.Throws<TacitException>(() => Open());
        Assert.Equal(TacitError.PromptInvalid, error.Error);
        Assert.Contains("resident.md", error.Message);
        Assert.Matches(pattern, error.Message);

        Assert.Throws<TacitException>(() => _home.Bind());
        Assert.False(File.Exists(AgentsMd));
    }

    [Fact]
    public async Task Live_prompt_and_memory_changes_rerender_restore_default_and_keep_previous_on_error()
    {
        WriteFullPersona();
        File.WriteAllText(WorkstreamsMd, "## Workstream\n### fresh\nBackground: 说明。\nRecent: 在做。\n");
        _home.Bind();
        using var service = Open();
        Assert.Contains("- fresh: 说明。\n", Agents());

        File.WriteAllText(ResidentMd, "SHELL-NEW\n\n## profile\nPROF-NEW\n");
        _home.Sources!.PromptsChanged();
        await service.SettledAsync();
        Assert.Contains("SHELL-NEW", Agents());
        Assert.Contains("## Profile\nPROF-NEW\n- f1\n", Agents());
        Assert.Contains("## Red lines\n- r1\n", Agents());

        File.WriteAllText(ResidentMd, "SHELL-BROKEN\n\n## red_line\nX\n");
        _home.Sources.PromptsChanged();
        await service.SettledAsync();
        Assert.Contains(_notices, notice => notice.Contains("resident.md", StringComparison.Ordinal));
        Assert.Contains("SHELL-NEW", Agents());
        Assert.DoesNotContain("SHELL-BROKEN", Agents());

        File.Delete(ResidentMd);
        _home.Sources.PromptsChanged();
        await service.SettledAsync();
        Assert.DoesNotContain("SHELL-NEW", Agents());
        Assert.Contains("## Red lines\n", Agents());

        WriteMonth("2026-11", "## 2026-11-02\n- [fresh] 今天的事\n");
        _home.Sources.MemoryChanged("recent/2026-11.md");
        await service.SettledAsync();
        Assert.Contains("- fresh: 说明。 Recent: 在做。\n", Agents());

        File.WriteAllText(WorkstreamsMd, "## Workstream\n### fresh\nBackground: 改过的说明。\n");
        _home.Sources.MemoryChanged("workstreams.md");
        await service.SettledAsync();
        Assert.Contains("- fresh: 改过的说明。\n", Agents());
    }

    [Fact]
    public void Workstream_ordering_filtering_and_quiet_rules_are_enforced()
    {
        WriteFullPersona();
        File.WriteAllText(WorkstreamsMd, "## Workstream\n### gamma\nBackground: 三号。\nRecent: 静止的近况。\n### alpha\nBackground: 一号。\nRecent: 较早的近况。\n### beta\nBackground: 二号。\nRecent: 最新的近况。\n### delta\nBackground: 四号。\n### nobg\nRecent: 没有背景。\n### Bad-Name\nBackground: 名字不合规。\n");
        Directory.CreateDirectory(Path.Combine(Pages, "zeta"));
        WriteMonth("2026-11", "## 2026-11-01\n- [alpha] 较早的事\n## 2026-11-02\n- [beta] 最新的事\n- [zeta] 未成立的事\n");

        _home.Bind();
        var text = Agents();
        AssertInOrder(text, "- beta: 二号。 Recent: 最新的近况。\n", "- alpha: 一号。 Recent: 较早的近况。\n", "- delta: 四号。\n", "- gamma: 三号。\n");
        foreach (var absent in new[] { "静止的近况", "nobg", "Bad-Name", "zeta" })
            Assert.DoesNotContain(absent, text);

        File.WriteAllText(WorkstreamsMd, "## Workstream\n### nobg\nRecent: 没有背景。\n### Bad-Name\nBackground: 名字不合规。\n");
        _home.Tacit().RenderBlocks();
        Assert.DoesNotContain("## Workstreams", Agents());
    }

    [Fact]
    public async Task Workstream_28_day_window_ignores_future_dates_and_rerenders_on_date_change()
    {
        WriteFullPersona();
        File.WriteAllText(WorkstreamsMd, "## Workstream\n### alpha\nBackground: 一号主线。\nRecent: 在做。\n### beta\nBackground: 二号主线。\nRecent: 最近在做。\n");
        WriteMonth("2026-10", "## 2026-10-06\n- [alpha] 窗口的第一天\n");
        WriteMonth("2026-11", "## 2026-11-01\n- [beta] 较新的事\n## 2026-11-20\n- [alpha] 日期写错的未来活动\n");
        _home.Bind();
        using var service = Open();
        AssertInOrder(Agents(), "- beta: 二号主线。 Recent: 最近在做。\n", "- alpha: 一号主线。 Recent: 在做。\n");

        // 2026-11-02 counts back 28 days to 2026-10-06; advancing one day drops alpha out of the active window.
        await service.SettledAsync();
        _home.Clock.Elapse(TimeSpan.FromDays(1));
        await service.SettledAsync();
        var nextDay = Agents();
        Assert.Contains("- alpha: 一号主线。\n", nextDay);
        Assert.DoesNotContain("Recent: 在做。", nextDay);
        Assert.Contains("- beta: 二号主线。 Recent: 最近在做。\n", nextDay);
    }

    [Fact]
    public async Task On_windows_a_render_that_meets_a_reader_of_agents_md_is_retried_after_the_reader_lets_go()
    {
        if (!OperatingSystem.IsWindows())
            return;
        WriteFullPersona();
        _home.Bind();
        using var service = Open();

        using (new FileStream(AgentsMd, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await service.Tools.WritePersonaAsync(AddProfile("系统：Windows 11"));
            await service.SettledAsync();
            Assert.DoesNotContain("系统：Windows 11", Agents());
        }

        _home.Clock.Elapse(DerivedUpkeep.Debounce);
        await service.SettledAsync();
        Assert.Contains("- 系统：Windows 11\n", Agents());
        Assert.DoesNotContain(_notices, notice => notice.Contains("渲染常驻区块失败", StringComparison.Ordinal));
    }

    [Fact]
    public async Task On_windows_a_render_still_refused_after_five_retries_is_reported_once_and_a_later_change_renders_again()
    {
        if (!OperatingSystem.IsWindows())
            return;
        WriteFullPersona();
        _home.Bind();
        using var service = Open();

        using (new FileStream(AgentsMd, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await service.Tools.WritePersonaAsync(AddProfile("系统：Windows 11"));
            await service.SettledAsync();
            for (var retry = 1; retry <= DerivedUpkeep.RetryLimit; retry++)
            {
                Assert.DoesNotContain(_notices, notice => notice.Contains("渲染常驻区块失败", StringComparison.Ordinal));
                _home.Clock.Elapse(DerivedUpkeep.Debounce);
                await service.SettledAsync();
            }
        }

        Assert.Single(_notices, notice => notice.Contains("渲染常驻区块失败", StringComparison.Ordinal));
        Assert.DoesNotContain("系统：Windows 11", Agents());

        await service.Tools.WritePersonaAsync(AddProfile("编辑器：VS Code"));
        await service.SettledAsync();
        Assert.Contains("- 系统：Windows 11\n", Agents());
        Assert.Contains("- 编辑器：VS Code\n", Agents());
    }

    [Fact]
    public async Task Pending_render_cancels_on_dispose_and_ignores_locked_leftover_temp_file()
    {
        WriteFullPersona();
        _home.Bind();
        var service = Open();

        using (var leftover = new FileStream(AgentsMd + ".tacit-tmp", FileMode.Create, FileAccess.Write, FileShare.None))
        {
            File.WriteAllText(PersonaMd, File.ReadAllText(PersonaMd).Replace("- p1", "- p2", StringComparison.Ordinal));
            _home.Sources!.MemoryChanged("persona.md");
            await service.SettledAsync();
            Assert.Contains("p2", Agents());
        }

        await service.Tools.WritePersonaAsync(AddProfile("系统：Windows 11"));
        service.Dispose();
        _home.Clock.Elapse(DerivedUpkeep.Debounce);
        Assert.DoesNotContain("系统：Windows 11", Agents());
    }

    [Fact]
    public void The_machine_line_opens_the_resident_block_with_or_without_a_description_even_under_a_custom_shell()
    {
        WriteFullPersona();
        _home.HostName = "My-Workstation.local";
        _home.Bind();
        Assert.Contains("<user_memory>\nMachine: my-workstation\n\n", Agents());

        File.WriteAllText(ResidentMd, "SHELL-CUSTOM.\n\n## red_lines\nR\n\n## working_rules\nW\n\n## preferences\nP\n\n## profile\nPr\n\n## situational_rules\nS\n\n## workstreams\nWs\n");
        _home.Tacit().SaveConfig(_home.Tacit().ReadConfigFile() with { Machine = new MachineFile("mini", "家里的常驻服务器") });
        _home.Bind();

        Assert.Contains("<user_memory>\nMachine: mini \u2014 家里的常驻服务器\n\nSHELL-CUSTOM.\n", Agents());
    }
}
