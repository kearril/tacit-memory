namespace TacitMemory.Core.Tests;

public sealed class UpdateCheckTests : CoreTestBase
{
    private const string TagPage = "https://github.com/kearril/tacit-memory/releases/tag/";

    private readonly ReleaseDouble _github = new();

    public UpdateCheckTests()
    {
        Home.ReleaseAddress = _github.Address;
        InitReady();
    }

    protected override void DisposeResources() => _github.Dispose();

    [Fact]
    public async Task The_latest_release_is_read_from_where_the_latest_release_page_redirects()
    {
        _github.Latest("v1.4.0");

        var release = await Service.Reports.LatestReleaseAsync();

        Assert.Equal(new LatestRelease("1.4.0", TagPage + "v1.4.0", Home.Clock.GetUtcNow()), release);
    }

    [Fact]
    public async Task A_release_is_kept_for_five_hours_and_then_asked_for_again()
    {
        _github.Latest("v1.4.0");
        var first = await Service.Reports.LatestReleaseAsync();
        _github.Latest("v1.5.0");

        Home.Clock.Advance(TimeSpan.FromHours(5) - TimeSpan.FromSeconds(1));
        Assert.Equal(first, await Service.Reports.LatestReleaseAsync());
        Assert.Equal(1, _github.Requests);

        Home.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal("1.5.0", (await Service.Reports.LatestReleaseAsync()).LatestVersion);
        Assert.Equal(2, _github.Requests);
    }

    [Fact]
    public async Task An_automatic_check_that_fails_answers_the_last_release_found()
    {
        _github.Latest("v1.4.0");
        var first = await Service.Reports.LatestReleaseAsync();
        Home.Clock.Advance(TimeSpan.FromHours(6));
        _github.Status = 403;

        Assert.Equal(first, await Service.Reports.LatestReleaseAsync());
        Assert.Equal(2, _github.Requests);
    }

    [Fact]
    public async Task An_automatic_check_with_nothing_found_yet_fails()
    {
        _github.Status = 403;

        var failure = await Assert.ThrowsAsync<TacitException>(() => Service.Reports.LatestReleaseAsync());

        Assert.Equal(TacitError.UpdateCheckRefused, failure.Error);
    }

    [Fact]
    public async Task A_refresh_asks_GitHub_within_the_five_hours_and_shares_what_it_found()
    {
        _github.Latest("v1.4.0");
        await Service.Reports.LatestReleaseAsync();
        _github.Latest("v1.5.0");

        Assert.Equal("1.5.0", (await Service.Reports.LatestReleaseAsync(refresh: true)).LatestVersion);
        Assert.Equal("1.5.0", (await Service.Reports.LatestReleaseAsync()).LatestVersion);
        Assert.Equal(2, _github.Requests);
    }

    [Theory]
    [InlineData(403, null, TacitError.UpdateCheckRefused)]
    [InlineData(429, null, TacitError.UpdateCheckRefused)]
    [InlineData(200, null, TacitError.UpdateCheckRefused)]
    [InlineData(301, TagPage + "v1.5.0", TacitError.UpdateCheckRefused)]
    [InlineData(302, "https://github.com/kearril/tacit-memory/releases", TacitError.UpdateCheckUnrecognized)]
    [InlineData(302, "https://github.com/someone/other-app/releases/tag/v1.5.0", TacitError.UpdateCheckUnrecognized)]
    [InlineData(302, TagPage + "latest-build", TacitError.UpdateCheckUnrecognized)]
    [InlineData(302, null, TacitError.UpdateCheckUnrecognized)]
    public async Task A_failed_refresh_names_its_reason_and_leaves_the_kept_release(int status, string? location, TacitError reason)
    {
        _github.Latest("v1.4.0");
        var first = await Service.Reports.LatestReleaseAsync();
        _github.Status = status;
        _github.Location = location;

        var failure = await Assert.ThrowsAsync<TacitException>(() => Service.Reports.LatestReleaseAsync(refresh: true));

        Assert.Equal(reason, failure.Error);
        Assert.Equal(first, await Service.Reports.LatestReleaseAsync());
        Assert.Equal(2, _github.Requests);
    }

    [Fact]
    public async Task A_refresh_that_cannot_connect_is_unreachable()
    {
        Home.ReleaseAddress = new Uri("http://127.0.0.1:9/releases/latest");

        var failure = await Assert.ThrowsAsync<TacitException>(() => OpenService().Reports.LatestReleaseAsync(refresh: true));

        Assert.Equal(TacitError.UpdateCheckUnreachable, failure.Error);
        // The socket's own words follow, and they differ between systems.
        Assert.Matches("^无法连接 GitHub 检查更新：.+", failure.Message);
        Assert.DoesNotContain("inner exception", failure.Message);
    }

    [Fact]
    public async Task A_refresh_unanswered_for_ten_seconds_is_unreachable()
    {
        _github.Hang = true;

        var pending = Service.Reports.LatestReleaseAsync(refresh: true);
        // The request's deadline is set before it is sent, so once it has arrived ten seconds end it.
        Assert.True(SpinWait.SpinUntil(() => _github.Requests == 1, TimeSpan.FromSeconds(10)));
        Home.Clock.Elapse(TimeSpan.FromSeconds(10));

        var failure = await Assert.ThrowsAsync<TacitException>(() => pending);
        Assert.Equal(TacitError.UpdateCheckUnreachable, failure.Error);
        Assert.Equal("无法连接 GitHub 检查更新：10 秒内没有响应。", failure.Message);
    }
}
