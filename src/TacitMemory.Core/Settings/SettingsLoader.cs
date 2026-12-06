using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using TacitMemory.Core.Configuration;
using TacitMemory.Core.Injection;
using TacitMemory.Core.Search;
using TacitMemory.Core.Transcripts;
using YamlDotNet.RepresentationModel;

namespace TacitMemory.Core.Settings;

/// <summary>
/// Reads the v2 config.yaml. Every problem is reported with its key path at once; an unknown key is a problem, so a key
/// left from v1 is refused like any typo. Both models are required.
/// </summary>
internal static class SettingsLoader
{
    public const int DefaultPort = 18888;
    public const string EmbeddingKeyVariable = "TACIT_EMBEDDING_API_KEY";
    public const string DecisionKeyVariable = "TACIT_DECISION_API_KEY";

    private static readonly string[] StandardClients = [SessionFormats.Claude, SessionFormats.Omp, SessionFormats.Antigravity];

    public static TacitSettings Load(TacitOptions options)
    {
        var path = Path.Combine(options.TacitHome, "config.yaml");
        if (!File.Exists(path))
            throw new TacitException(TacitError.NotInitialized, $"No config at {path}. Run `tacit init` first.");
        return Read(options, path, File.ReadAllText(path, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)));
    }

    /// <summary>
    /// The port the CLI calls: only server.port is read, so a config whose models are not filled in yet still lets the
    /// CLI say that the service is not running.
    /// </summary>
    public static int Port(TacitOptions options)
    {
        var path = Path.Combine(options.TacitHome, "config.yaml");
        if (!File.Exists(path))
            throw new TacitException(TacitError.NotInitialized, $"No config at {path}. Run `tacit init` first.");
        var reader = new Reader();
        var server = reader.Mapping(Parse(File.ReadAllText(path, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)), path), "", "server");
        var port = reader.Integer(server, "server", "port", DefaultPort, 1, 65535);
        return reader.Problems.Count == 0 ? port
            : throw new TacitException(TacitError.ConfigInvalid, $"{path} has problems:\n" + string.Join('\n', reader.Problems.Select(problem => "- " + problem)));
    }

    /// <summary>The memory folder alone, so `tacit check` also works beside a config v2 does not accept yet, such as v1's.</summary>
    public static string MemoryPath(TacitOptions options)
    {
        var path = Path.Combine(options.TacitHome, "config.yaml");
        if (!File.Exists(path))
            throw new TacitException(TacitError.NotInitialized, $"No config at {path}. Run `tacit init` first.");
        var reader = new Reader();
        var memory = reader.Mapping(Parse(File.ReadAllText(path, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)), path), "", "memory");
        var configured = reader.Text(memory, "memory", "path");
        return reader.Problems.Count == 0 ? Expand(configured, options, "memory")
            : throw new TacitException(TacitError.ConfigInvalid, $"{path} has problems:\n" + string.Join('\n', reader.Problems.Select(problem => "- " + problem)));
    }

    public static TacitSettings Read(TacitOptions options, string path, string text)
    {
        var reader = new Reader();
        var root = Parse(text, path);
        reader.OnlyKnown(root, "", "server", "machine", "memory", "raw", "sync", "clients", "models", "retrieval");

        var server = reader.Mapping(root, "", "server");
        reader.OnlyKnown(server, "server", "port", "host", "allowedHosts");
        var port = reader.Integer(server, "server", "port", DefaultPort, 1, 65535);
        var host = ReadHost(reader, server);
        var allowedHosts = ReadAllowedHosts(reader, server);

        var machineMap = reader.Mapping(root, "", "machine");
        reader.OnlyKnown(machineMap, "machine", "name", "description");
        var name = reader.Text(machineMap, "machine", "name");
        if (name is not null && !MachineName.IsValid(name))
            reader.Error("machine.name", $"\"{name}\" is not a machine name: use 1-32 of a-z, 0-9 and '-'.");
        var description = reader.Text(machineMap, "machine", "description");
        if (description is not null && description.IndexOfAny(TextFile.LineBreaks) >= 0)
            reader.Error("machine.description", "Must be one line.");
        var machine = new MachineConfig(name is not null && MachineName.IsValid(name) ? name : MachineName.FromHost(options.HostName), description);

        var memory = reader.Mapping(root, "", "memory");
        reader.OnlyKnown(memory, "memory", "path");
        var memoryPath = Expand(reader.Text(memory, "memory", "path"), options, "memory");

        var raw = reader.Mapping(root, "", "raw");
        reader.OnlyKnown(raw, "raw", "path", "scanMinutes", "idleMinutes");
        var rawPath = Expand(reader.Text(raw, "raw", "path"), options, "raw");
        var scanMinutes = reader.Integer(raw, "raw", "scanMinutes", 60, 0, 1440);
        var idleMinutes = reader.Integer(raw, "raw", "idleMinutes", 5, 1, 1440);

        var sync = reader.Mapping(root, "", "sync");
        reader.OnlyKnown(sync, "sync", "pullMinutes");
        var pullMinutes = reader.Integer(sync, "sync", "pullMinutes", 30, 0, 1440);

        var clients = ReadClients(reader, root, options);

        var models = reader.Mapping(root, "", "models", required: true);
        reader.OnlyKnown(models, "models", "embedding", "decision");
        var embedding = ReadModel(reader, models, "embedding", EmbeddingKeyVariable, options.Secrets);
        var decision = ReadModel(reader, models, "decision", DecisionKeyVariable, options.Secrets);

        var retrieval = reader.Mapping(root, "", "retrieval");
        reader.OnlyKnown(retrieval, "retrieval", "topK", "abstainThreshold");
        var topK = reader.Integer(retrieval, "retrieval", "topK", 5, 1, 16);
        var abstain = reader.Probability(retrieval, "retrieval", "abstainThreshold", MemorySearch.DefaultAbstain);

        if (reader.Problems.Count > 0 || embedding is null || decision is null)
            throw new TacitException(TacitError.ConfigInvalid, $"{path} has problems:\n" + string.Join('\n', reader.Problems.Select(problem => "- " + problem)));

        return new TacitSettings
        {
            TacitHome = options.TacitHome,
            Port = port,
            ExtraAddress = host,
            AllowedHosts = allowedHosts,
            Machine = machine,
            MemoryPath = memoryPath,
            RawPath = rawPath,
            ScanMinutes = scanMinutes,
            IdleMinutes = idleMinutes,
            PullMinutes = pullMinutes,
            Clients = clients,
            Embedding = embedding,
            Decision = decision,
            TopK = topK,
            AbstainThreshold = abstain,
        };
    }

    private static string Expand(string? configured, TacitOptions options, string fallback) =>
        configured is null ? Path.Combine(options.TacitHome, fallback) : HomePaths.Expand(configured, options.UserHome);

    private static IReadOnlyList<ClientSettings> ReadClients(Reader reader, YamlMappingNode root, TacitOptions options)
    {
        if (!root.Children.TryGetValue(new YamlScalarNode("clients"), out var node) || node is YamlScalarNode { Value: null or "" })
            return [];
        if (node is not YamlSequenceNode list)
        {
            reader.Error("clients", "Must be a list.");
            return [];
        }

        var clients = new List<ClientSettings>();
        for (var i = 0; i < list.Children.Count; i++)
        {
            var path = $"clients[{i}]";
            if (list.Children[i] is not YamlMappingNode map)
            {
                reader.Error(path, "Must be a mapping with name and contextFile.");
                continue;
            }

            reader.OnlyKnown(map, path, "name", "contextFile", "sessionsDir", "format");
            var name = reader.Text(map, path, "name", required: true);
            if (name is not null && !MachineName.IsValid(name))
                reader.Error(path + ".name", $"\"{name}\" is not a client name: use 1-32 of a-z, 0-9 and '-'.");
            var contextFile = reader.Text(map, path, "contextFile", required: true);
            var sessionsDir = reader.Text(map, path, "sessionsDir");
            var format = reader.Text(map, path, "format");
            if (format is not null && FormatOf(format) is null)
                reader.Error(path + ".format", $"\"{format}\" is not a session format: use claude, omp or antigravity.");
            if (sessionsDir is not null && format is null && name is not null && FormatOf(name) is null)
                reader.Error(path + ".format", $"Client {name} has sessionsDir but no format: set format to claude, omp or antigravity.");
            if (name is null || contextFile is null)
                continue;
            clients.Add(new ClientSettings(
                name,
                HomePaths.Expand(contextFile, options.UserHome),
                sessionsDir is null ? null : HomePaths.Expand(sessionsDir, options.UserHome),
                sessionsDir is null ? null : FormatOf(format ?? name)));
        }

        foreach (var shared in clients.GroupBy(client => client.ContextFile, OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1))
            reader.Error("clients", $"Clients {string.Join(", ", shared.Select(client => client.Name))} share the context file {shared.Key}; each needs its own.");
        foreach (var named in clients.GroupBy(client => client.Name).Where(group => group.Count() > 1))
            reader.Error("clients", $"Client {named.Key} is listed more than once.");
        return clients;
    }

    private static string? FormatOf(string name) =>
        name == "agy" ? SessionFormats.Antigravity : StandardClients.FirstOrDefault(standard => standard == name);

    private static ModelConfig? ReadModel(Reader reader, YamlMappingNode? models, string key, string variable, IReadOnlyDictionary<string, string> secrets)
    {
        var path = "models." + key;
        var map = reader.Mapping(models, "models", key, required: true);
        if (map is null)
            return null;
        reader.OnlyKnown(map, path, "provider", "url", "model", "apiKey");
        var providerText = reader.Text(map, path, "provider");
        var provider = ModelProvider.Generic;
        if (string.Equals(providerText, "cloudflare", StringComparison.OrdinalIgnoreCase))
            provider = ModelProvider.Cloudflare;
        else if (providerText is not null)
            reader.Error(path + ".provider", $"\"{providerText}\" is not a provider: leave it out, or use cloudflare.");
        var url = reader.Url(map, path, "url");
        var model = reader.Text(map, path, "model", required: true);
        var configured = reader.Text(map, path, "apiKey");
        var apiKey = secrets.TryGetValue(variable, out var fromEnvironment) && !string.IsNullOrWhiteSpace(fromEnvironment)
            ? new SecretValue(fromEnvironment.Trim(), SecretSource.Environment)
            : configured is null ? null : new SecretValue(configured, SecretSource.ConfigFile);
        return url is null || model is null ? null : new ModelConfig(url, model, apiKey, provider);
    }

    private static IPAddress? ReadHost(Reader reader, YamlMappingNode? server)
    {
        var text = reader.Text(server, "server", "host");
        if (text is null)
            return null;
        // IPAddress.TryParse also takes shorthand such as "127.1"; only a literal that prints back the same is an address.
        if (IPAddress.TryParse(text, out var address) && text.IndexOfAny(['%', '[']) < 0
            && (address.AddressFamily == AddressFamily.InterNetworkV6 ? text.Contains(':', StringComparison.Ordinal) : address.ToString() == text))
            return address.Equals(IPAddress.Loopback) ? null : address;
        reader.Error("server.host", $"\"{text}\" is not an IP address.");
        return null;
    }

    private static IReadOnlyList<string> ReadAllowedHosts(Reader reader, YamlMappingNode? server)
    {
        if (server is null || !server.Children.TryGetValue(new YamlScalarNode("allowedHosts"), out var node) || node is YamlScalarNode { Value: null or "" })
            return [];
        if (node is not YamlSequenceNode list)
        {
            reader.Error("server.allowedHosts", "Must be a list of hostnames.");
            return [];
        }

        var hosts = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < list.Children.Count; i++)
        {
            var path = $"server.allowedHosts[{i}]";
            if (list.Children[i] is not YamlScalarNode { Value: { } raw } || string.IsNullOrWhiteSpace(raw))
            {
                reader.Error(path, "Must be a hostname without a scheme or port.");
                continue;
            }

            var value = raw.Trim().ToLowerInvariant();
            if (Uri.CheckHostName(value) != UriHostNameType.Dns || value.StartsWith('.') || value.EndsWith('.'))
            {
                reader.Error(path, $"\"{raw}\" is not a hostname without a scheme or port.");
                continue;
            }

            if (seen.Add(value))
                hosts.Add(value);
        }

        return hosts;
    }

    private static YamlMappingNode Parse(string text, string path)
    {
        var yaml = new YamlStream();
        try
        {
            yaml.Load(new StringReader(text));
        }
        catch (YamlDotNet.Core.YamlException e)
        {
            throw new TacitException(TacitError.ConfigInvalid, $"{path} line {e.Start.Line}, column {e.Start.Column}: {(e.InnerException ?? e).Message}", e);
        }

        if (yaml.Documents.Count > 1)
            throw new TacitException(TacitError.ConfigInvalid, $"{path} must hold one YAML document.");
        return yaml.Documents.FirstOrDefault()?.RootNode switch
        {
            null or YamlScalarNode { Value: null or "" } => new YamlMappingNode(),
            YamlMappingNode mapping => mapping,
            _ => throw new TacitException(TacitError.ConfigInvalid, $"{path} must be a YAML mapping."),
        };
    }

    private sealed class Reader
    {
        public List<string> Problems { get; } = [];

        public void Error(string path, string message) => Problems.Add($"{path}: {message}");

        private static string Join(string path, string key) => path.Length == 0 ? key : $"{path}.{key}";

        public void OnlyKnown(YamlMappingNode? map, string path, params string[] known)
        {
            foreach (var key in map?.Children.Keys ?? [])
            {
                var name = (key as YamlScalarNode)?.Value ?? key.ToString();
                if (!known.Contains(name, StringComparer.Ordinal))
                    Error(Join(path, name), "Unknown key.");
            }
        }

        private static YamlNode? Value(YamlMappingNode? map, string key) =>
            map is not null && map.Children.TryGetValue(new YamlScalarNode(key), out var node)
            && node is not YamlScalarNode { Style: YamlDotNet.Core.ScalarStyle.Plain, Value: null or "" or "~" or "null" or "Null" or "NULL" }
                ? node
                : null;

        public YamlMappingNode? Mapping(YamlMappingNode? map, string path, string key, bool required = false)
        {
            switch (Value(map, key))
            {
                case null:
                    if (required)
                        Error(Join(path, key), "Required.");
                    return null;
                case YamlMappingNode mapping:
                    return mapping;
                default:
                    Error(Join(path, key), "Must be a mapping.");
                    return null;
            }
        }

        public string? Text(YamlMappingNode? map, string path, string key, bool required = false)
        {
            var node = Value(map, key);
            if (node is not null and not YamlScalarNode)
            {
                Error(Join(path, key), "Must be a single value.");
                return null;
            }

            var text = (node as YamlScalarNode)?.Value?.Trim();
            if (!string.IsNullOrEmpty(text))
                return text;
            if (required)
                Error(Join(path, key), "Required.");
            return null;
        }

        public int Integer(YamlMappingNode? map, string path, string key, int fallback, int min, int max)
        {
            if (Text(map, path, key) is not { } text)
                return fallback;
            if (int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) && value >= min && value <= max)
                return value;
            Error(Join(path, key), $"Must be a whole number from {min} to {max}, not \"{text}\".");
            return fallback;
        }

        public double Probability(YamlMappingNode? map, string path, string key, double fallback)
        {
            if (Text(map, path, key) is not { } text)
                return fallback;
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value is >= 0 and <= 1)
                return value;
            Error(Join(path, key), $"Must be a number from 0 to 1, not \"{text}\".");
            return fallback;
        }

        public Uri? Url(YamlMappingNode map, string path, string key)
        {
            if (Text(map, path, key, required: true) is not { } text)
                return null;
            if (Uri.TryCreate(text, UriKind.Absolute, out var url) && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps))
                return url;
            Error(Join(path, key), $"\"{text}\" is not an http or https URL.");
            return null;
        }
    }
}
