using System.Net;
using TacitMemory.Core;
using TacitMemory.Host.Api;

namespace TacitMemory.Host.Tests;

public sealed class BindingsApiTests : HostTestBase
{
    private static readonly ConnectRequest Omp = new("Omp", "~/.omp/agent/AGENTS.md", "~/.omp/agent/skills");

    private string AgentsMd => Path.Combine(Home.UserHome, ".omp", "agent", "AGENTS.md");
    private string SkillsFolder => Path.Combine(Home.UserHome, ".omp", "agent", "skills");

    [Fact]
    public async Task Bind_lists_expanded_paths_reports_problem_and_unbinds_with_404_on_repeat()
    {
        Directory.CreateDirectory(SkillsFolder);

        using var created = await PostJsonAsync("/api/bindings", Omp);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var done = await ReadJsonAsync<BindingDone>(created);
        Assert.Equal("omp", done.Client);
        Assert.NotNull(done.Mcp);
        Assert.EndsWith("/mcp", done.Mcp.Url.AbsoluteUri);
        Assert.Equal("tacit", done.Mcp.Name);
        Assert.True(File.Exists(AgentsMd));

        var list = await GetJsonAsync<BindingList>("/api/bindings");
        var binding = Assert.Single(list.Items);
        Assert.Equal(("omp", AgentsMd, SkillsFolder, (BindingProblem?)null), (binding.Client, binding.ContextFile, binding.SkillsFolder, binding.Problem));
        Assert.Equal(done.Mcp, list.Mcp);

        File.Delete(AgentsMd);
        Assert.Equal(BindingProblem.ContextFileMissing, Assert.Single((await GetJsonAsync<BindingList>("/api/bindings")).Items).Problem);

        using var unbound = await Local.DeleteAsync(Url("/api/bindings/OMP"));
        Assert.Equal(HttpStatusCode.OK, unbound.StatusCode);
        var removed = await ReadJsonAsync<BindingDone>(unbound);
        Assert.Equal("omp", removed.Client);
        Assert.Null(removed.Mcp);
        Assert.Empty((await GetJsonAsync<BindingList>("/api/bindings")).Items);

        using var missing = await Local.DeleteAsync(Url("/api/bindings/omp"));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(TacitError.BindingNotFound, (await ReadJsonAsync<ApiError>(missing)).Error);
    }

    [Fact]
    public async Task Conflict_propagates_core_reason_and_invalid_client_name_is_400()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SkillsFolder)!);
        File.WriteAllText(SkillsFolder, "in the way");
        var expected = Assert.Throws<TacitException>(() => Home.Tacit().Connect(Omp));

        using var conflict = await PostJsonAsync("/api/bindings", Omp);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        var error = await ReadJsonAsync<ApiError>(conflict);
        Assert.Equal((expected.Error, expected.Message), (error.Error, error.Message));
        Assert.Empty((await GetJsonAsync<BindingList>("/api/bindings")).Items);

        using var invalid = await PostJsonAsync("/api/bindings", Omp with { Client = "open ai" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(TacitError.ClientNameInvalid, (await ReadJsonAsync<ApiError>(invalid)).Error);
    }
}
