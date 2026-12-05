using System.Net;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using TacitMemory.Core;

namespace TacitMemory.Host.Tests;

public sealed class OpenApiTests(ReadOnlyHostFixture fixture) : IClassFixture<ReadOnlyHostFixture>
{
    private const string UpdateVariable = "TACIT_UPDATE_OPENAPI";

    private static readonly JsonSerializerOptions CanonicalOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    [Fact]
    public async Task The_document_matches_the_snapshot_in_the_web_folder()
    {
        var actual = Canonical(await fixture.GetOpenApiAsync());
        var snapshot = Path.Combine(RepositoryRoot(), "web", "openapi.json");

        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(UpdateVariable)))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(snapshot)!);
            File.WriteAllText(snapshot, actual + "\n");
            return;
        }

        Assert.True(File.Exists(snapshot), $"The OpenAPI snapshot is missing: {snapshot}. Run this test with {UpdateVariable}=1 to write it.");
        Assert.True(
            Canonical(File.ReadAllText(snapshot)) == actual,
            $"The management API document no longer matches {snapshot}. If the change is intended, run this test with {UpdateVariable}=1 "
            + "to rewrite the snapshot, then regenerate the frontend types from it.");
    }

    [Fact]
    public async Task The_document_satisfies_structural_and_schema_invariants()
    {
        var document = JsonNode.Parse(await fixture.GetOpenApiAsync())!;
        var paths = document["paths"]!;
        var schemas = document["components"]!["schemas"]!.AsObject();

        Assert.Equal("3.1.2", document["openapi"]!.GetValue<string>());
        foreach (var (path, method, schema) in new[]
        {
            ("/api/status", "get", "StatusReport"), ("/api/activity", "get", "ActivityReport"),
            ("/api/backups", "get", "BackupList"), ("/api/logs", "get", "ServiceLogDays"),
            ("/api/logs/{date}", "get", "ServiceLogDay"), ("/api/probe", "post", "ProbeReport"),
        })
            Assert.Equal($"#/components/schemas/{schema}", paths[path]![method]!["responses"]!["200"]!["content"]!["application/json"]!["schema"]!["$ref"]!.GetValue<string>());

        foreach (var (path, method, code) in new[]
        {
            ("/api/activity", "get", "401"), ("/api/backups", "get", "401"), ("/api/logs/{date}", "get", "400"),
            ("/api/logs/{date}", "get", "404"), ("/api/probe", "post", "409"), ("/api/recall/trace", "post", "400"),
        })
            Assert.NotNull(paths[path]![method]!["responses"]![code]);
        Assert.NotNull(paths["/api/recall/trace"]!["post"]!["requestBody"]);

        foreach (var (path, method) in new[] { ("/api/session", "post"), ("/api/access-password", "put") })
        {
            var responses = paths[path]![method]!["responses"]!;
            Assert.Equal("integer", responses["429"]?["headers"]?["Retry-After"]?["schema"]?["type"]?.GetValue<string>());
            Assert.NotNull(responses["415"]);
        }
        foreach (var method in new[] { "get", "delete" })
        {
            Assert.NotNull(paths["/api/session"]![method]!["responses"]!["200"]);
            Assert.Null(paths["/api/session"]![method]!["responses"]!["401"]);
        }

        Assert.Equal("#/components/schemas/TacitError", schemas["ApiError"]?["properties"]?["error"]?["$ref"]?.GetValue<string>());
        Assert.Equal(Enum.GetNames<TacitError>(), EnumValues(schemas, "TacitError"));
        Assert.Equal(ToolValues.PageTypes.All, EnumValues(schemas, "PageType"));
        Assert.Equal(["red_lines", "working_rules", "preferences", "profile", "situational_rules", "workstreams"], EnumValues(schemas, "ResidentPart"));
        Assert.Equal(["information", "warning", "error"], EnumValues(schemas, "ServiceLogLevel"));
        Assert.Contains("belowRelativeFloor", EnumValues(schemas, "UnitFate"));
        Assert.Contains("beyondActivityCap", EnumValues(schemas, "UnitFate"));

        // Nullable enum references must use oneOf with null rather than putting null inside enum arrays.
        Assert.All(schemas.Where(s => s.Value?["enum"] is not null), s => Assert.DoesNotContain(s.Value!["enum"]!.AsArray(), v => v is null));
        var pageType = schemas["PageListItem"]!["properties"]!["type"]!["oneOf"]!.AsArray();
        Assert.Contains(pageType, o => o?["type"]?.GetValue<string>() == "null");
        Assert.Contains(pageType, o => o?["$ref"]?.GetValue<string>() == "#/components/schemas/PageType");
        Assert.Equal(["null", "string"], schemas["ConfigSave"]!["properties"]!["secrets"]!["additionalProperties"]!["type"]!.AsArray().Select(t => t!.GetValue<string>()));
        Assert.Contains("report", schemas["RestorePreview"]!["required"]!.AsArray().Select(n => n!.GetValue<string>()));
        Assert.NotNull(schemas["ProbeResult"]!["properties"]!["elapsedMilliseconds"]);
        Assert.Null(schemas["ProbeResult"]!["properties"]!["elapsed"]);
    }

    [Fact]
    public async Task The_document_is_refused_by_the_origin_guard()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, fixture.Url("/api/openapi.json"));
        request.Headers.TryAddWithoutValidation("Origin", "https://evil.example");
        var (status, text) = await RequestJson.SendAsync(fixture.Local, request);

        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal(TacitError.ApiOriginRefused, RequestJson.ReadError(text).Error);
    }

    private static string[] EnumValues(JsonObject schemas, string name) =>
        schemas[name]?["enum"]?.AsArray().Select(v => v!.GetValue<string>()).ToArray() ?? [];

    private static string Canonical(string json) => JsonNode.Parse(json)!.ToJsonString(CanonicalOptions).ReplaceLineEndings("\n");

    private static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "TacitMemory.slnx")))
                return dir.FullName;
        }
        throw new InvalidOperationException("The solution folder was not found above the test assembly.");
    }
}
