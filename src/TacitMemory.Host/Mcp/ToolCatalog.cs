using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using TacitMemory.Core;

namespace TacitMemory.Host.Mcp;

public static class ToolCatalog
{
    public static IReadOnlyList<ToolDescription> Describe(LimitsConfig limits) =>
        MemberTools()
            .Select(tool => new ToolDescription(
                tool.Attribute.Name ?? tool.Method.Name,
                Fill(TextOf(tool.Method), limits),
                tool.Method.GetParameters()
                    .Where(parameter => parameter.ParameterType != typeof(CancellationToken) && parameter.ParameterType != typeof(RequestContext<CallToolRequestParams>))
                    .Select(parameter => new ParameterDescription(parameter.Name ?? "", TypeName(parameter.ParameterType), Fill(TextOf(parameter), limits)))
                    .ToList()))
            .ToList();

    internal static IReadOnlyList<McpServerTool> Tools(MemoryTools target, LimitsConfig limits) =>
        MemberTools()
            .Select(tool => (McpServerTool)new ConfiguredTool(McpServerTool.Create(tool.Method, target, new() { SerializerOptions = ArgumentJson }), limits))
            .ToList();

    // Include HostJson contracts so tool parameter deserialization avoids reflection under trimming.
    private static readonly JsonSerializerOptions ArgumentJson = new(McpJsonUtilities.DefaultOptions)
    {
        TypeInfoResolver = JsonTypeInfoResolver.Combine(HostJson.Default, McpJsonUtilities.DefaultOptions.TypeInfoResolver),
    };

    // Placeholders resolve to plain integers, so string replacement is safe on serialized tool JSON too.
    internal static string Fill(string text, LimitsConfig limits) =>
        text.Replace("{minAliases}", limits.Page.MinAliases.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);

    private static IEnumerable<(MethodInfo Method, McpServerToolAttribute Attribute)> MemberTools() =>
        typeof(MemoryTools)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(method => (Method: method, Attribute: method.GetCustomAttribute<McpServerToolAttribute>()))
            .Where(tool => tool.Attribute is not null)
            .Select(tool => (tool.Method, Attribute: tool.Attribute!));

    private static string TextOf(MemberInfo member) =>
        member.GetCustomAttribute<DescriptionAttribute>()?.Description.Trim() ?? "";

    private static string TextOf(ParameterInfo parameter) =>
        parameter.GetCustomAttribute<DescriptionAttribute>()?.Description.Trim() ?? "";

    private static string TypeName(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        if (underlying.IsArray)
            return TypeName(underlying.GetElementType()!) + "[]";
        return underlying == typeof(string) ? "string" : underlying == typeof(bool) ? "bool" : underlying.Name;
    }
}
