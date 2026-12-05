using System.Text;

namespace TacitMemory.Core.Tests;

public sealed class ServiceLogTests : CoreTestBase
{
    private static readonly DateOnly Today = TestHome.Today;
    private static readonly DateOnly Yesterday = Today.AddDays(-1);

    public ServiceLogTests() => InitReady();

    private string Logs => Path.Combine(Home.TacitHome, "logs");
    private string FileOf(DateOnly day) => Path.Combine(Logs, $"tacit-{day:yyyyMMdd}.log");

    private void Write(DateOnly day, string text)
    {
        Directory.CreateDirectory(Logs);
        File.WriteAllText(FileOf(day), text, new UTF8Encoding(false));
    }

    [Fact]
    public void LogDays_lists_newest_first_ignoring_non_matching_files_and_empty_when_missing()
    {
        var empty = Service.Reports.LogDays();
        Assert.Equal(Today, empty.Today);
        Assert.Empty(empty.Dates);

        Write(Yesterday, "");
        Write(Today, "");
        Write(Today.AddDays(-5), "");
        File.WriteAllText(Path.Combine(Logs, "tacit-2026110.log"), "");
        File.WriteAllText(Path.Combine(Logs, "notes.txt"), "");

        var days = Service.Reports.LogDays();
        Assert.Equal(Today, days.Today);
        Assert.Equal([Today, Yesterday, Today.AddDays(-5)], days.Dates);
    }

    [Fact]
    public void ServiceLog_parses_events_continuations_leading_lines_and_level_mapping()
    {
        Write(Yesterday, """
            - models.decision.apiKey：未设置
            2026-11-01 09:15:02.031 +08:00 INF 常驻服务启动：版本 1.0.0
            2026-11-01 09:15:03.500 +08:00 WRN 请求失败
            System.Threading.Tasks.TaskCanceledException: The operation was canceled.
               at Somewhere.Run()
            2026-11-01 09:16:00.000 +08:00 ERR 备份失败
            - detail
            2026-11-01 09:17:00.000 +08:00 DBG 调试
            2026-11-01 09:18:00.000 +08:00 VRB 详尽
            2026-11-01 09:19:00.000 +08:00 FTL 致命

            """.ReplaceLineEndings("\r\n"));

        var day = Service.Reports.ServiceLog(Yesterday.ToString("yyyy-MM-dd"));
        Assert.Equal(Yesterday, day.Date);
        Assert.Equal(Today, day.Today);
        Assert.Equal(7, day.Next);
        Assert.Null(day.Entries[0].Time);
        Assert.Equal(ServiceLogLevel.Information, day.Entries[0].Level);
        Assert.Equal("- models.decision.apiKey：未设置", day.Entries[0].Message);
        Assert.Equal(new ServiceLogEntry(new DateTimeOffset(2026, 11, 1, 9, 15, 2, 31, TimeSpan.FromHours(8)), ServiceLogLevel.Information, "常驻服务启动：版本 1.0.0"), day.Entries[1]);
        Assert.Equal("请求失败\nSystem.Threading.Tasks.TaskCanceledException: The operation was canceled.\n   at Somewhere.Run()", day.Entries[2].Message);
        Assert.Equal(ServiceLogLevel.Warning, day.Entries[2].Level);
        Assert.Equal("备份失败\n- detail", day.Entries[3].Message);
        Assert.Equal(ServiceLogLevel.Error, day.Entries[3].Level);
        Assert.Equal([ServiceLogLevel.Information, ServiceLogLevel.Information, ServiceLogLevel.Error], day.Entries.Skip(4).Select(e => e.Level));
    }

    [Fact]
    public void ServiceLog_handles_incomplete_tail_concurrent_writer_and_after_cursor()
    {
        Write(Today, "2026-11-02 10:00:00.000 +00:00 INF 第一条\n2026-11-02 10:00:01.000 +00:00 INF 第二");
        var partial = Service.Reports.ServiceLog(Today.ToString("yyyy-MM-dd"));
        Assert.Equal(["第一条"], partial.Entries.Select(entry => entry.Message));
        Assert.Equal(1, partial.Next);

        using (var writer = new FileStream(FileOf(Today), FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
        {
            writer.Write(Encoding.UTF8.GetBytes("条\n2026-11-02 10:00:02.000 +00:00 INF 第三条\n"));
            writer.Flush();

            var full = Service.Reports.ServiceLog(Today.ToString("yyyy-MM-dd"));
            Assert.Equal(["第一条", "第二条", "第三条"], full.Entries.Select(entry => entry.Message));
            var tail = Service.Reports.ServiceLog(Today.ToString("yyyy-MM-dd"), "1");
            Assert.Equal(["第二条", "第三条"], tail.Entries.Select(entry => entry.Message));
            Assert.Equal(3, tail.Next);
            Assert.Empty(Service.Reports.ServiceLog(Today.ToString("yyyy-MM-dd"), "3").Entries);
            var past = Service.Reports.ServiceLog(Today.ToString("yyyy-MM-dd"), "9");
            Assert.Empty(past.Entries);
            Assert.Equal(3, past.Next);
        }
    }

    [Fact]
    public void Missing_today_is_empty_and_missing_past_day_is_not_found()
    {
        var today = Service.Reports.ServiceLog(Today.ToString("yyyy-MM-dd"));
        Assert.Empty(today.Entries);
        Assert.Equal(0, today.Next);

        var refusal = Assert.Throws<TacitException>(() => Service.Reports.ServiceLog(Yesterday.ToString("yyyy-MM-dd")));
        Assert.Equal(TacitError.LogDateNotFound, refusal.Error);
        Assert.Contains("2026-11-01", refusal.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("20261101", null)]
    [InlineData("2026-13-01", null)]
    [InlineData("yesterday", null)]
    [InlineData("2026-11-02", "-1")]
    [InlineData("2026-11-02", "1.5")]
    [InlineData("2026-11-02", "two")]
    public void Invalid_date_or_after_parameter_is_refused(string date, string? after)
    {
        Write(Today, "");

        var refusal = Assert.Throws<TacitException>(() => Service.Reports.ServiceLog(date, after));

        Assert.Equal(TacitError.RequestInvalid, refusal.Error);
    }
}
