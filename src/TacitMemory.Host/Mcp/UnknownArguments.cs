using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace TacitMemory.Host.Mcp;

// The MCP SDK drops undeclared arguments during parameter binding, so inspect the raw call against the schema.
internal static class UnknownArguments
{
    public static IReadOnlyList<string> Of(RequestContext<CallToolRequestParams> request)
    {
        var given = request.Params?.Arguments;
        if (given is null || given.Count == 0)
            return [];

        var declared = DeclaredNames(request.MatchedPrimitive as McpServerTool ?? throw new InvalidOperationException("The call matched no tool."));
        return given.Keys.Where(name => !declared.Contains(name)).ToList();
    }

    private static HashSet<string> DeclaredNames(McpServerTool tool) =>
        tool.ProtocolTool.InputSchema.TryGetProperty("properties", out var properties)
            ? properties.EnumerateObject().Select(property => property.Name).ToHashSet()
            : [];
}
