using System.Text;
using System.Text.RegularExpressions;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using TacitMemory.Core;
using TacitMemory.Core.Tests;
using TacitMemory.Host.Mcp;

namespace TacitMemory.Host.Tests;

public sealed class ServiceHostTests : HostTestBase
{
    protected override bool NarrowLoopback => false;
    private protected override ModelDouble CreateModels() => new() { EmbeddingDown = true, RerankDown = true };

    protected override void AfterInit() =>
        Directory.CreateDirectory(Path.Combine(Home.DefaultMemory, "pages", "alpha"));

    private Task<McpClient> ConnectAsync(string? protocolVersion = null) =>
        McpClient.CreateAsync(
            new HttpClientTransport(new HttpClientTransportOptions { Endpoint = Host.Endpoint, TransportMode = HttpTransportMode.StreamableHttp }),
            protocolVersion is null ? null : new McpClientOptions { ProtocolVersion = protocolVersion });

    private static string Text(CallToolResult result) =>
        string.Concat(result.Content.OfType<TextContentBlock>().Select(block => block.Text));

    private static string Parameter(Tool tool, string name) =>
        tool.InputSchema.GetProperty("properties").GetProperty(name).GetProperty("description").GetString()!;

    private static string[] Required(Tool tool) =>
        tool.InputSchema.TryGetProperty("required", out var required)
            ? required.EnumerateArray().Select(name => name.GetString()!).Order().ToArray()
            : [];

    private static string[] Values(Tool tool, string parameter) =>
        tool.InputSchema.GetProperty("properties").GetProperty(parameter).GetProperty("enum").EnumerateArray().Select(v => v.GetString()!).ToArray();

    private static ValueTask<CallToolResult> Call(McpClient client, string tool, Dictionary<string, object?> args) =>
        client.CallToolAsync(tool, args);

    [Fact]
    public async Task Client_receives_server_instructions_with_recent_activity_and_matching_version()
    {
        Directory.CreateDirectory(Path.Combine(Home.DefaultMemory, "recent"));
        File.WriteAllText(Path.Combine(Home.DefaultMemory, "recent", "2026-11.md"), "## 2026-11-02\n- [alpha] MCP 接缝测试活动\n");
        await using var client = await ConnectAsync();

        Assert.Equal("tacit", client.ServerInfo?.Name);
        Assert.Equal((await GetNodeAsync("/api/session"))["version"]!.GetValue<string>(), client.ServerInfo?.Version);

        var instructions = Assert.IsType<string>(client.ServerInstructions);
        Assert.StartsWith("TacitMemory is the user's personal memory across sessions.", instructions);
        foreach (var part in new[]
        {
            "Memory is written in Chinese.", "## Recall", "## Write",
            "## Worth recording\n- The user corrects or interrupts the agent",
            "<recent_activity days=\"7\">\n- 2026-11-02 [alpha] MCP 接缝测试活动\n</recent_activity>",
        })
            Assert.Contains(part, instructions);
        Assert.DoesNotContain("## Workstreams", instructions);
    }

    [Theory]
    [InlineData(null, "2026-07-28")]
    [InlineData("2025-03-26", "2025-03-26")]
    [InlineData("2025-06-18", "2025-06-18")]
    [InlineData("2025-11-25", "2025-11-25")]
    public async Task Clients_on_current_and_older_revisions_connect_sessionless(string? requested, string expected)
    {
        await using var client = await ConnectAsync(requested);

        Assert.Equal(expected, client.NegotiatedProtocolVersion);
        Assert.Null(client.SessionId);
        Assert.StartsWith("TacitMemory is the user's personal memory across sessions.", client.ServerInstructions);
        Assert.NotEqual(true, (await Call(client, "recall", new() { ["query"] = "数据库" })).IsError);
    }

    [Fact]
    public async Task Raw_initialize_response_carries_no_session_header()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Host.Endpoint)
        {
            Content = new StringContent(
                """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"raw","version":"1"}}}""",
                Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");

        using var response = await Local.SendAsync(request);
        Assert.True(response.IsSuccessStatusCode);
        Assert.False(response.Headers.Contains("Mcp-Session-Id"));
    }

    [Fact]
    public async Task Tools_expose_expected_annotations_schemas_enums_and_descriptions()
    {
        await using var client = await ConnectAsync();
        var tools = (await client.ListToolsAsync()).ToDictionary(tool => tool.Name);

        Assert.Equal(["recall", "write_page", "write_persona", "write_recent"], tools.Keys.Order());

        var recall = tools["recall"].ProtocolTool;
        Assert.Equal((true, true, false), (recall.Annotations?.ReadOnlyHint, recall.Annotations?.IdempotentHint, recall.Annotations?.OpenWorldHint));
        Assert.True(recall.Meta?["anthropic/alwaysLoad"]?.GetValue<bool>());
        Assert.Empty(Required(recall));
        Assert.Equal(["pages", "activities", "rules", "persona"], Values(recall, "kind"));
        Assert.Equal(["domain", "from", "kind", "page", "query", "to", "workstream"], PropNames(recall));

        foreach (var writeName in new[] { "write_page", "write_recent", "write_persona" })
        {
            var ann = tools[writeName].ProtocolTool.Annotations!;
            Assert.Equal((false, true, false, false), (ann.ReadOnlyHint, ann.DestructiveHint, ann.IdempotentHint, ann.OpenWorldHint));
        }

        var writePage = tools["write_page"].ProtocolTool;
        Assert.Equal(["op", "page"], Required(writePage));
        Assert.Equal(["create", "upsert_section", "delete_section", "update_header"], Values(writePage, "op"));
        Assert.Equal(["incident", "decision", "entity", "work"], Values(writePage, "type"));
        Assert.False(writePage.InputSchema.GetProperty("properties").GetProperty("page").TryGetProperty("enum", out _));

        var writeRecent = tools["write_recent"].ProtocolTool;
        Assert.Equal(["text"], Required(writeRecent));
        Assert.Equal(["confirm_no_secret", "replaces", "source", "text", "workstream"], PropNames(writeRecent));

        var writePersona = tools["write_persona"].ProtocolTool;
        Assert.Equal(["op"], Required(writePersona));
        Assert.Equal(["add", "propose", "replace", "delete"], Values(writePersona, "op"));
        Assert.Equal(["red_lines", "working_rules", "preferences", "profile"], Values(writePersona, "persona_section"));
        Assert.Equal(["confirm_no_secret", "hash", "op", "persona_section", "scope", "source", "text", "trigger"], PropNames(writePersona));
        var personaLines = (writePersona.Description ?? "").Split('\n', StringSplitOptions.TrimEntries);
        foreach (var op in new[] { "add", "propose", "replace", "delete" })
            Assert.Contains(personaLines, line => line.StartsWith($"op={op}:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Configured_limits_flow_into_tool_descriptions_and_match_catalog()
    {
        File.AppendAllText(Path.Combine(Home.TacitHome, "config.yaml"), "limits: { page: { minAliases: 3 } }\n");
        await RestartAsync();

        await using var client = await ConnectAsync();
        var served = (await client.ListToolsAsync()).ToDictionary(tool => tool.Name);
        var catalog = ToolCatalog.Describe(Service.Config.Limits).ToDictionary(tool => tool.Name);

        Assert.Contains("At least 3.", Parameter(served["write_page"].ProtocolTool, "aliases"));
        foreach (var tool in served.Values)
        {
            var description = tool.ProtocolTool.Description ?? "";
            Assert.DoesNotMatch(@"\d+ characters", description);
            Assert.DoesNotContain("by default", description);
            Assert.DoesNotContain('{', description);
            Assert.Equal(catalog[tool.Name].Description, description);
            foreach (var p in catalog[tool.Name].Parameters.Where(p => p.Description.Length > 0))
                Assert.Equal(p.Description, Parameter(tool.ProtocolTool, p.Name));
        }
    }

    [Fact]
    public async Task Prompts_are_empty_and_consolidation_report_is_the_only_resource()
    {
        await using var client = await ConnectAsync();

        Assert.Empty(await client.ListPromptsAsync());
        await Assert.ThrowsAnyAsync<McpException>(() => client.ReadResourceAsync("tacit://checkup-report").AsTask());

        var resource = Assert.Single(await client.ListResourcesAsync());
        Assert.Equal("tacit://consolidation-report", resource.Uri);
        Assert.Contains("tacit-consolidate", resource.Description, StringComparison.Ordinal);

        var result = await client.ReadResourceAsync("tacit://consolidation-report");
        var text = string.Concat(result.Contents.OfType<TextResourceContents>().Select(c => c.Text));
        Assert.Contains(Home.DefaultMemory, text);
        foreach (var heading in new[]
        {
            "## A. Automatic\n", "### Format and rule violations\n", "### Persona candidates to remove\n",
            "### Weeks to summarize\n", "### Months to summarize\n", "### Workstream material\n",
            "## B. For proposals\n", "### Workstream proposal material\n", "### Persona evidence\n",
            "### Incident lessons\n", "### Changed pages\n", "### Suspected duplicate pages\n",
            "### Conflicting persona entries\n", "### Domain hygiene\n", "### Length hints\n",
        })
            Assert.Contains(heading, text);
    }

    [Fact]
    public async Task Write_page_lifecycle_round_trips_through_recall()
    {
        await using var client = await ConnectAsync();

        var created = await Call(client, "write_page", new()
        {
            ["op"] = "create",
            ["page"] = "alpha/db-upgrade",
            ["title"] = "数据库升级后扩展丢失",
            ["type"] = "incident",
            ["aliases"] = new[] { "全文检索插件失效", "升级后搜索不到中文" },
            ["sections"] = new[] { new Dictionary<string, string> { ["name"] = "根因", ["body"] = "扩展没有重装。" } },
        });
        Assert.NotEqual(true, created.IsError);

        var recalled = await Call(client, "recall", new() { ["page"] = "alpha/db-upgrade" });
        Assert.NotEqual(true, recalled.IsError);
        var hash = Regex.Match(Text(recalled), @"## 根因 \[([0-9a-f]{6})\]").Groups[1].Value;

        var upserted = await Call(client, "write_page", new()
        {
            ["op"] = "upsert_section",
            ["page"] = "alpha/db-upgrade",
            ["section"] = "根因",
            ["body"] = "扩展没有随升级重装。",
            ["hash"] = hash,
        });
        Assert.NotEqual(true, upserted.IsError);
        Assert.Contains("Replaced section 根因 [", Text(upserted));

        var updated = await Call(client, "write_page", new()
        {
            ["op"] = "update_header",
            ["page"] = "alpha/db-upgrade",
            ["add_aliases"] = new[] { "PGroonga 失效" },
        });
        Assert.NotEqual(true, updated.IsError);

        var finalRead = Text(await Call(client, "recall", new() { ["page"] = "alpha/db-upgrade" }));
        Assert.Contains("扩展没有随升级重装。", finalRead);
        Assert.DoesNotContain("扩展没有重装。", finalRead);
        Assert.Contains("Aliases: 全文检索插件失效; 升级后搜索不到中文; PGroonga 失效", finalRead);
    }

    [Fact]
    public async Task Write_recent_adds_recalls_and_maps_duplicate_to_non_error_reply()
    {
        await using var client = await ConnectAsync();

        var first = await Call(client, "write_recent", new() { ["text"] = "先查了索引", ["workstream"] = "alpha" });
        Assert.NotEqual(true, first.IsError);
        var code = Regex.Match(Text(first), @"Added activity \[([0-9a-f]{6})\]\.").Groups[1].Value;
        Assert.Equal(6, code.Length);

        var recalled = await Call(client, "recall", new() { ["query"] = "索引", ["kind"] = "activities" });
        Assert.NotEqual(true, recalled.IsError);
        Assert.Contains("activity 2026-11-02", Text(recalled));
        Assert.Contains("先查了索引", Text(recalled));

        Models!.Choose = (_, options) => options.ToDictionary(o => o.Key, o => o.Value.Contains("先查了索引", StringComparison.Ordinal) ? 0.95 : 0.0);
        var repeated = await Call(client, "write_recent", new() { ["text"] = "索引查完了，问题在分词器" });
        Assert.NotEqual(true, repeated.IsError);
        Assert.Contains($"Not added: today's activity [{code}]", Text(repeated));
        Assert.Contains($"replaces set to {code}", Text(repeated));
    }

    [Fact]
    public async Task Write_persona_round_trips_and_maps_refusal_to_is_error()
    {
        await using var client = await ConnectAsync();
        var personaPath = Path.Combine(Home.DefaultMemory, "persona.md");

        var added = await Call(client, "write_persona", new() { ["op"] = "add", ["persona_section"] = "preferences", ["text"] = "沟通：先要结论", ["source"] = "先要结论" });
        Assert.NotEqual(true, added.IsError);
        Assert.Matches(@"\[[0-9a-f]{6}\]", Text(added));

        var domain = await Call(client, "write_persona", new()
        {
            ["op"] = "add",
            ["persona_section"] = "working_rules",
            ["text"] = "变更表结构 → 先备份数据库",
            ["source"] = "先备份",
            ["scope"] = "domain:db-migration",
            ["trigger"] = "执行数据库迁移时",
        });
        Assert.NotEqual(true, domain.IsError);
        Assert.Contains("## Domain: db-migration\nTrigger: 执行数据库迁移时", File.ReadAllText(personaPath));

        var code = Regex.Match(Text(await Call(client, "recall", new() { ["kind"] = "persona" })), @"\[([0-9a-f]{6})\] 沟通：先要结论").Groups[1].Value;
        Assert.NotEqual(true, (await Call(client, "write_persona", new() { ["op"] = "replace", ["hash"] = code, ["text"] = "沟通：先说结论", ["source"] = "先说结论" })).IsError);

        var updatedCode = Regex.Match(Text(await Call(client, "recall", new() { ["kind"] = "persona" })), @"\[([0-9a-f]{6})\] 沟通：先说结论").Groups[1].Value;
        Assert.NotEqual(true, (await Call(client, "write_persona", new() { ["op"] = "delete", ["hash"] = updatedCode })).IsError);
        Assert.DoesNotContain("沟通：先说结论", File.ReadAllText(personaPath));

        var refused = await Call(client, "write_persona", new() { ["op"] = "add", ["persona_section"] = "preferences", ["text"] = "无来源" });
        Assert.True(refused.IsError);
        Assert.Contains("source", Text(refused));
    }

    [Fact]
    public async Task Write_persona_proposals_map_merged_and_rejected_to_non_error_replies()
    {
        await using var client = await ConnectAsync();
        Models!.EmbeddingDown = false;
        File.WriteAllText(
            Path.Combine(Home.DefaultMemory, "candidates.md"),
            "## Candidates\n\n### 沟通：先要结论\nBelongs to: Preferences\n- 2026-10-27 quote「先要结论」\n\n"
            + "## Rejection list\n\n### 每次提交前都运行全量测试\nBelongs to: Working rules\n- 2026-10-20 rejected quote「算了，别跑了」\n");

        Models.Choose = (_, options) => options.ToDictionary(o => o.Key, o => o.Value.Contains("先要结论", StringComparison.Ordinal) ? 0.95 : o.Key == options.Keys.Last() ? 0.05 : 0.0);
        var merged = await Call(client, "write_persona", new() { ["op"] = "propose", ["persona_section"] = "preferences", ["text"] = "沟通：先要结论", ["source"] = "先要结论" });
        Assert.NotEqual(true, merged.IsError);
        Assert.Contains("Merged into the candidate", Text(merged));

        Models.Choose = (_, options) => options.ToDictionary(o => o.Key, o => o.Value.Contains("全量测试", StringComparison.Ordinal) ? 0.95 : o.Key == options.Keys.Last() ? 0.05 : 0.0);
        var rejected = await Call(client, "write_persona", new() { ["op"] = "propose", ["persona_section"] = "working_rules", ["text"] = "提交前 → 先跑测试", ["source"] = "提交前跑全量测试" });
        Assert.NotEqual(true, rejected.IsError);
        Assert.Contains("2026-10-20", Text(rejected));
    }

    [Fact]
    public async Task Unknown_missing_and_invalid_arguments_reach_service_and_map_to_is_error()
    {
        await using var client = await ConnectAsync();

        var missingOp = await Call(client, "write_page", new() { ["page"] = "alpha/x" });
        Assert.True(missingOp.IsError);
        Assert.StartsWith("Refused: Missing parameter op.\nNext step: ", Text(missingOp));

        var badOp = await Call(client, "write_page", new() { ["op"] = "rewrite", ["page"] = "alpha/x" });
        Assert.True(badOp.IsError);
        Assert.StartsWith("Refused: Unknown op \"rewrite\".\nNext step: ", Text(badOp));

        var extraWrite = await Call(client, "write_page", new() { ["op"] = "upsert_section", ["page"] = "alpha/x", ["section"] = "根因", ["content"] = "x" });
        Assert.True(extraWrite.IsError);
        Assert.StartsWith("Refused: Unknown parameter content.\nNext step: ", Text(extraWrite));

        var extraRecall = await Call(client, "recall", new() { ["query"] = "数据库", ["limit"] = 5, ["content"] = null });
        Assert.True(extraRecall.IsError);
        Assert.Contains("- Unknown parameter limit.", Text(extraRecall));
        Assert.Contains("- Unknown parameter content.", Text(extraRecall));

        var removedRecent = await Call(client, "write_recent", new() { ["op"] = "add_activity", ["text"] = "一件事", ["items"] = new[] { "x" }, ["hash"] = "e3b0c4" });
        Assert.True(removedRecent.IsError);
        Assert.StartsWith("Refused:\n- Unknown parameter op.\n- Unknown parameter items.\n- Unknown parameter hash.\nNext step: ", Text(removedRecent));
        Assert.Contains("The workstream list is maintained by the tacit-consolidate skill.", Text(removedRecent));
    }

    [Fact]
    public async Task Second_service_on_a_taken_port_returns_null()
    {
        Assert.Equal("127.0.0.1", Host.Endpoint.Host);
        Assert.Null(await ServiceHost.TryStartAsync(Service, Port, NullLoggerProvider.Instance));
    }

    private static string[] PropNames(Tool tool) =>
        tool.InputSchema.GetProperty("properties").EnumerateObject().Select(p => p.Name).Order().ToArray();
}
