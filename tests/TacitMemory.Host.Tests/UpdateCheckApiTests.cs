using System.Net;
using TacitMemory.Core;
using TacitMemory.Core.Tests;
using TacitMemory.Host.Api;

namespace TacitMemory.Host.Tests;

public sealed class UpdateCheckApiTests : HostTestBase
{
    private readonly ReleaseDouble _github = new();

    protected override void ConfigureHome() => Home.ReleaseAddress = Track(_github).Address;

    [Fact]
    public async Task Answers_the_latest_release_and_a_refresh_asks_again()
    {
        _github.Latest("v1.4.0");
        Assert.Equal(
            """{"latestVersion":"1.4.0","releaseUrl":"https://github.com/kearril/tacit-memory/releases/tag/v1.4.0","checkedAt":"2026-11-02T10:00:00+00:00"}""",
            await Local.GetStringAsync(Url("/api/update-check")));

        _github.Latest("v1.5.0");
        Assert.Contains("\"latestVersion\":\"1.4.0\"", await Local.GetStringAsync(Url("/api/update-check")));
        Assert.Contains("\"latestVersion\":\"1.5.0\"", await Local.GetStringAsync(Url("/api/update-check?refresh=true")));
        Assert.Equal(2, _github.Requests);
    }

    [Fact]
    public async Task A_failed_check_answers_502_with_its_reason()
    {
        _github.Status = 429;

        using var response = await Local.GetAsync(Url("/api/update-check?refresh=true"));

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal(TacitError.UpdateCheckRefused, (await ReadJsonAsync<ApiError>(response)).Error);
    }
}
