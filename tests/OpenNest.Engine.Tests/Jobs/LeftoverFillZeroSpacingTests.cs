using Clipper2Lib;
using OpenNest.Clamps;
using OpenNest.CNC;
using OpenNest.CutOffs;
using OpenNest.Engine.Jobs;
using OpenNest.Engine.Jobs.Placement;
using OpenNest.Engine.NestingEngines.Irregular;
using OpenNest.Geometry;

namespace OpenNest.Engine.Tests.Jobs;

/// <summary>At part spacing 0 neighbors share an edge: the leftover fill puts those edges on one
/// line, and rounding never makes its layout fail the layout check.</summary>
public class LeftoverFillZeroSpacingTests
{
    private static Program Outline(params (double X, double Y)[] corners)
    {
        var program = new Program();
        program.MoveTo(corners[0].X, corners[0].Y);
        foreach (var (x, y) in corners.Skip(1).Append(corners[0]))
            program.LineTo(x, y);
        return program;
    }

    private static Drawing Rectangle(double x, double y) =>
        new($"rectangle {x} x {y}", Outline((0, 0), (x, 0), (x, y), (0, y)));

    private static Drawing Triangle(double x, double y) =>
        new("triangle", Outline((0, 0), (x, 0), (0, y)));

    /// <summary>An L whose legs are 0.3 of its sides.</summary>
    private static Drawing Angle(double x, double y) => new("angle",
        Outline((0, 0), (x, 0), (x, y * 0.3), (x * 0.3, y * 0.3), (x * 0.3, y), (0, y)));

    /// <summary>A rectangle with rounded corners.</summary>
    private static Drawing RoundedTag(double x, double y, double radius)
    {
        var program = new Program();
        program.MoveTo(radius, 0);
        program.LineTo(x - radius, 0);
        program.ArcTo(x, radius, x - radius, radius, RotationType.CCW);
        program.LineTo(x, y - radius);
        program.ArcTo(x - radius, y, x - radius, y - radius, RotationType.CCW);
        program.LineTo(radius, y);
        program.ArcTo(0, y - radius, radius, y - radius, RotationType.CCW);
        program.LineTo(0, radius);
        program.ArcTo(radius, 0, radius, radius, RotationType.CCW);
        return new Drawing("rounded", program);
    }

    private static Plate PlateWith(Size size, Drawing occupant, double edge = 0)
    {
        var plate = new Plate(size) { PartSpacing = 0, EdgeSpacing = new Spacing(edge, edge) };
        plate.Parts.Add(new Part(occupant, new Vector(edge, edge)));
        return plate;
    }

    /// <summary>A 12 x 24 sheet whose left half already holds a grid of tags.</summary>
    private static Plate HalfFullSheet(Drawing tag, double x, double y)
    {
        var plate = new Plate(12, 24) { PartSpacing = 0, EdgeSpacing = new Spacing(0, 0) };
        for (var column = 0; column < (int)(24 / x) / 2; column++)
            for (var row = 0; row < (int)(12 / y); row++)
                plate.Parts.Add(new Part(tag, new Vector(column * x, row * y)));
        return plate;
    }

    private static LeftoverFillResult Fill(Plate plate, Drawing filler, int quantity) =>
        PlateLeftoverFill.Run(new[] { plate },
            new[] { new NestItem { Drawing = filler, Quantity = quantity } },
            PlateFillService.DefaultStrategy, null, default);

    /// <summary>The gaps under <paramref name="widest"/> between facing box edges, overlaps
    /// included.</summary>
    private static List<double> Seams(IReadOnlyList<Part> parts, double widest = 0.001)
    {
        var seams = new List<double>();
        var boxes = parts.Select(part => part.BoundingBox).ToList();
        foreach (var a in boxes)
        {
            foreach (var b in boxes.Where(b => !ReferenceEquals(a, b)))
            {
                if (System.Math.Min(a.Top, b.Top) - System.Math.Max(a.Bottom, b.Bottom) > 0.01)
                    seams.Add(System.Math.Abs(b.Left - a.Right));
                if (System.Math.Min(a.Right, b.Right) - System.Math.Max(a.Left, b.Left) > 0.01)
                    seams.Add(System.Math.Abs(b.Bottom - a.Top));
            }
        }
        return seams.Where(gap => gap < widest).ToList();
    }

    [Theory]
    [InlineData(1.88, 0.5, 50, 50)]
    [InlineData(1.88, 0.5, 400, 156)]
    [InlineData(1.09375, 0.53125, 50, 50)] // Off the 1e-4 grid.
    [InlineData(1.09375, 0.53125, 500, 264)]
    public void TagsBesideAHalfFullSheetShareTheirEdges(double x, double y, int quantity,
        int expected)
    {
        var tag = Rectangle(x, y);
        var plate = HalfFullSheet(tag, x, y);

        var result = Fill(plate, tag, quantity);

        var added = Assert.Single(result.Plates).Parts;
        Assert.Empty(result.Violations);
        Assert.Equal(expected, added.Count);
        var seams = Seams(plate.Parts.Concat(added).ToList());
        Assert.NotEmpty(seams);
        Assert.All(seams, gap => Assert.True(gap < 1e-9, $"{gap}"));
    }

    [Fact]
    public void PartsAlreadyOnThePlateDoNotMove()
    {
        var tag = Rectangle(1.88, 0.5);
        var plate = HalfFullSheet(tag, 1.88, 0.5);
        var before = plate.Parts.Select(part => (part, part.Location)).ToList();

        Fill(plate, tag, 50);

        Assert.Equal(before.Count, plate.Parts.Count);
        Assert.All(before.Zip(plate.Parts), pair =>
        {
            Assert.Same(pair.First.part, pair.Second);
            Assert.True(pair.First.Location.X.Equals(pair.Second.Location.X));
            Assert.True(pair.First.Location.Y.Equals(pair.Second.Location.Y));
        });
    }

    [Fact]
    public void TrianglesTouchingOnSlantedEdgesPassTheLayoutCheck()
    {
        var plate = PlateWith(new Size(12, 14), Angle(1.48, 7.35));

        var result = Fill(plate, Triangle(1.85, 1.45), 4);

        Assert.Empty(result.Violations);
        Assert.Equal(4, Assert.Single(result.Plates).Parts.Count);
    }

    [Fact]
    public void ATriangleTouchingAnOccupantsCornerPassesTheLayoutCheck()
    {
        var plate = PlateWith(new Size(10, 11), Angle(5.81, 4.43));

        var result = Fill(plate, Triangle(1.74, 8.58), 1);

        Assert.Empty(result.Violations);
        Assert.Single(Assert.Single(result.Plates).Parts);
    }

    [Fact]
    public void TagsThePolygonPassPlacesShareTheirEdges()
    {
        // A rounded tag in a corner; the polygon pass turns some of the new tags.
        var plate = new Plate(new Size(15, 20))
        {
            PartSpacing = 0,
            EdgeSpacing = new Spacing(0.25, 0.25),
            Quadrant = 3,
        };
        var work = plate.WorkArea();
        plate.Parts.Add(new Part(RoundedTag(5.125, 5.875, 0.5),
            new Vector(work.Left, work.Bottom)));
        var line = new CutOff(new Vector(work.Left + work.Length * 0.75, 0), CutOffAxis.Vertical);
        plate.CutOffs.Add(line);
        plate.RegenerateCutOffs(new CutOffSettings());

        var result = PlateLeftoverFill.Run(new[] { plate }, new[]
        {
            new NestItem { Drawing = Rectangle(3.875, 3.125), Quantity = 10 },
            new NestItem { Drawing = Rectangle(4, 2.875), Quantity = 20 },
        }, PlateFillService.DefaultStrategy, null, default);

        var added = Assert.Single(result.Plates).Parts;
        Assert.Empty(result.Violations);
        Assert.True(added.Count >= 12, $"{added.Count}");
        var parts = plate.Parts.Where(part => !part.BaseDrawing.IsCutOff).Concat(added).ToList();
        var seams = Seams(parts, 0.02);
        Assert.NotEmpty(seams);
        Assert.All(seams, gap => Assert.True(gap < 1e-9, $"{gap}"));
    }

    /// <summary>The widest gap <see cref="SeamCloser"/> closes.</summary>
    private const double Closable = 7e-4;

    [Theory]
    [InlineData(0.5, 0)]
    [InlineData(2, 0)] // Its end is one arc, highest between two chords.
    [InlineData(0.5, 0.3)]
    [InlineData(2, 1.1)]
    public void ThePolygonPassPacksAgainstARoundedOccupantsBox(double radius, double angle)
    {
        var occupant = new Part(RoundedTag(6, 4, radius));
        occupant.Rotate(angle);
        occupant.UpdateBounds();
        var box = occupant.BoundingBox;
        // Off the 1e-4 grid.
        occupant = occupant.CloneAtOffset(
            new Vector(0.12345678 - box.Left, 0.23456789 - box.Bottom));
        var plate = new Plate(new Size(8, 14)) { PartSpacing = 0 };
        plate.Parts.Add(occupant);
        // Nearly as tall as the sheet, so it only fits beside the occupant.
        var filler = new NestItem { Drawing = Rectangle(4, 7.9), Quantity = 1 };
        filler.RotationStart = filler.RotationEnd = 0;

        var placed = LeftoverPolygonFill.Fill(plate, new[] { filler }, Array.Empty<Box>(),
            Array.Empty<Part>(), default);

        var gap = Assert.Single(placed).BoundingBox.Left - occupant.BoundingBox.Right;
        Assert.InRange(gap, 0, Closable);
    }

    [Fact]
    public void PartsInAnOccupantsNotchKeepOffIt()
    {
        // Legs of 2.4 leave a notch of 5.6 x 5.6 inside the occupant's box, which is the sheet.
        var plate = PlateWith(new Size(8, 8), Angle(8, 8));

        var result = Fill(plate, RoundedTag(1.8, 1.8, 0.2), 20);

        var added = Assert.Single(result.Plates).Parts;
        Assert.Empty(result.Violations);
        Assert.Equal(9, added.Count);
        Assert.All(added, part =>
        {
            Assert.True(part.BoundingBox.Left >= 2.4, $"{part.BoundingBox.Left}");
            Assert.True(part.BoundingBox.Bottom >= 2.4, $"{part.BoundingBox.Bottom}");
        });
        Assert.All(Seams(added, 0.02), gap => Assert.InRange(gap, 0, Closable));
    }

    [Fact]
    public void AFootprintHasNoRoomInAPieceSmallerThanItself()
    {
        // The corner a rounded occupant leaves at the sheet's edge, beside the rest of the sheet.
        var corner = new PathD
        {
            new(-15.696, 0.32), new(-15.7662, 0.4418), new(-15.7662, 0.8168),
            new(-15.831, 0.6176), new(-15.9583, 0.4423), new(-16.1336, 0.315),
            new(-16.3336, 0.25), new(-15.5744, 0.25),
        };
        // The radii round differently; without the rule some leave false positions.
        var tags = Enumerable.Range(50, 150).Select(thousandths => new NestJobPart(
            $"tag {thousandths}", PartGeometrySnapshot.FromProgram(
                RoundedTag(1.0252, 1.8617, thousandths / 1000.0).Program), 1));
        var job = new NestJob(tags.ToList(),
            new[] { new NestPlateStock("sheet", new Size(10, 21), null, 0) });
        var orientations = PartCatalog.Build(job, flush: true)
            .SelectMany(type => type.Orientations);
        var boundary = new PackBoundary(new PathsD { corner }, 0, new Box(-20.75, 0.25, 20.5, 9.5),
            new NoFitCache(0), flush: true);

        Assert.All(orientations, orientation => Assert.Empty(boundary.InnerFit(orientation)));
    }

    [Fact]
    public void LoosePartsMoveOnTheirOwnThoughTheirBoxesOverlap()
    {
        var occupant = new Box(0.5, 2.5, 0.9998, 1);
        var atTheEdge = new Box(0.0003, 0, 2, 2);
        var besideTheOccupant = new Box(1.5, 1.5, 2, 2);

        var moves = SeamCloser.Moves(new[] { atTheEdge, besideTheOccupant }, new[] { occupant },
            new Box(0, 0, 10, 10), loose: 0);

        Assert.Equal(-0.0003, moves[0].X, 9);
        Assert.Equal(-0.0002, moves[1].X, 9);
    }

    [Fact]
    public void PartsThatCannotCloseTheirSeamsAloneCloseThemTogether()
    {
        // Along a turned occupant, moving each tag on its own breaks the layout check.
        var occupant = new Part(RoundedTag(3, 2, 0.3));
        occupant.Rotate(0.4);
        occupant.UpdateBounds();
        var box = occupant.BoundingBox;
        var plate = new Plate(new Size(8.123, 24)) { PartSpacing = 0 };
        plate.Parts.Add(occupant.CloneAtOffset(
            new Vector(14.99997 - box.Left, 1.70001 - box.Bottom)));
        var tag = RoundedTag(1.5, 0.875, 0.0625);
        var packed = LeftoverPolygonFill.Fill(plate,
            new[] { new NestItem { Drawing = tag, Quantity = 400 } }, Array.Empty<Box>(),
            Array.Empty<Part>(), default);
        var occupants = plate.Parts.ToList();
        var boxes = packed.Select(part => part.BoundingBox).ToList();
        var alone = SeamCloser.Moves(boxes, occupants.Select(part => part.BoundingBox).ToList(),
            plate.WorkArea(), loose: 0);
        var movedAlone = packed.Select((part, i) => part.CloneAtOffset(alone[i])).ToList();
        Assert.True(PlateFillService.CertifyClear(plate, plate.WorkArea(), movedAlone, null, null,
            Array.Empty<Box>()).Count < packed.Count);

        var closed = PlateLeftoverFill.SeamsClosed(plate, occupants, packed, 0,
            new Dictionary<Drawing, int> { [tag] = packed.Count });

        Assert.Equal(packed.Count, closed.Count);
        Assert.NotSame(packed, closed);
        Assert.Contains(Seams(closed), gap => gap < 1e-9);
    }

    [Fact]
    public void AGroupStopsAtAPartUnderItsUpperMemberAndOtherSeamsClose()
    {
        // The first two interlock at a corner. Set on the sheet edge, 0.0005 down, the second
        // would enter the third, which lies under it.
        var tags = new[]
        {
            (Tag: RoundedTag(2, 2.06, 0.3), At: new Vector(0, 0.0005)),
            (Tag: RoundedTag(3, 1, 0.3), At: new Vector(1.94, 2.0002)),
            (Tag: RoundedTag(1.9, 1, 0.3), At: new Vector(2.5, 1)),
            (Tag: Rectangle(1, 1), At: new Vector(10, 0)),
            (Tag: Rectangle(1, 1), At: new Vector(11.0003, 0)),
        };
        for (var i = 0; i < tags.Length; i++)
            tags[i].Tag.Name = $"tag {i}"; // The layout check tells drawings apart by name.
        var packed = tags.Select(tag => new Part(tag.Tag, tag.At)).ToList();
        var plate = new Plate(new Size(10, 20)) { PartSpacing = 0 };
        var caps = tags.ToDictionary(tag => tag.Tag, _ => 1,
            (IEqualityComparer<Drawing>)ReferenceEqualityComparer.Instance);

        var closed = PlateLeftoverFill.SeamsClosed(plate, new List<Part>(), packed, packed.Count,
            caps).Select(part => part.BoundingBox).ToList();

        Assert.Equal(closed[2].Top, closed[1].Bottom, 9);
        Assert.Equal(closed[3].Right, closed[4].Left, 9);
    }

    /// <summary>The fill keeps new parts 0.0005 off a clamp without a clearance.</summary>
    [Fact]
    public void ATagStopsAtAClampAndOtherSeamsClose()
    {
        var tags = new[]
        {
            (Tag: Rectangle(0.99995, 1), At: new Vector(0, 1)),
            (Tag: Rectangle(1, 1), At: new Vector(1.0006, 0.5)),
            (Tag: Rectangle(1, 1.5), At: new Vector(10, 0)),
            (Tag: Rectangle(1, 1.6), At: new Vector(11.0003, 0)),
        };
        var packed = tags.Select(tag => new Part(tag.Tag, tag.At)).ToList();
        var plate = new Plate(new Size(10, 20)) { PartSpacing = 0 };
        plate.ClampZones.Add(new ClampZone("clamp", new Box(0, 0, 1, 1)));

        var closed = PlateLeftoverFill.SeamsClosed(plate, new List<Part>(), packed, packed.Count,
            tags.ToDictionary(tag => tag.Tag, _ => 1)).Select(part => part.BoundingBox).ToList();

        Assert.Equal(1.0005, closed[1].Left, 9);
        Assert.Equal(closed[2].Right, closed[3].Left, 9);
    }

    [Theory]
    [InlineData(0.0004)]
    [InlineData(-0.0004)]
    public void APartThatTouchesNothingShiftsSoItsNeighborMeetsBothSides(double offset)
    {
        // The first two end at 4, or a hair off it; the last rests against both.
        var boxes = new[]
        {
            new Box(0, 2, 4, 2), new Box(2 + offset, 0, 2, 2), new Box(4.0002, 1, 2, 2),
        };
        var work = new Box(0, 0, 10, 10);

        var held = SeamCloser.Moves(boxes, Array.Empty<Box>(), work);
        var shifted = SeamCloser.Moves(boxes, Array.Empty<Box>(), work, shiftFree: true);

        Assert.Equal(0, held[1].X, 9);
        Assert.Equal(new[] { 0, -offset, -0.0002 }, shifted.Select(move => move.X),
            (a, b) => System.Math.Abs(a - b) < 1e-9);
    }

    [Fact]
    public void APartThatTouchesNothingStaysWhenAShiftClosesNoMoreSeams()
    {
        // Three free parts end a hair past the held one above them. Setting the top one back
        // closes its seam with the held part and opens one with the free part below it.
        var boxes = new[]
        {
            new Box(0, 3, 4, 2), new Box(2, 0, 2.0004, 1), new Box(2, 1, 2.0004, 1),
            new Box(2, 2, 2.0004, 1), new Box(4.0004, 0.5, 2, 2), new Box(4.0004, 2.5, 2, 2),
        };

        var moves = SeamCloser.Moves(boxes, Array.Empty<Box>(), new Box(0, 0, 10, 10),
            shiftFree: true);

        Assert.All(moves, move => Assert.Equal(0, move.X, 9));
    }
}
