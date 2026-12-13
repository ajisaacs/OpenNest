using System.Reflection;
using System.Text.Json;
using ModelContextProtocol.Server;
using OpenNest.Geometry;
using OpenNest.Mcp;
using OpenNest.Mcp.Tools;

namespace OpenNest.FrontEnd.Tests;

/// <summary>
/// The input conventions the MCP tools share: camelCase parameters, drawing lists as arrays of
/// objects, the feeds as one object, and the schema each publishes for them.
/// </summary>
[Collection("FrontEndRegistry")]
public class McpToolInputTests
{
    private const string CommaName = "Bracket, left";

    private static Drawing Rectangle(string name, double width, double length)
    {
        var shape = new Shape();
        shape.Entities.Add(new Line(new Vector(0, 0), new Vector(width, 0)));
        shape.Entities.Add(new Line(new Vector(width, 0), new Vector(width, length)));
        shape.Entities.Add(new Line(new Vector(width, length), new Vector(0, length)));
        shape.Entities.Add(new Line(new Vector(0, length), new Vector(0, 0)));
        return new Drawing(name, OpenNest.Converters.ConvertGeometry.ToProgram(shape));
    }

    private static NestSession Session()
    {
        var session = new NestSession();
        session.Nest.Drawings.Add(Rectangle("A", 2, 2));
        session.Nest.Drawings.Add(Rectangle(CommaName, 2, 2));
        session.Nest.Plates.Add(new Plate(10, 10) { PartSpacing = 0.25, Quantity = 1 });
        return session;
    }

    private static int Count(NestSession session, string drawing) =>
        session.AllPlates().Sum(plate => plate.Quantity * plate.Parts.Count(part => part.BaseDrawing.Name == drawing));

    [Fact]
    public void PackPlacesADrawingWhoseNameHasAComma()
    {
        var session = Session();

        var text = new NestingTools(session).PackPlate(0, McpItems.Of((CommaName, 3), ("A", 1)));

        Assert.Contains($"[0] {CommaName}: requested=3, placed=3, remaining=0", text);
        Assert.Contains("[1] A: requested=1, placed=1, remaining=0", text);
        Assert.Equal(3, Count(session, CommaName));
        Assert.Equal(1, Count(session, "A"));
    }

    [Fact]
    public void AutoNestToolsPlaceADrawingWhoseNameHasAComma()
    {
        var onePlate = Session();
        var plateText = new NestingTools(onePlate).AutoNestPlate(0, McpItems.Of((CommaName, 2)), "Rectangles");
        Assert.Contains($"[0] {CommaName}: requested=2, placed=2, remaining=0", plateText);
        Assert.Equal(2, Count(onePlate, CommaName));

        var job = Session();
        var jobText = new NestingTools(job).AutoNestJob(0, McpItems.Of((CommaName, 2)), "Rectangles");
        Assert.Contains($"{CommaName}: requested=2, already=0, newly placed=2, remaining=0", jobText);
        Assert.Equal(2, Count(job, CommaName));
    }

    [Fact]
    public void AnOmittedQuantityIsOne()
    {
        var session = Session();

        var text = new NestingTools(session).PackPlate(0, [new SessionDrawingInput { Drawing = "A" }]);

        Assert.Contains("[0] A: requested=1, placed=1, remaining=0", text);
    }

    [Fact]
    public void JobQuantityIsTheSessionTotalWhilePlateQuantityIsPerCall()
    {
        var session = Session();
        session.Nest.Plates.Add(new Plate(10, 10) { PartSpacing = 0.25, Quantity = 1 });
        var tools = new NestingTools(session);

        Assert.Contains("[0] A: requested=2, placed=2, remaining=0", tools.PackPlate(0, McpItems.Of(("A", 2))));
        Assert.Contains("[0] A: requested=2, placed=2, remaining=0", tools.PackPlate(0, McpItems.Of(("A", 2))));
        Assert.Equal(4, Count(session, "A"));

        // Five in the whole session: the four already nested are subtracted and one is placed.
        Assert.Contains("A: requested=5, already=4, newly placed=1, remaining=0",
            tools.AutoNestJob(1, McpItems.Of(("A", 5)), "Rectangles"));
        Assert.Equal(5, Count(session, "A"));
    }

    [Fact]
    public void ItemsAreValidatedBeforeAnythingIsPlaced()
    {
        var session = Session();
        // A nest keeps one drawing per name as drawings join it, but a rename can still leave two alike.
        session.Nest.Drawings.Add(Rectangle("twin", 2, 2));
        var renamed = Rectangle("other", 3, 3);
        session.Nest.Drawings.Add(renamed);
        renamed.Name = "twin";
        var tools = new NestingTools(session);
        var calls = new Func<SessionDrawingInput[], string>[]
        {
            items => tools.PackPlate(0, items),
            items => tools.AutoNestPlate(0, items, "Rectangles"),
            items => tools.AutoNestJob(0, items, "Rectangles"),
        };

        foreach (var call in calls)
        {
            Assert.Equal("Error: items is required", call(null!));
            Assert.Equal("Error: items is required", call([]));
            Assert.Equal("Error: items[1] needs a drawing name", call([new SessionDrawingInput { Drawing = "A" }, new SessionDrawingInput()]));
            Assert.Equal("Error: items[0] needs a drawing name", call([null!]));
            Assert.Equal("Error: drawing 'missing' not found", call(McpItems.Of(("A", 1), ("missing", 1))));
            Assert.Equal("Error: drawing 'A,Bracket' not found", call(McpItems.Of(("A,Bracket", 1))));
            Assert.Equal("Error: ambiguous drawing name 'twin' matches multiple drawings", call(McpItems.Of(("twin", 1))));
            Assert.Equal("Error: duplicate drawing 'A' in request", call(McpItems.Of(("A", 1), ("A", 2))));
            Assert.Equal("Error: negative quantity '-2' is not supported", call(McpItems.Of(("A", 1), (CommaName, -2))));
        }
        Assert.Equal("Error: autonest quantities must be positive", calls[1](McpItems.Of(("A", 1), (CommaName, 0))));
        Assert.Equal("Error: whole-job quantities must be positive", calls[2](McpItems.Of(("A", 1), (CommaName, 0))));
        Assert.Empty(session.GetPlate(0).Parts);
    }

    private static IEnumerable<MethodInfo> ToolMethods() =>
        typeof(NestSession).Assembly.GetTypes()
            .Where(type => type.GetCustomAttribute<McpServerToolTypeAttribute>() != null)
            .SelectMany(type => type.GetMethods())
            .Where(method => method.GetCustomAttribute<McpServerToolAttribute>() != null);

    /// <summary>The input schema the server publishes for <paramref name="tool"/>, built as the SDK builds it.</summary>
    private static JsonElement Schema(string tool)
    {
        var method = ToolMethods().Single(m => m.GetCustomAttribute<McpServerToolAttribute>()!.Name == tool);
        return McpServerTool.Create(method, _ => throw new InvalidOperationException("The tool is not called.")).ProtocolTool.InputSchema;
    }

    [Fact]
    public void EveryParameterIsCamelCaseWithTheCancellationTokenLast()
    {
        foreach (var method in ToolMethods())
        {
            var parameters = method.GetParameters();
            Assert.All(parameters, parameter => Assert.Matches("^[a-z][A-Za-z0-9]*$", parameter.Name));
            var token = Array.FindIndex(parameters, parameter => parameter.ParameterType == typeof(CancellationToken));
            Assert.True(token < 0 || token == parameters.Length - 1, $"{method.Name}: CancellationToken is not last");
        }
    }

    [Theory]
    [InlineData("pack_plate", "how many to place in this call")]
    [InlineData("autonest_plate", "how many to place in this call")]
    [InlineData("autonest_job", "total wanted in the whole session")]
    public void ItemsSchemaNamesDrawingAndQuantityAndWhatQuantityCounts(string tool, string meaning)
    {
        var parameters = Schema(tool).GetProperty("properties");
        Assert.False(parameters.TryGetProperty("drawingNames", out _));
        Assert.False(parameters.TryGetProperty("quantities", out _));
        Assert.Contains("items", Schema(tool).GetProperty("required").EnumerateArray().Select(name => name.GetString()));

        var items = parameters.GetProperty("items");
        Assert.Equal("array", items.GetProperty("type").GetString());
        Assert.Contains(meaning, items.GetProperty("description").GetString());

        var item = items.GetProperty("items");
        Assert.Equal("object", item.GetProperty("type").GetString());
        var properties = item.GetProperty("properties");
        Assert.Equal(["drawing", "quantity"], properties.EnumerateObject().Select(property => property.Name));
        Assert.Contains("string", TypeNames(properties.GetProperty("drawing")));
        Assert.Contains("Exact name", properties.GetProperty("drawing").GetProperty("description").GetString());
        Assert.Equal(["integer"], TypeNames(properties.GetProperty("quantity")));
        var quantity = properties.GetProperty("quantity").GetProperty("description").GetString();
        Assert.Contains("how many to place in this call", quantity);
        Assert.Contains("the total wanted in the whole session", quantity);
    }

    [Theory]
    [InlineData("estimate_nest")]
    [InlineData("estimate_set")]
    public void FeedsSchemaDescribesEveryFeed(string tool)
    {
        var names = new[] { "feedrate", "holeFeedrate", "etchFeedrate", "rapidFeedrate", "pierceSeconds" };
        var parameters = Schema(tool).GetProperty("properties");
        Assert.All(names, name => Assert.False(parameters.TryGetProperty(name, out _)));

        var feeds = parameters.GetProperty("feeds");
        Assert.Equal("object", feeds.GetProperty("type").GetString());
        Assert.Contains("in/min or mm/s", feeds.GetProperty("description").GetString());
        Assert.Contains("rates the machine sets win", feeds.GetProperty("description").GetString());
        var properties = feeds.GetProperty("properties");
        Assert.Equal(names, properties.EnumerateObject().Select(property => property.Name));
        Assert.All(names, name =>
        {
            Assert.Contains("number", TypeNames(properties.GetProperty(name)));
            Assert.False(string.IsNullOrWhiteSpace(properties.GetProperty(name).GetProperty("description").GetString()));
        });
        Assert.Contains("seconds", properties.GetProperty("pierceSeconds").GetProperty("description").GetString());
        Assert.Contains("rapid speed wins", properties.GetProperty("rapidFeedrate").GetProperty("description").GetString());
        Assert.All(new[] { "feedrate", "holeFeedrate", "etchFeedrate", "pierceSeconds" }, name => Assert.Contains(
            "process rate wins", properties.GetProperty(name).GetProperty("description").GetString()));
    }

    private static string[] TypeNames(JsonElement schema)
    {
        var type = schema.GetProperty("type");
        return type.ValueKind == JsonValueKind.Array
            ? type.EnumerateArray().Select(name => name.GetString()!).ToArray()
            : [type.GetString()!];
    }
}
