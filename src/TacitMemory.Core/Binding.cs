namespace TacitMemory.Core;

public sealed record ConnectRequest(string Client, string ContextFile, string SkillsFolder);

public sealed record BindingResult(
    string ContextFile,
    Uri? Endpoint,
    IReadOnlyList<string> Before,
    IReadOnlyList<string> EndpointBlock,
    IReadOnlyList<string> After,
    IReadOnlyList<string> CreatedFolders)
{
    public string Report => string.Join(Environment.NewLine, Before.Concat(EndpointBlock).Concat(After));
}

public sealed record BindingDone(string Client, IReadOnlyList<string> Lines, McpServer? Mcp, IReadOnlyList<string> CreatedFolders)
{
    internal static BindingDone From(string client, BindingResult result) =>
        new(
            client,
            [.. result.Before, .. result.After],
            result.Endpoint is null ? null : new McpServer(result.Endpoint, McpServer.StreamableHttp, McpServer.SuggestedName),
            result.CreatedFolders);
}

public sealed record McpServer(Uri Url, string Transport, string Name)
{
    internal const string StreamableHttp = "Streamable HTTP";
    internal const string SuggestedName = "tacit";

    internal static McpServer On(int port) => new(new Uri($"http://127.0.0.1:{port}/mcp"), StreamableHttp, SuggestedName);
}

public sealed record BindingList(IReadOnlyList<BindingCheck> Items, McpServer Mcp);

public enum BlockState
{
    Written,
    Unchanged,

    FileMissing,

    MarkersBroken,

    FileNotUtf8,

    PersonaUnreadable,
}

public sealed record BlockRender(string ContextFile, BlockState State, string Message);
