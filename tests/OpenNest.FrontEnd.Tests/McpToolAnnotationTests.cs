using System.Reflection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using OpenNest.Mcp;

namespace OpenNest.FrontEnd.Tests;

/// <summary>
/// The annotations every tool publishes in <c>tools/list</c>, read from the tool the SDK builds for
/// its method, as <c>WithToolsFromAssembly</c> does. A hint the attribute does not set is null
/// there (the attribute's own getters would answer with the default), so these tests tell a
/// decision from a default: a new tool must say what it is before it can be registered.
/// </summary>
public class McpToolAnnotationTests
{
    // Tools that change nothing: not the session, not a file a user keeps, not the nest server.
    private static readonly string[] ReadOnlyTools =
    [
        "check_nest",
        "estimate_nest",
        "estimate_set",
        "get_library_drawing",
        "get_release",
        "get_server_nest",
        "get_set",
        "inspect_plate",
        "list_machines",
        "plan_release",
        "read_bom",
        "search_library_drawings",
        "search_server_nests",
        "search_sets",
    ];

    // Tools that write but only add: nothing already in the session's nest, in a file or on the
    // nest server is removed or replaced (plan_cutting replaces only its own pending proposal).
    // list_posts and compare_programs are here, not read-only, because they load and construct every
    // post processor DLL in the folder their caller names: a client must not run them unasked as a
    // harmless read.
    private static readonly string[] AdditiveTools =
    [
        "compare_programs",
        "create_drawing",
        "create_set",
        "fill_plate",
        "import_drawing",
        "list_posts",
        "pack_plate",
        "plan_cutting",
    ];

    // WithToolsFromAssembly registers non-public and static tool methods too.
    private const BindingFlags AnyMethod =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    private static List<Tool> PublishedTools() =>
        typeof(NestSession).Assembly.GetTypes()
            .Where(type => type.GetCustomAttribute<McpServerToolTypeAttribute>() != null)
            .SelectMany(type => type.GetMethods(AnyMethod))
            .Where(method => method.GetCustomAttribute<McpServerToolAttribute>() != null)
            .Select(method => McpServerTool.Create(method, _ => throw new InvalidOperationException("Listed, never called.")))
            .Select(tool => tool.ProtocolTool)
            .ToList();

    private static string[] Names(IEnumerable<Tool> tools) =>
        tools.Select(tool => tool.Name).OrderBy(name => name, StringComparer.Ordinal).ToArray();

    [Fact]
    public void EveryToolSetsEveryHintAndATitle()
    {
        var tools = PublishedTools();

        Assert.NotEmpty(tools);
        var undecided = tools
            .Where(tool => tool.Annotations is not
            {
                ReadOnlyHint: not null,
                DestructiveHint: not null,
                IdempotentHint: not null,
                OpenWorldHint: not null,
            }
                || string.IsNullOrWhiteSpace(tool.Annotations.Title))
            .ToList();

        // Set ReadOnly, Destructive, Idempotent, OpenWorld and Title on the tool's [McpServerTool].
        Assert.Empty(Names(undecided));
    }

    [Fact]
    public void ReadOnlyToolsAreExactlyTheListedOnes()
    {
        var readOnly = PublishedTools().Where(tool => tool.Annotations?.ReadOnlyHint == true).ToList();

        // A new read-only tool is added to ReadOnlyTools once its code is known to change nothing.
        Assert.Equal(ReadOnlyTools, Names(readOnly));
        Assert.All(readOnly, tool =>
        {
            Assert.False(tool.Annotations!.DestructiveHint);
            Assert.True(tool.Annotations.IdempotentHint);
        });
    }

    [Fact]
    public void WritingToolsThatOnlyAddAreExactlyTheListedOnes()
    {
        var additive = PublishedTools()
            .Where(tool => tool.Annotations is { ReadOnlyHint: false, DestructiveHint: false });

        // Every other writing tool can remove or replace something and says so (Destructive).
        Assert.Equal(AdditiveTools, Names(additive));
    }

    // A tool that can save is a writing tool even when a call only reports: hints describe the tool,
    // not one call's arguments, and a client must not run the saving call unasked.
    [Theory]
    [InlineData("renest_server_nest", false)]
    [InlineData("update_server_nest_drawings", true)]
    public void AToolWithADryRunIsStillDestructive(string name, bool idempotent)
    {
        var tool = Assert.Single(PublishedTools(), tool => tool.Name == name);

        Assert.False(tool.Annotations!.ReadOnlyHint);
        Assert.True(tool.Annotations.DestructiveHint);
        Assert.Equal(idempotent, tool.Annotations.IdempotentHint);
    }

    [Fact]
    public void NoToolReachesBeyondTheSessionLocalFilesAndTheShopsOwnServers()
    {
        // The nest server and MaterialLedger are the one configured, shop-owned pair: a closed domain.
        // A tool that follows a caller's URL or searches the web is open-world and is listed here.
        Assert.Empty(Names(PublishedTools().Where(tool => tool.Annotations?.OpenWorldHint != false)));
    }
}
