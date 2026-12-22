using System.Linq;
using OpenNest.CNC;
using OpenNest.Desktop.Interaction;
using OpenNest.Geometry;

namespace OpenNest.Desktop.Tests.Interaction;

public class DimensionTargetsTests
{
    private const double Tolerance = 0.5;

    /// <summary>
    /// A 10x10 square entered by a lead-in from (-3, 0), with an etched line from (2, 2) to
    /// (8, 2) and a rapid away to (20, 5) at the end.
    /// </summary>
    private static Drawing LeadAndEtch()
    {
        var program = new Program();
        program.Codes.Add(new RapidMove(new Vector(-3, 0)));
        program.Codes.Add(new LinearMove(new Vector(0, 0)) { Layer = LayerType.Leadin });
        foreach (var code in InteractionFixtures.Rect(10, 10).Codes.Skip(1))
            program.Codes.Add(code);
        program.Codes.Add(new RapidMove(new Vector(2, 2)));
        program.Codes.Add(new LinearMove(new Vector(8, 2)) { Layer = LayerType.Scribe });
        program.Codes.Add(new RapidMove(new Vector(20, 5)));
        return new Drawing("lead and etch", program);
    }

    [Fact]
    public void A_rotated_and_offset_part_lands_in_the_plate_frame()
    {
        var plate = new Plate(new Size(100, 100));
        var bar = new Drawing("bar", InteractionFixtures.Rect(10, 4));
        var part = new Part(bar, new Vector(30, 40));
        part.Rotate(Math.Angle.HalfPI, part.Location);
        plate.Parts.Add(part);

        var targets = new DimensionTargets(plate);

        var box = part.BoundingBox;
        var partLines = targets.Entities.OfType<Line>()
            .Where(l => l.StartPoint.X > 0.5 && l.StartPoint.X < 99.5)
            .ToList();
        Assert.Equal(4, partLines.Count);
        var left = partLines.Min(l => System.Math.Min(l.StartPoint.X, l.EndPoint.X));
        var top = partLines.Max(l => System.Math.Max(l.StartPoint.Y, l.EndPoint.Y));
        Assert.Equal(26, box.Left, 9);
        Assert.Equal(box.Left, left, 9);
        Assert.Equal(box.Top, top, 9);
        // The 10-long sides now run up and down.
        Assert.Equal(2,
            partLines.Count(l => l.IsVertical() && System.Math.Abs(l.Length - 10) < 1e-9));
        Assert.IsType<Line>(targets.EntityAt(new Vector(box.Left, box.Bottom + 5), Tolerance));
    }

    [Fact]
    public void Leads_and_rapids_are_not_pickable_but_etches_are()
    {
        var plate = new Plate(new Size(100, 100));
        plate.Parts.Add(new Part(LeadAndEtch(), new Vector(50, 50)));

        var targets = new DimensionTargets(plate);

        // The lead-in from (47, 50) and the rapids to it and away to (70, 55).
        Assert.Null(targets.EntityAt(new Vector(48, 50), Tolerance));
        Assert.Null(SnapNear(targets, new Vector(47, 50), Tolerance));
        Assert.Null(targets.EntityAt(new Vector(64, 53.5), Tolerance));
        Assert.Null(SnapNear(targets, new Vector(70, 55), Tolerance));
        var etch = Assert.IsType<Line>(targets.EntityAt(new Vector(55, 52.1), Tolerance));
        Assert.Equal(6, etch.Length, 9);
        Assert.Equal(4 + 1 + 4, targets.Entities.Count); // square, etch, sheet edges
    }

    [Fact]
    public void Display_only_parts_are_not_pickable()
    {
        var plate = new Plate(new Size(100, 100));
        var shown = new Drawing("shown", InteractionFixtures.Rect(10, 10));
        var part = new Part(shown, new Vector(50, 50));
        plate.Parts.Add(part);
        part.DisplayOnly = true;

        Assert.Null(new DimensionTargets(plate).EntityAt(new Vector(55, 50), Tolerance));
    }

    [Fact]
    public void Cut_off_lines_and_sheet_edges_are_pickable()
    {
        var plate = InteractionFixtures.Plate();

        var targets = new DimensionTargets(plate);

        var cutOff = Assert.IsType<Line>(targets.EntityAt(new Vector(80.2, 60), Tolerance));
        Assert.Equal(80, cutOff.StartPoint.X, 9);
        Assert.True(cutOff.IsVertical());
        var top = Assert.IsType<Line>(targets.EntityAt(new Vector(60, 99.8), Tolerance));
        Assert.Equal(100, top.StartPoint.Y, 9);
        Assert.Equal(100, top.Length, 9);
        var right = Assert.IsType<Line>(targets.EntityAt(new Vector(99.9, 40), Tolerance));
        Assert.Equal(100, right.StartPoint.X, 9);
    }

    [Fact]
    public void An_outlined_sheet_is_picked_by_its_real_edges()
    {
        // An L: the top-right quarter of the 100x100 bounding box is not sheet.
        var plate = new Plate(new Size(100, 100))
        {
            Outline = new SheetOutline(new[]
            {
                new Vector(0, 0), new Vector(100, 0), new Vector(100, 50),
                new Vector(50, 50), new Vector(50, 100), new Vector(0, 100),
            }),
        };

        var targets = new DimensionTargets(plate);

        var notch = Assert.IsType<Line>(targets.EntityAt(new Vector(75, 50), Tolerance));
        Assert.Equal(50, notch.StartPoint.Y, 9);
        Assert.Equal(50, notch.Length, 9);
        Assert.Null(targets.EntityAt(new Vector(75, 100), Tolerance));
    }

    [Fact]
    public void An_outlined_sheets_obstacles_and_quadrant_place_its_edges()
    {
        var square = new[]
        {
            new Vector(0, 0), new Vector(100, 0), new Vector(100, 100), new Vector(0, 100),
        };
        var hole = new[]
        {
            new Vector(40, 40), new Vector(60, 40), new Vector(60, 60), new Vector(40, 60),
        };
        var plate = new Plate(new Size(100, 100))
        {
            Outline = new SheetOutline(square, new[] { hole }),
            Quadrant = 3,
        };

        var targets = new DimensionTargets(plate);

        var edge = Assert.IsType<Line>(targets.EntityAt(new Vector(-50, -40), Tolerance));
        Assert.Equal(20, edge.Length, 9);
        Assert.IsType<Line>(targets.EntityAt(new Vector(-50, -100), Tolerance));
        Assert.Null(targets.EntityAt(new Vector(50, 40), Tolerance));
    }

    [Fact]
    public void Snaps_are_ends_middles_and_centers_and_the_nearest_wins()
    {
        // The holed square at the origin: a radius-3 circle at (5, 5).
        var targets = new DimensionTargets(InteractionFixtures.Plate());

        var middle = SnapNear(targets, new Vector(25.2, 0.1), Tolerance);
        Assert.Equal(DimensionSnapKind.Midpoint, middle?.Kind);
        Assert.Equal(0, middle!.Value.Point.DistanceTo(new Vector(25, 0)), 12);
        // Within reach of the line too: the tool lets the snap win.
        Assert.NotNull(targets.EntityAt(new Vector(25.2, 0.1), Tolerance));

        var corner = SnapNear(targets, new Vector(29.8, 10.3), Tolerance);
        Assert.Equal(DimensionSnapKind.Endpoint, corner?.Kind);
        Assert.Equal(0, corner!.Value.Point.DistanceTo(new Vector(30, 10)), 12);

        var center = SnapNear(targets, new Vector(5.3, 4.8), Tolerance);
        Assert.Equal(DimensionSnapKind.Center, center?.Kind);
        Assert.Equal(0, center!.Value.Point.DistanceTo(new Vector(5, 5)), 12);
        Assert.Null(SnapNear(targets, new Vector(5.3, 4.8), 0.1));
    }

    // Measured from a slanted line far off the sheet, which no point lies on.
    private static DimensionSnap? SnapNear(DimensionTargets targets, Vector world,
        double tolerance) =>
        targets.SnapFrom(new Line(new Vector(-500, 0), new Vector(-501, 1.7)), world, tolerance);
}
