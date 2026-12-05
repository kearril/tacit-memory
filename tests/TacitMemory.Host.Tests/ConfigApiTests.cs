using System.Net;
using System.Text.Json;
using TacitMemory.Core;
using TacitMemory.Host.Api;

namespace TacitMemory.Host.Tests;

public sealed class ConfigApiTests : HostTestBase
{
    protected override string ExtraConfig => "retrieval: { topK: 3 }\n";

    protected override void ConfigureHome() =>
        Home.EnvironmentVariables["TACIT_RERANKER_API_KEY"] = "env-key";

    private string ConfigPath => Path.Combine(Home.TacitHome, "config.yaml");
    private Task<ConfigView> GetConfigAsync() => GetJsonAsync<ConfigView>("/api/config");
    private Task<HttpResponseMessage> SaveConfigAsync(ConfigSave body) => PutJsonAsync("/api/config", body);

    [Fact]
    public async Task Get_config_reports_file_running_defaults_keys_secrets_and_no_store()
    {
        using var response = await Local.GetAsync(Url("/api/config"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        var view = await ReadJsonAsync<ConfigView>(response);

        Assert.Equal((3, 3, 5, 18888), (view.File.Retrieval.TopK, view.Running.Retrieval.TopK, view.Defaults.Retrieval.TopK, view.Defaults.Server.Port));
        Assert.NotNull(view.Defaults.Decision.SamePage);
        Assert.NotEmpty(view.Hash);

        var topK = Assert.Single(view.Keys, k => k.Path == ConfigKeyPath.RetrievalTopK);
        Assert.Equal((1, false), (topK.Min, topK.Restart));
        Assert.True(Assert.Single(view.Keys, k => k.Path == ConfigKeyPath.ServerPort).Restart);
        Assert.True(Assert.Single(view.Keys, k => k.Path == ConfigKeyPath.MemoryPath).ReadOnly);

        Assert.Equal(
            [
                new SecretState(ConfigKeyPath.ModelsEmbeddingApiKey, null, "TACIT_EMBEDDING_API_KEY", null),
                new SecretState(ConfigKeyPath.ModelsRerankerApiKey, SecretSource.Environment, "TACIT_RERANKER_API_KEY", null),
                new SecretState(ConfigKeyPath.ModelsDecisionApiKey, SecretSource.ConfigFile, "TACIT_DECISION_API_KEY", "test-key"),
                new SecretState(ConfigKeyPath.BackupWebDavPassword, null, "TACIT_WEBDAV_PASSWORD", null),
            ],
            view.Secrets);
        Assert.DoesNotContain("env-key", JsonSerializer.Serialize(view, ManagementApiJson.Options));

        File.WriteAllText(ConfigPath, File.ReadAllText(ConfigPath).Replace("topK: 3", "topK: 7"));
        var handEdited = await GetConfigAsync();
        Assert.Equal((7, 3), (handEdited.File.Retrieval.TopK, handEdited.Running.Retrieval.TopK));
    }

    [Fact]
    public async Task Saved_live_settings_and_disabled_model_take_effect_without_restart()
    {
        foreach (var slug in new[] { "a", "b", "c" })
        {
            var path = Path.Combine(Home.DefaultMemory, "pages", "p", slug + ".md");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, $"---\ntitle: 部署问题 {slug}\naliases: [别名一, 别名二]\ndates: {{ first: 2026-10-01, last: 2026-10-05 }}\n---\n\n## 经过\n部署失败\n");
        }
        var view = await GetConfigAsync();

        using var response = await SaveConfigAsync(new ConfigSave(
            view.Hash,
            view.File with { Retrieval = view.File.Retrieval with { TopK = 1 }, Models = view.File.Models with { Reranker = null } }));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var saved = await ReadJsonAsync<ConfigSaved>(response);
        Assert.NotEqual(view.Hash, saved.Hash);
        var fileText = File.ReadAllText(ConfigPath);
        Assert.Contains("topK: 1\n", fileText);
        Assert.DoesNotContain("#", fileText);
        Assert.DoesNotContain("reranker", fileText);
        Assert.Contains("1 result(s).", (await Service.Tools.RecallAsync(new RecallRequest { Query = "部署失败" })).Text);

        var after = await GetConfigAsync();
        Assert.Equal(saved.Hash, after.Hash);
        Assert.Null(after.Running.Models.Reranker);
        Assert.NotNull(after.Running.Models.Embedding);
        var status = await Service.Reports.StatusAsync(new Uri("http://127.0.0.1:18888/mcp"));
        Assert.Contains(status.Models!.Items, m => m.Role == "reranker" && m.State == ModelState.Unconfigured);
    }

    [Fact]
    public async Task Restart_required_settings_are_saved_and_reported_beside_running_values()
    {
        var view = await GetConfigAsync();
        using var response = await SaveConfigAsync(new ConfigSave(view.Hash, view.File with
        {
            Server = view.File.Server with { Port = 19001 },
            Limits = view.File.Limits with { Page = new PageLimitsFile(MinAliases: 3) },
            Retrieval = view.File.Retrieval with { TopK = 2 },
        }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var saved = await ReadJsonAsync<ConfigSaved>(response);
        Assert.Equal(
            [new RestartChange(ConfigKeyPath.ServerPort, "18888", "19001"), new RestartChange(ConfigKeyPath.LimitsPageMinAliases, "2", "3")],
            saved.Restart);
        var after = await GetConfigAsync();
        Assert.Equal((19001, 18888, 2, 2), (after.File.Server.Port, after.Running.Server.Port, after.Running.Limits.Page!.MinAliases, after.Running.Retrieval.TopK));
    }

    [Fact]
    public async Task Secrets_are_kept_when_omitted_written_when_supplied_and_removed_when_null()
    {
        var view = await GetConfigAsync();
        using (var kept = await SaveConfigAsync(new ConfigSave(view.Hash, view.File with { Retrieval = view.File.Retrieval with { TopK = 4 } })))
            Assert.Equal(HttpStatusCode.OK, kept.StatusCode);
        Assert.Contains("apiKey: test-key", File.ReadAllText(ConfigPath));

        view = await GetConfigAsync();
        using (var written = await SaveConfigAsync(new ConfigSave(view.Hash, view.File, new Dictionary<string, string?> { ["models.decision.apiKey"] = "new-key" })))
            Assert.Equal(HttpStatusCode.OK, written.StatusCode);
        Assert.Contains("apiKey: new-key", File.ReadAllText(ConfigPath));
        Assert.Equal("new-key", (await GetConfigAsync()).Secrets.Single(s => s.Path == ConfigKeyPath.ModelsDecisionApiKey).Value);

        view = await GetConfigAsync();
        using (var removed = await SaveConfigAsync(new ConfigSave(view.Hash, view.File, new Dictionary<string, string?> { ["models.decision.apiKey"] = null })))
            Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        Assert.DoesNotContain("apiKey", File.ReadAllText(ConfigPath));
        Assert.Null((await GetConfigAsync()).Secrets.Single(s => s.Path == ConfigKeyPath.ModelsDecisionApiKey).Source);
    }

    [Fact]
    public async Task Invalid_saves_return_400_with_problem_paths_and_stale_hash_returns_409()
    {
        var before = File.ReadAllText(ConfigPath);
        var view = await GetConfigAsync();

        using var badValues = await SaveConfigAsync(new ConfigSave(view.Hash, view.File with
        {
            Retrieval = view.File.Retrieval with { TopK = 0 },
            Decision = view.File.Decision with { SamePage = new ThresholdFile(0.2, 0.8) },
        }));
        var valuesError = await ReadJsonAsync<ApiError>(badValues);
        Assert.Equal((HttpStatusCode.BadRequest, TacitError.ConfigRejected), (badValues.StatusCode, valuesError.Error));
        Assert.Equal(["decision.samePage", "retrieval.topK"], valuesError.Problems!.Select(p => p.Path));
        Assert.All(valuesError.Problems!, p => Assert.NotEmpty(p.Message));

        using var readOnly = await SaveConfigAsync(new ConfigSave(view.Hash, view.File with { Language = "en", Memory = new MemoryFile("~/elsewhere") }));
        Assert.Equal(["memory.path", "language"], (await ReadJsonAsync<ApiError>(readOnly)).Problems!.Select(p => p.Path));

        using var hostNoPw = await SaveConfigAsync(new ConfigSave(view.Hash, view.File with { Server = view.File.Server with { Host = "0.0.0.0" } }));
        Assert.Equal("server.host", Assert.Single((await ReadJsonAsync<ApiError>(hostNoPw)).Problems!).Path);

        using var nonSecret = await SaveConfigAsync(new ConfigSave(view.Hash, view.File, new Dictionary<string, string?> { ["retrieval.topK"] = "9" }));
        Assert.Equal("retrieval.topK", Assert.Single((await ReadJsonAsync<ApiError>(nonSecret)).Problems!).Path);

        using var badProvider = await SaveConfigAsync(new ConfigSave(view.Hash, view.File with { Models = view.File.Models with { Decision = view.File.Models.Decision! with { Provider = "openai" } } }));
        Assert.Equal("models.decision.provider", Assert.Single((await ReadJsonAsync<ApiError>(badProvider)).Problems!).Path);
        Assert.Equal(before, File.ReadAllText(ConfigPath));

        File.AppendAllText(ConfigPath, "backup: { keep: 2 }\n");
        var edited = File.ReadAllText(ConfigPath);
        using var stale = await SaveConfigAsync(new ConfigSave(view.Hash, view.File));
        Assert.Equal((HttpStatusCode.Conflict, TacitError.ConfigChanged), (stale.StatusCode, (await ReadJsonAsync<ApiError>(stale)).Error));
        Assert.Equal(edited, File.ReadAllText(ConfigPath));
    }
}
