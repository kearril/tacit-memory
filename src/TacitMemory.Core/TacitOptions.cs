using TacitMemory.Core.Configuration;

namespace TacitMemory.Core;

internal sealed record TacitOptions
{
    public required string TacitHome { get; init; }

    public required string UserHome { get; init; }

    public TimeProvider Time { get; init; } = TimeProvider.System;

    public string HostName { get; init; } = Environment.MachineName;

    public IReadOnlyDictionary<string, string> Secrets { get; init; } = new Dictionary<string, string>();

    internal Uri LatestReleaseAddress { get; init; } = Updates.ReleaseCheck.GitHubLatest;

    /// <summary>The built web interface the service serves under /ui: the web folder beside the executable.</summary>
    internal string WebRoot { get; init; } = Path.Combine(AppContext.BaseDirectory, "web");

    public static TacitOptions FromEnvironment()
    {
        var userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var tacitHome = Environment.GetEnvironmentVariable("TACIT_HOME");
        return new TacitOptions
        {
            TacitHome = string.IsNullOrWhiteSpace(tacitHome) ? Path.Combine(userHome, ".tacit") : Path.GetFullPath(tacitHome),
            UserHome = userHome,
            Secrets = new[] { Settings.SettingsLoader.EmbeddingKeyVariable, Settings.SettingsLoader.DecisionKeyVariable }
                .Select(name => (Name: name, Value: Environment.GetEnvironmentVariable(name)))
                .Where(variable => !string.IsNullOrWhiteSpace(variable.Value))
                .ToDictionary(variable => variable.Name, variable => variable.Value!),
        };
    }
}
