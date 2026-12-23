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

    // Library and server-nest tools say what they act on, so they cannot be read as session tools.
    [Theory]
    [InlineData("import_dxf", "import_drawing")]
    [InlineData("search_drawings", "search_library_drawings")]
    [InlineData("get_drawing", "get_library_drawing")]
    [InlineData("update_drawing", "update_library_drawing")]
    [InlineData("add_drawing", "add_library_drawing")]
    [InlineData("nest_summary", "get_server_nest")]
    [InlineData("renest_nest", "renest_server_nest")]
    public void RenamedToolIsRegisteredOnceUnderItsNewName(string oldName, string newName)
    {
        var names = RegisteredToolNames();

        Assert.Single(names, name => name == newName);
        Assert.DoesNotContain(oldName, names);
    }

    // update_nest was the server tool's name once; it now changes the session's nest, as load_nest and save_nest do.
    [Fact]
    public void UpdateNestIsTheSessionToolAndUpdateServerNestTheServers()
    {
        var names = RegisteredToolNames();

        Assert.Single(names, name => name == "update_nest");
        Assert.Single(names, name => name == "update_server_nest");
    }
}
