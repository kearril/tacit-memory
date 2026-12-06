namespace TacitMemory.Core;

public sealed record ModelConfig(Uri Url, string Model, SecretValue? ApiKey, ModelProvider Provider);

public enum ModelProvider
{
    Generic,

    Cloudflare,
}

public sealed record MachineConfig(string Name, string? Description);

public enum SecretSource
{
    Environment,
    ConfigFile,
}

public sealed record SecretValue(string Value, SecretSource Source, string? InConfig)
{
    public bool WrittenInConfig => InConfig is not null;

    // Never include the secret value; config records may be printed or logged.
    public override string ToString() => $"secret from {Source}";
}
