using TacitMemory.Core.Clients;
using TacitMemory.Core.Configuration;
using TacitMemory.Core.Injection;
using TacitMemory.Core.Localization;
using TacitMemory.Core.Maintenance;
using TacitMemory.Core.Status;
using TacitMemory.Core.Upkeep;

namespace TacitMemory.Core;

public sealed class ServiceSettings
{
    private readonly TacitOptions _options;
    private readonly MaintenanceGate _gate;
    private readonly DerivedUpkeep _upkeep;
    private readonly MaintenanceRunner _runner;
    private readonly AccessControl _access;
    private readonly Func<TacitConfig> _config;
    private readonly Func<IReadOnlyList<RestartChange>> _reload;

    internal ServiceSettings(
        TacitOptions options, MaintenanceGate gate, DerivedUpkeep upkeep, MaintenanceRunner runner, AccessControl access,
        Func<TacitConfig> config, Func<IReadOnlyList<RestartChange>> reload)
    {
        _options = options;
        _gate = gate;
        _upkeep = upkeep;
        _runner = runner;
        _access = access;
        _config = config;
        _reload = reload;
    }

    private MemoryLanguage Language => _config().Language;

    public PromptList Prompts() =>
        new([.. Enum.GetValues<PromptName>().Select(PromptView)], [.. ResidentFile.Sections.Select(section => section.Part)]);

    public PromptCheck CheckPrompt(PromptName name, string text)
    {
        var running = RunningPrompts();
        return new PromptCheck(
            PromptFiles.Measure(Language, running, name, text),
            PromptFiles.Check(_options.TacitHome, Language, running, name, text));
    }

    private PromptDocuments RunningPrompts() => _upkeep.PromptState.Running;

    private PromptDocumentView PromptView(PromptName name)
    {
        var (running, problems) = _upkeep.PromptState;
        return PromptFiles.View(_options.TacitHome, Language, running, name, problems.GetValueOrDefault(name));
    }

    public PromptName PromptNamed(string name)
    {
        foreach (var candidate in Enum.GetValues<PromptName>())
        {
            if (string.Equals(candidate.ToString(), name, StringComparison.OrdinalIgnoreCase) && name == name.ToLowerInvariant())
                return candidate;
        }
        throw new TacitException(TacitError.PromptUnknown, RequestMessages.PromptUnknown.Format(Language, name));
    }

    public async Task<PromptSaved> SavePromptAsync(PromptName name, string? hash, string text, CancellationToken cancellationToken = default)
    {
        using var hold = await _gate.WriteAsync(cancellationToken);
        var path = PromptFiles.PathOf(_options.TacitHome, name);
        var current = PromptView(name);
        if (current.Hash != hash)
            throw new TacitException(TacitError.PromptChanged, RequestMessages.PromptChanged.Format(Language, Path.GetFileName(path)));

        var content = text.ReplaceLineEndings("\n");
        RefuseUnless(name, content);
        Directory.CreateDirectory(PromptFiles.Folder(_options.TacitHome));
        ConfigWriter.Replace(path, content);
        return Applied(name);
    }

    public async Task<PromptSaved> RestorePromptDefaultAsync(PromptName name, CancellationToken cancellationToken = default)
    {
        using var hold = await _gate.WriteAsync(cancellationToken);
        var path = PromptFiles.PathOf(_options.TacitHome, name);
        if (!File.Exists(path))
            return new PromptSaved(PromptView(name), []);

        RefuseUnless(name, PromptFiles.DefaultText(name));
        File.Delete(path);
        return Applied(name);
    }

    private PromptSaved Applied(PromptName name)
    {
        // The resident blocks show resident.md, so a change to it renders them now, and what went wrong is returned.
        var notices = _upkeep.RefreshNow(Refresh.Prompts | (name == PromptName.Resident ? Refresh.Resident : Refresh.None));
        return new PromptSaved(PromptView(name), notices);
    }

    private void RefuseUnless(PromptName name, string text)
    {
        var refusals = PromptFiles.Check(_options.TacitHome, Language, RunningPrompts(), name, text);
        if (refusals.Count == 0)
            return;
        var file = Path.GetFileName(PromptFiles.PathOf(_options.TacitHome, name));
        throw new TacitException(TacitError.PromptRejected, string.Join(" ", refusals))
        {
            Problems = [.. refusals.Select(refusal => new ConfigProblem(file, refusal))],
        };
    }

    public ConfigView ConfigView()
    {
        var path = ConfigFilePath;
        var text = File.ReadAllText(path);
        var loaded = ConfigLoader.Read(_options, path, text);
        return new ConfigView(
            ContentHash.Of(text),
            WithoutSecrets(ConfigFile.From(loaded)),
            WithoutSecrets(ConfigFile.From(_config())),
            ConfigSchema.Defaults(_options),
            ConfigSchema.Keys,
            ConfigSchema.SecretStates(loaded, _options));
    }

    public Task<ConfigSaved> SaveConfigAsync(
        ConfigFile file, string hash, IReadOnlyDictionary<string, string?>? secrets = null, CancellationToken cancellationToken = default) =>
        _runner.RunAsync("config", _ => Task.FromResult(SaveConfigCore(file, hash, secrets ?? new Dictionary<string, string?>())), cancellationToken);

    private ConfigSaved SaveConfigCore(ConfigFile file, string hash, IReadOnlyDictionary<string, string?> secrets)
    {
        var path = ConfigFilePath;
        var current = File.ReadAllText(path);
        if (ContentHash.Of(current) != hash)
            throw new TacitException(TacitError.ConfigChanged, RequestMessages.ConfigChanged.In(Language));

        var held = ConfigLoader.Read(_options, path, current);
        var unknown = secrets.Keys.Where(key => ConfigKeys.Secrets.All(secret => secret.Path != key)).ToList();
        if (unknown.Count > 0)
        {
            var refused = unknown.Select(key => new ConfigProblem(key, RequestMessages.NotASecretKey.In(Language))).ToList();
            throw new TacitException(TacitError.ConfigRejected, string.Join(" ", refused.Select(problem => problem.Message))) { Problems = refused };
        }

        var kept = ConfigFile.From(held);
        var withSecrets = ConfigKeys.Secrets.Aggregate(
            file, (result, secret) => result.WithSecret(secret, secrets.TryGetValue(secret.Path, out var value) ? value : kept.ValueAt(secret)));
        var content = ConfigWriter.Render(withSecrets, _options);
        TacitConfig saved;
        try
        {
            saved = ConfigLoader.Read(_options, path, content);
        }
        catch (TacitException e) when (e.Error == TacitError.ConfigInvalid)
        {
            throw new TacitException(TacitError.ConfigRejected, e.Message, e) { Problems = e.Problems };
        }

        var (before, after) = (ConfigFile.From(held), ConfigFile.From(saved));
        var problems = ConfigKeys.ReadOnly
            .Where(key => before.ValueAt(key) != after.ValueAt(key))
            .Select(key => new ConfigProblem(key.Path, RequestMessages.ConfigReadOnly.In(Language)))
            .ToList();
        if (saved.ExtraAddress is not null && !_access.PasswordSet)
            problems.Add(new ConfigProblem(ConfigKeys.Host.Path, RequestMessages.ConfigExtraNeedsPassword.In(Language)));
        if (problems.Count > 0)
            throw new TacitException(TacitError.ConfigRejected, string.Join(" ", problems.Select(problem => problem.Message))) { Problems = problems };

        ConfigWriter.Replace(path, content);
        IReadOnlyList<RestartChange> restart;
        try
        {
            restart = _reload();
        }
        catch
        {
            ConfigWriter.Replace(path, current);
            throw;
        }

        return new ConfigSaved(ContentHash.Of(content), restart);
    }

    private string ConfigFilePath => Path.Combine(_options.TacitHome, "config.yaml");

    private static ConfigFile WithoutSecrets(ConfigFile file) =>
        ConfigKeys.Secrets.Aggregate(file, (result, secret) => result.WithSecret(secret, null));

    public BindingList Bindings() => new(BindingChecks.Produce(_options, Language).Items, McpServer.On(_config().Port));

    public BindingDone Connect(ConnectRequest request)
    {
        lock (_upkeep.RenderLock)
            return BindingDone.From(ClientName.Normalize(request.Client), Binder.Connect(_options, request));
    }

    public BindingDone Disconnect(string client)
    {
        lock (_upkeep.RenderLock)
            return BindingDone.From(ClientName.Normalize(client), Binder.Disconnect(_options, client));
    }
}
