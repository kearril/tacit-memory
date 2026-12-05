using System.Net;
using System.Text;
using TacitMemory.Core;
using TacitMemory.Core.Tests;

namespace TacitMemory.Host.Tests;

public sealed class ActivityApiTests : HostTestBase
{
    private string Recent => Path.Combine(Home.DefaultMemory, "recent");

    [Fact]
    public async Task Get_activity_serves_counts_consolidation_days_and_skipped_files_as_json()
    {
        Directory.CreateDirectory(Recent);
        File.WriteAllText(
            Path.Combine(Recent, "2026-10.md"),
            "## 2026-10-30\n- [alpha] 第一条\n- 没有标注\n",
            new UTF8Encoding(false));
        File.WriteAllBytes(Path.Combine(Recent, "2026-09.md"), [0x23, 0x23, 0x20, 0xC3, 0x28]);
        TestHome.Git(
            Home.DefaultMemory,
            "-c", "user.name=test", "-c", "user.email=test@example.com",
            "commit", "--allow-empty", "-m", "consolidate: 一次", "--date=2026-10-20T12:00:00");

        var report = await GetJsonAsync<ActivityReport>("/api/activity");

        Assert.Equal(new DateOnly(2025, 11, 3), report.From);
        Assert.Equal(new DateOnly(2026, 11, 2), report.To);
        var day = Assert.Single(report.Days);
        Assert.Equal(new DateOnly(2026, 10, 30), day.Day);
        Assert.Equal([new WorkstreamCount("alpha", 1)], day.Workstreams);
        Assert.Equal(1, day.Unlabeled);
        Assert.Equal(["recent/2026-09.md"], report.SkippedFiles);
        Assert.Equal([new DateOnly(2026, 10, 20)], report.ConsolidationDays);
        Assert.False(report.HistoryUnreadable);
    }

    [Fact]
    public async Task Empty_activity_log_returns_200_with_empty_window()
    {
        using var response = await Local.GetAsync(Url("/api/activity"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var report = await ReadJsonAsync<ActivityReport>(response);
        Assert.Empty(report.Days);
        Assert.Empty(report.SkippedFiles);
    }
}
