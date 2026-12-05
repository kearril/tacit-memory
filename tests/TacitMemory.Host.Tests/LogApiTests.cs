using System.Net;
using System.Text;
using TacitMemory.Core;
using TacitMemory.Host.Api;

namespace TacitMemory.Host.Tests;

public sealed class LogApiTests : HostTestBase
{
    private void Write(string day, string text)
    {
        var logs = Path.Combine(Home.TacitHome, "logs");
        Directory.CreateDirectory(logs);
        File.WriteAllText(Path.Combine(logs, $"tacit-{day}.log"), text.ReplaceLineEndings("\n"), new UTF8Encoding(false));
    }

    [Fact]
    public async Task Log_days_and_day_entries_serialize_expected_json_shape()
    {
        Write("20261030", "");
        Write("20261101", "2026-11-01 09:15:02.031 +08:00 INF 常驻服务启动\n2026-11-01 09:16:00.000 +08:00 WRN 监听失败\n");

        var days = await GetNodeAsync("/api/logs");
        Assert.Equal("2026-11-02", days["today"]!.GetValue<string>());
        Assert.Equal(["2026-11-01", "2026-10-30"], days["dates"]!.AsArray().Select(d => d!.GetValue<string>()));

        var day = await GetNodeAsync("/api/logs/2026-11-01");
        Assert.Equal("2026-11-01", day["date"]!.GetValue<string>());
        Assert.Equal("2026-11-02", day["today"]!.GetValue<string>());
        Assert.Equal(2, day["next"]!.GetValue<int>());
        var second = day["entries"]![1]!;
        Assert.Equal("2026-11-01T09:16:00+08:00", second["time"]!.GetValue<string>());
        Assert.Equal("warning", second["level"]!.GetValue<string>());
        Assert.Equal("监听失败", second["message"]!.GetValue<string>());
    }

    [Fact]
    public async Task After_query_returns_only_new_entries_and_empty_today_is_200()
    {
        var emptyToday = await GetJsonAsync<ServiceLogDay>("/api/logs/2026-11-02");
        Assert.Empty(emptyToday.Entries);
        Assert.Equal(0, emptyToday.Next);

        Write("20261102", "2026-11-02 10:00:00.000 +00:00 INF 一\n2026-11-02 10:00:01.000 +00:00 INF 二\n");

        var tail = await GetJsonAsync<ServiceLogDay>("/api/logs/2026-11-02?after=1");
        Assert.Equal(["二"], tail.Entries.Select(e => e.Message));
        Assert.Equal(2, tail.Next);

        var past = await GetJsonAsync<ServiceLogDay>("/api/logs/2026-11-02?after=5");
        Assert.Empty(past.Entries);
        Assert.Equal(2, past.Next);
    }

    [Theory]
    [InlineData("/api/logs/2026-11-02?after=-1", HttpStatusCode.BadRequest, TacitError.RequestInvalid)]
    [InlineData("/api/logs/2026-11-02?after=x", HttpStatusCode.BadRequest, TacitError.RequestInvalid)]
    [InlineData("/api/logs/20261101", HttpStatusCode.BadRequest, TacitError.RequestInvalid)]
    [InlineData("/api/logs/2026-10-01", HttpStatusCode.NotFound, TacitError.LogDateNotFound)]
    public async Task Invalid_queries_are_400_and_missing_past_day_is_404(string path, HttpStatusCode status, TacitError error)
    {
        using var response = await Local.GetAsync(Url(path));

        Assert.Equal(status, response.StatusCode);
        Assert.Equal(error, (await ReadJsonAsync<ApiError>(response)).Error);
    }
}
