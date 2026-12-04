using System.Globalization;
using System.Net;
using System.Text;
using TacitMemory.Core.Injection;
using TacitMemory.Core.Localization;
using YamlDotNet.RepresentationModel;

namespace TacitMemory.Core.Configuration;

internal static class ConfigLoader
{
    public static TacitConfig Load(TacitOptions options)
    {
        var config = Read(options);
        if (!Directory.Exists(Path.Combine(config.MemoryPath, ".git")) && !File.Exists(Path.Combine(config.MemoryPath, ".git")))
            throw new TacitException(TacitError.NotInitialized, Messages.NotInitializedMemory.Format(config.Language, config.MemoryPath));
        return config;
    }

    internal static TacitConfig Read(TacitOptions options) =>
        Read(options, Path.Combine(options.TacitHome, "config.yaml"));

    internal static TacitConfig Read(TacitOptions options, string path)
    {
        var fallbackLanguage = LanguageCodes.WithoutConfig;
        if (!File.Exists(path))
            throw new TacitException(TacitError.NotInitialized, Messages.NotInitializedConfig.Format(fallbackLanguage, path));

        string text;
        using (var file = new StreamReader(path, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
            text = file.ReadToEnd();
        return Read(options, path, text);
    }

    internal static TacitConfig Read(TacitOptions options, string path, string text)
    {
        var fallbackLanguage = LanguageCodes.WithoutConfig;
        var root = Parse(new StringReader(text), path, fallbackLanguage);
        var languageText = root.Children.TryGetValue(new YamlScalarNode("language"), out var languageNode)
            ? (languageNode as YamlScalarNode)?.Value
            : null;
        var language = LanguageCodes.Parse(languageText) ?? fallbackLanguage;

        var reader = new ConfigReader(language);
        reader.OnlyKnown(root, "", "server", "memory", "language", "machine", "models", "limits", "consolidation", "decision", "retrieval", "backup", "sync");
        if (reader.Text(root, "", "language") is { } code && LanguageCodes.Parse(code) is null)
            reader.Error("language", Messages.ConfigExpectedLanguage, code);

        var server = reader.Mapping(root, "", "server");
        reader.OnlyKnown(server, "server", "port", "host");
        var port = reader.Integer(server, ConfigKeys.Port);
        var extraAddress = ReadExtraAddress(reader, server);

        var memory = reader.Mapping(root, "", "memory");
        reader.OnlyKnown(memory, "memory", "path");
        var memoryPath = reader.Text(memory, "memory", "path") is { } configured
            ? HomePaths.Expand(configured, options.UserHome)
            : ConfigKeys.DefaultMemoryPath(options.TacitHome);

        var machine = ReadMachine(reader, root, options);
        var models = ReadModels(reader, root, options.Secrets);
        var limits = ReadLimits(reader, root);
        var consolidation = ReadConsolidation(reader, root);
        var decision = ReadDecision(reader, root);
        var retrieval = ReadRetrieval(reader, root);
        var backup = ReadBackup(reader, root, options.Secrets);
        var sync = ReadSync(reader, root);

        if (reader.Problems.Count > 0)
        {
            var message = new StringBuilder(Messages.ConfigErrors.Format(language, path));
            foreach (var error in reader.Errors)
                message.Append('\n').Append(error);
            throw new TacitException(TacitError.ConfigInvalid, message.ToString()) { Problems = reader.Problems };
        }

        var prompts = PromptFiles.Load(options.TacitHome, language);
        ServerInstructionText.Check(language, prompts, options.TacitHome);

        return new TacitConfig
        {
            Port = port,
            ExtraAddress = extraAddress,
            MemoryPath = memoryPath,
            Language = language,
            Machine = machine,
            Models = models,
            Limits = limits,
            Consolidation = consolidation,
            Decision = decision,
            Retrieval = retrieval,
            Backup = backup,
            Sync = sync,
            Prompts = prompts,
        };
    }

    public static MemoryLanguage LanguageOf(TacitOptions options)
    {
        try
        {
            return Load(options).Language;
        }
        catch (TacitException)
        {
            return LanguageCodes.WithoutConfig;
        }
    }

    internal static LooseSettings ReadLoose(TacitOptions options)
    {
        var fallbackLanguage = LanguageCodes.WithoutConfig;
        YamlMappingNode root;
        try
        {
            var path = Path.Combine(options.TacitHome, "config.yaml");
            if (!File.Exists(path))
                return new LooseSettings(ConfigKeys.Port.Default, fallbackLanguage);
            using var file = new StreamReader(path, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            root = Parse(file, path, fallbackLanguage);
        }
        catch (Exception e) when (e is TacitException or IOException or UnauthorizedAccessException)
        {
            return new LooseSettings(ConfigKeys.Port.Default, fallbackLanguage);
        }

        var language = LanguageCodes.Parse(Scalar(root, "language")) ?? fallbackLanguage;
        var server = root.Children.TryGetValue(new YamlScalarNode("server"), out var serverNode) ? serverNode as YamlMappingNode : null;
        var port = int.TryParse(Scalar(server, "port"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)
            && value >= ConfigKeys.Port.Lowest && value <= ConfigKeys.Port.Highest
            ? value
            : ConfigKeys.Port.Default;
        return new LooseSettings(port, language);
    }

    private static string? Scalar(YamlMappingNode? map, string key) =>
        map is not null && map.Children.TryGetValue(new YamlScalarNode(key), out var node) ? (node as YamlScalarNode)?.Value : null;

    private static YamlMappingNode Parse(TextReader text, string path, MemoryLanguage language)
    {
        var yaml = new YamlStream();
        try
        {
            yaml.Load(text);
        }
        catch (YamlDotNet.Core.YamlException e)
        {
            var reason = (e.InnerException ?? e).Message;
            throw new TacitException(
                TacitError.ConfigInvalid, Messages.ConfigUnparsable.Format(language, path, e.Start.Line, e.Start.Column, reason), e);
        }

        return yaml.Documents.FirstOrDefault()?.RootNode switch
        {
            null => new YamlMappingNode(),
            YamlMappingNode mapping => mapping,
            YamlScalarNode { Value: null or "" } => new YamlMappingNode(),
            var other => throw new TacitException(
                TacitError.ConfigInvalid, Messages.ConfigUnparsable.Format(
                    language, path, other.Start.Line, other.Start.Column, Messages.ConfigExpectedMapping.In(language))),
        };
    }

    private static IPAddress? ReadExtraAddress(ConfigReader reader, YamlMappingNode? server)
    {
        var text = reader.Text(server, "server", "host");
        if (text is null)
            return null;
        if (IsIpAddressLiteral(text, out var address))
            return address.Equals(IPAddress.Loopback) ? null : address;
        reader.Error(ConfigReader.Join("server", "host"), Messages.ConfigExpectedIpAddress, text);
        return null;
    }

    // IPAddress.TryParse accepts shorthand forms like "1" or "127.1" and ports/zones; require a strict IP literal.
    private static bool IsIpAddressLiteral(string text, out IPAddress address)
    {
        address = IPAddress.None;
        if (text.Contains('[') || text.Contains(']') || text.Contains('%') || text.Contains(' '))
            return false;
        if (!IPAddress.TryParse(text, out var parsed))
            return false;
        if (parsed.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && parsed.ToString() != text)
            return false;
        if (parsed.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 && !text.Contains(':'))
            return false;
        address = parsed;
        return true;
    }

    private static ModelsConfig ReadModels(ConfigReader reader, YamlMappingNode root, IReadOnlyDictionary<string, string> secrets)
    {
        var models = reader.Mapping(root, "", "models");
        reader.OnlyKnown(models, "models", "embedding", "reranker", "decision");

        ModelConfig? Model(ModelKeys keys)
        {
            var path = keys.Path;
            var map = reader.Mapping(models, "models", keys.Name);
            if (map is null)
                return null;
            reader.OnlyKnown(map, path, keys.Provider.Key, keys.Url.Key, keys.Model.Key, keys.ApiKey.Key);
            var provider = ReadProvider(reader, map, path);
            var url = reader.Url(map, path, keys.Url.Key);
            var model = reader.Text(map, path, keys.Model.Key, required: true);
            var apiKey = ReadSecret(reader, map, keys.ApiKey, secrets, required: false);
            return url is null || model is null ? null : new ModelConfig(url, model, apiKey, provider);
        }

        return new ModelsConfig(Model(ConfigKeys.Embedding), Model(ConfigKeys.Reranker), Model(ConfigKeys.Decision));
    }

    private static ModelProvider ReadProvider(ConfigReader reader, YamlMappingNode? map, string path)
    {
        var text = reader.Text(map, path, "provider");
        if (text is null)
            return ModelProvider.Generic;
        if (string.Equals(text, "cloudflare", StringComparison.OrdinalIgnoreCase))
            return ModelProvider.Cloudflare;
        reader.Error(ConfigReader.Join(path, "provider"), Messages.ConfigExpectedProvider, text);
        return ModelProvider.Generic;
    }

    private static MachineConfig ReadMachine(ConfigReader reader, YamlMappingNode root, TacitOptions options)
    {
        var machine = reader.Mapping(root, "", "machine");
        reader.OnlyKnown(machine, "machine", "name", "description");

        var name = reader.Text(machine, "machine", "name");
        if (name is not null && !MachineName.IsValid(name))
            reader.Error(ConfigKeys.Machine.Name.Path, Messages.ConfigExpectedMachineName, name);

        var description = reader.Text(machine, "machine", "description");
        if (description is not null && description.IndexOfAny(TextFile.LineBreaks) >= 0)
            reader.Error(ConfigKeys.Machine.Description.Path, Messages.ConfigExpectedSingleLine);

        return new MachineConfig(
            name is not null && MachineName.IsValid(name) ? name : MachineName.FromHost(options.HostName),
            description);
    }

    private static LimitsConfig ReadLimits(ConfigReader reader, YamlMappingNode root)
    {
        var limits = reader.Mapping(root, "", "limits");
        reader.OnlyKnown(limits, "limits", "page", "brief");

        var page = reader.Mapping(limits, "limits", "page");
        reader.OnlyKnown(page, "limits.page", "minAliases");

        return new LimitsConfig(reader.Integer(limits, ConfigKeys.Brief), new PageLimits(reader.Integer(page, ConfigKeys.MinAliases)));
    }

    private static ConsolidationConfig ReadConsolidation(ConfigReader reader, YamlMappingNode root)
    {
        var consolidation = reader.Mapping(root, "", "consolidation");
        reader.OnlyKnown(
            consolidation, "consolidation", "remindAfterDays", "remindCandidates", "budgetSeconds", "maxConcurrency", "hintEntryLength", "hintResidentLength");
        return new ConsolidationConfig(
            reader.Integer(consolidation, ConfigKeys.RemindAfterDays),
            reader.Integer(consolidation, ConfigKeys.BudgetSeconds),
            reader.Integer(consolidation, ConfigKeys.MaxConcurrency),
            reader.Integer(consolidation, ConfigKeys.RemindCandidates),
            reader.Integer(consolidation, ConfigKeys.HintEntryLength),
            reader.Integer(consolidation, ConfigKeys.HintResidentLength));
    }

    private static DecisionThresholds ReadDecision(ConfigReader reader, YamlMappingNode root)
    {
        var decision = reader.Mapping(root, "", "decision");
        reader.OnlyKnown(decision, "decision", "samePreference", "samePage", "sameTopic", "ruleConflict");

        Threshold? Read(ThresholdKeys keys)
        {
            var map = reader.Mapping(decision, "decision", keys.Name);
            if (map is null)
                return null;
            reader.OnlyKnown(map, keys.Path, keys.Certain.Key, keys.Unlikely.Key);
            var certain = reader.Probability(map, keys.Certain, required: true);
            var unlikely = reader.Probability(map, keys.Unlikely, required: true);
            if (certain is null || unlikely is null)
                return null;
            if (unlikely >= certain)
                reader.Error(keys.Path, Messages.ConfigThresholdOrder, unlikely, certain);
            return new Threshold(certain.Value, unlikely.Value);
        }

        return new DecisionThresholds(
            Read(ConfigKeys.SamePreference), Read(ConfigKeys.SamePage), Read(ConfigKeys.SameTopic), Read(ConfigKeys.RuleConflict));
    }

    private static RetrievalConfig ReadRetrieval(ConfigReader reader, YamlMappingNode root)
    {
        var retrieval = reader.Mapping(root, "", "retrieval");
        reader.OnlyKnown(retrieval, "retrieval", "candidates", "topK", "minRerankScore");
        return new RetrievalConfig(
            reader.Integer(retrieval, ConfigKeys.Candidates),
            reader.Integer(retrieval, ConfigKeys.TopK),
            reader.Probability(retrieval, ConfigKeys.MinRerankScore));
    }

    private static BackupConfig ReadBackup(ConfigReader reader, YamlMappingNode root, IReadOnlyDictionary<string, string> secrets)
    {
        var backup = reader.Mapping(root, "", "backup");
        reader.OnlyKnown(backup, "backup", "keep", "webdav");
        return new BackupConfig(reader.Integer(backup, ConfigKeys.Keep), ReadWebDav(reader, backup, secrets));
    }

    private static SyncConfig ReadSync(ConfigReader reader, YamlMappingNode root)
    {
        var sync = reader.Mapping(root, "", "sync");
        reader.OnlyKnown(sync, "sync", "remote", "pullMinutes");
        var remote = reader.Text(sync, "sync", "remote");
        return new SyncConfig(string.IsNullOrWhiteSpace(remote) ? null : remote.Trim(), reader.Integer(sync, ConfigKeys.Sync.PullMinutes));
    }

    private static WebDavConfig? ReadWebDav(ConfigReader reader, YamlMappingNode? backup, IReadOnlyDictionary<string, string> secrets)
    {
        const string path = "backup.webdav";
        var webdav = reader.Mapping(backup, "backup", "webdav");
        reader.OnlyKnown(webdav, path, "url", "username", "password", "file");
        var url = reader.Url(webdav, path, "url");
        var username = reader.Text(webdav, path, "username");
        var password = ReadSecret(reader, webdav, ConfigKeys.WebDavPassword, secrets, required: username is not null);
        var file = reader.Text(webdav, path, "file");
        if (file is not null && !CloudFileName.IsValid(file))
            reader.Error(ConfigKeys.WebDavFile.Path, Messages.ConfigExpectedCloudFileName, file);
        return url is null
            ? null
            : new WebDavConfig(AsDirectory(url), username, password, file is not null && CloudFileName.IsValid(file) ? file : CloudFileName.Default);
    }

    private static Uri AsDirectory(Uri url) =>
        url.AbsolutePath.EndsWith('/') ? url : new UriBuilder(url) { Path = url.AbsolutePath + "/" }.Uri;

    private static SecretValue? ReadSecret(
        ConfigReader reader, YamlMappingNode? map, ConfigEntry entry, IReadOnlyDictionary<string, string> secrets, bool required)
    {
        var variable = entry.SecretVariable!;
        var configured = reader.Text(map, entry.Section, entry.Key);
        if (secrets.TryGetValue(variable, out var fromEnvironment) && !string.IsNullOrWhiteSpace(fromEnvironment))
            return new SecretValue(fromEnvironment.Trim(), SecretSource.Environment, configured);
        if (configured is not null)
            return new SecretValue(configured, SecretSource.ConfigFile, configured);
        if (required)
            reader.Error(entry.Path, Messages.ConfigSecretMissing, variable);
        return null;
    }
}
