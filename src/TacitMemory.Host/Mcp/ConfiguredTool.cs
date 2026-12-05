using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using TacitMemory.Core;

namespace TacitMemory.Host.Mcp;

internal sealed class ConfiguredTool(McpServerTool inner, LimitsConfig limits) : DelegatingMcpServerTool(inner)
{
    private readonly Tool _protocolTool = Filled(inner.ProtocolTool, limits);

    public override Tool ProtocolTool => _protocolTool;

    private static Tool Filled(Tool tool, LimitsConfig limits)
    {
        var contract = McpJsonUtilities.DefaultOptions.For<Tool>();
        return JsonSerializer.Deserialize(ToolCatalog.Fill(JsonSerializer.Serialize(tool, contract), limits), contract)!;
    }
}
