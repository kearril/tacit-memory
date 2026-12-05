using System.Globalization;
using System.Text;

namespace TacitMemory.Core.Tests;

public sealed class ConfigKeyTableTests : CoreTestBase
{
    public ConfigKeyTableTests() => InitReady();

    private string ConfigPath => Path.Combine(Home.TacitHome, "config.yaml");
    private void WriteConfig(string yaml) => File.WriteAllText(ConfigPath, yaml.ReplaceLineEndings("\n"));
    private IReadOnlyList<ConfigKey> Ranged => [.. Service.Settings.ConfigView().Keys.Where(key => key.Min is not null)];

    [Fact]
    public void Every_key_with_a_range_refuses_a_number_beyond_either_end_naming_its_path()
    {
        var missed = new List<string>();
        foreach (var key in Ranged)
        {
            foreach (var beyond in (double[])[key.Max!.Value + 1, key.Min!.Value - 1])
            {
                WriteConfig(TestHome.Models + "language: zh\n" + Yaml(WithPartner(key.Path.Dotted(), beyond)));
                var error = Assert.Throws<TacitException>(() => Home.Tacit().LoadConfigFile());
                if (error.Error != TacitError.ConfigInvalid || (error.Problems ?? []).All(p => p.Path != key.Path.Dotted()))
                    missed.Add($"{key.Path.Dotted()} = {beyond}");
            }
        }
        Assert.Empty(missed);
    }

    [Fact]
    public void Key_table_matches_contract_order_defaults_serialize_empty_and_far_ends_round_trip()
    {
        var view = Service.Settings.ConfigView();
        Assert.Equal(Enum.GetValues<ConfigKeyPath>(), view.Keys.Select(k => k.Path));

        Home.Tacit().SaveConfig(view.Defaults with { Language = "zh" });
        Assert.Equal("language: zh\n", File.ReadAllText(ConfigPath));

        WriteConfig("language: zh\n");
        Home.Tacit().SaveConfig(Home.Tacit().ReadConfigFile());
        Assert.Equal("language: zh\n", File.ReadAllText(ConfigPath));

        var values = Ranged.ToDictionary(
            k => k.Path.Dotted(),
            k => k.Path.Dotted().EndsWith(".unlikely", StringComparison.Ordinal) ? k.Min!.Value : k.Max!.Value);
        WriteConfig(TestHome.Models + "language: zh\n" + Yaml(values));
        var before = Home.Tacit().ReadConfigFile();
        Home.Tacit().SaveConfig(before);
        Assert.Equal(before, Home.Tacit().ReadConfigFile());
        var text = File.ReadAllText(ConfigPath);
        foreach (var path in values.Keys)
            Assert.Contains(path[(path.LastIndexOf('.') + 1)..] + ":", text);
    }

    [Fact]
    public async Task Restart_and_read_only_keys_are_enforced_on_reload_and_save()
    {
        var changes = new Dictionary<ConfigKeyPath, Func<ConfigFile, ConfigFile>>
        {
            [ConfigKeyPath.ServerPort] = f => f with { Server = f.Server with { Port = 19999 } },
            [ConfigKeyPath.ServerHost] = f => f with { Server = f.Server with { Host = "192.168.1.10" } },
            [ConfigKeyPath.MemoryPath] = f => f with { Memory = new MemoryFile(Path.Combine(Home.UserHome, "elsewhere")) },
            [ConfigKeyPath.Language] = f => f with { Language = "en" },
            [ConfigKeyPath.LimitsPageMinAliases] = f => f with { Limits = f.Limits with { Page = new PageLimitsFile(MinAliases: 4) } },
        };

        foreach (var key in Service.Settings.ConfigView().Keys.Where(k => k.Restart))
        {
            Assert.True(changes.ContainsKey(key.Path), $"no change for {key.Path}");
            var running = Service.Settings.ConfigView().Running;
            Home.Tacit().SaveConfig(changes[key.Path](Home.Tacit().ReadConfigFile()));
            var restart = await Service.ReloadAsync();
            Assert.Equal(running, Service.Settings.ConfigView().Running);
            Assert.Equal([key.Path], restart.Select(c => c.Path));
            File.WriteAllText(ConfigPath, "language: zh\n" + TestHome.Models);
            await Service.ReloadAsync();
        }

        foreach (var key in Service.Settings.ConfigView().Keys.Where(k => k.ReadOnly))
        {
            Assert.True(changes.ContainsKey(key.Path), $"no change for {key.Path}");
            var current = Service.Settings.ConfigView();
            var error = await Assert.ThrowsAsync<TacitException>(() => Service.Settings.SaveConfigAsync(changes[key.Path](current.File), current.Hash));
            Assert.Equal(TacitError.ConfigRejected, error.Error);
            Assert.Equal([key.Path.Dotted()], (error.Problems ?? []).Select(p => p.Path));
        }
    }

    [Fact]
    public void Config_writer_round_trips_orders_non_defaults_rejects_invalid_and_handles_machine_identity()
    {
        WriteConfig(TestHome.Models + "server: { port: 19999, host: 192.168.1.10 }\nlanguage: zh\nlimits: { brief: 1500, page: { minAliases: 3 } }\nconsolidation: { remindAfterDays: 5, hintEntryLength: 120 }\ndecision: { samePage: { certain: 0.9, unlikely: 0.2 } }\nretrieval: { topK: 8, minRerankScore: 0.3 }\nbackup: { keep: 0, webdav: { url: 'https://dav.example/tacit/', username: me, password: pw, file: workstation.zip } }\n");
        var before = Home.Tacit().LoadConfig();
        Home.Tacit().SaveConfig(Home.Tacit().ReadConfigFile());
        Assert.Equal(before with { Prompts = null! }, Home.Tacit().LoadConfig() with { Prompts = null! });

        var file = new ConfigFile
        {
            Backup = new BackupFile(Keep: 3, WebDav: new WebDavFile("https://dav.example/tacit/", "me", null)),
            Retrieval = new RetrievalFile(Candidates: 30, TopK: 8),
            Language = "en",
            Server = new ServerFile(Port: 18888, Host: "0.0.0.0"),
            Memory = new MemoryFile(Path.Combine(Home.TacitHome, "memory")),
            Models = new ModelsFile(Reranker: new ModelFile("cloudflare", "https://api.cloudflare.com/run/rerank", "bge-reranker", "it's")),
            Limits = new LimitsFile(Brief: 3000, Page: new PageLimitsFile(MinAliases: 3)),
            Decision = new DecisionFile(SameTopic: new ThresholdFile(0.95, 0.05)),
        };
        Home.EnvironmentVariables["TACIT_WEBDAV_PASSWORD"] = "env-pw";
        Home.Tacit().SaveConfig(file);
        Assert.Equal(
            "server:\n  host: '0.0.0.0'\nlanguage: en\nmodels:\n  reranker:\n    provider: cloudflare\n    url: https://api.cloudflare.com/run/rerank\n    model: bge-reranker\n    apiKey: 'it''s'\nlimits:\n  page:\n    minAliases: 3\ndecision:\n  sameTopic:\n    certain: 0.95\n    unlikely: 0.05\nretrieval:\n  topK: 8\nbackup:\n  keep: 3\n  webdav:\n    url: https://dav.example/tacit/\n    username: me\n",
            File.ReadAllText(ConfigPath));

        var savedText = File.ReadAllText(ConfigPath);
        var invalid = Home.Tacit().ReadConfigFile() with { Server = new ServerFile(Port: 70000), Models = new ModelsFile(Embedding: new ModelFile(null, "not a url", "", null)) };
        var error = Assert.Throws<TacitException>(() => Home.Tacit().SaveConfig(invalid));
        Assert.Equal(TacitError.ConfigInvalid, error.Error);
        foreach (var path in new[] { "server.port", "models.embedding.url", "models.embedding.model" })
            Assert.Contains(path, error.Message);
        Assert.Equal(savedText, File.ReadAllText(ConfigPath));
        Assert.False(File.Exists(ConfigPath + ".tmp"));

        Home.HostName = "Work-Box.local";
        var defaults = Home.Tacit().ReadConfigFile() with { Machine = new MachineFile("work-box", null) };
        Home.Tacit().SaveConfig(defaults);
        Assert.DoesNotContain("machine:", File.ReadAllText(ConfigPath));

        Home.Tacit().SaveConfig(defaults with { Machine = new MachineFile("server-box", "常驻服务器") });
        Assert.Contains("machine:\n  name: server-box\n  description: '常驻服务器'\n", File.ReadAllText(ConfigPath).ReplaceLineEndings("\n"));
        Assert.Equal(new MachineConfig("server-box", "常驻服务器"), Home.Tacit().LoadConfig().Machine);
    }

    private static Dictionary<string, double> WithPartner(string path, double value)
    {
        var values = new Dictionary<string, double> { [path] = value };
        if (path.EndsWith(".certain", StringComparison.Ordinal)) values[path[..^"certain".Length] + "unlikely"] = value > 0 ? 0 : -2;
        else if (path.EndsWith(".unlikely", StringComparison.Ordinal)) values[path[..^"unlikely".Length] + "certain"] = 1;
        return values;
    }

    private static string Yaml(IReadOnlyDictionary<string, double> values)
    {
        var root = new SortedDictionary<string, object>(StringComparer.Ordinal);
        foreach (var (path, value) in values)
        {
            var parts = path.Split('.');
            var node = root;
            foreach (var part in parts[..^1])
            {
                if (!node.TryGetValue(part, out var child)) node[part] = child = new SortedDictionary<string, object>(StringComparer.Ordinal);
                node = (SortedDictionary<string, object>)child;
            }
            node[parts[^1]] = value.ToString("R", CultureInfo.InvariantCulture);
        }

        var output = new StringBuilder();
        Render(root, 0);
        return output.ToString();

        void Render(SortedDictionary<string, object> node, int depth)
        {
            foreach (var (key, value) in node)
            {
                output.Append(' ', depth * 2).Append(key).Append(':');
                if (value is SortedDictionary<string, object> child) { output.Append('\n'); Render(child, depth + 1); }
                else output.Append(' ').Append(value).Append('\n');
            }
        }
    }
}
