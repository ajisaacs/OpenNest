using System.Reflection;
using ModelContextProtocol.Server;
using OpenNest.Mcp;

namespace OpenNest.FrontEnd.Tests;

/// <summary>The tool names the MCP server registers by scanning its assembly, as Program.cs does.</summary>
public class McpToolRegistrationTests
{
    private static List<string> RegisteredToolNames() =>
        typeof(NestSession).Assembly.GetTypes()
            .Where(type => type.GetCustomAttribute<McpServerToolTypeAttribute>() != null)
            .SelectMany(type => type.GetMethods())
            .Select(method => method.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .OfType<string>()
            .ToList();

    [Fact]
    public void TestEngineIsRegisteredOnlyInDebugBuilds()
    {
        // The test project and the MCP project build in the same configuration.
#if DEBUG
        Assert.Contains("test_engine", RegisteredToolNames());
#else
        Assert.DoesNotContain("test_engine", RegisteredToolNames());
#endif
    }

    [Fact]
    public void MergedFillAndInspectToolsReplaceTheOldOnes()
    {
        var names = RegisteredToolNames();

        Assert.Contains("fill_plate", names);
        Assert.Contains("inspect_plate", names);
        foreach (var removed in new[] { "fill_area", "fill_remnants", "get_plate_info", "get_parts", "check_overlaps" })
            Assert.DoesNotContain(removed, names);
        Assert.Equal(names.Count, names.Distinct().Count());
    }

    [Fact]
    public void LoadNestIsTheOneToolThatLoadsANestFromAFileOrTheServer()
    {
        var names = RegisteredToolNames();

        Assert.Single(names, name => name == "load_nest");
        Assert.DoesNotContain("open_nest", names);
    }
}
