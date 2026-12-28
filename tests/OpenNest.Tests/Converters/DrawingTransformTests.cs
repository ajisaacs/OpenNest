using OpenNest.Bending;
using OpenNest.Breakoffs;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Converters;
using OpenNest.Dimensions;
using OpenNest.Geometry;
using OpenNest.Labels;
using OpenNest.TabbedCutouts;

namespace OpenNest.Tests.Converters;

/// <summary>
/// Scaling and flipping an L-shaped plate from (1, 2) to (11, 8) with a rounded corner, a hole
/// off its middle and nothing symmetric about it.
/// </summary>
public class DrawingTransformTests
{
    private static readonly Vector Corner = new(1, 2);
    private static readonly Vector Middle = new(6, 5);

    private static List<Entity> Plate() =>
    [
        new Line(1, 2, 11, 2),
        new Line(11, 2, 11, 4),
        new Line(11, 4, 5, 4),
        new Line(5, 4, 5, 7),
        new Arc(4, 7, 1, 0, System.Math.PI / 2),
        new Line(4, 8, 1, 8),
        new Line(1, 8, 1, 2),
        new Circle(9, 3, 0.25),
    ];

    private static List<Entity> Moved(DrawingTransform transform, IEnumerable<Entity> entities) =>
        entities.Select(transform.Map).ToList();

    private static Vector Mirrored(Vector p) => new(12 - p.X, p.Y);

    private static void Same(Vector expected, Vector actual) =>
        Assert.Equal(0, expected.DistanceTo(actual), 9);

    [Fact]
    public void Scale_ResizesEveryEntityAboutTheAnchor_AndLeavesTheOriginalsAlone()
    {
        var plate = Plate();
        var scaled = Moved(DrawingTransform.Scale(2, Corner), plate);

        var box = scaled.GetBoundingBox();
        Same(Corner, new Vector(box.Left, box.Bottom));
        Assert.Equal(20, box.Length, 9);
        Assert.Equal(12, box.Width, 9);
        Assert.Equal(0.5, ((Circle)scaled[^1]).Radius, 9);
        Same(new Vector(17, 4), ((Circle)scaled[^1]).Center);
        Assert.Equal(plate.Select(e => e.Id), scaled.Select(e => e.Id));
        Assert.Equal(10, plate.GetBoundingBox().Length, 9);
    }

    [Fact]
    public void Flip_MirrorsInPlace_AndKeepsTheOutlineClosed()
    {
        var plate = Plate();
        plate[0].Layer = new Layer("OUTER");
        plate[0].Tag = "tagged";
        plate[0].IsVisible = false;
        var flipped = Moved(DrawingTransform.Flip(Middle), plate);

        var box = flipped.GetBoundingBox();
        Same(Corner, new Vector(box.Left, box.Bottom));
        Assert.Equal(10, box.Length, 9);
        Same(new Vector(3, 3), ((Circle)flipped[^1]).Center);
        var arc = (Arc)flipped[4];
        Assert.False(arc.IsReversed);
        Same(Mirrored(((Arc)plate[4]).MidPoint()), arc.MidPoint());
        Same(Mirrored(((Arc)plate[4]).StartPoint()), arc.EndPoint());

        Assert.Equal(plate.Select(e => e.Id), flipped.Select(e => e.Id));
        Assert.Same(plate[0].Layer, flipped[0].Layer);
        Assert.Equal("tagged", flipped[0].Tag);
        Assert.False(flipped[0].IsVisible);
        Same(new Vector(9, 3), ((Circle)plate[^1]).Center);

        // Last: building shapes turns entities round to run in order.
        var outline = Assert.Single(ShapeBuilder.GetShapes(flipped.Take(7)));
        Assert.True(outline.IsClosed());
    }

    [Theory]
    [InlineData(0.3, 2.1, false)]
    [InlineData(5.5, 0.4, false)]
    [InlineData(2.1, 0.3, true)]
    [InlineData(0, 2 * System.Math.PI, false)]
    [InlineData(2 * System.Math.PI, 0, true)]
    [InlineData(1, 1 + 2 * System.Math.PI, false)]
    public void Flip_KeepsAnArcsSweep(double start, double end, bool reversed)
    {
        var arc = new Arc(4, 7, 2, start, end, reversed);
        var flipped = (Arc)DrawingTransform.Flip(Middle).Map(arc);

        Assert.Equal(arc.SweepAngle(), flipped.SweepAngle(), 9);
        Same(Mirrored(arc.MidPoint()), flipped.MidPoint());
        Same(Mirrored(arc.StartPoint()), flipped.EndPoint());
        Assert.Equal(arc.IsFullCircle(), flipped.IsFullCircle());
    }

    [Fact]
    public void FlippingTwice_GivesThePartBack()
    {
        var plate = Plate();
        var flip = DrawingTransform.Flip(Middle);
        var back = Moved(flip, Moved(flip, plate));

        for (var i = 0; i < plate.Count; i++)
        {
            Same(plate[i].BoundingBox.Location, back[i].BoundingBox.Location);
            Assert.Equal(plate[i].Length, back[i].Length, 9);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Scale_RefusesAnUnusableFactor(double factor)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DrawingTransform.Scale(factor, Corner));
        Assert.Throws<ArgumentOutOfRangeException>(() => DrawingTransform.ConvertUnits(factor, Corner));
    }

    [Theory]
    [InlineData(BendDirection.Up, "UP 90\u00B0 R 0.06", BendDirection.Down, "DOWN 90\u00B0 R 0.06")]
    [InlineData(BendDirection.Down, "down 45 \u00B0", BendDirection.Up, "up 45 \u00B0")]
    [InlineData(BendDirection.Down, "DN90 SUPPORT", BendDirection.Up, "UP90 SUPPORT")]
    [InlineData(BendDirection.Up, "UP 90 UPPER FLANGE", BendDirection.Down, "DOWN 90 UPPER FLANGE")]
    [InlineData(BendDirection.Up, "Up 90", BendDirection.Down, "Down 90")]
    [InlineData(BendDirection.Unknown, "GROUP 2", BendDirection.Unknown, "GROUP 2")]
    [InlineData(BendDirection.Up, null, BendDirection.Down, null)]
    public void Flip_TurnsABendOver(
        BendDirection direction, string note, BendDirection expected, string expectedNote)
    {
        var bend = new Bend
        {
            StartPoint = new Vector(2, 2),
            EndPoint = new Vector(2, 8),
            Direction = direction,
            Angle = 90,
            Radius = 0.06,
            NoteText = note,
        };

        var flipped = DrawingTransform.Flip(Middle).Map(bend);
        Same(new Vector(10, 2), flipped.StartPoint);
        Same(new Vector(10, 8), flipped.EndPoint);
        Assert.Equal(expected, flipped.Direction);
        Assert.Equal(expectedNote, flipped.NoteText);
        Assert.Equal((90, 0.06), (flipped.Angle, flipped.Radius));

        var scaled = DrawingTransform.Scale(2, Corner).Map(bend);
        Same(new Vector(3, 14), scaled.EndPoint);
        Assert.Equal((direction, note, 0.06), (scaled.Direction, scaled.NoteText, scaled.Radius));
    }

    // Every dimension kind lands where the part's own mirror or enlargement puts it.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PlacedDimensions_StayWhereTheyWereOnThePart(bool flip)
    {
        var plate = Plate();
        var transform = flip ? DrawingTransform.Flip(Middle) : DrawingTransform.Scale(2, Corner);
        var moved = Moved(transform, plate);
        Entity Find(Guid id) => plate.Find(e => e.Id == id);
        var hole = plate[^1].Id;
        var arc = plate[4].Id;
        DrawingDimension Aligned(DimensionAnchor anchor, Guid to = default) => new()
        {
            Kind = DimensionKind.Aligned,
            EntityId = plate[1].Id,
            ToEntityId = to,
            Anchor = anchor,
            Offset = 0.7,
        };
        var dimensions = new List<DrawingDimension>
        {
            new() { Kind = DimensionKind.OverallHorizontal, Offset = -1 },
            new() { Kind = DimensionKind.OverallVertical, Offset = 1.5 },
            new() { Kind = DimensionKind.Diameter, EntityId = hole, Offset = 0.5, Angle = 0.4 },
            new() { Kind = DimensionKind.Radius, EntityId = arc, Offset = 0.5, Angle = 0.4 },
            Aligned(DimensionAnchor.Length),
            Aligned(DimensionAnchor.Line, plate[6].Id),
            Aligned(DimensionAnchor.Start, arc),
            Aligned(DimensionAnchor.End, arc),
            Aligned(DimensionAnchor.Start, plate[3].Id),
            Aligned(DimensionAnchor.Center, hole),
            Aligned(DimensionAnchor.TangentLeft, hole),
            Aligned(DimensionAnchor.TangentRight, hole),
        };
        dimensions[4].Along = 5;

        foreach (var dimension in dimensions)
        {
            var was = DimensionBuilder.Layout(plate, dimension);
            var now = DimensionBuilder.Layout(moved, transform.Map(dimension, Find));

            Assert.True(was.IsValid && now.IsValid, now.Error);
            Assert.Equal(was.Value * transform.Factor, now.Value, 9);
            Same(transform.Map(was.LabelPoint), now.LabelPoint);
            // An overall dimension's line runs left to right whichever way the part lies.
            var ends = new[] { transform.Map(was.LineStart), transform.Map(was.LineEnd) };
            Assert.Contains(ends, end => end.DistanceTo(now.LineStart) < 1e-9);
            Assert.Contains(ends, end => end.DistanceTo(now.LineEnd) < 1e-9);
        }
    }

    [Fact]
    public void LabelBox_StaysReadable_AndShrinksWithThePartOnly()
    {
        var box = new LabelBox(new Vector(3, 4), 2, 0.5, 0.3);

        var flipped = DrawingTransform.Flip(Middle).Map(box);
        Same(new Vector(9, 4), flipped.Center);
        Assert.Equal((2, 0.5), (flipped.Width, flipped.Height));
        Assert.Equal(-0.3, flipped.Rotation, 9);
        // Upward text cannot become text reading down.
        var upward = new LabelBox(new Vector(3, 4), 2, 0.5, System.Math.PI / 2);
        Assert.Equal(System.Math.PI / 2, DrawingTransform.Flip(Middle).Map(upward).Rotation, 9);

        var larger = DrawingTransform.Scale(2, Corner).Map(box);
        Same(new Vector(5, 6), larger.Center);
        Assert.Equal((2, 0.5, 0.3), (larger.Width, larger.Height, larger.Rotation));
        var smaller = DrawingTransform.Scale(0.5, Corner).Map(box);
        Assert.Equal((1, 0.25), (smaller.Width, smaller.Height));
    }

    [Fact]
    public void CutPin_KeepsItsLeadsAtItsPlaceOnTheContour()
    {
        var pin = new ContourCutPin(new Vector(8, 2), new LineLeadIn { Length = 0.4 }, new NoLeadOut());
        var flipped = DrawingTransform.Flip(Middle).Map(pin);

        Same(new Vector(4, 2), flipped.Point);
        Assert.Equal(0.4, ((LineLeadIn)flipped.LeadIn).Length);
    }

    [Fact]
    public void LabeledRegion_CoversTheSameGeometry()
    {
        var flipped = DrawingTransform.Flip(Middle).Map(new Box(1, 2, 3, 5));
        Assert.Equal((8, 2, 3, 5), (flipped.Left, flipped.Bottom, flipped.Length, flipped.Width));

        var scaled = DrawingTransform.Scale(2, Corner).Map(new Box(1, 2, 3, 5));
        Assert.Equal((1, 2, 6, 10), (scaled.Left, scaled.Bottom, scaled.Length, scaled.Width));
    }

    // The joining line runs up the middle of a 10 x 4 rectangle, or off to one side of it.
    [Theory]
    [InlineData(5, false, true)]
    [InlineData(5, true, true)]
    [InlineData(8, false, true)]
    [InlineData(8, true, true)]
    [InlineData(5, false, false)]
    [InlineData(8, false, false)]
    public void Breakoff_KeepsItsScrapAndItsTabs(double x, bool otherSide, bool flip)
    {
        var join = new Line(x, 0, x, 4);
        List<Entity> part =
            [new Line(0, 0, 10, 0), new Line(10, 0, 10, 4), new Line(10, 4, 0, 4), new Line(0, 4, 0, 0), join];
        var breakoff = new Breakoff
        {
            EdgeIds = [join.Id],
            Flip = otherSide,
            TabWidth = 0.1,
            TabCenters = [0.05, 1.1, 3.95],
        };
        var transform = flip ? DrawingTransform.Flip(new Vector(5, 2)) : DrawingTransform.Scale(2, new Vector(0, 0));
        CheckBreakoff(part, breakoff, transform);
    }

    // Tabs are measured from the joining line's left end, which a flip makes its right end. The
    // line halves the part, so only the side it was on tells which half is scrap.
    [Theory]
    [InlineData(1, 3, false)]
    [InlineData(1, 3, true)]
    [InlineData(2, 2, false)]
    [InlineData(2, 2, true)]
    public void Breakoff_AcrossThePart_KeepsItsScrapAndItsTabs(double left, double right, bool otherSide)
    {
        List<Entity> joins = [new Line(0, left, 4, left), new Line(4, left, 10, right)];
        List<Entity> part =
        [
            new Line(0, 0, 10, 0), new Line(10, 0, 10, 4), new Line(10, 4, 0, 4), new Line(0, 4, 0, 0), .. joins,
        ];
        var breakoff = new Breakoff
        {
            EdgeIds = joins.Select(e => e.Id).ToList(),
            Flip = otherSide,
            TabWidth = 0.1,
            TabCenters = [0.05, 3, 9.9],
        };
        CheckBreakoff(part, breakoff, DrawingTransform.Flip(new Vector(5, 2)));
    }

    // Both halves share one bounding box, so only the edge they do not share tells them apart.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Breakoff_AcrossTheDiagonal_KeepsItsScrap(bool otherSide)
    {
        var join = new Line(0, 0, 10, 4);
        var part = Rectangle(0, 0, 10, 4, join);
        var breakoff = new Breakoff
        {
            EdgeIds = [join.Id],
            Flip = otherSide,
            TabWidth = 0.1,
            TabCenters = [0.05, 3, 9.9],
        };
        CheckBreakoff(part, breakoff, DrawingTransform.Flip(new Vector(5, 2)));
    }

    // Rounding alone decides between equal halves, and scaling rounds differently.
    [Fact]
    public void Breakoff_HalvingThePart_KeepsItsScrapWhenScaled()
    {
        for (var left = 0.05; left < 5; left += 0.23)
        {
            foreach (var factor in new[] { 0.5, 3, 4, 1 / 25.4 })
            {
                var join = new Line(left + 5, 0, left + 5, 4);
                var part = Rectangle(left, 0, left + 10, 4, join);
                var breakoff = new Breakoff { EdgeIds = [join.Id], TabWidth = 0.01, TabCenters = [0.005, 2, 3.995] };
                CheckBreakoff(part, breakoff, DrawingTransform.Scale(factor, new Vector(left, 0)));
            }
        }
    }

    // The tabs a new breakoff gets sit at both ends of its line, half a tab in. Scaled as points
    // they would run off the line, and the breakoff would be cut through.
    [Theory]
    [InlineData(0.5)]
    [InlineData(0.97)]
    [InlineData(3)]
    [InlineData(25.4)]
    public void Breakoff_KeepsItsEndTabsAtTheEnds(double factor)
    {
        var join = new Line(6, 0, 6, 4);
        var part = Rectangle(0, 0, 10, 4, join);
        var breakoff = new Breakoff { EdgeIds = [join.Id], TabWidth = 0.06, TabCenters = [0.03, 1.5, 3.97] };
        var now = MovedLayout(part, breakoff, DrawingTransform.Scale(factor, new Vector(0, 0)));

        Assert.True(now.IsValid, now.Error);
        Assert.Equal(0.03, now.TabCenters[0], 9);
        Assert.Equal(1.5 * factor, now.TabCenters[1], 9);
        Assert.Equal(4 * factor - 0.03, now.TabCenters[2], 9);
    }

    [Fact]
    public void Breakoff_SpacesTabsEvenly_WhenTheyWouldRunIntoEachOther()
    {
        var join = new Line(6, 0, 6, 4);
        var part = Rectangle(0, 0, 10, 4, join);
        var breakoff = new Breakoff { EdgeIds = [join.Id], TabWidth = 0.06, TabCenters = [0.03, 0.2, 3.97] };

        var now = MovedLayout(part, breakoff, DrawingTransform.Scale(0.2, new Vector(0, 0)));
        Assert.True(now.IsValid, now.Error);
        Assert.Equal(new[] { 0.03, 0.4, 0.77 }, now.TabCenters.Select(c => System.Math.Round(c, 9)));

        // No room for three tabs at all: it does not apply, and says why.
        Assert.False(MovedLayout(part, breakoff, DrawingTransform.Scale(0.03, new Vector(0, 0))).IsValid);
    }

    [Fact]
    public void Breakoff_KeepsATabNearAnEndOnTheLine()
    {
        var join = new Line(6, 0, 6, 4);
        var breakoff = new Breakoff { EdgeIds = [join.Id], TabWidth = 0.06, TabCenters = [0.04, 1.5, 3.97] };

        var now = MovedLayout(
            Rectangle(0, 0, 10, 4, join), breakoff, DrawingTransform.Scale(0.5, new Vector(0, 0)));
        Assert.Equal(new[] { 0.03, 0.75, 1.97 }, now.TabCenters.Select(c => System.Math.Round(c, 9)));
    }

    // One that does not apply still moves, for when its line is back.
    [Fact]
    public void FeaturesThatDoNotApply_ScaleTheirTabs()
    {
        var breakoff = new Breakoff { EdgeIds = [Guid.NewGuid()], TabCenters = [1, 2] };
        var cutout = new TabbedCutout { EdgeIds = [Guid.NewGuid()], TabCenters = [1, 2] };
        var part = Rectangle(0, 0, 10, 4);
        var transform = DrawingTransform.Scale(2, new Vector(0, 0));

        var (breakoffs, cutouts) = transform.Map([breakoff], [cutout], part, Moved(transform, part));
        Assert.Equal(new[] { 2.0, 4 }, breakoffs[0].TabCenters);
        Assert.Equal(new[] { 2.0, 4 }, cutouts[0].TabCenters);
    }

    private static List<Entity> Rectangle(
        double left, double bottom, double right, double top, params Entity[] inside) =>
    [
        new Line(left, bottom, right, bottom), new Line(right, bottom, right, top),
        new Line(right, top, left, top), new Line(left, top, left, bottom), .. inside,
    ];

    private static BreakoffLayout MovedLayout(
        List<Entity> part, Breakoff breakoff, DrawingTransform transform)
    {
        var after = Moved(transform, part);
        return BreakoffBuilder.Layout(
            after, Assert.Single(transform.Map([breakoff], [], part, after).Breakoffs));
    }

    // One arc joins part and scrap: flipped, it runs from its other end.
    [Fact]
    public void Breakoff_OnAnArc_KeepsItsTabs()
    {
        var join = new Arc(10, 2, 2, System.Math.PI / 2, 3 * System.Math.PI / 2);
        List<Entity> part =
            [new Line(0, 0, 10, 0), new Line(10, 0, 10, 4), new Line(10, 4, 0, 4), new Line(0, 4, 0, 0), join];
        var breakoff = new Breakoff { EdgeIds = [join.Id], TabWidth = 0.1, TabCenters = [0.1, 1.1, 6] };

        CheckBreakoff(part, breakoff, DrawingTransform.Flip(new Vector(5, 2)));
    }

    private static void CheckBreakoff(List<Entity> part, Breakoff breakoff, DrawingTransform transform)
    {
        var after = Moved(transform, part);
        var was = BreakoffBuilder.Layout(part, breakoff);
        var (breakoffs, _) = transform.Map([breakoff], [], part, after);
        var now = BreakoffBuilder.Layout(after, Assert.Single(breakoffs));

        Assert.True(was.IsValid && now.IsValid, was.Error ?? now.Error);
        Assert.Equal(
            0, transform.Map(Centroid(was.Scrap)).DistanceTo(Centroid(now.Scrap)), 5);
        Assert.Equal(was.TabWidth, now.TabWidth);
        if (transform.IsFlip)
            SamePoints(
                was.TabCenters.Select(was.PointAt).Select(transform.Map),
                now.TabCenters.Select(now.PointAt));
    }

    // The center of the area inside a loop whose entities run end to start.
    private static Vector Centroid(IReadOnlyList<Entity> loop)
    {
        var points = loop
            .SelectMany(e => e is Arc arc ? arc.ToPoints(200) : [((Line)e).StartPoint, ((Line)e).EndPoint])
            .ToList();
        var area = 0.0;
        var sum = new Vector(0, 0);
        for (var i = 0; i < points.Count; i++)
        {
            var (a, b) = (points[i], points[(i + 1) % points.Count]);
            var cross = a.X * b.Y - b.X * a.Y;
            area += cross / 2;
            sum += (a + b) * cross;
        }
        return sum / (6 * area);
    }

    // A hole drawn as one arc all the way round cannot say where a point on it is, so its tabs
    // are spaced evenly rather than lost.
    [Fact]
    public void TabbedCutout_OnAFullArc_KeepsItsTabCount()
    {
        var hole = new Arc(4, 2, 1, 0, 2 * System.Math.PI);
        var part = Rectangle(0, 0, 10, 4, hole);
        var cutout = new TabbedCutout { EdgeIds = [hole.Id], TabWidth = 0.1, TabCenters = [1, 3] };
        var transform = DrawingTransform.Flip(new Vector(5, 2));
        var after = Moved(transform, part);

        Assert.True(TabbedCutoutBuilder.Layout(part, cutout).IsValid);
        var now = TabbedCutoutBuilder.Layout(
            after, Assert.Single(transform.Map([], [cutout], part, after).Cutouts));
        Assert.True(now.IsValid, now.Error);
        Assert.Equal(2, now.TabCenters.Count);

        var scale = DrawingTransform.Scale(2, new Vector(0, 0));
        var scaled = scale.Map([], [cutout], part, Moved(scale, part)).Cutouts;
        Assert.Equal(new[] { 2.0, 6 }, scaled[0].TabCenters);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TabbedCutout_KeepsItsTabs(bool flip)
    {
        List<Entity> hole =
            [new Line(2, 1, 6, 1), new Line(6, 1, 5, 3), new Line(5, 3, 2, 3), new Line(2, 3, 2, 1)];
        List<Entity> part =
            [new Line(0, 0, 10, 0), new Line(10, 0, 10, 4), new Line(10, 4, 0, 4), new Line(0, 4, 0, 0), .. hole];
        var cutout = new TabbedCutout
        {
            EdgeIds = hole.Select(e => e.Id).ToList(),
            TabWidth = 0.1,
            TabCenters = [1, 5, 10.5],
        };
        var transform = flip ? DrawingTransform.Flip(new Vector(5, 2)) : DrawingTransform.Scale(3, new Vector(0, 0));
        var after = Moved(transform, part);

        var was = TabbedCutoutBuilder.Layout(part, cutout);
        var now = TabbedCutoutBuilder.Layout(
            after, Assert.Single(transform.Map([], [cutout], part, after).Cutouts));

        Assert.True(was.IsValid && now.IsValid, was.Error ?? now.Error);
        Assert.Equal(0.1, now.TabWidth);
        SamePoints(was.TabCenters.Select(was.PointAt).Select(transform.Map), now.TabCenters.Select(now.PointAt));
    }

    private static void SamePoints(IEnumerable<Vector> expected, IEnumerable<Vector> actual)
    {
        static List<Vector> Sorted(IEnumerable<Vector> points) =>
            points.OrderBy(p => System.Math.Round(p.X, 6)).ThenBy(p => p.Y).ToList();
        var pairs = Sorted(expected).Zip(Sorted(actual)).ToList();
        Assert.Equal(3, pairs.Count);
        Assert.All(pairs, pair => Assert.Equal(0, pair.First.DistanceTo(pair.Second), 6));
    }
}
