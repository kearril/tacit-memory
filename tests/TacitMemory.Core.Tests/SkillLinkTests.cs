using System.Diagnostics;
using System.Text.Json.Nodes;

namespace TacitMemory.Core.Tests;

public sealed class SkillLinkTests : CoreTestBase
{
    private static readonly string[] Names = ["tacit-memory", "tacit-remember", "tacit-consolidate"];

    public static TheoryData<string> SkillNames => new(Names);
    public static IEnumerable<object[]> BlockerCases => from k in new[] { "dir", "file", "foreign-link" } from n in Names select new object[] { k, n };
    public static IEnumerable<object[]> DisconnectForeignCases => from k in new[] { "dir", "foreign-link" } from n in Names select new object[] { k, n };

    public SkillLinkTests() => InitReady();

    protected override void DisposeResources()
    {
        foreach (var name in Names)
            if (IsLinkEntry(LinkOf(name))) Unlink(LinkOf(name));
    }

    private string SkillsFolder => Path.Combine(Home.UserHome, ".omp", "agent", "skills");
    private string LinkOf(string name) => Path.Combine(SkillsFolder, name);
    private string FolderOf(string name) => Path.Combine(Home.TacitHome, "skills", name);
    private string Link => LinkOf("tacit-memory");
    private string SkillFolder => FolderOf("tacit-memory");
    private string SkillFile => Path.Combine(SkillFolder, "SKILL.md");
    private string AgentsMd => Path.Combine(Home.UserHome, ".omp", "agent", "AGENTS.md");
    private string BetaAgentsMd => Path.Combine(Home.UserHome, "beta", "AGENTS.md");
    private string BindingsJson => Path.Combine(Home.TacitHome, "bindings.json");

    private static bool IsLinkEntry(string path) => new DirectoryInfo(path).LinkTarget is not null;
    private static string? LeadsTo(string path) => IsLinkEntry(path) ? new DirectoryInfo(path).ResolveLinkTarget(returnFinalTarget: true)?.FullName : null;
    private static string Same(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    private static StringComparison Comparison => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static void Unlink(string link)
    {
        if (OperatingSystem.IsWindows()) Directory.Delete(link, recursive: false);
        else File.Delete(link);
    }

    private string PlantBlocker(string kind, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (kind == "dir")
        {
            Directory.CreateDirectory(path);
            File.WriteAllText(Path.Combine(path, "mine.md"), "my own skill");
            return path;
        }
        if (kind == "file")
        {
            File.WriteAllText(path, "not a skill");
            return path;
        }
        var other = Home.PathFor("other-skill");
        Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(other, "SKILL.md"), "someone else's");
        if (!OperatingSystem.IsWindows())
            Directory.CreateSymbolicLink(path, other);
        else
        {
            using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe")) { Arguments = $"/d /c mklink /J \"{path}\" \"{other}\"", UseShellExecute = false, CreateNoWindow = true })!;
            p.WaitForExit();
            Assert.Equal(0, p.ExitCode);
        }
        return other;
    }

    private static void AssertBlockerIntact(string kind, string path, string target)
    {
        if (kind == "dir") Assert.Equal("my own skill", File.ReadAllText(Path.Combine(path, "mine.md")));
        else if (kind == "file") Assert.Equal("not a skill", File.ReadAllText(path));
        else Assert.Equal(Same(target), Same(LeadsTo(path)!));
    }

    [Theory]
    [MemberData(nameof(SkillNames))]
    public void Connect_generates_each_skill_and_links_it_into_the_skills_folder(string name)
    {
        Home.Bind();
        var link = LinkOf(name);
        Assert.True(File.Exists(Path.Combine(FolderOf(name), "SKILL.md")));
        Assert.True(IsLinkEntry(link));
        Assert.True(string.Equals(Same(FolderOf(name)), Same(LeadsTo(link)!), Comparison));
        Assert.Contains($"name: {name}", File.ReadAllText(Path.Combine(link, "SKILL.md")));
    }

    [Fact]
    public void Connect_makes_a_real_directory_junction_on_windows()
    {
        if (!OperatingSystem.IsWindows()) return;
        Home.Bind();
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/d /c dir /AL \"{SkillsFolder}\"") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true })!;
        var listing = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.Contains("<JUNCTION>", listing);
        Assert.Contains("tacit-memory", listing);
    }

    [Fact]
    public void Reconnecting_preserves_existing_links_and_restores_missing_ones()
    {
        Home.Bind();
        var created = new DirectoryInfo(Link).CreationTimeUtc;
        Assert.Equal(SkillsFolder, (string?)JsonNode.Parse(File.ReadAllText(BindingsJson))!["bindings"]![0]!["skillsFolder"]);

        Thread.Sleep(50);
        Home.Bind();
        Assert.Equal(created, new DirectoryInfo(Link).CreationTimeUtc);
        Assert.Single(JsonNode.Parse(File.ReadAllText(BindingsJson))!["bindings"]!.AsArray());

        Unlink(LinkOf("tacit-remember"));
        Thread.Sleep(50);
        Home.Bind();
        Assert.Equal(created, new DirectoryInfo(Link).CreationTimeUtc);
        Assert.All(Names, name => Assert.Equal(Same(FolderOf(name)), Same(LeadsTo(LinkOf(name))!)));
    }

    [Theory]
    [MemberData(nameof(BlockerCases))]
    public void Existing_entry_with_a_skill_name_refuses_connect_without_side_effects(string kind, string name)
    {
        var taken = LinkOf(name);
        var target = PlantBlocker(kind, taken);

        var error = Assert.Throws<TacitException>(() => Home.Bind());

        Assert.Equal(TacitError.SkillLinkRefused, error.Error);
        Assert.Contains(taken, error.Message);
        Assert.All(Names.Where(otherName => otherName != name), otherName => Assert.False(IsLinkEntry(LinkOf(otherName))));
        Assert.False(File.Exists(AgentsMd));
        Assert.False(File.Exists(BindingsJson));
        Assert.False(Directory.Exists(Path.Combine(Home.TacitHome, "skills")));
        AssertBlockerIntact(kind, taken, target);
    }

    [Fact]
    public void Refusals_and_read_only_bindings_file_leave_no_links_behind()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SkillsFolder)!);
        File.WriteAllText(SkillsFolder, "in the way");
        Assert.Equal(TacitError.FolderIsAFile, Assert.Throws<TacitException>(() => Home.Tacit().Connect(new ConnectRequest("omp", AgentsMd, SkillsFolder))).Error);
        Assert.Equal("in the way", File.ReadAllText(SkillsFolder));
        Assert.False(File.Exists(AgentsMd));
        File.Delete(SkillsFolder);

        Directory.CreateDirectory(Path.GetDirectoryName(AgentsMd)!);
        File.WriteAllText(AgentsMd, "<!-- tacit:end -->\n<!-- tacit:begin -->\n");
        Assert.Equal(TacitError.MarkersBroken, Assert.Throws<TacitException>(() => Home.Bind()).Error);
        Assert.All(Names, name => Assert.False(Directory.Exists(LinkOf(name))));
        Assert.False(File.Exists(SkillFile));
        File.Delete(AgentsMd);

        File.WriteAllText(BindingsJson, "{\n  \"bindings\": []\n}\n");
        File.SetAttributes(BindingsJson, FileAttributes.ReadOnly);
        try
        {
            Assert.Throws<UnauthorizedAccessException>(() => Home.Bind());
            Assert.All(Names, name => Assert.False(IsLinkEntry(LinkOf(name))));
        }
        finally
        {
            File.SetAttributes(BindingsJson, FileAttributes.Normal);
        }
    }

    [Fact]
    public void Disconnect_removes_links_keeps_skills_and_reports_already_missing_links()
    {
        Home.Bind();
        var skill = File.ReadAllBytes(SkillFile);
        File.WriteAllText(Path.Combine(SkillFolder, "other.txt"), "stays");

        Home.Unbind();
        Assert.All(Names, name => { Assert.False(IsLinkEntry(LinkOf(name))); Assert.False(Directory.Exists(LinkOf(name))); Assert.True(File.Exists(Path.Combine(FolderOf(name), "SKILL.md"))); });
        Assert.Equal(skill, File.ReadAllBytes(SkillFile));
        Assert.Equal("stays", File.ReadAllText(Path.Combine(SkillFolder, "other.txt")));
        Assert.Empty(JsonNode.Parse(File.ReadAllText(BindingsJson))!["bindings"]!.AsArray());

        Home.Bind();
        var missing = LinkOf("tacit-remember");
        Unlink(missing);
        Assert.Contains(missing, Home.Unbind().Report);
        Assert.All(Names, name => Assert.False(Directory.Exists(LinkOf(name))));
    }

    [Theory]
    [MemberData(nameof(DisconnectForeignCases))]
    public void Disconnect_leaves_foreign_directory_or_link_alone(string kind, string name)
    {
        Home.Bind();
        var taken = LinkOf(name);
        Unlink(taken);
        var target = PlantBlocker(kind, taken);

        Home.Unbind();

        AssertBlockerIntact(kind, taken, target);
        Assert.All(Names.Where(otherName => otherName != name), otherName => Assert.False(Directory.Exists(LinkOf(otherName))));
    }

    [Theory]
    [InlineData("omp")]
    [InlineData("beta")]
    public void Shared_skills_folder_reuses_links_and_keeps_them_until_the_last_client_leaves(string first)
    {
        Home.Bind();
        Directory.CreateDirectory(Path.GetDirectoryName(BetaAgentsMd)!);
        var joined = Home.Tacit().Connect(new ConnectRequest("beta", BetaAgentsMd, SkillsFolder));
        Assert.Contains("已由 omp 使用", joined.Report);
        Assert.Equal(2, JsonNode.Parse(File.ReadAllText(BindingsJson))!["bindings"]!.AsArray().Count);

        var last = first == "omp" ? "beta" : "omp";
        Assert.Contains($"仍被 {last} 使用，保留", Home.Unbind(first).Report);
        Assert.All(Names, name => Assert.Equal(Same(FolderOf(name)), Same(LeadsTo(LinkOf(name))!)));

        Home.Unbind(last);
        Assert.All(Names, name => Assert.False(Directory.Exists(LinkOf(name))));
        Assert.All(Names, name => Assert.True(File.Exists(Path.Combine(FolderOf(name), "SKILL.md"))));
    }
}
