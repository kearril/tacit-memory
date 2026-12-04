namespace TacitMemory.Core;

public sealed record InitRequest
{
    public MemoryLanguage? Language { get; init; }

    public Func<MemoryLanguage>? AskLanguage { get; init; }

    public string? MemoryPath { get; init; }

    public string? Remote { get; init; }
}

public sealed record InitResult
{
    public required MemoryLanguage Language { get; init; }

    public required string MemoryPath { get; init; }

    public required bool RepositoryCreated { get; init; }

    public required IReadOnlyList<string> Created { get; init; }

    public required IReadOnlyList<string> Existing { get; init; }

    public required string Report { get; init; }
}
