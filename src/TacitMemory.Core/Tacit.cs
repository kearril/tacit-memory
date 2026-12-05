using Microsoft.Extensions.Logging;
using TacitMemory.Core.Clients;
using TacitMemory.Core.Configuration;
using TacitMemory.Core.Localization;
using TacitMemory.Core.Models;
using TacitMemory.Core.Setup;
using TacitMemory.Core.Show;
using TacitMemory.Core.Skills;
using TacitMemory.Core.Status;

namespace TacitMemory.Core;

public sealed class Tacit(TacitOptions options)
{
    public Task<InitResult> InitAsync(InitRequest request, CancellationToken cancellationToken = default) =>
        Initializer.RunAsync(options, request, cancellationToken);

    public TacitConfig LoadConfig() => ConfigLoader.Load(options);

    public TacitConfig LoadConfigFile() => ConfigLoader.Read(options);

    public ConfigFile ReadConfigFile() => ConfigFile.From(ConfigLoader.Read(options));

    public void SaveConfig(ConfigFile file)
    {
        var path = Path.Combine(options.TacitHome, "config.yaml");
        var content = ConfigWriter.Render(file, options);
        ConfigLoader.Read(options, path, content);
        ConfigWriter.Replace(path, content);
    }

    public async Task<ProbeReport> ProbeAsync(
        TacitConfig config, IReadOnlyList<ModelRole> roles, bool explicitTargets, CancellationToken cancellationToken = default)
    {
        var results = await ModelProbe.RunAsync(config, roles, options.ModelClock, cancellationToken);
        return new ProbeReport(results, ProbeLines.Build(config.Language, results, explicitTargets));
    }

    public SkillResult GenerateSkills()
    {
        var language = ConfigLoader.LanguageOf(options);
        return SkillSet.Write(options.TacitHome, PromptFiles.ReadSkill(options.TacitHome, language));
    }

    public async Task<ShowResult> ShowAsync(ShowTarget target, bool useDefault = false, CancellationToken cancellationToken = default)
    {
        if (!useDefault)
            return await Viewer.Show(options, LoadConfig(), target, cancellationToken);
        if (target is ShowTarget.Remember or ShowTarget.Consolidation)
            throw NoBuiltInText(target == ShowTarget.Remember ? "remember" : "consolidate");
        return Viewer.Default(target);
    }

    public ShowResult ShowTools(TacitConfig config, IReadOnlyList<ToolDescription> tools) =>
        Viewer.Tools(config.Language, tools);

    private TacitException NoBuiltInText(string target) =>
        new(TacitError.NoBuiltInText, Messages.NoBuiltInText.Format(ConfigLoader.LanguageOf(options), target));

    public BindingResult Connect(ConnectRequest request) => Binder.Connect(options, request);

    public BindingResult Disconnect(string client) => Binder.Disconnect(options, client);

    internal IReadOnlyList<BlockRender> RenderBlocks()
    {
        var config = LoadConfig();
        return Binder.RenderAll(options, config, config.Prompts);
    }

    public MemoryService OpenService(Action<string> notice, ILoggerFactory loggerFactory) =>
        new(options, LoadConfig(), notice, loggerFactory.CreateLogger(MemoryService.LogCategory));

    public AccessControl OpenAccess(ILoggerFactory loggerFactory) =>
        new(options, LoadConfig(), loggerFactory.CreateLogger(MemoryService.LogCategory));

    public Task<StatusReport> OfflineStatus(TacitConfig config, bool portAnsweredByOther = false, CancellationToken cancellationToken = default) =>
        StatusReporter.OfflineAsync(options, config, portAnsweredByOther, cancellationToken);

    public LooseSettings ReadLooseSettings() => ConfigLoader.ReadLoose(options);

    public StatusReport InvalidConfigStatus(TacitException error, LooseSettings settings, bool portAnsweredByOther = false) =>
        StatusReporter.InvalidConfig(options, error, settings, portAnsweredByOther);

    public string ServiceNotRunningMessage(MemoryLanguage language, int port, bool portAnsweredByOther) =>
        StatusReporter.NotRunningHint(language, port, portAnsweredByOther);
}
