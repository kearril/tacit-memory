namespace TacitMemory.Core.Tests;

public sealed class PersonaIndexTests : CoreTestBase
{
    private const string PersonaText = "## Red lines\n\n## Working rules\n\n## Preferences\n- 数据库升级前先备份，再动手\n\n## Profile\n";

    private const string CandidatesText = """
        ## Candidates

        ### 数据库升级前先备份
        Belongs to: Preferences
        - 2026-10-28 quote「升级数据库前先备份」

        ## Rejection list

        ### 数据库升级不写回滚脚本
        Belongs to: Working rules
        - 2026-10-27 quote「升级不用写回滚」

        """;

    public PersonaIndexTests() => Home.UseManualSources();

    private void WriteSamplePage() =>
        WriteMemoryFile("pages/my-app/db-upgrade.md",
            "---\ntitle: 数据库升级后扩展丢失\naliases: [别名一, 别名二]\ndates: { first: 2026-10-01, last: 2026-10-05 }\n---\n\n## 根因\n升级数据库后 PGroonga 扩展没有重装。\n");

    [Theory]
    [InlineData(null, true)]
    [InlineData("pages", true)]
    [InlineData("activities", false)]
    public async Task Recall_never_returns_persona_or_candidates_and_does_not_spend_candidate_slots(string? kind, bool expectsPage)
    {
        // With candidates: 1, any persona entry matching the query would displace the page entirely.
        InitReady("retrieval: { candidates: 1 }\n", withModels: true);
        WriteSamplePage();
        WriteMemoryFile("persona.md", PersonaText);
        WriteMemoryFile("candidates.md", CandidatesText);

        var result = await RecallAsync(query: "数据库升级前先备份", kind: kind);

        Assert.False(result.IsError, result.Text);
        Assert.DoesNotContain("先备份", result.Text);
        Assert.DoesNotContain("写回滚", result.Text);
        if (expectsPage)
            Assert.Contains("my-app/db-upgrade", result.Text);
    }

    [Fact]
    public async Task Malformed_lines_in_judgment_files_do_not_stop_index_or_search()
    {
        InitReady(withModels: true);
        WriteSamplePage();
        WriteMemoryFile("persona.md", "随便写的一行\n## 不认识的节\n- 不该参与判断\n### 不是三级标题也不是候选\n");
        WriteMemoryFile("candidates.md", "没有标题的一行\n## Candidates\n### 没有归属的候选\n- 不是出现记录\n## 其他\n### 不该参与\nBelongs to: Preferences\n");

        var result = await RecallAsync(query: "数据库升级");

        Assert.False(result.IsError, result.Text);
        Assert.Contains("my-app/db-upgrade", result.Text);
    }

    [Theory]
    [InlineData("persona.md")]
    [InlineData("candidates.md")]
    public async Task Non_utf8_judgment_file_is_reported_at_startup_and_recovers_on_live_fix(string name)
    {
        InitReady(withModels: true);
        var path = Path.Combine(Memory, name);
        File.WriteAllBytes(path, [0x2D, 0x0A, 0xFF, 0xFE, 0x0A]);

        Assert.Contains(name, await Service.Tools.ServerInstructionsAsync());

        File.WriteAllText(path, "## Preferences\n- 先说结论\n");
        Home.Sources!.MemoryChanged(name);
        await Service.SettledAsync();
        Assert.DoesNotContain(name, await Service.Tools.ServerInstructionsAsync());

        File.WriteAllBytes(path, [0x2D, 0x0A, 0xFF, 0xFE, 0x0A]);
        Home.Sources!.MemoryChanged(name);
        await Service.SettledAsync();
        Assert.Contains(name, await Service.Tools.ServerInstructionsAsync());
    }
}
