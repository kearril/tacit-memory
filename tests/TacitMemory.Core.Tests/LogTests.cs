using System.Globalization;
using Microsoft.Extensions.Logging;

namespace TacitMemory.Core.Tests;

public sealed class LogTests : CoreTestBase
{
    private const string BodyMarker = "正文原话 body-marker-4471";
    private const string TitleMarker = "title-marker-2281";
    private const string QueryMarker = "query-marker-8812";
    private const string ActivityMarker = "activity-marker-5530";
    private const string PersonaMarker = "persona-marker-6604";

    private readonly CapturingLoggerFactory _logs = new();

    public LogTests()
    {
        InitReady(withModels: true);
        OpenService(_logs);
    }

    private IEnumerable<LogEntry> EventsOf(string tool) => _logs.Entries.Where(entry => entry.Message.Contains(tool, StringComparison.Ordinal));

    [Fact]
    public async Task Startup_tool_calls_api_calls_notices_and_backups_log_metadata_without_memory_text()
    {
        var startup = Assert.Single(_logs.Entries, entry => entry.Message.Contains(ProductVersion.Current, StringComparison.Ordinal)).Message;
        Assert.Contains(Service.Config.Port.ToString(CultureInfo.InvariantCulture), startup, StringComparison.Ordinal);
        Assert.Contains(Service.Config.MemoryPath, startup, StringComparison.Ordinal);

        var written = await CreatePageAsync("my-app/deploy", TitleMarker, BodyMarker);
        Assert.False(written.IsError);
        await Service.SettledAsync();
        var writeLine = Assert.Single(EventsOf("write_page")).Message;
        Assert.Contains("my-app/deploy", writeLine, StringComparison.Ordinal);
        Assert.Contains("已写入", writeLine, StringComparison.Ordinal);
        Assert.Contains(Notices, notice => notice.Contains("明文密钥", StringComparison.Ordinal));
        Assert.Contains(_logs.Entries, entry => entry.Level == LogLevel.Information && entry.Message.Contains("明文密钥", StringComparison.Ordinal));
        Assert.Contains(_logs.Entries, entry => entry.Level == LogLevel.Information && entry.Message.Contains("自动备份已写入", StringComparison.Ordinal));

        await RecallAsync(page: "my-app/deploy");
        await RecallAsync(query: QueryMarker + "\n  第二行", workstream: "my-app", from: "2026-01-01");
        await RecallAsync(query: QueryMarker, page: "my-app/deploy");

        var reads = EventsOf("recall").Select(entry => entry.Message).ToList();
        Assert.Equal(3, reads.Count);
        Assert.Contains("my-app/deploy", reads[0], StringComparison.Ordinal);
        Assert.Contains("方式 page", reads[0], StringComparison.Ordinal);
        Assert.Contains("方式 search", reads[1], StringComparison.Ordinal);
        Assert.Contains("筛选 workstream=my-app from=2026-01-01", reads[1], StringComparison.Ordinal);
        Assert.Contains($"查询「{QueryMarker} 第二行」", reads[1], StringComparison.Ordinal);
        Assert.Matches(@"结果 \d+ 条", reads[1]);
        Assert.DoesNotContain("\n", reads[1], StringComparison.Ordinal);
        Assert.Contains("已拒绝", reads[2], StringComparison.Ordinal);
        Assert.DoesNotContain("结果", reads[2], StringComparison.Ordinal);

        await Service.Tools.WriteRecentAsync(new WriteRecentRequest { Text = ActivityMarker, Workstream = "my-app", Replaces = "abc123" });
        await Service.Tools.WritePersonaAsync(new WritePersonaRequest { Op = "delete", Section = "preferences", Text = PersonaMarker, Hash = "def456" });
        Assert.Contains(EventsOf("write_recent"), entry => entry.Message.Contains("abc123", StringComparison.Ordinal));
        Assert.Contains(EventsOf("write_persona"), entry => entry.Message.Contains("def456", StringComparison.Ordinal));

        Assert.DoesNotContain(BodyMarker, _logs.AllText, StringComparison.Ordinal);
        Assert.DoesNotContain(TitleMarker, _logs.AllText, StringComparison.Ordinal);
        Assert.DoesNotContain(ActivityMarker, _logs.AllText, StringComparison.Ordinal);
        Assert.DoesNotContain(PersonaMarker, _logs.AllText, StringComparison.Ordinal);

        Service.RecordApiCall("GET", "/api/backups", 404, TimeSpan.FromMilliseconds(3));
        Service.RecordApiCall("GET", "/api/logs", 500, TimeSpan.FromMilliseconds(3));
        Service.RecordApiCall("POST", "/api/backup", 200, TimeSpan.FromMilliseconds(3));
        Service.RecordApiCall("PUT", "/api/config", 400, TimeSpan.FromMilliseconds(3));
        Assert.Equal(
            ["管理 API GET /api/backups 返回 404，耗时 3 毫秒", "管理 API GET /api/logs 返回 500，耗时 3 毫秒",
             "管理 API POST /api/backup 返回 200，耗时 3 毫秒", "管理 API PUT /api/config 返回 400，耗时 3 毫秒"],
            _logs.Entries.Select(entry => entry.Message).Where(message => message.StartsWith("管理 API", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Model_failures_log_cooldown_and_never_leak_any_model_key()
    {
        const string decisionKey = "sk-log-test-secret-7f3a9c";
        const string embeddingKey = "sk-log-embedding-secret-2d8e";
        const string rerankerKey = "sk-log-reranker-secret-9b1c";
        File.WriteAllText(
            Path.Combine(Home.TacitHome, "config.yaml"),
            ("language: zh\n" + Models.ModelsYaml(decisionKey: decisionKey, embeddingKey: embeddingKey, rerankerKey: rerankerKey)).ReplaceLineEndings("\n"));
        OpenService(_logs);

        Models.EmbeddingDown = true;
        Models.RerankDown = true;
        await CreatePageAsync("tacit-memory/db-upgrade", "数据库升级后扩展丢失", BodyMarker);
        Models.EmbeddingDown = false;
        Home.Clock.Advance(TimeSpan.FromMinutes(1));
        Models.DecisionDown = true;
        await CreatePageAsync("tacit-memory/pg-search", "升级后搜不到中文", BodyMarker);
        await RecallAsync(query: "升级");

        Assert.Contains(_logs.Entries, entry => entry.Message.Contains("embedding", StringComparison.Ordinal));
        Assert.Contains(_logs.Entries, entry => entry.Message.Contains("reranker", StringComparison.Ordinal));
        Assert.Contains(_logs.Entries, entry => entry.Level == LogLevel.Warning
            && entry.Message.Contains("decision", StringComparison.Ordinal)
            && entry.Message.Contains("30", StringComparison.Ordinal));
        Assert.DoesNotContain(decisionKey, _logs.AllText, StringComparison.Ordinal);
        Assert.DoesNotContain(embeddingKey, _logs.AllText, StringComparison.Ordinal);
        Assert.DoesNotContain(rerankerKey, _logs.AllText, StringComparison.Ordinal);
    }
}
