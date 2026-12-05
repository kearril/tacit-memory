using System.Net;
using TacitMemory.Core;
using TacitMemory.Host.Api;

namespace TacitMemory.Host.Tests;

public sealed class ConsolidationApiTests : HostTestBase
{
    private void EstablishWorkstream() =>
        File.WriteAllText(Path.Combine(Home.DefaultMemory, "workstreams.md"), "## Workstream\n### alpha\nBackground: 有背景的主线。\n");

    [Fact]
    public async Task Reports_due_state_based_on_workstreams()
    {
        Assert.Equal("""{"due":true}""", await Local.GetStringAsync(Url("/api/consolidation")));

        EstablishWorkstream();
        Assert.Equal("""{"due":false}""", await Local.GetStringAsync(Url("/api/consolidation")));
    }

    [Fact]
    public async Task Unreadable_git_history_returns_git_failed_error()
    {
        EstablishWorkstream();
        Directory.Move(Path.Combine(Home.DefaultMemory, ".git"), Path.Combine(Home.DefaultMemory, ".git-moved"));

        using var response = await Local.GetAsync(Url("/api/consolidation"));

        Assert.False(response.IsSuccessStatusCode);
        Assert.Equal(TacitError.GitFailed, (await ReadJsonAsync<ApiError>(response)).Error);
    }
}
