using OpenNest.CNC;
using OpenNest.CutOffs;
using OpenNest.Geometry;
using OpenNest.IO;
using OpenNest.Mcp;
using OpenNest.Mcp.Tools;

namespace OpenNest.FrontEnd.Tests;

public class McpPlateToolsTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "opennest-mcp-plates-" + Guid.NewGuid());

    public McpPlateToolsTests() => Directory.CreateDirectory(directory);
    public void Dispose() => Directory.Delete(directory, true);

    [Fact]
    public void NegativeIndexOnLoadedNestIsNotAPlate()
    {
        var session = new NestSession { Nest = new Nest() };
        var loaded = new Plate(10, 20);
        session.Nest.Plates.Add(loaded);
        Assert.Contains("Created plate 1", new SetupTools(session).CreatePlate(30, 40));
        var created = session.Nest.Plates[1];

        Assert.Null(session.GetPlate(-1));
        Assert.Equal("Error: plate -1 not found", new SetupTools(session).ClearPlate(-1));
        Assert.Same(loaded, session.GetPlate(0));
        Assert.Same(created, session.GetPlate(1));
        Assert.Equal(30, created.Size.Width);
        Assert.Null(session.GetPlate(2));
        Assert.Equal(2, session.Nest.Plates.Count);

        // A session nothing was loaded into holds an empty nest, which created plates join.
        var fresh = new NestSession();
        Assert.Empty(fresh.Nest.Plates);
        Assert.Null(fresh.GetPlate(0));
        Assert.Contains("Created plate 0", new SetupTools(fresh).CreatePlate(30, 40));
        Assert.Null(fresh.GetPlate(-1));
        Assert.Same(Assert.Single(fresh.Nest.Plates), fresh.GetPlate(0));
        Assert.Null(fresh.GetPlate(1));
    }

    [Fact]
    public void FillOnOutlinedSheetNamesTheMcpToolsThatCanNestIt()
    {
        var session = new NestSession { Nest = new Nest("fixture") };
        session.Nest.Drawings.Add(new Drawing("square", new Program()));
        var outline = new SheetOutline(new[]
        {
            new Vector(0, 0), new Vector(96, 0), new Vector(96, 24),
            new Vector(48, 24), new Vector(48, 48), new Vector(0, 48),
        });
        var plate = new Plate(10, 10) { Outline = outline };
        session.Nest.Plates.Add(plate);

        Assert.Equal(
            "Error: Fill strategies need a rectangular sheet. Use autonest_plate or autonest_job "
                + "with engine Irregular. Nothing committed.",
            new NestingTools(session).FillPlate(0, "square"));
        Assert.Empty(plate.Parts);
    }

    private static string Delete(SetupTools tools, int index) => tools.DeletePlate(index);

    [Fact]
    public void DeleteEmptyLoadedMiddlePlateRenumbersAppendedAndPersists()
    {
        var session = new NestSession { Nest = new Nest("fixture") };
        var drawing = new Drawing("square", new Program());
        session.Nest.Drawings.Add(drawing);
        var occupied = new Plate(20, 30) { Quantity = 2 };
        occupied.Parts.Add(new Part(drawing));
        var unused = new Plate(40, 50);
        var appended = new Plate(60, 70) { PartSpacing = 1.25, Quantity = 3 };
        session.Nest.Plates.Add(occupied);
        session.Nest.Plates.Add(unused);
        session.Nest.Plates.Add(appended);
        var tools = new SetupTools(session);

        var result = Delete(tools, 1);
        Assert.Contains("Deleted plate 1", result);
        Assert.Contains("2 -> 1", result);
        Assert.Equal(new[] { occupied, appended }, session.Nest.Plates);
        Assert.Same(appended, session.GetPlate(1));
        Assert.Null(session.GetPlate(2));
        Assert.Contains("60.0 x 70.0", new InspectionTools(session).InspectPlate(1));
        Assert.Equal(2, drawing.Quantity.Nested);

        var path = Path.Combine(directory, "cleaned.nest");
        Assert.Contains("Saved nest", new InputTools(session).SaveNest(path));
        var reloaded = new NestReader(path).Read();
        // NestWriter already omits empty plates; the deletion is session cleanup,
        // and the saved file must still retain the occupied plate and its counts.
        var saved = Assert.Single(reloaded.Plates);
        Assert.Single(saved.Parts);
        Assert.Equal(20, saved.Size.Width);
        Assert.Equal(2, saved.Quantity);
        Assert.Equal(2, reloaded.Drawings.Single().Quantity.Nested);
    }

    [Fact]
    public void DeleteRefusesOccupiedCutoffAndInvalidIndicesWithoutMutation()
    {
        var session = new NestSession { Nest = new Nest("fixture") };
        var drawing = new Drawing("square", new Program());
        session.Nest.Drawings.Add(drawing);
        var occupied = new Plate(20, 30) { Quantity = 4 };
        var part = new Part(drawing);
        occupied.Parts.Add(part);
        var cutoff = new Plate(40, 50);
        var definition = new CutOff(new Vector(10, 10), CutOffAxis.Vertical);
        cutoff.CutOffs.Add(definition);
        session.Nest.Plates.Add(occupied);
        session.Nest.Plates.Add(cutoff);
        var tools = new SetupTools(session);

        Assert.Contains("occupied", Delete(tools, 0));
        Assert.Contains("cutoff", Delete(tools, 1), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not found", Delete(tools, -1));
        Assert.Contains("not found", Delete(tools, 2));
        Assert.Same(occupied, session.GetPlate(0));
        Assert.Same(cutoff, session.GetPlate(1));
        Assert.Same(part, Assert.Single(occupied.Parts));
        Assert.Same(definition, Assert.Single(cutoff.CutOffs));
        Assert.Equal(4, drawing.Quantity.Nested);
        Assert.Equal(new[] { occupied, cutoff }, session.Nest.Plates);

        // A session nothing was loaded into must also delete.
        var standalone = new NestSession();
        standalone.Nest.Plates.Add(new Plate(12, 13));
        Assert.Contains("Deleted plate 0", Delete(new SetupTools(standalone), 0));
        Assert.Empty(standalone.Nest.Plates);
    }

    [Fact]
    public void EveryToolRefusesAMissingPlateInTheSameWords()
    {
        var session = new NestSession { Nest = new Nest("fixture") };
        session.Nest.Drawings.Add(new Drawing("square", new Program()));
        session.Nest.Plates.Add(new Plate(20, 30));
        var nesting = new NestingTools(session);
        var output = new OutputTools(session);
        var items = McpItems.Of(("square", 1));
        const string missing = "Error: plate 4 not found";

        Assert.Equal(missing, new InspectionTools(session).InspectPlate(4));
        Assert.Equal(missing, new SetupTools(session).ClearPlate(4));
        Assert.Equal(missing, new CuttingTools(session).PlanCutting(4));
        Assert.Equal(missing, nesting.FillPlate(4, "square"));
        Assert.Equal(missing, nesting.FillPlate(4, "square", remnants: true));
        Assert.Equal(missing, nesting.PackPlate(4, items));
        Assert.Equal(missing, nesting.AutoNestPlate(4, items));
        Assert.Equal(missing, nesting.AutoNestJob(4, items));
        Assert.Equal(missing, output.SetPlateOutline(4));
        Assert.Equal(missing, output.ExportPlate(4, Path.Combine(directory, "none.dxf")));
        // delete_plate words its own refusal around the session's reason.
        Assert.Equal("Error: plate 4 not found; no plates changed", Delete(new SetupTools(session), 4));

        Assert.False(session.TryGetPlate(4, out var plate, out var error));
        Assert.Null(plate);
        Assert.Equal(missing, error);
        Assert.True(session.TryGetPlate(0, out plate, out error));
        Assert.Same(session.Nest.Plates[0], plate);
        Assert.Null(error);
        Assert.Single(session.Nest.Plates);
    }

    [Fact]
    public void EveryToolRefusesAMissingDrawingInTheSameWords()
    {
        var session = new NestSession { Nest = new Nest("fixture") };
        var square = new Drawing("square", new Program());
        session.Nest.Drawings.Add(square);
        session.Nest.Plates.Add(new Plate(20, 30));
        var nesting = new NestingTools(session);
        const string missing = "Error: drawing 'round' not found";

        Assert.Equal(missing, nesting.FillPlate(0, "round"));
        Assert.Equal(missing, nesting.FillPlate(0, "round", remnants: true));
        Assert.Equal(missing, nesting.PackPlate(0, McpItems.Of(("round", 1))));
        Assert.Equal(missing, new OutputTools(session).ExportDrawing("round", Path.Combine(directory, "round.dxf")));

        Assert.False(session.TryGetDrawing("round", out var drawing, out var error));
        Assert.Null(drawing);
        Assert.Equal(missing, error);
        Assert.True(session.TryGetDrawing("square", out drawing, out error));
        Assert.Same(square, drawing);
        Assert.Null(error);
    }
}
