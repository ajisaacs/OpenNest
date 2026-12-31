using System.Linq;
using OpenNest.CNC;
using OpenNest.CNC.CuttingStrategy;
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
    public void A_part_with_lead_ins_applied_keeps_its_cut_edges_pickable()
    {
        var plate = new Plate(new Size(100, 100));
        var part = new Part(InteractionFixtures.Holed(), new Vector(50, 50));
        plate.Parts.Add(part);
        var clean = new DimensionTargets(plate).Entities.Count;
        part.ApplyLeadIns(LineLeads(), Vector.Zero);
        Assert.Contains(part.Program.Codes,
            c => c is LinearMove { Layer: LayerType.Leadin });

        var targets = new DimensionTargets(plate);

        // The lead-in may enter in the middle of an edge; that edge is still one line.
        foreach (var middle in new[]
        {
            new Vector(55, 50), new Vector(60, 55), new Vector(55, 60), new Vector(50, 55),
        })
        {
            var edge = Assert.IsType<Line>(targets.EntityAt(middle, 0.01));
            Assert.Equal(10, edge.Length, 6);
        }
        Assert.Contains(targets.Entities, e => e is Circle { Radius: > 2.999 and < 3.001 });
        Assert.Equal(clean, targets.Entities.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_edge_split_by_its_lead_in_is_one_line(bool turnedBack)
    {
        // Entered at (4, 0). Turned back, the cut returns to the entry along another line.
        var program = new Program();
        program.Codes.Add(new RapidMove(new Vector(4, -1)));
        program.Codes.Add(new LinearMove(new Vector(4, 0)) { Layer = LayerType.Leadin });
        var corners = turnedBack
            ? new[] { new Vector(10, 0), new Vector(10, 10), new Vector(4, 0) }
            : new[]
            {
                new Vector(10, 0), new Vector(10, 10), new Vector(0, 10), new Vector(0, 0),
                new Vector(4, 0),
            };
        foreach (var corner in corners)
            program.Codes.Add(new LinearMove(corner) { Layer = LayerType.Display });
        program.Codes.Add(new LinearMove(new Vector(5, -1)) { Layer = LayerType.Leadout });
        var plate = new Plate(new Size(100, 100));
        plate.Parts.Add(new Part(new Drawing("split", program), new Vector(50, 50)));

        var targets = new DimensionTargets(plate);

        var edge = Assert.IsType<Line>(targets.EntityAt(new Vector(58, 50), 0.01));
        Assert.Equal(turnedBack ? 6 : 10, edge.Length, 9);
        Assert.Equal((turnedBack ? 3 : 4) + 4, targets.Entities.Count);
    }

    [Theory]
    [InlineData(RotationType.CW)]
    [InlineData(RotationType.CCW)]
    public void An_arc_split_by_its_lead_in_is_one_arc(RotationType rotation)
    {
        // A half disc of radius 5 about the origin, entered at the top of its arc.
        var side = rotation == RotationType.CW ? 1 : -1;
        var top = new Vector(0, 5);
        var program = new Program();
        program.Codes.Add(new RapidMove(new Vector(0, 6)));
        program.Codes.Add(new LinearMove(top) { Layer = LayerType.Leadin });
        program.Codes.Add(new ArcMove(new Vector(5 * side, 0), Vector.Zero, rotation)
        { Layer = LayerType.Display });
        program.Codes.Add(new LinearMove(new Vector(-5 * side, 0)) { Layer = LayerType.Display });
        program.Codes.Add(new ArcMove(top, Vector.Zero, rotation) { Layer = LayerType.Display });
        var plate = new Plate(new Size(100, 100));
        plate.Parts.Add(new Part(new Drawing("half disc", program), new Vector(50, 50)));

        var arc = Assert.Single(new DimensionTargets(plate).Entities.OfType<Arc>());

        Assert.Equal(System.Math.PI, arc.SweepAngle(), 9);
        Assert.Equal(0, arc.MidPoint().DistanceTo(new Vector(50, 55)), 9);
    }

    [Fact]
    public void An_edge_split_by_its_lead_in_is_one_line_on_a_tabbed_contour()
    {
        var targets = Contour(new Vector(4, 0),
            To(10, 0), To(10, 4), To(10, 6, LayerType.Tab), To(10, 10), To(0, 10), To(0, 0),
            To(4, 0));

        Assert.Equal(10, Assert.IsType<Line>(targets.EntityAt(new Vector(58, 50), 0.01)).Length, 9);
        Assert.Null(targets.EntityAt(new Vector(60, 55), 0.01));
    }

    [Fact]
    public void Ends_that_do_not_meet_are_not_joined()
    {
        // Open cuts whose first and last moves lie on one line, then on one circle.
        var lines = Contour(new Vector(6, 0),
            To(10, 0), To(10, 10), To(0, 10), To(0, 0), To(4, 0));
        var arcs = Contour(new Vector(0, 5),
            Turn(5, 0), To(-5, 0), Turn(-3, 4));

        Assert.Null(lines.EntityAt(new Vector(55, 50), 0.01));
        Assert.Null(arcs.EntityAt(new Vector(48.4188612, 54.7434165), 0.01));
    }

    [Fact]
    public void Arcs_of_different_circles_meeting_at_the_seam_stay_two()
    {
        // An S: a radius-5 arc about the origin runs on into one about (0, 10).
        var targets = Contour(new Vector(0, 5),
            new ArcMove(new Vector(5, 10), new Vector(0, 10), RotationType.CCW)
            { Layer = LayerType.Display },
            To(-5, 0), Turn(0, 5));

        Assert.Equal(2, targets.Entities.OfType<Arc>().Count());
    }

    [Fact]
    public void An_etch_is_not_joined_to_the_cut_it_runs_into()
    {
        var targets = Contour(new Vector(4, 0),
            To(10, 0), To(10, 10), To(0, 0), To(4, 0, LayerType.Scribe));

        var etch = Assert.IsType<Line>(targets.EntityAt(new Vector(52, 50), 0.01));
        Assert.Equal(4, etch.Length, 9);
        Assert.Same(SpecialLayers.Scribe, etch.Layer);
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

    /// <summary>The targets of a one-contour part at (50, 50), led in to its start.</summary>
    private static DimensionTargets Contour(Vector start, params ICode[] moves)
    {
        var program = new Program();
        program.Codes.Add(new RapidMove(start + new Vector(0, 1)));
        program.Codes.Add(new LinearMove(start) { Layer = LayerType.Leadin });
        program.Codes.AddRange(moves);
        var plate = new Plate(new Size(100, 100));
        plate.Parts.Add(new Part(new Drawing("contour", program), new Vector(50, 50)));
        return new DimensionTargets(plate);
    }

    private static LinearMove To(double x, double y, LayerType layer = LayerType.Display) =>
        new(new Vector(x, y)) { Layer = layer };

    /// <summary>A clockwise arc about the origin.</summary>
    private static ArcMove Turn(double x, double y) =>
        new(new Vector(x, y), Vector.Zero, RotationType.CW) { Layer = LayerType.Display };

    private static CuttingParameters LineLeads() => new()
    {
        ExternalLeadIn = new LineLeadIn { Length = 0.15, ApproachAngle = 60 },
        InternalLeadIn = new LineLeadIn { Length = 0.15, ApproachAngle = 60 },
    };

    // Measured from a slanted line far off the sheet, which no point lies on.
    private static DimensionSnap? SnapNear(DimensionTargets targets, Vector world,
        double tolerance) =>
        targets.SnapFrom(new Line(new Vector(-500, 0), new Vector(-501, 1.7)), world, tolerance);
}
