using OpenNest.Geometry;
using OpenNest.Mcp;
using OpenNest.Mcp.Tools;

namespace OpenNest.FrontEnd.Tests;

/// <summary>
/// fill_plate's three regions (whole plate, area, remnants) and inspect_plate's optional sections,
/// each of which replaced a tool of its own.
/// </summary>
public sealed class McpFillAndInspectToolsTests
{
    private static NestSession Session(double width = 48, double length = 48)
    {
        var session = new NestSession();
        new InputTools(session).CreateDrawing("square", "rectangle", 4, 4);
        new SetupTools(session).CreatePlate(width, length, partSpacing: 0.5);
        return session;
    }

    [Fact]
    public void FillWithoutARegionFillsTheWholePlate()
    {
        var session = Session();

        var response = new NestingTools(session).FillPlate(0, "square", 6);

        Assert.StartsWith("Fill plate 0 with 'square' (Lattice): success", response);
        Assert.Contains("Parts added: 6", response);
        Assert.Equal(6, session.GetPlate(0)!.Parts.Count);
    }

    [Fact]
    public void FillWithAnAreaFillsOnlyThatRectangle()
    {
        var session = Session();
        var area = new FillAreaInput { X = 0, Y = 0, Width = 10, Length = 10 };

        var response = new NestingTools(session).FillPlate(0, "square", area: area);

        Assert.StartsWith("Fill area (0.0,0.0 10.0x10.0) on plate 0 with 'square' (Lattice): success", response);
        var parts = session.GetPlate(0)!.Parts;
        Assert.NotEmpty(parts);
        Assert.All(parts, part =>
        {
            var box = part.BoundingBox;
            Assert.True(box.Right <= 10 + 1e-6 && box.Top <= 10 + 1e-6, $"part outside the area: {box}");
        });
    }

    [Fact]
    public void FillWithRemnantsFillsEachEmptyRegion()
    {
        var session = Session();
        var tools = new NestingTools(session);
        tools.FillPlate(0, "square", 1);
        var before = session.GetPlate(0)!.Parts.Count;

        var response = tools.FillPlate(0, "square", 2, remnants: true);

        Assert.Matches(@"^Found \d+ remnant area\(s\) on plate 0", response);
        Assert.Contains("Total parts added:", response);
        Assert.True(session.GetPlate(0)!.Parts.Count > before);
    }

    [Fact]
    public void FillWithRemnantsOnAnEmptyPlateReportsTheWholeSheetAsOneRemnant()
    {
        var session = Session();

        var response = new NestingTools(session).FillPlate(0, "square", 3, remnants: true);

        Assert.StartsWith("Found 1 remnant area(s) on plate 0", response);
        Assert.Equal(3, session.GetPlate(0)!.Parts.Count);
    }

    [Fact]
    public void FillRefusesAreaCombinedWithRemnantsAndPlacesNothing()
    {
        var session = Session();
        var area = new FillAreaInput { Width = 10, Length = 10 };

        var response = new NestingTools(session).FillPlate(0, "square", area: area, remnants: true);

        Assert.Equal("Error: give either area or remnants, not both. Nothing committed.", response);
        Assert.Empty(session.GetPlate(0)!.Parts);
    }

    [Fact]
    public void EveryFillRegionRefusesAWholeJobEngineAndAnOutlinedSheet()
    {
        var session = Session();
        var tools = new NestingTools(session);
        var area = new FillAreaInput { Width = 10, Length = 10 };

        Assert.Contains("is a whole-job engine", tools.FillPlate(0, "square", engine: "Irregular"));
        Assert.Contains("is a whole-job engine", tools.FillPlate(0, "square", engine: "Irregular", area: area));
        Assert.Contains("is a whole-job engine", tools.FillPlate(0, "square", engine: "Irregular", remnants: true));

        session.GetPlate(0)!.Outline = new SheetOutline(new[]
        {
            new Vector(0, 0), new Vector(48, 0), new Vector(48, 24),
            new Vector(24, 24), new Vector(24, 48), new Vector(0, 48),
        });
        Assert.StartsWith("Error: Fill strategies need a rectangular sheet", tools.FillPlate(0, "square", area: area));
        Assert.StartsWith("Error: Fill strategies need a rectangular sheet", tools.FillPlate(0, "square", remnants: true));
        Assert.Empty(session.GetPlate(0)!.Parts);
    }

    [Fact]
    public void FillReportsAMissingPlateOrDrawingForEveryRegion()
    {
        var tools = new NestingTools(Session());
        var area = new FillAreaInput { Width = 10, Length = 10 };

        Assert.Equal("Error: plate 5 not found", tools.FillPlate(5, "square", area: area));
        Assert.Equal("Error: plate 5 not found", tools.FillPlate(5, "square", remnants: true));
        Assert.Equal("Error: drawing 'nope' not found", tools.FillPlate(0, "nope", area: area));
        Assert.Equal("Error: drawing 'nope' not found", tools.FillPlate(0, "nope", remnants: true));
    }

    private static NestSession Overlapping()
    {
        var session = Session();
        var drawing = session.GetDrawing("square")!;
        var plate = session.GetPlate(0)!;
        plate.Parts.Add(new Part(drawing));
        plate.Parts.Add(new Part(drawing));
        plate.Parts.Add(new Part(drawing, new Vector(20, 20)));
        return session;
    }

    [Fact]
    public void InspectReturnsOnlyThePlateInfoByDefault()
    {
        var response = new InspectionTools(Overlapping()).InspectPlate(0);

        Assert.StartsWith("Plate 0:", response);
        Assert.Contains("Size: 48.0 x 48.0", response);
        Assert.Contains("Parts: 3", response);
        Assert.Contains("square: 3", response);
        Assert.DoesNotContain("showing up to", response);
        Assert.DoesNotContain("overlap", response);
    }

    [Fact]
    public void InspectAddsThePartsListUpToMaxParts()
    {
        var tools = new InspectionTools(Overlapping());

        var all = tools.InspectPlate(0, includeParts: true);
        Assert.Contains("Plate 0: 3 parts (showing up to 50)", all);
        Assert.Contains("[2] square: loc=(20.00,20.00)", all);
        Assert.DoesNotContain("overlap", all);

        var limited = tools.InspectPlate(0, includeParts: true, maxParts: 1);
        Assert.Contains("[0] square:", limited);
        Assert.DoesNotContain("[1] square:", limited);
        Assert.Contains("... and 2 more", limited);

        Assert.DoesNotContain("[0] square:", tools.InspectPlate(0, maxParts: 1));
    }

    [Fact]
    public void InspectAddsTheOverlapReport()
    {
        var response = new InspectionTools(Overlapping()).InspectPlate(0, checkOverlaps: true);

        Assert.StartsWith("Plate 0:", response);
        Assert.Contains("Plate 0: 1 overlapping pair(s) detected!", response);
        Assert.Contains("Part 0 overlaps part 1", response);
        Assert.DoesNotContain("showing up to", response);
    }

    [Fact]
    public void InspectWithBothSectionsListsPartsThenOverlaps()
    {
        var response = new InspectionTools(Overlapping()).InspectPlate(0, includeParts: true, checkOverlaps: true);

        var info = response.IndexOf("Utilization:", StringComparison.Ordinal);
        var parts = response.IndexOf("showing up to", StringComparison.Ordinal);
        var overlaps = response.IndexOf("overlapping pair(s) detected!", StringComparison.Ordinal);
        Assert.True(info >= 0 && info < parts && parts < overlaps, response);
    }

    [Fact]
    public void InspectOfAnEmptyPlateKeepsTheOldSectionMessages()
    {
        var response = new InspectionTools(Session()).InspectPlate(0, includeParts: true, checkOverlaps: true);

        Assert.Contains("Parts: 0", response);
        Assert.Contains("Plate 0 has no parts" + Environment.NewLine, response);
        Assert.Contains("Plate 0: no overlaps possible (fewer than 2 parts)", response);
    }

    [Fact]
    public void InspectReportsAMissingPlateOnce()
    {
        Assert.Equal(
            "Error: plate 3 not found",
            new InspectionTools(Session()).InspectPlate(3, includeParts: true, checkOverlaps: true));
    }
}
