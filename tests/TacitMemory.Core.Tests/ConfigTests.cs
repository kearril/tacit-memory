using System.Net;

namespace TacitMemory.Core.Tests;

public sealed class ConfigTests : CoreTestBase
{
    private const string BaseModels = TestHome.Models;

    public ConfigTests() => InitReady();

    private string ConfigPath => Path.Combine(Home.TacitHome, "config.yaml");
    private string RulesPath => Path.Combine(Home.TacitHome, "prompts", "rules.md");
    private void WriteConfig(string yaml) => File.WriteAllText(ConfigPath, yaml.ReplaceLineEndings("\n"));
    private TacitException LoadFails() => Assert.Throws<TacitException>(() => Home.Tacit().LoadConfig());

    [Fact]
    public void Only_models_need_filling_in_everything_else_takes_the_documented_defaults()
    {
        WriteConfig(BaseModels);
        var config = Home.Tacit().LoadConfig();

        Assert.Equal(18888, config.Port);
        Assert.Null(config.ExtraAddress);
        Assert.Equal(Home.DefaultMemory, config.MemoryPath);
        Assert.Equal(MemoryLanguage.En, config.Language);
        Assert.Equal(new LimitsConfig(3000, new PageLimits(2)), config.Limits);
        Assert.Equal(new ConsolidationConfig(3, 20, 5, 2, 200, 6000), config.Consolidation);
        Assert.Equal(new DecisionThresholds(null, null, null, null), config.Decision);
        Assert.Equal(new RetrievalConfig(30, 5, null), config.Retrieval);
        Assert.Equal(new BackupConfig(7, null), config.Backup);
        Assert.Equal(new Uri("http://127.0.0.1:38417/v1/embeddings"), config.Models.Embedding!.Url);
        Assert.Equal("qwen3-reranker-0.6b", config.Models.Reranker!.Model);
        Assert.Equal(ModelProvider.Generic, config.Models.Embedding.Provider);
        Assert.Equal(ModelProvider.Generic, config.Models.Reranker.Provider);
        Assert.Equal(
            new ModelConfig(new Uri("https://api.typesafe.ai/v1/systemone"), "jev-latest", new SecretValue("test-key", SecretSource.ConfigFile, InConfig: "test-key"), ModelProvider.Generic),
            config.Models.Decision);
        Assert.Null(config.Prompts.Rules);
        Assert.False(File.Exists(RulesPath));
    }

    [Fact]
    public async Task Init_template_overrides_partial_models_and_url_preservation_work()
    {
        using var fresh = new TestHome();
        await fresh.Tacit().InitAsync(new InitRequest { Language = MemoryLanguage.Zh });
        var initial = fresh.Tacit().LoadConfig();
        Assert.Equal(fresh.DefaultMemory, initial.MemoryPath);
        Assert.Equal(3000, initial.Limits.Brief);
        Assert.Null(initial.Models.Embedding);
        Assert.Null(initial.Models.Reranker);
        Assert.Null(initial.Models.Decision);

        var freshPath = Path.Combine(fresh.TacitHome, "config.yaml");
        File.WriteAllText(freshPath, File.ReadAllText(freshPath) + "\n" + BaseModels);
        Assert.Equal(new Uri("http://127.0.0.1:38417/v1/embeddings"), fresh.Tacit().LoadConfig().Models.Embedding!.Url);

        WriteConfig(BaseModels + """
            server: { port: 19999 }
            memory: { path: '~/notes/memory' }
            language: en
            limits: { brief: 1500, page: { minAliases: 3 } }
            consolidation: { budgetSeconds: 5, maxConcurrency: 2, remindCandidates: 3, hintEntryLength: 120, hintResidentLength: 4000 }
            decision: { samePage: { certain: 0.9, unlikely: 0.2 } }
            retrieval: { minRerankScore: 0.3 }
            backup: { keep: 0, webdav: { url: 'https://dav.example/tacit', username: me, password: pw, file: workstation.zip } }
            """);
        Directory.CreateDirectory(Path.Combine(Home.UserHome, "notes", "memory", ".git"));
        var config = Home.Tacit().LoadConfig();
        Assert.Equal(19999, config.Port);
        Assert.Equal(Path.Combine(Home.UserHome, "notes", "memory"), config.MemoryPath);
        Assert.Equal(MemoryLanguage.En, config.Language);
        Assert.Equal(new LimitsConfig(1500, new PageLimits(3)), config.Limits);
        Assert.Equal(new ConsolidationConfig(3, 5, 2, 3, 120, 4000), config.Consolidation);
        Assert.Equal(new Threshold(0.9, 0.2), config.Decision.SamePage);
        Assert.Null(config.Decision.SamePreference);
        Assert.Equal(0.3, config.Retrieval.MinRerankScore);
        Assert.Equal(new BackupConfig(0, new WebDavConfig(new Uri("https://dav.example/tacit/"), "me", new SecretValue("pw", SecretSource.ConfigFile, InConfig: "pw"), "workstation.zip")), config.Backup);

        WriteConfig(BaseModels.Replace("http://127.0.0.1:38417/v1/embeddings", "http://127.0.0.1:38417/v1/embeddings/")
            .Replace("https://api.typesafe.ai/v1/systemone", "https://api.typesafe.ai/v1"));
        var urls = Home.Tacit().LoadConfig().Models;
        Assert.Equal("http://127.0.0.1:38417/v1/embeddings/", urls.Embedding!.Url.OriginalString);
        Assert.Equal("https://api.typesafe.ai/v1", urls.Decision!.Url.OriginalString);

        WriteConfig("server: { port: 19999 }\n");
        var noModels = Home.Tacit().LoadConfig();
        Assert.Equal(19999, noModels.Port);
        Assert.Null(noModels.Models.Embedding);
        Assert.Null(noModels.Models.Reranker);
        Assert.Null(noModels.Models.Decision);

        WriteConfig("models: {}\n");
        Assert.Null(Home.Tacit().LoadConfig().Models.Embedding);

        WriteConfig(BaseModels.Replace("  reranker: { url: 'http://127.0.0.1:38417/v1/rerank', model: qwen3-reranker-0.6b }\n", ""));
        var partial = Home.Tacit().LoadConfig().Models;
        Assert.Null(partial.Reranker);
        Assert.Equal("qwen3-embedding-0.6b", partial.Embedding!.Model);
        Assert.NotNull(partial.Decision);
    }

    [Theory]
    [InlineData("limits: { persona: { redLines: 3 } }", "limits.persona")]
    [InlineData("limits: { itemLength: 80 }", "limits.itemLength")]
    [InlineData("limits: { itemLength: -1 }", "limits.itemLength")]
    [InlineData("limits: { mainline: 5 }", "limits.mainline")]
    [InlineData("limits: { domains: 3 }", "limits.domains")]
    [InlineData("limits: { domainEntries: 4 }", "limits.domainEntries")]
    [InlineData("limits: { triggerLength: 20 }", "limits.triggerLength")]
    [InlineData("limits: { page: { titleLength: 50 } }", "limits.page.titleLength")]
    [InlineData("limits: { page: { aliasLength: 30 } }", "limits.page.aliasLength")]
    [InlineData("consolidation: { hintEntryLength: 0 }", "consolidation.hintEntryLength")]
    [InlineData("consolidation: { hintEntryLength: 1.5 }", "consolidation.hintEntryLength")]
    [InlineData("consolidation: { hintResidentLength: nine }", "consolidation.hintResidentLength")]
    [InlineData("consolidation: { hintItemLength: 100 }", "consolidation.hintItemLength")]
    [InlineData("consolidation: { mainlineStaleDays: 14 }", "mainlineStaleDays")]
    [InlineData("consolidation: { budgetSeconds: 0 }", "consolidation.budgetSeconds")]
    [InlineData("consolidation: { budgetSeconds: -3 }", "consolidation.budgetSeconds")]
    [InlineData("consolidation: { budgetSeconds: 2.5 }", "consolidation.budgetSeconds")]
    [InlineData("consolidation: { maxConcurrency: 0 }", "consolidation.maxConcurrency")]
    [InlineData("consolidation: { maxConcurrency: nine }", "consolidation.maxConcurrency")]
    [InlineData("server: { prot: 19999 }", "server.prot")]
    [InlineData("colour: blue", "colour")]
    [InlineData("server: { port: abc }", "server.port")]
    [InlineData("server: { port: 70000 }", "server.port")]
    [InlineData("server: 18888", "server")]
    [InlineData("server: { host: 'localhost' }", "server.host")]
    [InlineData("server: { host: 'example.com' }", "server.host")]
    [InlineData("server: { host: '1' }", "server.host")]
    [InlineData("server: { host: '127.1' }", "server.host")]
    [InlineData("server: { host: '[::1]' }", "server.host")]
    [InlineData("server: { host: '192.168.1.10:18888' }", "server.host")]
    [InlineData("server: { host: 'fe80::1%eth0' }", "server.host")]
    [InlineData("language: fr", "language")]
    [InlineData("backup: { keep: 1.5 }", "backup.keep")]
    [InlineData("backup: { remote: 'git@example.com:me/memory.git' }", "backup.remote")]
    [InlineData("backup: { webdav: { username: me, password: pw } }", "backup.webdav.url")]
    [InlineData("backup: { webdav: { url: 'ftp://dav.example/tacit/' } }", "backup.webdav.url")]
    [InlineData("backup: { webdav: { url: 'https://dav.example/tacit/', token: x } }", "backup.webdav.token")]
    [InlineData("backup: { webdav: { url: 'https://dav.example/tacit/', file: \"backup.tar\" } }", "backup.webdav.file")]
    [InlineData("backup: { webdav: { url: 'https://dav.example/tacit/', file: \"sub/backup.zip\" } }", "backup.webdav.file")]
    [InlineData("backup: { webdav: { url: 'https://dav.example/tacit/', file: \"sub\\\\backup.zip\" } }", "backup.webdav.file")]
    [InlineData("backup: { webdav: { url: 'https://dav.example/tacit/', file: \".zip\" } }", "backup.webdav.file")]
    [InlineData("backup: { webdav: { url: 'https://dav.example/tacit/', file: \"a#b.zip\" } }", "backup.webdav.file")]
    [InlineData("backup: { webdav: { url: 'https://dav.example/tacit/', file: \"c:backup.zip\" } }", "backup.webdav.file")]
    [InlineData("checkup: { remindAfterDays: 7 }", "checkup")]
    [InlineData("candidates: { minDays: 2 }", "candidates")]
    [InlineData("decision: { samePage: { certain: 0.2, unlikely: 0.8 } }", "decision.samePage")]
    [InlineData("decision: { samePage: { certain: 1.5, unlikely: 0.1 } }", "decision.samePage.certain")]
    [InlineData("retrieval: { minRerankScore: high }", "retrieval.minRerankScore")]
    [InlineData("machine: { name: MyHost }", "machine.name")]
    [InlineData("machine: { name: bad_name }", "machine.name")]
    [InlineData("machine: { name: a12345678901234567890123456789012 }", "machine.name")]
    [InlineData("machine: { description: \"line 1\\nline 2\" }", "machine.description")]
    public void Invalid_setting_is_refused_with_its_key_path(string yaml, string keyPath)
    {
        WriteConfig(BaseModels + yaml + "\n");
        var error = LoadFails();
        Assert.Equal(TacitError.ConfigInvalid, error.Error);
        Assert.Contains(keyPath, error.Message);
    }

    [Theory]
    [InlineData("url: 'http://127.0.0.1:38417/v1/embeddings'", "endpoint: 'http://127.0.0.1:38417/v1'", "models.embedding.endpoint", "models.embedding.url")]
    [InlineData("url: 'http://127.0.0.1:38417/v1/embeddings'", "url: 'ftp://127.0.0.1/v1/embeddings'", "models.embedding.url", null)]
    [InlineData("url: 'http://127.0.0.1:38417/v1/embeddings'", "url: '/v1/embeddings'", "models.embedding.url", null)]
    [InlineData("url: 'http://127.0.0.1:38417/v1/embeddings'", "url: 'not a url'", "models.embedding.url", null)]
    [InlineData("url: 'http://127.0.0.1:38417/v1/embeddings'", "url: ''", "models.embedding.url", null)]
    [InlineData("model: qwen3-embedding-0.6b", "model: ''", "models.embedding.model", null)]
    [InlineData("apiKey: test-key", "apiKeyEnv: JEV_KEY", "models.decision.apiKeyEnv", null)]
    [InlineData("model: qwen3-reranker-0.6b", "model: qwen3-reranker-0.6b, provider: clouflare", "models.reranker.provider", "cloudflare")]
    [InlineData("model: qwen3-reranker-0.6b", "model: qwen3-reranker-0.6b, provider: generic", "models.reranker.provider", "cloudflare")]
    [InlineData("model: qwen3-reranker-0.6b", "model: qwen3-reranker-0.6b, provider: openai", "models.reranker.provider", "cloudflare")]
    [InlineData(null, "models:\n  embedding: { url: 'http://127.0.0.1:38417/v1/embeddings' }\n", "models.embedding.model", null)]
    [InlineData(null, "models:\n  embedding: { model: qwen3-embedding-0.6b }\n", "models.embedding.url", null)]
    public void Invalid_model_setting_is_refused_with_its_key_path(string? find, string replace, string expectedPath, string? extraExpected)
    {
        WriteConfig(find is null ? replace : BaseModels.Replace(find, replace));
        var error = LoadFails();
        Assert.Equal(TacitError.ConfigInvalid, error.Error);
        Assert.Contains(expectedPath, error.Message);
        if (extraExpected is not null)
            Assert.Contains(extraExpected, error.Message);
    }

    [Theory]
    [InlineData("decision", "test-key", "TACIT_DECISION_API_KEY", "env-key", "env-key", SecretSource.Environment, "test-key")]
    [InlineData("decision", null, "TACIT_DECISION_API_KEY", "env-key", "env-key", SecretSource.Environment, null)]
    [InlineData("decision", "test-key", "TACIT_DECISION_API_KEY", "  ", "test-key", SecretSource.ConfigFile, "test-key")]
    [InlineData("embedding", "emb-config", "TACIT_EMBEDDING_API_KEY", "emb-env", "emb-env", SecretSource.Environment, "emb-config")]
    [InlineData("reranker", "rer-config", null, null, "rer-config", SecretSource.ConfigFile, "rer-config")]
    [InlineData("reranker", null, "TACIT_RERANKER_API_KEY", "rer-env", "rer-env", SecretSource.Environment, null)]
    public void Model_api_keys_resolve_from_environment_or_config(string slot, string? configKey, string? envVar, string? envValue, string expectedValue, SecretSource expectedSource, string? expectedInConfig)
    {
        var yaml = BaseModels.Replace(", apiKey: test-key", "");
        if (configKey is not null)
        {
            var token = slot switch { "embedding" => "model: qwen3-embedding-0.6b", "reranker" => "model: qwen3-reranker-0.6b", _ => "model: jev-latest" };
            yaml = yaml.Replace(token, $"{token}, apiKey: {configKey}");
        }
        WriteConfig(yaml);
        if (envVar is not null && envValue is not null)
            Home.EnvironmentVariables[envVar] = envValue;

        var models = Home.Tacit().LoadConfig().Models;
        var target = slot switch { "embedding" => models.Embedding!, "reranker" => models.Reranker!, _ => models.Decision! };
        Assert.Equal(new SecretValue(expectedValue, expectedSource, InConfig: expectedInConfig), target.ApiKey);
    }

    [Theory]
    [InlineData("cloudflare")]
    [InlineData("Cloudflare")]
    [InlineData("CLOUDFLARE")]
    public void Cloudflare_provider_is_accepted_case_insensitively_on_every_model_slot(string provider)
    {
        WriteConfig(BaseModels
            .Replace("model: qwen3-embedding-0.6b", $"model: qwen3-embedding-0.6b, provider: {provider}")
            .Replace("model: qwen3-reranker-0.6b", $"model: qwen3-reranker-0.6b, provider: {provider}")
            .Replace("model: jev-latest", $"model: jev-latest, provider: {provider}"));

        var config = Home.Tacit().LoadConfig();
        Assert.Equal(ModelProvider.Cloudflare, config.Models.Embedding!.Provider);
        Assert.Equal(ModelProvider.Cloudflare, config.Models.Reranker!.Provider);
        Assert.Equal(ModelProvider.Cloudflare, config.Models.Decision!.Provider);
    }

    [Fact]
    public void Secrets_webdav_errors_missing_init_and_rules_behave_as_documented()
    {
        WriteConfig(BaseModels.Replace(", apiKey: test-key", ""));
        var noKeys = Home.Tacit().LoadConfig().Models;
        Assert.Null(noKeys.Decision!.ApiKey);
        Assert.Null(noKeys.Embedding!.ApiKey);
        Assert.Null(noKeys.Reranker!.ApiKey);
        Assert.DoesNotContain("sk-visible-value", new SecretValue("sk-visible-value", SecretSource.ConfigFile, InConfig: "sk-visible-value").ToString());

        WriteConfig(BaseModels + "backup: { webdav: { url: 'https://dav.example/tacit' } }\n");
        Assert.Equal(new WebDavConfig(new Uri("https://dav.example/tacit/"), null, null, "tacit-backup.zip"), Home.Tacit().LoadConfig().Backup.WebDav);

        WriteConfig(BaseModels + "backup: { webdav: { url: 'https://dav.example/tacit/', username: me } }\n");
        var missingPw = LoadFails().Message;
        Assert.Contains("backup.webdav.password", missingPw);
        Assert.Contains("TACIT_WEBDAV_PASSWORD", missingPw);

        WriteConfig(BaseModels + "backup: { webdav: { url: 'https://dav.example/tacit/', username: me, password: pw } }\n");
        Home.EnvironmentVariables["TACIT_WEBDAV_PASSWORD"] = "env-pw";
        Assert.Equal(new SecretValue("env-pw", SecretSource.Environment, InConfig: "pw"), Home.Tacit().LoadConfig().Backup.WebDav!.Password);

        WriteConfig(BaseModels + "server: { port: abc }\nlanguage: fr\n");
        var multi = LoadFails().Message;
        Assert.Contains("server.port", multi);
        Assert.Contains("language", multi);

        WriteConfig(BaseModels + "server: { port: 1\n");
        var broken = LoadFails();
        Assert.Equal(TacitError.ConfigInvalid, broken.Error);
        Assert.Contains("config.yaml", broken.Message);

        WriteConfig("language: zh\n" + BaseModels);
        File.WriteAllText(RulesPath, "## Worth recording\n- 用户纠正 Agent\n  补充说明\n- 环境事实\n\n## Not recorded\n- 常规改动\n");
        var rules = Home.Tacit().LoadConfig().Prompts.Rules!;
        Assert.Equal(["用户纠正 Agent", "环境事实"], rules.WorthRecording);
        Assert.Equal(["常规改动"], rules.NotRecorded);

        File.WriteAllText(RulesPath, "## Worth recording\n" + string.Concat(Enumerable.Range(1, 12).Select(i => $"- 规则 {i}\n")) + "\n## Not recorded\n- 常规改动\n");
        var tooMany = LoadFails();
        Assert.Equal(TacitError.PromptInvalid, tooMany.Error);
        Assert.Contains("Worth recording", tooMany.Message);
        Assert.Contains("2", tooMany.Message);
        File.Delete(RulesPath);

        WriteConfig(BaseModels + "memory: { path: '~/missing' }\n");
        var missingRepo = LoadFails();
        Assert.Equal(TacitError.NotInitialized, missingRepo.Error);
        Assert.Contains("tacit init", missingRepo.Message);

        File.Delete(ConfigPath);
        var missingConfig = LoadFails();
        Assert.Equal(TacitError.NotInitialized, missingConfig.Error);
        Assert.Contains("tacit init", missingConfig.Message);
    }

    [Theory]
    [InlineData("0.0.0.0", "0.0.0.0")]
    [InlineData("192.168.1.10", "192.168.1.10")]
    [InlineData("fd7a:115c:a1e0::1", "fd7a:115c:a1e0::1")]
    [InlineData("127.0.0.2", "127.0.0.2")]
    [InlineData("::1", "::1")]
    [InlineData("127.0.0.1", null)]
    public void A_server_host_that_is_an_ip_address_is_kept_and_127_0_0_1_is_the_default(string written, string? expected)
    {
        WriteConfig(BaseModels + $"server:\n  host: {written}\n");
        Assert.Equal(expected is null ? null : IPAddress.Parse(expected), Home.Tacit().LoadConfig().ExtraAddress);
    }

    [Theory]
    [InlineData("Dev-Box.local", "dev-box")]
    [InlineData("My_Host (Home).tailnet.ts.net", "my-host-home")]
    [InlineData("---My--Host---", "my-host")]
    [InlineData("中文主机名", "machine")]
    [InlineData("", "machine")]
    [InlineData("abcdefghijklmnopqrstuvwxyz-1234567890", "abcdefghijklmnopqrstuvwxyz-12345")]
    public void An_unconfigured_machine_name_normalizes_the_host_name(string hostName, string expected)
    {
        Home.HostName = hostName;
        WriteConfig(BaseModels);
        var config = Home.Tacit().LoadConfig();
        Assert.Equal(expected, config.Machine.Name);
        Assert.Null(config.Machine.Description);
    }
}
