using TacitMemory.Core;
using TacitMemory.Host.Mcp;

namespace TacitMemory.Host.Tests;

public sealed class ToolCatalogTests
{
    private static LimitsConfig Limits(int minAliases = 2) => new(3000, new PageLimits(minAliases));

    [Fact]
    public void Catalog_describes_all_tools_with_types_credential_rule_and_no_removed_limits()
    {
        var tools = ToolCatalog.Describe(Limits()).ToDictionary(tool => tool.Name);

        Assert.Equal(["recall", "write_page", "write_persona", "write_recent"], tools.Keys.Order());
        foreach (var tool in tools.Values)
        {
            Assert.False(string.IsNullOrWhiteSpace(tool.Description), tool.Name);
            Assert.NotEmpty(tool.Parameters);
            Assert.DoesNotContain('{', tool.Description);
            Assert.All(tool.Parameters, p =>
            {
                Assert.False(string.IsNullOrWhiteSpace(p.Description), $"{tool.Name}.{p.Name}");
                Assert.DoesNotMatch(@"\d+ characters", p.Description);
                Assert.DoesNotContain("CancellationToken", p.Type);
            });
        }

        foreach (var name in new[] { "write_recent", "write_persona" })
        {
            Assert.DoesNotMatch(@"\d+ characters", tools[name].Description);
            Assert.DoesNotMatch(@"at most \d+", tools[name].Description);
            Assert.DoesNotMatch(@"\d+ entries", tools[name].Description);
        }

        foreach (var name in new[] { "write_page", "write_recent", "write_persona" })
        {
            Assert.Contains("never its value", tools[name].Description);
            Assert.DoesNotContain("never store one", tools[name].Description);
        }

        Assert.Contains(tools["write_page"].Parameters, p => p.Name == "op" && p.Type == "string");
        Assert.Contains(tools["write_page"].Parameters, p => p.Name == "aliases" && p.Type == "string[]");
        Assert.Contains(tools["write_persona"].Parameters, p => p.Name == "confirm_no_secret" && p.Type == "bool");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void Configured_min_aliases_fills_description(int minAliases)
    {
        var tools = ToolCatalog.Describe(Limits(minAliases)).ToDictionary(tool => tool.Name);
        var aliasesDescription = tools["write_page"].Parameters.Single(p => p.Name == "aliases").Description;

        Assert.Contains($"At least {minAliases}.", aliasesDescription);
        Assert.All(tools.Values, tool => Assert.DoesNotContain('{', tool.Description));
    }
}
