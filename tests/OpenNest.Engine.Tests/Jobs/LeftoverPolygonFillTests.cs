using OpenNest.Clamps;
using OpenNest.CNC;
using OpenNest.CutOffs;
using OpenNest.Engine.Jobs;
using OpenNest.Engine.Jobs.Placement;
using OpenNest.Geometry;

namespace OpenNest.Engine.Tests.Jobs;

public class LeftoverPolygonFillTests
{
    private const double Spacing = 0.25;

    /// <summary>A 20 x 20 L: a 20 x 8 base with an 8 x 12 upright on its left, leaving a
    /// 12 x 12 notch at the top right inside its bounding box.</summary>
    private static Program BigL()
    {
        var program = new Program();
        program.MoveTo(0, 0);
        program.LineTo(20, 0);
        program.LineTo(20, 8);
        program.LineTo(8, 8);
        program.LineTo(8, 20);
        program.LineTo(0, 20);
        program.LineTo(0, 0);
        return program;
    }

    private static (Plate Plate, Part Occupant, Drawing Small) LPlate()
    {
        // The plate is the L's bounding box: the free rectangles offer nothing.
        var plate = new Plate(new Size(20, 20)) { PartSpacing = Spacing };
        var occupant = new Part(new Drawing("SYN-L", BigL()), new Vector(0, 0));
        plate.Parts.Add(occupant);
        return (plate, occupant, new Drawing("SYN-SMALL", TestDrawingFactory.Rectangle(4, 4)));
    }

    [Fact]
    public void LeftoverFill_PlacesPartsInTheNotchOfAnLShapedPart()
    {
        var (plate, occupant, small) = LPlate();

        var result = PlateLeftoverFill.Run(new[] { plate },
            new[] { new NestItem { Drawing = small, Quantity = 3 } }, PlateFillService.DefaultStrategy, null,
            CancellationToken.None);

        var fill = Assert.Single(result.Plates);
        Assert.Equal(3, fill.Parts.Count);
        Assert.Empty(result.Violations);
        Assert.Same(occupant, Assert.Single(plate.Parts));
        foreach (var part in fill.Parts)
        {
            // In the notch, clear of the L by the part spacing.
            Assert.True(part.BoundingBox.Left >= 8 + Spacing - 1e-6, $"left {part.BoundingBox.Left}");
            Assert.True(part.BoundingBox.Bottom >= 8 + Spacing - 1e-6, $"bottom {part.BoundingBox.Bottom}");
        }
        var requirements = new Dictionary<Drawing, (string, int)>(ReferenceEqualityComparer.Instance)
        {
            [small] = (small.Name, 3),
        };
        Assert.Empty(NestLayoutCheck.Validate(
            new List<(Plate, List<Part>)> { (plate, fill.Parts.Append(occupant).ToList()) }, requirements,
            new HashSet<Part>(new[] { occupant }, ReferenceEqualityComparer.Instance)));
    }

    [Fact]
    public void LeftoverFill_PolygonPassKeepsACutOffDropSeparated()
    {
        // The L at the origin of a 26-long sheet, and a vertical cut-off at X 21 freeing the
        // empty drop beyond it: the strip beside the L is too narrow for the rectangle pass, so
        // only the polygon pass reaches the notch, and it must keep off the separator.
        var plate = new Plate(new Size(20, 26)) { PartSpacing = Spacing };
        plate.Parts.Add(new Part(new Drawing("SYN-L", BigL()), new Vector(0, 0)));
        var separator = new CutOff(new Vector(21, 0), CutOffAxis.Vertical);
        plate.CutOffs.Add(separator);
        plate.RegenerateCutOffs(new CutOffSettings());
        Assert.Contains(CutOff.Separators(plate).Keys, part => ReferenceEquals(part.BaseDrawing, separator.Drawing));
        var small = new Drawing("SYN-SMALL", TestDrawingFactory.Rectangle(4, 4));

        var result = PlateLeftoverFill.Run(new[] { plate },
            new[] { new NestItem { Drawing = small, Quantity = 3 } }, PlateFillService.DefaultStrategy, null,
            CancellationToken.None);

        Assert.Empty(result.Violations);
        var fill = Assert.Single(result.Plates);
        Assert.Equal(3, fill.Parts.Count);
        Assert.All(fill.Parts, part => Assert.True(part.BoundingBox.Right <= 21 - Spacing + 1e-6,
            $"right {part.BoundingBox.Right}"));
        // Trimmed around the new parts, the line still frees the drop.
        plate.Parts.AddRange(fill.Parts);
        plate.RegenerateCutOffs(new CutOffSettings());
        Assert.Contains(CutOff.Separators(plate).Keys, part => ReferenceEquals(part.BaseDrawing, separator.Drawing));
    }

    [Fact]
    public void PolygonPass_TakesNoMoreThanTheNotchHolds()
    {
        var (plate, _, small) = LPlate();

        var placed = LeftoverPolygonFill.Fill(plate, new[] { new NestItem { Drawing = small, Quantity = 10 } },
            Array.Empty<Box>(), Array.Empty<Part>(), CancellationToken.None);

        // The notch less the spacing is 11.75 square: two 4 x 4 parts each way.
        Assert.Equal(4, placed.Count);
    }

    [Fact]
    public void PolygonPass_KeepsOutOfTheKeepOuts()
    {
        var (plate, _, small) = LPlate();

        var placed = LeftoverPolygonFill.Fill(plate, new[] { new NestItem { Drawing = small, Quantity = 3 } },
            new[] { new Box(10, 10, 10, 10) }, Array.Empty<Part>(), CancellationToken.None);

        Assert.Empty(placed);
    }

    [Fact]
    public void PolygonPass_KeepsClearOfPartsAlreadyAccepted()
    {
        var (plate, _, small) = LPlate();
        var accepted = new List<Part> { new(small, new Vector(15, 15)) };

        var placed = LeftoverPolygonFill.Fill(plate, new[] { new NestItem { Drawing = small, Quantity = 10 } },
            Array.Empty<Box>(), accepted, CancellationToken.None);

        // One of the notch's four spots is taken.
        Assert.Equal(3, placed.Count);
        Assert.All(placed, part => Assert.False(part.BoundingBox.Offset(Spacing - 1e-6).Intersects(
            accepted[0].BoundingBox)));
    }

    [Fact]
    public void LeftoverFill_ARepeatedPlateFillsItsNotchForEveryCopy()
    {
        var (plate, _, small) = LPlate();
        plate.Quantity = 2;

        var result = PlateLeftoverFill.Run(new[] { plate },
            new[] { new NestItem { Drawing = small, Quantity = 7 } }, PlateFillService.DefaultStrategy, null,
            CancellationToken.None);

        // Seven copies over two plates: three per plate, six in all.
        Assert.Equal(3, Assert.Single(result.Plates).Parts.Count);
        Assert.Equal(6, result.Placed()[small]);
        Assert.Empty(result.Violations);
    }

    [Fact]
    public void PolygonPass_KeepsRoundPartsOutOfAClampsCorners()
    {
        var (plate, occupant, _) = LPlate();
        plate.ClampZones.Add(new ClampZone("clamp", new Box(16, 16, 4, 4)));
        var round = new Drawing("SYN-ROUND", TestDrawingFactory.ArcPart());

        var placed = LeftoverPolygonFill.Fill(plate, new[] { new NestItem { Drawing = round, Quantity = 10 } },
            InteractiveClamps.ClearanceRectangles(plate), Array.Empty<Part>(), CancellationToken.None);

        Assert.NotEmpty(placed);
        var requirements = new Dictionary<Drawing, (string, int)>(ReferenceEqualityComparer.Instance)
        {
            [round] = (round.Name, placed.Count),
        };
        // Clear of the clamp, corners included: the layout check reports a part over it.
        Assert.Empty(NestLayoutCheck.Validate(
            new List<(Plate, List<Part>)> { (plate, placed.Append(occupant).ToList()) }, requirements,
            new HashSet<Part>(new[] { occupant }, ReferenceEqualityComparer.Instance)));
    }

    [Fact]
    public void PolygonPass_PacksAroundAPartInTheMiddleOfALongPlate()
    {
        // 40 long (X) by 20 wide (Y), a 20 x 10 block in the middle: free space with a hole.
        var plate = new Plate(new Size(20, 40)) { PartSpacing = Spacing };
        var block = new Part(new Drawing("SYN-BLOCK", TestDrawingFactory.Rectangle(20, 10)), new Vector(10, 5));
        plate.Parts.Add(block);
        var small = new Drawing("SYN-SMALL", TestDrawingFactory.Rectangle(4, 4));

        var placed = LeftoverPolygonFill.Fill(plate, new[] { new NestItem { Drawing = small, Quantity = 100 } },
            Array.Empty<Box>(), Array.Empty<Part>(), CancellationToken.None);

        // At least two columns of four at each end.
        Assert.True(placed.Count >= 16, $"placed {placed.Count}");
        Assert.All(placed, part => Assert.True(part.BoundingBox.Right <= 40 + 1e-6 && part.BoundingBox.Top <= 20 + 1e-6));
        var requirements = new Dictionary<Drawing, (string, int)>(ReferenceEqualityComparer.Instance)
        {
            [small] = (small.Name, placed.Count),
        };
        Assert.Empty(NestLayoutCheck.Validate(
            new List<(Plate, List<Part>)> { (plate, placed.Append(block).ToList()) }, requirements,
            new HashSet<Part>(new[] { block }, ReferenceEqualityComparer.Instance)));
    }
}
