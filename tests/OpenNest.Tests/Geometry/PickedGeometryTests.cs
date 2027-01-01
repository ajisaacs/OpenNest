using OpenNest.Geometry;

namespace OpenNest.Tests.Geometry;

/// <summary>
/// What is cut of a made-up 12 x 8 plate when block inserts draw on it too. Its own hole, where it
/// has one, is 1 across at (6, 4).
/// </summary>
public class PickedGeometryTests
{
    private const double Pi = System.Math.PI;
    private static readonly Vector Middle = new(6, 4);

    private static List<Entity> Rect(double x, double y, double w, double h) =>
        Loop((x, y), (x + w, y), (x + w, y + h), (x, y + h));

    private static List<Entity> Loop(params (double X, double Y)[] points) =>
        points
            .Select((p, i) => (Entity)new Line(
                p.X, p.Y, points[(i + 1) % points.Length].X, points[(i + 1) % points.Length].Y))
            .ToList();

    private static Circle Hole(double radius = 0.5) => new(Middle, radius);

    private static T On<T>(string layer, T entity) where T : Entity
    {
        entity.Layer = new Layer(layer);
        return entity;
    }

    private static PickedGeometry Part(List<Entity> drawn, params List<Entity>[] inserts)
    {
        var view = DrawingViews.Find(drawn, [], null, inserts).Views[0];
        return PickedGeometry.Of(view, drawn, inserts, []);
    }

    private static void AssertSame(IEnumerable<Entity> expected, PickedGeometry part) =>
        Assert.Equal(
            expected.ToHashSet(ReferenceEqualityComparer.Instance),
            part.Entities.ToHashSet(ReferenceEqualityComparer.Instance));

    [Fact]
    public void AnEdgeSplitDifferentlyInABlock_IsCutOnce()
    {
        List<Entity> drawn = [.. Rect(0, 0, 12, 8)];

        var split = Part(drawn, Loop((0, 0), (5, 0), (12, 0), (12, 8), (0, 8)));
        AssertSame(drawn, split);

        // And the other way around.
        List<Entity> pieces = [.. Loop((0, 0), (5, 0), (12, 0), (12, 8), (0, 8))];
        AssertSame(pieces, Part(pieces, Rect(0, 0, 12, 8)));
    }

    // An L whose edges run past both arcs. The one at (12, 8) is inside the sharp outline, the one
    // where the L goes in, at (6, 4), outside it.
    [Fact]
    public void ArcsThatRoundTheOutlinesCorners_AreOnThePart_ButNotCut()
    {
        List<Entity> edges = [.. Loop((0, 0), (12, 0), (12, 8), (6, 8), (6, 4), (0, 4))];
        var outer = new Arc(new Vector(11, 7), 1, 0, Pi / 2);
        var inner = new Arc(new Vector(5, 5), 1, Pi * 3 / 2, 0);
        var elsewhere = new Arc(new Vector(2, 6), 1, Pi * 3 / 2, 0);

        var part = Part([.. edges, outer, inner, elsewhere]);

        AssertSame([.. edges, outer, inner], part);
        Assert.Equal([outer, inner], part.OpenLines);
    }

    [Fact]
    public void ArcsThatRoundTheCornersOfAPartInABlock_AreOnThePart_ButNotCut()
    {
        List<Entity> edges = [.. Loop((0, 0), (12, 0), (12, 8), (6, 8), (6, 4), (0, 4))];
        var outer = new Arc(new Vector(11, 7), 1, 0, Pi / 2);
        var inner = new Arc(new Vector(5, 5), 1, Pi * 3 / 2, 0);

        var part = Part([], [.. edges, outer, inner]);

        AssertSame([.. edges, outer, inner], part);
        Assert.Equal([outer, inner], part.OpenLines);
    }

    // So shallow a corner that its arc alone would count as an open line.
    [Fact]
    public void TheArcOfAShallowCorner_IsLeftOutOnce()
    {
        List<Entity> edges = [.. Loop((0, 0), (12, 0), (12, 4), (6, 8), (0, 8))];
        var (half, radius) = (System.Math.Atan2(4, 6) / 2, 2.0);
        var center = new Vector(6 - radius * System.Math.Tan(half), 8 - radius);
        var arc = new Arc(center, radius, Pi / 2 - 2 * half, Pi / 2);

        var part = Part([.. edges, arc]);

        Assert.Same(arc, Assert.Single(part.OpenLines));
        Assert.Equal(6, part.Entities.Count);
    }

    [Fact]
    public void AnEdgeOnlyPartlyRepeated_IsKept()
    {
        List<Entity> drawn = [.. Rect(0, 0, 12, 8), new Line(2, 2, 5, 2)];
        var longer = new Line(2, 2, 6, 2);

        AssertSame([.. drawn, longer], Part(drawn, [longer]));
    }

    // The insert is turned by any angle and every number in the file has four places.
    [Fact]
    public void ACopyOffByRounding_IsCutOnce()
    {
        var random = new Random(2);
        double R(double value) => System.Math.Round(value, 4);
        for (var n = 0; n < 500; n++)
        {
            var (x, y) = (random.NextDouble() * 4 - 2, random.NextDouble() * 3 - 1.5);
            var turn = random.NextDouble() * 6;
            var (cos, sin) = (System.Math.Cos(turn), System.Math.Sin(turn));
            Vector At(double u, double v) => new(6 + u * cos - v * sin, 4 + u * sin + v * cos);
            Vector Drawn(double u, double v) => new(R(At(u, v).X), R(At(u, v).Y));

            List<Entity> drawn =
            [
                .. Rect(0, 0, 12, 8),
                new Circle(Drawn(x, y), 0.25),
                new Line(Drawn(x + 0.4, y), Drawn(x + 1, y)),
            ];
            List<Entity> insert =
            [
                new Circle(At(R(x), R(y)), 0.25),
                new Line(At(R(x + 1), R(y)), At(R(x + 0.4), R(y))),
            ];

            AssertSame(drawn, Part(drawn, insert));
        }
    }

    [Theory]
    [InlineData(0.6)]
    [InlineData(2.3)]
    public void ALargerCircleOnAHole_IsASymbol(double radius)
    {
        List<Entity> drawn = [.. Rect(0, 0, 12, 8), Hole()];
        var symbol = Hole(radius);

        var part = Part(drawn, [symbol]);

        AssertSame(drawn, part);
        Assert.Equal([symbol], part.Symbols);
    }

    // Cut in what falls out of the hole, it does no harm; it may be a bore, and the circle around
    // it only shows a chamfer or the bolt holes.
    [Fact]
    public void ASmallerCircleAloneInADrawnCircle_IsCut()
    {
        List<Entity> drawn = [.. Rect(0, 0, 12, 8), Hole(2)];
        var bore = Hole(0.75);

        AssertSame([.. drawn, bore], Part(drawn, [bore]));
    }

    // Only what is drawn at the hole goes, and a slot that rounding left open is a slot.
    [Fact]
    public void ASlotAndASlit_InTheInsertOfAHolesSymbol_AreCut()
    {
        List<Entity> drawn = [.. Rect(0, 0, 12, 8), Hole()];
        var slit = new Line(1, 1, 3, 1);
        List<Entity> slot =
        [
            new Line(1.50015, 6, 2.49985, 6),
            new Arc(new Vector(2.5, 6.25), 0.25, -Pi / 2, Pi / 2, false),
            new Line(2.49985, 6.5, 1.50015, 6.5),
            new Arc(new Vector(1.5, 6.25), 0.25, Pi / 2, 1.5 * Pi, false),
        ];

        AssertSame([.. drawn, .. slot], Part(drawn, [Hole(), .. slot]));
        AssertSame([.. drawn, slit], Part(drawn, [Hole(), slit]));

        // Close to the hole, or passing it.
        List<Entity> close = [.. Rect(6.8, 3.8, 0.4, 0.4)];
        close[0] = new Line(6.80015, 3.8, 7.19985, 3.8);
        AssertSame([.. drawn, .. close], Part(drawn, [Hole(), .. close]));
        var past = new Line(2, 1, 11, 7.5);
        AssertSame([.. drawn, past], Part(drawn, [Hole(), past]));

        // Near the hole at one end only, joined to what is not.
        List<Entity> bent = [new Line(7, 4, 7.5, 4), new Line(7.5, 4, 10, 4)];
        AssertSame([.. drawn, .. bent], Part(drawn, [Hole(), .. bent]));
    }

    // Whichever way its lines run, and whichever comes first in the file.
    [Fact]
    public void ASlitOfSeveralLines_IsCutWhole_InAnyOrder()
    {
        List<Entity> drawn = [.. Rect(0, 0, 12, 8), Hole()];
        Vector[] points = [new(7, 4), new(7.5, 4), new(9, 5), new(10, 4)];
        int[][] orders = [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]];
        foreach (var order in orders)
        {
            for (var turned = 0; turned < 8; turned++)
            {
                var slit = order
                    .Select(i => (Entity)((turned >> i & 1) == 0
                        ? new Line(points[i], points[i + 1])
                        : new Line(points[i + 1], points[i])))
                    .ToList();

                AssertSame([.. drawn, .. slit], Part(drawn, [Hole(), .. slit]));
            }
        }

        // A stroke that ends in the middle of a longer slit.
        List<Entity> branch =
            [new Line(7.5, 4, 10, 4), new Line(7.5, 2, 7.5, 4), new Line(7, 4, 7.5, 4)];
        AssertSame([.. drawn, .. branch], Part(drawn, [Hole(), .. branch]));
    }

    // A line and its copy lead back to where they start, but close nothing.
    [Fact]
    public void ALineDrawnTwiceInABlock_IsNoOutline()
    {
        List<Entity> drawn = [.. Rect(0, 0, 12, 8), Hole()];
        var slit = new Line(2, 2, 5, 2);
        AssertSame([.. drawn, slit], Part(drawn, [slit, new Line(5, 2, 2, 2)]));

        var curve = new Arc(new Vector(3, 6), 1, 0, 2, false);
        AssertSame(
            [.. drawn, curve],
            Part(drawn, [curve, new Arc(new Vector(3, 6), 1, 0, 2, false)]));

        // Twice over a hole, it goes with the rest of the symbol.
        List<Entity> center = [Hole(0.7), new Line(5, 4, 7, 4), new Line(5, 4, 7, 4)];
        AssertSame(drawn, Part(drawn, center));
    }

    [Fact]
    public void AHoleOfTwoHalves_IsAnOutline()
    {
        List<Entity> drawn = [.. Rect(0, 0, 12, 8), Hole()];
        List<Entity> halves = [Arc(0, Pi), Arc(Pi, 0)];

        AssertSame(drawn, Part(drawn, halves));
    }

    // The insert is the whole part once more, small enough to pass for a symbol on its hole.
    [Fact]
    public void ASlit_InAnInsertThatRedrawsThePart_IsCut()
    {
        List<Entity> drawn = [.. Rect(4, 2, 4, 4), Hole()];
        var slit = new Line(4.5, 3, 7.5, 3);

        AssertSame([.. drawn, slit], Part(drawn, [.. Rect(4, 2, 4, 4), Hole(), slit]));
    }

    // A hole's symbol: its circle again, and crossing centerlines that would be cut as slits.
    [Fact]
    public void ASymbolWithTheHolesOwnCircle_IsLeftOutWhole()
    {
        List<Entity> drawn = [.. Rect(0, 0, 12, 8), Hole()];
        List<Entity> cross = [new Line(5, 4, 7, 4), new Line(6, 3, 6, 5)];

        var part = Part(drawn, [Hole(), .. cross]);

        AssertSame(drawn, part);
        Assert.Equal(cross, part.Symbols);
    }

    // A nut's threads, corners and square, and a stud's centerline and cross.
    [Fact]
    public void HardwareOnAHole_IsLeftOutWhole()
    {
        List<Entity> drawn = [.. Rect(0, 0, 12, 8), Hole()];
        List<Entity> nut =
            [Hole(0.4), Hole(0.3), .. Rect(5.2, 3.2, 1.6, 1.6), new Line(5.3, 3.2, 5.3, 3.3)];
        List<Entity> stud = [.. Rect(5, 3.98, 2, 0.04), new Line(5.5, 4, 7.5, 4)];

        var part = Part(drawn, nut, stud);

        AssertSame(drawn, part);
        Assert.Equal(nut.Count + stud.Count, part.Symbols.Count);
    }

    [Fact]
    public void ASlotOnlyABlockDraws_IsCut()
    {
        List<Entity> drawn = [.. Rect(0, 0, 12, 8), Hole()];
        List<Entity> slot =
        [
            new Line(2, 2, 3, 2), new Arc(new Vector(3, 2.25), 0.25, -Pi / 2, Pi / 2, false),
            new Line(3, 2.5, 2, 2.5), new Arc(new Vector(2, 2.25), 0.25, Pi / 2, 1.5 * Pi, false),
        ];

        AssertSame([.. drawn, .. slot], Part(drawn, slot));
    }

    [Fact]
    public void BoltHolesAroundADrawnHole_AreCut_ButTheirCircleIsNot()
    {
        List<Entity> drawn = [.. Rect(0, 0, 12, 8), Hole()];
        List<Entity> bolts =
        [
            new Circle(7.5, 4, 0.2), new Circle(6, 5.5, 0.2),
            new Circle(4.5, 4, 0.2), new Circle(6, 2.5, 0.2),
        ];
        var boltCircle = Hole(1.5);

        var part = Part(drawn, [.. bolts, boltCircle]);

        AssertSame([.. drawn, .. bolts], part);
        Assert.Equal([boltCircle], part.Symbols);
    }

    // The drawing has the bolt circle, and the hole in its middle is real.
    [Fact]
    public void ABlocksHoleInsideADrawnBoltCircle_IsCut()
    {
        List<Entity> drawn =
            [.. Rect(0, 0, 12, 8), Hole(1.5), new Circle(7.5, 4, 0.2), new Circle(4.5, 4, 0.2)];
        var center = Hole();

        AssertSame([.. drawn, center], Part(drawn, [center]));
    }

    [Fact]
    public void ABlocksHoleInTheMiddleOfADisc_IsCut()
    {
        List<Entity> disc = [Hole(3)];
        var center = Hole();

        AssertSame([.. disc, center], Part(disc, [center]));
    }

    // The disc's edge is drawn twice, a hair apart: its copy is no hole for the bore to sit on.
    [Theory]
    [InlineData(3, 2.9998)]
    [InlineData(2.9998, 3)]
    public void ABoreInADisc_WhoseEdgeIsDrawnTwice_IsCut(double edge, double copy)
    {
        List<Entity> flange = [Hole(copy), Hole(0.5), Hole(1)];

        var part = Part([Hole(edge)], flange);

        Assert.Contains(flange[1], part.Entities);
        Assert.Contains(flange[2], part.Entities);

        var bore = Hole(0.5);
        part = Part([Hole(edge), Hole(copy)], [Hole(2.99985), bore]);
        Assert.Contains(bore, part.Entities);
    }

    // The picked outline is the block's, however small it is around the drawing's hole.
    [Fact]
    public void ThePartsOwnOutline_IsNeverASymbol()
    {
        var hole = Hole(0.7);
        var disc = Hole(3);
        var view = DrawingViews.Find([hole], [], null, [[disc]]).Views.First(v => v.FromBlock);

        AssertSame([hole, disc], PickedGeometry.Of(view, [hole], [[disc]], []));
    }

    // The bolt holes only the block draws show that the drawn circle is no hole.
    [Fact]
    public void ABlocksHubOnADrawnBoltCircle_IsCut()
    {
        List<Entity> drawn = [.. Rect(0, 0, 12, 8), Hole(1.5)];
        List<Entity> hub = [Hole(2), Hole(), new Circle(7.5, 4, 0.2), new Circle(4.5, 4, 0.2)];

        AssertSame([.. drawn, .. hub], Part(drawn, hub));
    }

    [Fact]
    public void AnOpeningNotAroundTheMiddleOfOneHole_IsCut()
    {
        // Around two holes, then an L with a hole in its corner.
        List<Entity> two = [.. Rect(0, 0, 12, 8), Hole(), new Circle(7.5, 4, 0.5)];
        var window = Rect(5, 3, 3.5, 2);
        AssertSame([.. two, .. window], Part(two, window));

        List<Entity> one = [.. Rect(0, 0, 12, 8), Hole()];
        var angle = Loop((5, 3), (7, 3), (7, 3.2), (5.2, 3.2), (5.2, 5), (5, 5));
        AssertSame([.. one, .. angle], Part(one, angle));
    }

    [Fact]
    public void AnOpeningMoreThanFiveTimesTheHole_IsCut()
    {
        List<Entity> drawn = [.. Rect(0, 0, 12, 8), Hole()];
        var opening = Hole(2.6);

        AssertSame([.. drawn, opening], Part(drawn, [opening]));
    }

    [Fact]
    public void AnOpeningAroundASmallMarkOfItsCenter_IsCut()
    {
        List<Entity> drawn = [.. Rect(0, 0, 12, 8), Hole(0.05)];
        var opening = Rect(4, 2, 4, 4);

        AssertSame([.. drawn, .. opening], Part(drawn, opening));
    }

    // Cut from the drawing's copy, the side would not meet the block's other three.
    [Fact]
    public void ABlocksOutline_StaysClosed_OverALooseCopyOfASide()
    {
        var copy = new Line(0.0003, 0.0003, 11.9997, 0.0003);
        var outline = Rect(0, 0, 12, 8);

        AssertSame(outline, Part([copy], outline));

        var window = Rect(2, 2, 3, 3);
        List<Entity> drawn = [.. Rect(0, 0, 12, 8), new Line(2.0003, 2, 4.9997, 2)];
        AssertSame([.. drawn.Take(4), .. window], Part(drawn, window));
    }

    // All four sides are there twice, but only the block's meet.
    [Fact]
    public void ABlocksOutline_StaysClosed_OverLooseCopiesOfEverySide()
    {
        var outline = Rect(0, 0, 12, 8);
        List<Entity> copies =
        [
            new Line(0.0003, 0, 11.9997, 0), new Line(12, 0.0003, 12, 7.9997),
            new Line(11.9997, 8, 0.0003, 8), new Line(0, 7.9997, 0, 0.0003),
        ];

        AssertSame(outline, Part(copies, outline));
    }

    // Neither is cut from the other's line: a bend is not cut, and a longer line may be left out.
    [Fact]
    public void ABlocksWindow_StaysClosed_OnABendOrALongerLine()
    {
        List<Entity> drawn = [.. Rect(0, 0, 12, 8)];
        var line = new Line(1, 2, 9, 2);
        var window = Rect(2, 2, 3, 3);
        var view = DrawingViews.Find(drawn, []).Views[0];

        AssertSame(
            [.. drawn, line, .. window],
            PickedGeometry.Of(view, [.. drawn, line], [window], [line]));
        AssertSame([.. drawn, line, .. window], Part([.. drawn, line], window));
    }

    // The shared side is cut twice, but no outline is left open.
    [Fact]
    public void OutlinesSharingASide_BothStayClosed()
    {
        List<Entity> drawn = [.. Rect(0, 0, 12, 8), .. Rect(2, 2, 3, 3)];
        var beside = Rect(5, 2, 3, 3);
        var onTheEdge = Rect(0, 6, 1, 2);

        AssertSame([.. drawn, .. beside, .. onTheEdge], Part(drawn, beside, onTheEdge));
    }

    [Fact]
    public void ABlocksLooseLine_GoesForAnotherBlocksOutline()
    {
        List<Entity> drawn = [.. Rect(0, 0, 12, 8)];
        var window = Rect(2, 2, 3, 3);
        List<Entity> withLine = [new Line(2, 2, 5, 2)];

        AssertSame([.. drawn, .. window], Part(drawn, withLine, window));
    }

    [Fact]
    public void TwoInsertsOnTopOfEachOther_AreCutOnce()
    {
        List<Entity> drawn = [.. Rect(0, 0, 12, 8)];
        var window = Rect(2, 2, 3, 3);

        AssertSame([.. drawn, .. window], Part(drawn, window, Rect(2, 2, 3, 3)));
    }

    // It would be left open: the rest of it is not the block's.
    [Fact]
    public void ADrawnWindow_KeepsTheSideItSharesWithABlocks()
    {
        var beside = Rect(5, 2, 3, 3);
        void AssertKept(params Entity[] open)
        {
            List<Entity> drawn = [.. Rect(0, 0, 12, 8), .. open];
            AssertSame([.. drawn, .. beside], Part(drawn, beside));
        }

        // Open at one corner, in two orders, and at every corner by what rounding leaves.
        AssertKept(
            new Line(2, 2, 5, 2), new Line(5, 2, 5, 5), new Line(5, 5, 2, 5),
            new Line(2, 5, 2, 2.001));
        AssertKept(
            new Line(5, 5, 5, 2), new Line(2, 5, 2, 2.001), new Line(2, 5, 5, 5),
            new Line(5, 2, 2, 2));
        AssertKept(
            new Line(2.00015, 2, 4.99985, 2), new Line(5, 2.00015, 5, 4.99985),
            new Line(4.99985, 5, 2.00015, 5), new Line(2, 4.99985, 2, 2.00015));
    }

    [Fact]
    public void TheDrawingItself_IsNotChanged()
    {
        // Every other side runs the wrong way around.
        static List<Entity> Mixed(double x, double y, double w, double h) =>
        [
            new Line(x, y, x + w, y), new Line(x + w, y + h, x + w, y),
            new Line(x + w, y + h, x, y + h), new Line(x, y, x, y + h),
        ];
        var drawn = Mixed(0, 0, 12, 8);
        var window = Mixed(2, 2, 3, 2);
        var view = DrawingViews.Find(Rect(0, 0, 12, 8), []).Views[0];
        string Lines() => string.Join(
            "; ", drawn.Concat(window).Cast<Line>().Select(l => $"{l.StartPoint} {l.EndPoint}"));
        var before = Lines();

        PickedGeometry.Of(view, drawn, [window], []);

        Assert.Equal(before, Lines());
    }

    [Fact]
    public void AMarkInAnInsertOfHardware_IsKept_AndIsNoOutline()
    {
        List<Entity> drawn = [.. Rect(0, 0, 12, 8), Hole()];
        var mark = On("ETCH", new Circle(2, 2, 0.5));
        List<Entity> nut = [Hole(0.7), new Line(5, 4, 7, 4)];

        var part = Part(drawn, [.. nut, mark]);

        AssertSame([.. drawn, mark], part);
        Assert.Equal(nut, part.Symbols);
    }

    [Fact]
    public void AMarkAndACutOfOneShape_AreBothKept()
    {
        List<Entity> drawn = [.. Rect(0, 0, 12, 8), On("ETCH", Hole())];
        var hole = Hole();
        AssertSame([.. drawn, hole], Part(drawn, [hole]));

        List<Entity> cut = [.. Rect(0, 0, 12, 8), Hole()];
        var mark = On("ETCH", Hole(0.7));
        AssertSame([.. cut, mark], Part(cut, [mark]));

        List<Entity> etched = [.. Rect(0, 0, 12, 8), On("ETCH", new Line(2, 2, 5, 2))];
        var slit = new Line(2, 2, 5, 2);
        AssertSame([.. etched, slit], Part(etched, [slit]));
    }

    [Fact]
    public void ABendsLine_IsNeverReplaced()
    {
        List<Entity> drawn = [.. Rect(0, 0, 12, 8)];
        var bend = new Line(2, 2, 5, 2);
        var window = Rect(2, 2, 3, 3);
        var view = DrawingViews.Find(drawn, []).Views[0];

        // Its middle can lie off the part.
        var beside = new Line(11, 4, 15, 4);

        var part = PickedGeometry.Of(view, [.. drawn, bend, beside], [window], [bend, beside]);

        Assert.Contains(bend, part.Entities);
        Assert.Contains(beside, part.Entities);
    }

    public static TheoryData<Entity, Entity, bool> Pairs => new()
    {
        // Two halves, a quarter against the rest, and a half against its whole circle.
        { Arc(0, Pi), Arc(Pi, 0), false },
        { Arc(0, Pi), Arc(0, Pi), true },
        { Arc(Pi, 0, reversed: true), Arc(0, Pi), true },
        { Arc(0, Pi, reversed: true), Arc(0, Pi), false },
        { Arc(Pi / 2, 0), Arc(0, Pi / 2), false },
        { Arc(0, Pi / 2), Arc(1.75 * Pi, Pi), true },
        { Arc(1.75 * Pi, 0.25 * Pi), Arc(-0.25 * Pi, 0.25 * Pi), true },
        { Arc(0, Pi), new Circle(6, 4, 1), true },
        { new Circle(6, 4, 1), Arc(0, Pi), false },
        // Lines that cross, run side by side, or part at a slight angle.
        { new Line(6, 3, 6, 5), new Line(5, 4, 7, 4), false },
        { new Line(5, 4, 7, 4), new Line(5, 4.0007, 7, 4.0007), false },
        { new Line(5, 4, 7, 4), new Line(5, 4, 7, 4.002), false },
        { new Line(5, 4, 7, 4), new Line(7.0002, 4.0001, 5.0002, 4), true },
        // A tenth of a thousandth is a lot to a tiny hole, and a short side is no repeat of a
        // long one it ends on.
        { new Circle(6.0001, 4, 0.001), new Circle(6, 4, 0.001), false },
        { new Line(5, 4, 5, 4.0004), new Line(5, 4, 7, 4), false },
    };

    [Theory]
    [MemberData(nameof(Pairs))]
    public void OnlyWhatRunsAllAlongAnEntity_RepeatsIt(Entity entity, Entity other, bool repeats) =>
        Assert.Equal(repeats, PickedGeometry.IsRepeated(entity, [other]));

    // An outline of shallow curves is made of many of these.
    [Theory]
    [InlineData(12, 0.05)]
    [InlineData(100, 0.2)]
    [InlineData(10000, 2)]
    public void AShortArc_IsNotRepeatedByTheNextOne(double radius, double length)
    {
        var sweep = length / radius;

        Assert.False(PickedGeometry.IsRepeated(
            new Arc(Middle, radius, 1, 1 + sweep, false),
            [new Arc(Middle, radius, 1 + sweep, 1 + 2 * sweep, false)]));
    }

    [Fact]
    public void AnArcInTwoPieces_RepeatsTheWhole()
    {
        Assert.True(PickedGeometry.IsRepeated(
            new Circle(6, 4, 1), [Arc(0, 2), Arc(2, 4), Arc(4, 0)]));
        Assert.False(PickedGeometry.IsRepeated(new Circle(6, 4, 1), [Arc(0, 2), Arc(2.1, 0)]));
    }

    [Fact]
    public void LinesThatCloseNothing_AreHeld_AndListed()
    {
        var fold = new Line(3, 0, 3, 8);
        var fromBlock = new Line(9, 2, 10, 3);
        var mark = On("ETCH", new Line(4, 1, 5, 1));
        List<Entity> drawn = [.. Rect(0, 0, 12, 8), Hole(), fold, mark];

        var part = Part(drawn, [fromBlock]);

        AssertSame([.. drawn, fromBlock], part);
        Assert.Equal([fold, fromBlock], part.OpenLines);
    }

    // A break cut is open on purpose.
    [Fact]
    public void ABreakCut_IsNotListed()
    {
        List<Entity> drawn = [.. Rect(0, 0, 12, 8), On("Break", new Line(3, 0, 3, 8))];

        Assert.Empty(Part(drawn).OpenLines);
    }

    // The converter does not cut a bend's line, so there is nothing to leave out.
    [Fact]
    public void ABendsLine_IsNotListed()
    {
        var bend = new Line(3, 0, 3, 8);
        List<Entity> drawn = [.. Rect(0, 0, 12, 8), bend];
        var view = DrawingViews.Find(drawn, [], null, []).Views[0];

        Assert.Empty(PickedGeometry.Of(view, drawn, [], [bend]).OpenLines);
    }

    // The block closes the part, and its copy of a loose side takes the place of the drawing's.
    [Fact]
    public void ACopyOfTheOutline_IsNotListed()
    {
        var sides = Rect(0, 0, 12, 8);
        List<Entity> drawn = [new Line(0, 0, 12, 0), new Line(3, 3, 4, 4)];
        var view = DrawingViews.Find(drawn, [], null, [sides]).Views[0];

        Assert.Equal([drawn[1]], PickedGeometry.Of(view, drawn, [sides], []).OpenLines);
    }

    // The view is the block's, but the drawing's own copy of its outline is the one cut.
    [Fact]
    public void TheOutlineCutInPlaceOfABlocks_IsNotInsideIt()
    {
        var fold = new Line(3, 0, 3, 8);
        List<Entity> drawn = [.. Rect(0, 0, 12, 8), fold];
        var block = Rect(0, 0, 12, 8);
        var view = DrawingViews.Find([], [], null, [block]).Views[0];

        Assert.Equal([fold], PickedGeometry.Of(view, drawn, [block], []).OpenLines);
    }

    private static Arc Arc(double start, double end, bool reversed = false) =>
        new(Middle, 1, start, end, reversed);
}
