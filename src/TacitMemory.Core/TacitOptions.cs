using TacitMemory.Core.Configuration;
using TacitMemory.Core.Upkeep;

namespace TacitMemory.Core;

public sealed record TacitOptions
{
    public required string TacitHome { get; init; }

    public required string UserHome { get; init; }

    public TimeProvider Time { get; init; } = TimeProvider.System;

    public string HostName { get; init; } = Environment.MachineName;

    public TimeProvider? ModelTime { get; init; }

    public IReadOnlyDictionary<string, string> Secrets { get; init; } = new Dictionary<string, string>();

    internal TimeProvider ModelClock => ModelTime ?? Time;

    internal ManualSources? Sources { get; init; }

    internal DateOnly Today => DateOnly.FromDateTime(Time.GetLocalNow().DateTime);

    internal Func<Task>? BeforeBackupPack { get; init; }

    internal Uri LatestReleaseAddress { get; init; } = Updates.ReleaseCheck.GitHubLatest;

    public static TacitOptions FromEnvironment()
    {
        var userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var tacitHome = Environment.GetEnvironmentVariable("TACIT_HOME");
        return new TacitOptions
        {
            TacitHome = string.IsNullOrWhiteSpace(tacitHome) ? Path.Combine(userHome, ".tacit") : Path.GetFullPath(tacitHome),
            UserHome = userHome,
            Secrets = SecretVariables.All
                .Select(name => (Name: name, Value: Environment.GetEnvironmentVariable(name)))
                .Where(variable => !string.IsNullOrWhiteSpace(variable.Value))
                .ToDictionary(variable => variable.Name, variable => variable.Value!),
        };
    }
}
