namespace TacitMemory.Core;

public sealed record ToolResult(string Text, bool IsError, bool Written = false);

public sealed record RecallRequest
{
    public string? Query { get; init; }

    public string? Page { get; init; }

    public string? Workstream { get; init; }

    public string? From { get; init; }

    public string? To { get; init; }

    public string? Kind { get; init; }

    public string? Domain { get; init; }

    public IReadOnlyList<string>? UnknownParameters { get; init; }
}

public sealed record PageSectionInput(string Name, string Body);

public sealed record WritePageRequest
{
    public string? Op { get; init; }

    public string? Page { get; init; }

    public string? Title { get; init; }

    public string? Type { get; init; }

    public IReadOnlyList<string>? Aliases { get; init; }

    public IReadOnlyList<PageSectionInput>? Sections { get; init; }

    public IReadOnlyList<string>? Related { get; init; }

    public IReadOnlyList<string>? Supersedes { get; init; }

    public string? Section { get; init; }

    public string? Body { get; init; }

    public string? Hash { get; init; }

    public IReadOnlyList<string>? AddAliases { get; init; }

    public bool? ConfirmNoSecret { get; init; }

    public IReadOnlyList<string>? UnknownParameters { get; init; }
}

public sealed record WriteRecentRequest
{
    public string? Text { get; init; }

    public string? Workstream { get; init; }

    public string? Source { get; init; }

    public string? Replaces { get; init; }

    public bool? ConfirmNoSecret { get; init; }

    public IReadOnlyList<string>? UnknownParameters { get; init; }
}

public sealed record WritePersonaRequest
{
    public string? Op { get; init; }

    public string? Section { get; init; }

    public string? Text { get; init; }

    public string? Source { get; init; }

    public string? Hash { get; init; }

    public string? Scope { get; init; }

    public string? Trigger { get; init; }

    public bool? ConfirmNoSecret { get; init; }

    public IReadOnlyList<string>? UnknownParameters { get; init; }
}

public sealed record ToolDescription(string Name, string Description, IReadOnlyList<ParameterDescription> Parameters);

public sealed record ParameterDescription(string Name, string Type, string Description);
