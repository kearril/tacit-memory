using System.Net;

namespace TacitMemory.Core.Settings;

/// <summary>A client of this machine: its context file gets the managed block; its sessions, when given, are captured.</summary>
internal sealed record ClientSettings(string Name, string ContextFile, string? SessionsDir, string? Format);

/// <summary>
/// The v2 config.yaml of one machine, with defaults filled in and paths made absolute. Remotes are not here: each
/// repository's own git origin is the only source.
/// </summary>
internal sealed record TacitSettings
{
    public required string TacitHome { get; init; }

    public required int Port { get; init; }

    public IPAddress? ExtraAddress { get; init; }

    public IReadOnlyList<string> AllowedHosts { get; init; } = [];

    public required MachineConfig Machine { get; init; }

    public required string MemoryPath { get; init; }

    public required string RawPath { get; init; }

    public required int ScanMinutes { get; init; }

    public required int IdleMinutes { get; init; }

    public required int PullMinutes { get; init; }

    public required IReadOnlyList<ClientSettings> Clients { get; init; }

    public required ModelConfig Embedding { get; init; }

    public required ModelConfig Decision { get; init; }

    public required int TopK { get; init; }

    public required double AbstainThreshold { get; init; }

    public string IndexPath => Path.Combine(TacitHome, "cache", "index.db");

    public string StatePath => Path.Combine(TacitHome, "state");

    public string LogsPath => Path.Combine(TacitHome, "logs");
}
