using Clipper2Lib;
using OpenNest.CutOffs;
using OpenNest.Geometry;
using OpenNest.Shapes;

namespace OpenNest.Tests;

/// <summary>
/// <see cref="SheetOutline"/>: the material of a non-rectangular sheet, and what a plate, its
/// cut-offs and its remnant do with one.
/// </summary>
public class SheetOutlineTests
{
    /// <summary>A 96 x 48 sheet (X by Y) missing its upper-right 48 x 24 corner.</summary>
    public static SheetOutline EllSheet() => new(new[]
    {
        new Vector(0, 0), new Vector(96, 0), new Vector(96, 24), new Vector(48, 24), new Vector(48, 48), new Vector(0, 48),
    });

    [Fact]
    public void Constructor_NormalizesToTheOriginAndCounterclockwise()
    {
        // Clockwise, offset from the origin, with a repeated closing vertex.
        var outline = new SheetOutline(new[]
        {
            new Vector(10, 10), new Vector(10, 30), new Vector(50, 30), new Vector(50, 10), new Vector(10, 10),
        });

        Assert.Equal(new[] { new Vector(0, 0), new Vector(40, 0), new Vector(40, 20), new Vector(0, 20) }, outline.Points);
        Assert.Equal(20, outline.Size.Width);
        Assert.Equal(40, outline.Size.Length);
        Assert.Equal(800, outline.Area, 9);
    }

    [Fact]
    public void Constructor_RejectsDegenerateAndSelfCrossingPolygons()
    {
        Assert.Throws<ArgumentException>(() => new SheetOutline(new[] { new Vector(0, 0), new Vector(1, 0) }));
        Assert.Throws<ArgumentException>(() => new SheetOutline(new[] { new Vector(0, 0), new Vector(1, 0), new Vector(2, 0) }));
        Assert.Throws<ArgumentException>(() => new SheetOutline(new[] { new Vector(0, 0), new Vector(1, double.NaN), new Vector(0, 1) }));
        // A bow tie.
        Assert.Throws<ArgumentException>(() => new SheetOutline(new[]
        {
            new Vector(0, 0), new Vector(10, 10), new Vector(10, 0), new Vector(0, 10),
        }));
    }

    [Fact]
    public void Obstacles_ReduceTheAreaAndAreDroppedWhenOutside()
    {
        var outline = new SheetOutline(
            new[] { new Vector(0, 0), new Vector(100, 0), new Vector(100, 50), new Vector(0, 50) },
            new[]
            {
                new[] { new Vector(10, 10), new Vector(20, 10), new Vector(20, 20), new Vector(10, 20) },
                new[] { new Vector(200, 200), new Vector(210, 200), new Vector(210, 210) },
            });

        Assert.Single(outline.Obstacles);
        Assert.Equal(5000 - 100, outline.Area, 6);
        Assert.Throws<ArgumentException>(() => new SheetOutline(
            new[] { new Vector(0, 0), new Vector(10, 0), new Vector(10, 10), new Vector(0, 10) },
            new[] { new[] { new Vector(-1, -1), new Vector(11, -1), new Vector(11, 11), new Vector(-1, 11) } }));
    }

    [Fact]
    public void Equality_IsExactOnVertices()
    {
        Assert.Equal(EllSheet(), EllSheet());
        Assert.Equal(EllSheet().GetHashCode(), EllSheet().GetHashCode());
        var moved = new SheetOutline(EllSheet().Points.Select((p, i) => i == 2 ? new Vector(96, 24.001) : p));
        Assert.NotEqual(EllSheet(), moved);
    }

    [Fact]
    public void Usable_ErodesTheMaterialAndHoldsOnlyRegionsInsideIt()
    {
        var sheet = EllSheet();
        var usable = sheet.Usable(1, new Vector());
        var bounds = Clipper.GetBounds(usable);
        Assert.Equal(1, bounds.left, 6);
        Assert.Equal(1, bounds.top, 6);
        Assert.Equal(95, bounds.right, 6);
        Assert.Equal(47, bounds.bottom, 6);

        // A 10 x 10 square in the lower-left corner, exactly at the inset.
        Assert.True(sheet.Holds(Square(1, 1, 10), 1, new Vector(), 0));
        // The same square in the missing corner.
        Assert.False(sheet.Holds(Square(60, 30, 10), 1, new Vector(), 0));
        // Just across the inset by more than the slack.
        Assert.False(sheet.Holds(Square(0.9, 1, 10), 1, new Vector(), 1e-5));
        Assert.True(sheet.Holds(Square(0.9999999, 1, 10), 1, new Vector(), 1e-5));
    }

    [Fact]
    public void Usable_FollowsThePlacementOrigin()
    {
        var sheet = EllSheet();
        Assert.Equal(new Vector(-96, 0), sheet.PlacementOrigin(2));
        Assert.Equal(new Vector(-96, -48), sheet.PlacementOrigin(3));
        Assert.Equal(new Vector(0, -48), sheet.PlacementOrigin(4));
        Assert.True(sheet.Holds(Square(-95, -47, 10), 1, sheet.PlacementOrigin(3), 0));
        Assert.False(sheet.Holds(Square(1, 1, 10), 1, sheet.PlacementOrigin(3), 0));
    }

    [Fact]
    public void Rotated_TurnsTheSheetAboutItsOwnCorner()
    {
        var sheet = EllSheet();

        var ccw = sheet.Rotated90(RotationType.CCW);
        Assert.Equal(96, ccw.Size.Width);
        Assert.Equal(48, ccw.Size.Length);
        // The missing corner moves from upper right to upper left.
        Assert.False(ccw.Holds(Square(2, 60, 10), 0, new Vector(), 0));
        Assert.True(ccw.Holds(Square(36, 60, 10), 0, new Vector(), 0));

        var cw = sheet.Rotated90(RotationType.CW);
        Assert.False(cw.Holds(Square(36, 2, 10), 0, new Vector(), 0));
        Assert.True(cw.Holds(Square(2, 2, 10), 0, new Vector(), 0));

        var half = sheet.Rotated180();
        Assert.Equal(sheet.Size, half.Size);
        Assert.False(half.Holds(Square(2, 2, 10), 0, new Vector(), 0));
        Assert.True(half.Holds(Square(80, 30, 10), 0, new Vector(), 0));
        Assert.Equal(sheet, half.Rotated180());
    }

    [Fact]
    public void FromGeometry_TakesTheLargestLoopAndKeepsInsideTheTrueEdges()
    {
        var entities = new List<Entity>
        {
            new Line(0, 0, 96, 0), new Line(96, 0, 96, 24), new Line(96, 24, 48, 24),
            new Line(48, 24, 48, 48), new Line(48, 48, 0, 48), new Line(0, 48, 0, 0),
            // A round burn mark.
            new Circle(new Vector(20, 20), 3),
        };

        var outline = SheetOutline.FromGeometry(entities);

        // Straight edges are kept exactly: the sheet keeps its drawn size and corners.
        Assert.Equal(48, outline.Size.Width);
        Assert.Equal(96, outline.Size.Length);
        Assert.Equal(6, outline.Points.Count);
        // The burn mark's polygon contains its circle.
        var obstacle = Assert.Single(outline.Obstacles);
        Assert.All(obstacle, p => Assert.InRange(p.DistanceTo(new Vector(20, 20)), 3 - 1e-9, 3 + SheetOutline.ChordTolerance + 1e-9));
        for (var i = 0; i < obstacle.Count; i++)
        {
            var middle = (obstacle[i] + obstacle[(i + 1) % obstacle.Count]) * 0.5;
            Assert.True(middle.DistanceTo(new Vector(20, 20)) >= 3 - 1e-9, "an obstacle chord cuts inside its circle");
        }
        Assert.Throws<ArgumentException>(() => SheetOutline.FromGeometry(new List<Entity> { new Line(0, 0, 10, 0) }));
    }

    [Fact]
    public void FromGeometry_ChordsEachArcOnTheSideThatTakesMaterialAway()
    {
        // A 60 x 30 sheet with a rounded corner at the upper right (bulging out) and a
        // half-round bite out of the bottom edge (bulging in).
        var corner = new Vector(50, 20);
        var bite = new Vector(30, 0);
        var entities = new List<Entity>
        {
            new Line(0, 0, 25, 0),
            new Arc(bite, 5, System.Math.PI, 0, true),
            new Line(35, 0, 60, 0),
            new Line(60, 0, 60, 20),
            new Arc(corner, 10, 0, System.Math.PI / 2),
            new Line(50, 30, 0, 30),
            new Line(0, 30, 0, 0),
        };

        var outline = SheetOutline.FromGeometry(entities);

        Assert.Equal(30, outline.Size.Width, 9);
        Assert.Equal(60, outline.Size.Length, 9);
        var points = outline.Points;
        for (var i = 0; i < points.Count; i++)
        {
            // Sampled along every edge: never past the rounded corner, never in the bite.
            for (var k = 0; k <= 4; k++)
            {
                var p = points[i] + (points[(i + 1) % points.Count] - points[i]) * (k / 4.0);
                if (p.X > corner.X && p.Y > corner.Y)
                    Assert.True(p.DistanceTo(corner) <= 10 + 1e-9, $"({p.X}, {p.Y}) is past the rounded corner");
                Assert.True(p.DistanceTo(bite) >= 5 - 1e-9, $"({p.X}, {p.Y}) is in the bite");
            }
        }
        // Within the chord tolerance of the true area: 60 x 30 less the corner and the bite.
        var area = 60 * 30 - (100 - 25 * System.Math.PI) - 12.5 * System.Math.PI;
        Assert.InRange(outline.Area, area - 0.1, area);
    }

    [Fact]
    public void Plate_OutlineSetsTheSizeAndAnotherSizeDropsIt()
    {
        var plate = new Plate(10, 10) { Outline = EllSheet() };

        Assert.Equal(48, plate.Size.Width);
        Assert.Equal(96, plate.Size.Length);
        Assert.Equal(96 * 48 - 48 * 24, plate.Area(), 6);

        plate.Size = new Size(48, 96); // the same box keeps it
        Assert.NotNull(plate.Outline);
        plate.Size = new Size(60, 120);
        Assert.Null(plate.Outline);
        Assert.Equal(60 * 120, plate.Area());
    }

    [Fact]
    public void Plate_RotationsTurnTheOutlineAndAutoSizeLeavesIt()
    {
        var plate = new Plate { Outline = EllSheet() };
        plate.Parts.Add(new Part(new RectangleShape { Name = "SQ", Length = 10, Width = 10 }.GetDrawing(), new Vector(1, 1)));

        plate.Rotate90(RotationType.CCW);
        Assert.Equal(96, plate.Size.Width);
        Assert.Equal(48, plate.Size.Length);
        Assert.Equal(EllSheet().Rotated90(RotationType.CCW), plate.Outline);

        plate.Rotate180();
        Assert.Equal(EllSheet().Rotated90(RotationType.CCW).Rotated180(), plate.Outline);

        plate.AutoSize();
        Assert.Equal(96, plate.Size.Width);
        Assert.NotNull(plate.Outline);
    }

    [Fact]
    public void Plate_OutlinedSheetHasNoExpectedRemnantAndRefusesAutomaticCutOffs()
    {
        var plate = new Plate { Outline = EllSheet() };
        plate.Parts.Add(new Part(new RectangleShape { Name = "SQ", Length = 10, Width = 10 }.GetDrawing(), new Vector(0, 0)));

        Assert.Null(PlateRemnant.Expected(plate, 12));
        var exception = Assert.Throws<ArgumentException>(() =>
            AutomaticCutOffPlanner.Create(plate, new AutomaticCutOffOptions { Spacing = 35 }, new CutOffSettings()));
        Assert.Contains("outline", exception.Message);
    }

    [Fact]
    public void CutOff_IsTrimmedToTheOutlinedMaterial()
    {
        var settings = new CutOffSettings { Overtravel = 0.5 };
        var plate = new Plate { Outline = EllSheet() };
        // Through the arm: material from Y 0 to 24 only.
        plate.CutOffs.Add(new CutOff(new Vector(70, 0), CutOffAxis.Vertical));
        // Through the full height.
        plate.CutOffs.Add(new CutOff(new Vector(20, 0), CutOffAxis.Vertical));
        // Along Y 36: material from X 0 to 48 only.
        plate.CutOffs.Add(new CutOff(new Vector(0, 36), CutOffAxis.Horizontal));
        plate.RegenerateCutOffs(settings);

        var arm = Assert.Single(plate.Parts.Where(p => p.BaseDrawing == plate.CutOffs[0].Drawing)).Program.BoundingBox();
        Assert.Equal(0, arm.Bottom, 9);
        Assert.Equal(24.5, arm.Top, 9);

        var full = Assert.Single(plate.Parts.Where(p => p.BaseDrawing == plate.CutOffs[1].Drawing)).Program.BoundingBox();
        Assert.Equal(0, full.Bottom, 9);
        Assert.Equal(48.5, full.Top, 9);

        var band = Assert.Single(plate.Parts.Where(p => p.BaseDrawing == plate.CutOffs[2].Drawing)).Program.BoundingBox();
        Assert.Equal(0, band.Left, 9);
        Assert.Equal(48.5, band.Right, 9);
    }

    [Fact]
    public void CutOff_PartBeyondAnObstacle_DoesNotCarryTheCutAcrossIt()
    {
        // A 100 x 50 sheet (X by Y) with a hole in it from Y 20 to 30.
        var plate = new Plate
        {
            Outline = new SheetOutline(
                new[] { new Vector(0, 0), new Vector(100, 0), new Vector(100, 50), new Vector(0, 50) },
                new[] { new[] { new Vector(10, 20), new Vector(30, 20), new Vector(30, 30), new Vector(10, 30) } }),
        };
        plate.Parts.Add(TestHelpers.MakePartAt(15, 35, 10));
        var cutOff = new CutOff(new Vector(20, 0), CutOffAxis.Vertical);
        var settings = new CutOffSettings { Overtravel = 0.5, PartClearance = 0.02 };

        cutOff.Regenerate(plate, settings);

        var segments = CutOff.CutStrokes(cutOff.Drawing.Program)
            .Select(l => (Low: System.Math.Min(l.StartPoint.Y, l.EndPoint.Y), High: System.Math.Max(l.StartPoint.Y, l.EndPoint.Y)))
            .OrderBy(s => s.Low)
            .ToArray();
        Assert.Equal(3, segments.Length);
        Assert.Equal(0, segments[0].Low, 6);
        Assert.Equal(20.5, segments[0].High, 6);
        Assert.Equal(30, segments[1].Low, 6);
        Assert.Equal(34.98, segments[1].High, 3);
        Assert.Equal(45.02, segments[2].Low, 3);
        Assert.Equal(50.5, segments[2].High, 6);
    }

    [Fact]
    public void CutOff_OnARectangleIsUnchanged()
    {
        var settings = new CutOffSettings { Overtravel = 0.5 };
        var rectangle = new Plate(48, 96);
        rectangle.CutOffs.Add(new CutOff(new Vector(70, 0), CutOffAxis.Vertical));
        rectangle.RegenerateCutOffs(settings);
        var box = Assert.Single(rectangle.Parts).Program.BoundingBox();
        Assert.Equal(0, box.Bottom, 9);
        Assert.Equal(48.5, box.Top, 9);
    }

    private static PathsD Square(double x, double y, double side) =>
        new() { new PathD { new(x, y), new(x + side, y), new(x + side, y + side), new(x, y + side) } };
}
