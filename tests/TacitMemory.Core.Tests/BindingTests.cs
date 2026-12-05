using System.Text;
using System.Text.Json.Nodes;

namespace TacitMemory.Core.Tests;

public sealed class BindingTests : CoreTestBase
{
    private static readonly string[] SkillNames = ["tacit-memory", "tacit-remember", "tacit-consolidate"];
    private const string Persona = "## Red lines\n- 不要自行发布版本；改为先请用户确认（理由：影响外部）\n  <!-- 2026-10-25 quote「发布前必须问我」 -->\n\n## Working rules\n- 需求不清时 → 先连续追问\n\n## Preferences\n\n## Profile\n- 系统：Windows 11 x64";

    public BindingTests() => InitReady();

    private string AgentsMd => Path.Combine(Home.UserHome, ".omp", "agent", "AGENTS.md");
    private string SkillsFolder => Path.Combine(Home.UserHome, ".omp", "agent", "skills");
    private string McpJson => Path.Combine(Home.UserHome, ".omp", "agent", "mcp.json");
    private string PersonaMd => Path.Combine(Memory, "persona.md");
    private string BindingsJson => Path.Combine(Home.TacitHome, "bindings.json");
    private string OtherAgentsMd => Path.Combine(Home.UserHome, "beta", "AGENTS.md");
    private string OtherSkillsFolder => Path.Combine(Home.UserHome, "beta", "skills");
    private string LinkOf(string name) => Path.Combine(SkillsFolder, name);

    private void WriteAgentsMd(string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(AgentsMd)!);
        File.WriteAllText(AgentsMd, text);
    }

    private JsonArray BindingsArray() => JsonNode.Parse(File.ReadAllText(BindingsJson))!["bindings"]!.AsArray();
    private JsonObject Record() => Assert.Single(BindingsArray())!.AsObject();
    private static bool IsLinkEntry(string path) => new DirectoryInfo(path).LinkTarget is not null;
    private static int CountBlocks(string text) => text.Split("<!-- tacit:begin").Length - 1;
    private static string InOtherCase(string path) => path.Replace($"{Path.DirectorySeparatorChar}.omp{Path.DirectorySeparatorChar}", $"{Path.DirectorySeparatorChar}.OMP{Path.DirectorySeparatorChar}");

    private List<string> Snapshot() =>
        Directory.EnumerateFileSystemEntries(Home.Root, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(path => Directory.Exists(path) ? $"dir {path}" : $"file {path} {Convert.ToBase64String(File.ReadAllBytes(path))}")
            .ToList();

    [Fact]
    public void Connect_creates_context_records_binding_reports_endpoint_and_ignores_mcp_config()
    {
        var result = Home.Bind("OMP");
        Assert.StartsWith("<!-- tacit:begin", File.ReadAllText(AgentsMd));
        Assert.False(File.Exists(McpJson));
        var record = Record();
        Assert.Equal(["client", "contextFile", "skillsFolder"], record.Select(p => p.Key));
        Assert.Equal("omp", (string?)record["client"]);
        Assert.Equal(AgentsMd, (string?)record["contextFile"]);
        Assert.Equal(SkillsFolder, (string?)record["skillsFolder"]);
        Assert.Equal(new Uri("http://127.0.0.1:18888/mcp"), result.Endpoint);
        Assert.Equal(3, result.EndpointBlock.Count);
        Assert.Contains("http://127.0.0.1:18888/mcp", result.EndpointBlock[0]);
        foreach (var token in new[] { "http://127.0.0.1:18888/mcp", "Streamable HTTP", "tacit", "server.port", "omp" })
            Assert.Contains(token, result.Report);
        Assert.DoesNotContain("OMP", result.Report);

        File.WriteAllText(McpJson, "{ // comments\n  \"mcpServers\": {}\n}\n");
        var mcpBefore = File.ReadAllBytes(McpJson);
        Home.Unbind();
        Assert.Equal(mcpBefore, File.ReadAllBytes(McpJson));

        var tilde = Home.Tacit().Connect(new ConnectRequest("omp", "~/.omp/agent/AGENTS.md", "~/.omp/agent/skills"));
        Assert.Equal(AgentsMd, tilde.ContextFile);
        Assert.Equal(AgentsMd, (string?)Record()["contextFile"]);
        Assert.Equal(SkillsFolder, (string?)Record()["skillsFolder"]);
        Assert.Equal(mcpBefore, File.ReadAllBytes(McpJson));
    }

    [Fact]
    public void Connect_appends_resident_block_and_preserves_persona_ordering_and_unformatted_lines()
    {
        File.WriteAllText(PersonaMd, Persona);
        WriteAgentsMd("# My rules\n- be brief\n");
        Home.Bind();

        var text = File.ReadAllText(AgentsMd);
        Assert.StartsWith("# My rules\n- be brief\n\n<!-- tacit:begin", text);
        Assert.EndsWith("</user_memory>\n<!-- tacit:end -->\n", text);
        Assert.Contains("- 不要自行发布版本；改为先请用户确认（理由：影响外部）\n", text);
        Assert.DoesNotContain("原话", text);
        Assert.DoesNotContain("## Preferences", text);
        Assert.True(text.IndexOf("## Red lines", StringComparison.Ordinal) < text.IndexOf("## Working rules", StringComparison.Ordinal));
        Assert.True(text.IndexOf("## Working rules", StringComparison.Ordinal) < text.IndexOf("## Profile", StringComparison.Ordinal));

        File.WriteAllText(PersonaMd, "## 读书\n- 最近在读《思考，快与慢》\n\n## Preferences\n- 沟通：先要结论\n- 格式不对的偏好\n\n## Red lines\n- 不要删库\n");
        Home.Tacit().RenderBlocks();
        var ordered = File.ReadAllText(AgentsMd);
        Assert.True(ordered.IndexOf("## Red lines", StringComparison.Ordinal) is > 0 and var rl
            && rl < ordered.IndexOf("## Preferences", StringComparison.Ordinal)
            && ordered.IndexOf("## Preferences", StringComparison.Ordinal) < ordered.IndexOf("## 读书", StringComparison.Ordinal));
        Assert.Contains("- 格式不对的偏好\n", ordered);
        Assert.Contains("- 最近在读《思考，快与慢》\n", ordered);

        File.WriteAllText(PersonaMd, "写在第一个标题之前的话\n\n## Preferences\n沟通上喜欢直接，这一段没有写成列表\n* 星号列表也算\n<!-- 2026-10-31 一条独立的注释 -->\n");
        Home.Tacit().RenderBlocks();
        var loose = File.ReadAllText(AgentsMd);
        Assert.Contains("## Preferences\nTastes to weigh against the task.", loose);
        Assert.Contains("\n沟通上喜欢直接，这一段没有写成列表\n* 星号列表也算\n", loose);
        Assert.Contains("\n写在第一个标题之前的话\n</user_memory>", loose);
        Assert.DoesNotContain("独立的注释", loose);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a_b")]
    [InlineData("omp!")]
    [InlineData("open ai")]
    [InlineData("ümlaut")]
    [InlineData("a.b")]
    [InlineData("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb")]
    public void Invalid_client_names_are_refused_without_writing_anything(string name)
    {
        var before = Snapshot();
        Assert.Equal(TacitError.ClientNameInvalid, Assert.Throws<TacitException>(() => Home.Tacit().Connect(new ConnectRequest(name, AgentsMd, SkillsFolder))).Error);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void Connect_creates_missing_folders_is_idempotent_and_refuses_conflicts_blockers_and_non_utf8()
    {
        var contextFolder = Path.GetDirectoryName(AgentsMd)!;
        var created = Home.Tacit().Connect(new ConnectRequest("omp", AgentsMd, SkillsFolder));
        Assert.Equal([contextFolder, SkillsFolder], created.CreatedFolders);
        Assert.Contains(created.Before, line => line.Contains(contextFolder, StringComparison.Ordinal) && line.Contains("新建", StringComparison.Ordinal));
        Assert.Contains(created.Before, line => line.Contains(SkillsFolder, StringComparison.Ordinal) && line.Contains("新建", StringComparison.Ordinal));
        Assert.True(Directory.Exists(LinkOf("tacit-memory")));

        var bytes = File.ReadAllBytes(AgentsMd);
        var written = File.GetLastWriteTimeUtc(AgentsMd);
        Thread.Sleep(50);
        var repeated = Home.Tacit().Connect(new ConnectRequest("omp", AgentsMd, SkillsFolder));
        Assert.Empty(repeated.CreatedFolders);
        Assert.DoesNotContain(repeated.Before, line => line.Contains("新建", StringComparison.Ordinal));
        Assert.Equal(bytes, File.ReadAllBytes(AgentsMd));
        Assert.Equal(written, File.GetLastWriteTimeUtc(AgentsMd));
        Assert.Single(BindingsArray());

        Home.Bind(new string('a', 32));
        Home.Unbind(new string('a', 32));

        Directory.CreateDirectory(Path.GetDirectoryName(OtherAgentsMd)!);
        Directory.CreateDirectory(OtherSkillsFolder);
        var beforeConflict = Snapshot();
        var conflict = Assert.Throws<TacitException>(() => Home.Tacit().Connect(new ConnectRequest("omp", OtherAgentsMd, SkillsFolder)));
        Assert.Equal(TacitError.BindingConflict, conflict.Error);
        Assert.Contains("tacit disconnect --client omp", conflict.Message);
        Assert.Equal(beforeConflict, Snapshot());
        Assert.Equal(TacitError.BindingConflict, Assert.Throws<TacitException>(() => Home.Tacit().Connect(new ConnectRequest("omp", OtherAgentsMd, OtherSkillsFolder))).Error);
        Assert.Equal(beforeConflict, Snapshot());

        Home.Unbind();
        Directory.Delete(Path.Combine(Home.UserHome, ".omp"), recursive: true);

        var blocker = Path.Combine(Home.UserHome, ".omp", "agent");
        Directory.CreateDirectory(Path.GetDirectoryName(blocker)!);
        File.WriteAllText(blocker, "in the way");
        var beforeBlocker = Snapshot();
        var folderErr = Assert.Throws<TacitException>(() => Home.Tacit().Connect(new ConnectRequest("omp", Path.Combine(blocker, "AGENTS.md"), SkillsFolder)));
        Assert.Equal(TacitError.FolderIsAFile, folderErr.Error);
        Assert.Contains(blocker, folderErr.Message);
        Assert.Equal(beforeBlocker, Snapshot());

        File.Delete(blocker);
        Directory.CreateDirectory(SkillsFolder);
        File.WriteAllBytes(PersonaMd, Encoding.Latin1.GetBytes("## Preferences\n- café\n"));
        var beforeUtf8 = Snapshot();
        Assert.Equal(TacitError.FileNotUtf8, Assert.Throws<TacitException>(() => Home.Tacit().Connect(new ConnectRequest("omp", AgentsMd, SkillsFolder))).Error);
        Assert.Equal(beforeUtf8, Snapshot());
    }

    [Theory]
    [InlineData("<!-- tacit:begin x -->\nno end\n")]
    [InlineData("no begin\n<!-- tacit:end -->\n")]
    [InlineData("<!-- tacit:begin -->\n<!-- tacit:end -->\n<!-- tacit:begin -->\n<!-- tacit:end -->\n")]
    [InlineData("<!-- tacit:end -->\n<!-- tacit:begin -->\n")]
    public void Broken_markers_are_refused_and_nothing_is_written(string agents)
    {
        WriteAgentsMd(agents);
        Directory.CreateDirectory(SkillsFolder);
        var before = Snapshot();
        var error = Assert.Throws<TacitException>(() => Home.Tacit().Connect(new ConnectRequest("omp", AgentsMd, SkillsFolder)));
        Assert.Equal(TacitError.MarkersBroken, error.Error);
        Assert.Contains(AgentsMd, error.Message);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void Rendering_preserves_surrounding_bytes_and_skips_unreadable_or_missing_files()
    {
        WriteAgentsMd("# Before\r\nline\r\n");
        Home.Bind();
        File.AppendAllText(AgentsMd, "\r\n# After\r\n");
        File.WriteAllText(PersonaMd, Persona);

        Assert.Equal(BlockState.Written, Assert.Single(Home.Tacit().RenderBlocks()).State);
        var rendered = File.ReadAllText(AgentsMd);
        Assert.StartsWith("# Before\r\nline\r\n\r\n<!-- tacit:begin", rendered);
        Assert.EndsWith("<!-- tacit:end -->\r\n\r\n# After\r\n", rendered);
        Assert.Contains("- 需求不清时 → 先连续追问\r\n", rendered);

        var beforeBadPersona = File.ReadAllBytes(AgentsMd);
        File.WriteAllBytes(PersonaMd, Encoding.Latin1.GetBytes("## Preferences\n- café\n"));
        Assert.Equal(BlockState.PersonaUnreadable, Assert.Single(Home.Tacit().RenderBlocks()).State);
        Assert.Equal(beforeBadPersona, File.ReadAllBytes(AgentsMd));

        File.WriteAllText(PersonaMd, Persona);
        var gbk = Encoding.Latin1.GetBytes("# régles\n");
        File.WriteAllBytes(AgentsMd, gbk);
        Assert.Equal(BlockState.FileNotUtf8, Assert.Single(Home.Tacit().RenderBlocks()).State);
        Assert.Equal(gbk, File.ReadAllBytes(AgentsMd));

        File.Delete(AgentsMd);
        Assert.Equal(BlockState.FileMissing, Assert.Single(Home.Tacit().RenderBlocks()).State);
        Assert.False(File.Exists(AgentsMd));

        File.Delete(BindingsJson);
        Assert.Empty(Home.Tacit().RenderBlocks());

        File.WriteAllText(BindingsJson, "{ not json");
        var broken = Assert.Throws<TacitException>(() => Home.Tacit().RenderBlocks());
        Assert.Equal(TacitError.BindingsInvalid, broken.Error);
        Assert.Contains("bindings.json", broken.Message);
    }

    [Fact]
    public void Disconnect_restores_original_bytes_and_handles_missing_files_case_unknown_and_broken_config()
    {
        var original = "# My rules\n- be brief\n"u8.ToArray();
        WriteAgentsMd(Encoding.UTF8.GetString(original));
        File.WriteAllText(PersonaMd, Persona);
        Home.Bind();
        var beforeUnknown = Snapshot();
        Assert.Equal(TacitError.BindingNotFound, Assert.Throws<TacitException>(() => Home.Unbind("nobody")).Error);
        Assert.Equal(beforeUnknown, Snapshot());

        Home.Unbind("OMP");
        Assert.Equal(original, File.ReadAllBytes(AgentsMd));
        Assert.Empty(BindingsArray());

        WriteAgentsMd("# My rules\r\n- be brief");
        Home.Bind();
        Home.Tacit().RenderBlocks();
        Home.Unbind();
        Assert.Equal("# My rules\r\n- be brief", File.ReadAllText(AgentsMd));

        File.Delete(AgentsMd);
        Home.Bind();
        Home.Unbind();
        Assert.True(File.Exists(AgentsMd));
        Assert.Equal("", File.ReadAllText(AgentsMd));

        Home.Bind();
        File.Delete(AgentsMd);
        File.WriteAllText(Path.Combine(Home.TacitHome, "config.yaml"), "models: [\n");
        var gone = Home.Unbind();
        Assert.Contains(AgentsMd, gone.Report);
        Assert.Null(gone.Endpoint);
        Assert.Empty(BindingsArray());
    }

    [Theory]
    [InlineData("omp", "beta")]
    [InlineData("beta", "omp")]
    public void Clients_sharing_both_paths_keep_one_block_and_three_links_until_the_last_one_leaves(string first, string second)
    {
        File.WriteAllText(PersonaMd, Persona);
        Home.Bind("omp");
        Home.Bind("beta");
        Assert.Equal(1, CountBlocks(File.ReadAllText(AgentsMd)));
        Assert.All(SkillNames, name => Assert.True(IsLinkEntry(LinkOf(name))));

        File.WriteAllText(PersonaMd, "## Preferences\n- 沟通：先要结论\n");
        Assert.Equal(BlockState.Written, Assert.Single(Home.Tacit().RenderBlocks()).State);
        Assert.Contains("- 沟通：先要结论\n", File.ReadAllText(AgentsMd));

        Home.Unbind(first);
        Assert.Equal(1, CountBlocks(File.ReadAllText(AgentsMd)));
        Assert.All(SkillNames, name => Assert.True(IsLinkEntry(LinkOf(name))));
        Assert.Single(BindingsArray());

        Home.Unbind(second);
        Assert.Equal(0, CountBlocks(File.ReadAllText(AgentsMd)));
        Assert.All(SkillNames, name => Assert.False(Directory.Exists(LinkOf(name))));
        Assert.Empty(BindingsArray());
    }

    [Fact]
    public void Shared_context_only_and_case_differing_paths_follow_platform_semantics()
    {
        File.WriteAllText(PersonaMd, Persona);
        Home.Bind();
        Directory.CreateDirectory(OtherSkillsFolder);
        var sharedOnly = Home.Tacit().Connect(new ConnectRequest("beta", AgentsMd, OtherSkillsFolder));
        Assert.Contains("已由 omp 使用", sharedOnly.Report);
        Assert.Equal(1, CountBlocks(File.ReadAllText(AgentsMd)));
        Assert.Contains("仍被 beta 使用，保留", Home.Unbind("omp").Report);
        Assert.Equal(1, CountBlocks(File.ReadAllText(AgentsMd)));
        Assert.All(SkillNames, name => Assert.True(IsLinkEntry(Path.Combine(OtherSkillsFolder, name))));
        Home.Unbind("beta");
        Assert.Equal(0, CountBlocks(File.ReadAllText(AgentsMd)));

        Home.Bind();
        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
        {
            var result = Home.Tacit().Connect(new ConnectRequest("beta", InOtherCase(AgentsMd), InOtherCase(SkillsFolder)));
            Assert.Contains("已由 omp 使用", result.Report);
            Assert.Equal(1, CountBlocks(File.ReadAllText(AgentsMd)));
            Assert.Single(Home.Tacit().RenderBlocks());
            Assert.Contains("仍被 beta 使用，保留", Home.Unbind("omp").Report);
            Assert.True(File.Exists(AgentsMd));
            Assert.All(SkillNames, name => Assert.True(IsLinkEntry(LinkOf(name))));
        }
        else
        {
            Directory.CreateDirectory(InOtherCase(SkillsFolder));
            var result = Home.Tacit().Connect(new ConnectRequest("beta", InOtherCase(AgentsMd), InOtherCase(SkillsFolder)));
            Assert.DoesNotContain("已由 omp 使用", result.Report);
            Assert.Equal(1, CountBlocks(File.ReadAllText(AgentsMd)));
            Assert.Equal(1, CountBlocks(File.ReadAllText(InOtherCase(AgentsMd))));
            Assert.Equal(2, Home.Tacit().RenderBlocks().Count);
        }
    }
}
