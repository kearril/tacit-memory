using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace TacitMemory.Core.Tests;

public sealed class RecallTests : CoreTestBase
{
    public RecallTests() => InitReady();

    private void Hand(string workstream, string slug, string title, string body, string dates = "{ first: 2026-10-01, last: 2026-10-05 }", string aliases = "[别名一, 别名二]") =>
        WriteMemoryFile($"pages/{workstream}/{slug}.md", $"---\ntitle: {title}\naliases: {aliases}\ndates: {dates}\n---\n\n{body.ReplaceLineEndings("\n")}\n");

    private void DbUpgrade(string workstream = "my-app") => Hand(workstream, "db-upgrade", "数据库升级后扩展丢失", """
        ## 现象
        升级 PostgreSQL 后中文搜索没有结果。

        ## 根因
        PGroonga 扩展没有随升级重装。

        ## 解法
        重新执行 CREATE EXTENSION pgroonga。
        """, aliases: "[全文检索插件失效, 升级后搜索不到中文]");

    [Fact]
    public async Task Search_groups_sections_handles_alias_hits_untyped_pages_no_hits_and_result_labels()
    {
        DbUpgrade();
        Hand("my-app", "untyped", "数据库升级无类型", "## 现象\n升级 PostgreSQL 后中文搜索没有结果。");
        await CreatePageAsync("my-app/deploy", "部署脚本超时", body: "部署脚本在拉取镜像时超时。", aliases: ["发布卡住", "上线超时"]);
        await Service.Tools.WriteRecentAsync(new WriteRecentRequest { Text = "数据库升级后中文搜索又没有结果" });

        // Chinese sentence query finds matching section with dates & last changed.
        var sentence = await RecallAsync(query: "上次数据库升级以后中文搜索没有结果");
        Assert.False(sentence.IsError, sentence.Text);
        Assert.Contains("[1] page my-app/db-upgrade: 数据库升级后扩展丢失", sentence.Text);
        Assert.Matches(@"### 现象 \[[0-9a-f]{6}\] \(last changed 2026-11-02\)\n升级 PostgreSQL 后中文搜索没有结果。", sentence.Text);
        Assert.Contains("Dates: 2026-10-01 to 2026-10-05", sentence.Text);
        Assert.Contains("my-app/untyped", sentence.Text);

        // Multiple matching sections merge into one result listing Other sections and last-changed dates.
        var multi = await RecallAsync(query: "PGroonga 扩展 pgroonga");
        Assert.Contains("1 result(s).", multi.Text);
        Assert.Matches(@"### 根因 \[[0-9a-f]{6}\] \(last changed 2026-11-02\)\n", multi.Text);
        Assert.Matches(@"### 解法 \[[0-9a-f]{6}\] \(last changed 2026-11-02\)\n", multi.Text);
        Assert.DoesNotContain("### 现象", multi.Text);
        Assert.Contains("Other sections: 现象", multi.Text);

        // Alias match displays first two sections and lists the rest.
        var alias = await RecallAsync(query: "插件失效");
        Assert.Contains("### 现象 [", alias.Text);
        Assert.Contains("### 根因 [", alias.Text);
        Assert.Contains("Other sections: 解法", alias.Text);

        // Newly created page is immediately searchable; unmatched query returns plain message.
        Assert.Contains("my-app/deploy", (await RecallAsync(query: "拉取镜像超时")).Text);
        var miss = await RecallAsync(query: "天气预报");
        Assert.False(miss.IsError);
        Assert.StartsWith("No relevant memory.", miss.Text);

        // Every mixed result is labeled page or activity, and .cache/index.db stays ignored by git.
        var mixed = await RecallAsync(query: "数据库升级 中文搜索");
        var headers = mixed.Text.Split('\n').Where(l => Regex.IsMatch(l, @"^\[\d+\] ")).ToList();
        Assert.True(headers.Count >= 2);
        Assert.All(headers, h => Assert.Matches(@"^\[\d+\] (page|activity) ", h));
        Assert.Contains(headers, h => h.Contains(" page "));
        Assert.Contains(headers, h => h.Contains(" activity "));
        Assert.True(File.Exists(Path.Combine(Memory, ".cache", "index.db")));
        Assert.DoesNotContain(".cache", Git("status", "--porcelain", "--ignored=no"));
    }

    [Fact]
    public async Task Section_last_changed_tracks_edits_individually_and_usage_never_reorders_search()
    {
        Hand("my-app", "dated", "日期测试", "## 现状\n旧的说法\n\n## 历史\n早先的记录");
        var before = await RecallAsync(page: "my-app/dated");
        Home.Clock.Advance(TimeSpan.FromDays(3));
        var hash = Regex.Match(before.Text, @"## 现状 \[([0-9a-f]{6})\]").Groups[1].Value;
        var edited = await Service.Tools.WritePageAsync(new WritePageRequest { Op = "upsert_section", Page = "my-app/dated", Section = "现状", Body = "新的说法", Hash = hash });
        var read = await RecallAsync(page: "my-app/dated");

        Assert.False(edited.IsError, edited.Text);
        Assert.Matches(@"## 现状 \[[0-9a-f]{6}\] \(last changed 2026-11-05\)\n新的说法", read.Text);
        Assert.Matches(@"## 历史 \[[0-9a-f]{6}\] \(last changed 2026-11-02\)\n早先的记录", read.Text);

        // Heavy usage on one page never changes search result ordering.
        Hand("my-app", "first", "备份甲", "## 要点\n每日备份到 zip");
        Hand("my-app", "second", "备份乙", "## 要点\n每日备份到 zip");
        await Service.Maintenance.ReindexAsync();
        var searchBefore = await RecallAsync(query: "每日备份");
        var countBefore = (await Service.PageCountsAsync())["my-app/second"];
        for (var i = 0; i < 30; i++)
            await RecallAsync(page: "my-app/second");
        Assert.Equal(countBefore + 30, (await Service.PageCountsAsync())["my-app/second"]);
        Assert.Equal(searchBefore.Text, (await RecallAsync(query: "每日备份")).Text);
    }

    [Theory]
    [InlineData("这次的坑在路径转义。", "坑")]
    [InlineData("路径转义又是一个坑。", "坑")]
    [InlineData("路径转义：坑", "坑")]
    [InlineData("文件名要改。", "改 bug")]
    public async Task Single_cjk_character_matches_anywhere_and_beside_english(string body, string query)
    {
        Hand("my-app", "pit", "又一次", "## 经过\n" + body);
        Assert.Contains("my-app/pit", (await RecallAsync(query: query)).Text);
    }

    [Theory]
    [InlineData("env.ps1", true)]
    [InlineData("UTF-8", true)]
    [InlineData("utf-8 编码", false)]
    public async Task Filenames_and_punctuated_terms_match_as_written(string query, bool mustExcludeSplit)
    {
        Hand("my-app", "encoding", "脚本编码", "## 现象\n运行 env.ps1 时报错，文件不是 UTF-8 编码。");
        Hand("my-app", "other", "无关", "## 内容\nps1 的 env，8 的 utf 分开写的词。");

        var result = await RecallAsync(query: query);
        Assert.Contains("my-app/encoding", result.Text);
        if (mustExcludeSplit)
            Assert.DoesNotContain("my-app/other", result.Text);
    }

    [Fact]
    public async Task Workstream_date_range_and_top_k_filters_narrow_results()
    {
        InitReady("retrieval: { topK: 2 }\n");
        DbUpgrade("work-a");
        DbUpgrade("work-b");
        var ws = await RecallAsync(query: "数据库升级", workstream: "Work-B");
        Assert.Contains("work-b/db-upgrade", ws.Text);
        Assert.DoesNotContain("work-a/db-upgrade", ws.Text);

        Hand("p", "early", "部署问题早", "## 经过\n部署失败", dates: "{ first: 2026-09-01, last: 2026-09-10 }");
        Hand("p", "spanning", "部署问题跨", "## 经过\n部署失败", dates: "{ first: 2026-09-05, last: 2026-10-20 }");
        Hand("p", "late", "部署问题晚", "## 经过\n部署失败", dates: "{ first: 2026-10-25, last: 2026-10-30 }");
        WriteMemoryFile("pages/p/undated.md", "---\ntitle: 部署问题无日期\naliases: [a, b]\n---\n\n## 经过\n部署失败\n");
        await Service.Maintenance.ReindexAsync();

        var ranged = await RecallAsync(query: "部署失败", from: "2026-10-01", to: "2026-10-24");
        Assert.Contains("p/spanning", ranged.Text);
        Assert.DoesNotContain("p/early", ranged.Text);
        Assert.DoesNotContain("p/late", ranged.Text);
        Assert.DoesNotContain("p/undated", ranged.Text);

        var capped = await RecallAsync(query: "部署失败");
        Assert.Contains("2 result(s).", capped.Text);
        Assert.DoesNotContain("[3]", capped.Text);

        var undated = await RecallAsync(query: "无日期");
        Assert.Contains("p/undated", undated.Text);
    }

    [Theory]
    [InlineData("q", "p", null, null, "Give query or page, not both.")]
    [InlineData(null, null, null, null, "Missing parameter query or page.")]
    [InlineData("q", null, "2026-13-01", null, "from \"2026-13-01\" must be a date written YYYY-MM-DD.")]
    [InlineData("q", null, null, "events", "Unknown kind \"events\"")]
    public async Task Malformed_arguments_are_refused(string? query, string? page, string? from, string? kind, string expected)
    {
        var result = await RecallAsync(query: query, page: page, from: from, kind: kind);
        Assert.True(result.IsError);
        Assert.Contains(expected, result.Text);
    }

    [Fact]
    public async Task Unknown_parameters_are_refused_by_name_before_missing_query_or_page()
    {
        var query = await Service.Tools.RecallAsync(new RecallRequest { Query = "数据库", UnknownParameters = ["limit"] });
        var read = await Service.Tools.RecallAsync(new RecallRequest { Page = "my-app/db-upgrade", UnknownParameters = ["top_k"] });
        var project = await Service.Tools.RecallAsync(new RecallRequest { Query = "数据库", UnknownParameters = ["project"] });
        var both = await Service.Tools.RecallAsync(new RecallRequest { UnknownParameters = ["top_k"] });

        Assert.StartsWith("Refused: Unknown parameter limit.\nNext step: Call recall again with only these parameters: query, page, workstream, from, to, kind, domain; give exactly one of query or page, unless kind is persona or rules.", query.Text);
        Assert.StartsWith("Refused: Unknown parameter top_k.\nNext step: ", read.Text);
        Assert.StartsWith("Refused: Unknown parameter project.\nNext step: Call recall again with only these parameters: query, page, workstream, ", project.Text);
        Assert.StartsWith("Refused:\n- Unknown parameter top_k.\n- Missing parameter query or page.\nNext step: ", both.Text);
    }

    [Fact]
    public async Task Live_and_offline_page_changes_sync_and_corrupt_or_old_schema_index_rebuilds()
    {
        DbUpgrade();
        // Non-UTF8 page is skipped while healthy pages remain searchable.
        File.WriteAllBytes(PagePath("my-app/broken"), [0x2D, 0x2D, 0x2D, 0x0A, 0xFF, 0xFE, 0x0A]);
        Assert.Contains("my-app/db-upgrade", (await RecallAsync(query: "数据库升级")).Text);

        // Live hand edits, creation, and deletion.
        Hand("my-app", "db-upgrade", "数据库升级后扩展丢失", "## 现象\n改成了关于证书过期的内容。");
        Hand("my-app", "cert", "证书", "## 现象\n证书续期失败。");
        await Watchers.Eventually(Service, async () => (await RecallAsync(query: "证书过期")).Text.Contains("my-app/db-upgrade", StringComparison.Ordinal));
        await Watchers.Eventually(Service, async () => (await RecallAsync(query: "续期失败")).Text.Contains("my-app/cert", StringComparison.Ordinal));
        File.Delete(PagePath("my-app/cert"));
        await Watchers.Eventually(Service, async () => (await RecallAsync(query: "续期失败")).Text.StartsWith("No relevant memory.", StringComparison.Ordinal));

        // Offline changes sync on restart.
        CloseService();
        File.Delete(PagePath("my-app/db-upgrade"));
        Hand("my-app", "cert", "证书", "## 现象\n证书续期失败。");
        Assert.StartsWith("No relevant memory.", (await RecallAsync(query: "过期")).Text);
        Assert.Contains("my-app/cert", (await RecallAsync(query: "续期失败")).Text);

        // Unreadable index.db and outdated schema version both rebuild cleanly.
        var database = Path.Combine(Memory, ".cache", "index.db");
        CloseService();
        File.WriteAllText(database, "not a database");
        Assert.Contains("my-app/cert", (await RecallAsync(query: "续期失败")).Text);

        CloseService();
        File.Delete(database);
        using (var old = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString()))
        {
            old.Open();
            var cmd = old.CreateCommand();
            cmd.CommandText = "CREATE TABLE meta (key TEXT PRIMARY KEY, value TEXT NOT NULL); INSERT INTO meta (key, value) VALUES ('schema', '2');";
            cmd.ExecuteNonQuery();
        }
        Assert.Contains("my-app/cert", (await RecallAsync(query: "续期失败")).Text);
    }
}
