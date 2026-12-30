using OpenNest.Geometry;

namespace OpenNest.Tests.Geometry;

/// <summary>
/// Which lines inside a made-up 20 x 10 plate close nothing, so that they are not cut.
/// </summary>
public class OpenLinesTests
{
    private static List<Entity> Path(params (double X, double Y)[] points) =>
        points.Zip(points.Skip(1), (a, b) => (Entity)new Line(a.X, a.Y, b.X, b.Y)).ToList();

    private static List<Entity> Rect(double x, double y, double w, double h) =>
        Path((x, y), (x + w, y), (x + w, y + h), (x, y + h), (x, y));

    private static Arc ArcOf(double x, double y, double radius, double from, double to) =>
        new(x, y, radius, from * System.Math.PI / 180, to * System.Math.PI / 180);

    private static List<Entity> Plate => Rect(0, 0, 20, 10);

    // What is left out, which must not depend on the order of the file or on how a line runs.
    private static HashSet<Entity> LeftOut(List<Entity> outline, List<Entity> inside)
    {
        var shape = new Shape();
        shape.Entities.AddRange(outline);
        shape.UpdateBounds();
        HashSet<Entity> first = null;
        for (var seed = 0; seed < 8; seed++)
        {
            var order = inside.ToArray();
            if (seed > 0)
                new Random(seed).Shuffle(order);
            foreach (var entity in order.Where((_, i) => (i + seed) % 3 == 1))
                entity.Reverse();
            var found = OpenLines.Find(shape, order)
                .ToHashSet<Entity>(ReferenceEqualityComparer.Instance);
            first ??= found;
            Assert.True(first.SetEquals(found), $"order {seed}");
        }
        return first;
    }

    private static void AssertLeftOut(List<Entity> inside) =>
        Assert.Equal(inside.Count, LeftOut(Plate, inside).Count);

    private static void AssertKept(List<Entity> inside) => Assert.Empty(LeftOut(Plate, inside));

    [Fact]
    public void ALineFromEdgeToEdge_IsLeftOut() => AssertLeftOut(Path((5, 0), (5, 10)));

    [Fact]
    public void ALineThatTouchesNothing_IsLeftOut() => AssertLeftOut(Path((3, 3), (9, 4), (12, 8)));

    [Fact]
    public void ALineAndItsCopy_AreLeftOut() =>
        AssertLeftOut([.. Path((3, 3), (9, 4)), .. Path((9, 4), (3, 3))]);

    [Fact]
    public void AHole_IsKept_AndTheCrossOnItLeftOut()
    {
        var circle = new Circle(new Vector(6, 5), 1);
        var cross = Path((5, 5), (7, 5));
        List<Entity> slot =
        [
            .. Path((11, 4), (14, 4)), ArcOf(14, 5, 1, 270, 90), .. Path((14, 6), (11, 6)),
            ArcOf(11, 5, 1, 90, 270),
        ];

        Assert.Equal(cross.ToHashSet(), LeftOut(Plate, [circle, .. cross, .. slot]));
    }

    // Without its miters the inner line of a chamfer would be cut as a hole, with no warning.
    [Fact]
    public void AClosedChamferLineWithItsMiters_IsKept() => AssertKept(
    [
        .. Rect(0.25, 0.25, 19.5, 9.5),
        .. Path((0, 0), (0.25, 0.25)), .. Path((20, 0), (19.75, 0.25)),
        .. Path((20, 10), (19.75, 9.75)), .. Path((0, 10), (0.25, 9.75)),
    ]);

    // The fold lines of a box: two run from edge to edge and the others between them.
    [Fact]
    public void FoldLinesThatCrossThePart_AreLeftOut() => AssertLeftOut(
    [
        .. Path((0, 2), (20, 2)), .. Path((0, 8), (20, 8)), .. Path((3, 2), (3, 8)),
        .. Path((17, 2), (17, 8)),
    ]);

    // Those of a pan stop at its corner notches.
    [Fact]
    public void FoldLinesThatStopShortOfEachOther_AreLeftOut() => AssertLeftOut(
    [
        .. Path((2, 1), (18, 1)), .. Path((2, 9), (18, 9)), .. Path((1, 2), (1, 8)),
        .. Path((19, 2), (19, 8)), .. Path((1.5, 0.5), (18.5, 0.5)),
        .. Path((0.5, 1.5), (0.5, 8.5)),
    ]);

    // The two lines of a sheet seen on edge.
    [Fact]
    public void LinesSideBySide_AreLeftOut() =>
        AssertLeftOut([.. Path((3, 5), (17, 5)), .. Path((3, 5.05), (17, 5.05))]);

    // Closed only where one line ends along another.
    [Fact]
    public void AnOpeningWithASideThatRunsOn_IsKept()
    {
        AssertKept([.. Path((5, 3), (5, 7), (9, 7), (9, 3)), .. Path((4, 3), (10, 3))]);

        // Its far corner falls short, or the far side is missing.
        AssertKept(
        [
            .. Path((5, 3), (5, 6.98)), .. Path((5.02, 7), (9, 7), (9, 3)),
            .. Path((4, 3), (10, 3)),
        ]);
        AssertKept([.. Path((3, 2), (3, 8)), .. Path((3, 3), (7, 3)), .. Path((3, 7), (7, 7))]);
    }

    // The side along the edge is drawn too, a little short.
    [Fact]
    public void ANotchAllButClosedAlongTheEdge_IsKept() =>
        AssertKept([.. Path((5, 0), (5, 3), (9, 3), (9, 0)), .. Path((8.98, 0), (5, 0))]);

    [Theory]
    [InlineData(3000, 3000)]
    [InlineData(3001, 0)]
    public void OfTooManyLines_NoneAreLeftOut(int count, int leftOut) => Assert.Equal(
        leftOut,
        LeftOut(
            Plate,
            [.. Enumerable.Range(1, count).SelectMany(i => Path((i * 0.006, 2), (i * 0.006, 8)))])
            .Count);

    // The last two are as far in all around as a chamfer's line.
    [Theory]
    [InlineData(3, 5, 4, 0.1)]
    [InlineData(3, 5, 4, 1)]
    [InlineData(0.2, 19.6, 9.6, 0.1)]
    [InlineData(0.2, 19.6, 9.6, 0.01)]
    public void AnOpeningWithSidesThatCross_IsKept(double at, double w, double h, double over) =>
        AssertKept(
        [
            .. Path((at - over, at), (at + w + over, at)),
            .. Path((at + w, at - over), (at + w, at + h + over)),
            .. Path((at + w + over, at + h), (at - over, at + h)),
            .. Path((at, at + h + over), (at, at - over)),
        ]);

    [Fact]
    public void AnOpeningWithACornerThatFallsShortAndOthersThatCross_IsKept() => AssertKept(
    [
        .. Path((8.005, 5), (10.05, 5)), .. Path((10, 4.95), (10, 6.05)),
        .. Path((10.05, 6), (7.95, 6)), .. Path((8, 6.05), (8, 5.005)),
    ]);

    // Beside the edge all around, it is a chamfer's line that was not trimmed well.
    [Fact]
    public void AChamferLineWithACornerThatFallsShortAndOthersThatCross_IsLeftOut() =>
        AssertLeftOut(
        [
            .. Path((0.21, 0.2), (19.9, 0.2)), .. Path((19.8, 0.1), (19.8, 9.9)),
            .. Path((19.9, 9.8), (0.1, 9.8)), .. Path((0.2, 9.9), (0.2, 0.21)),
        ]);

    // Searching a dense hatch would take minutes.
    [Theory]
    [InlineData(141, 1)]
    [InlineData(142, 0)]
    public void WithTooManyCrossings_NothingIsLeftOut(int count, int leftOut)
    {
        var hatch = Enumerable.Range(1, count).Select(i => 2 + i * 0.02)
            .SelectMany(at => Path((2, at), (5, at)).Concat(Path((at, 2), (at, 5))));

        Assert.Equal(leftOut, LeftOut(Plate, [.. hatch, .. Path((15, 0), (15, 10))]).Count);
    }

    [Fact]
    public void TheMarksOfATappedHole_AreLeftOutWithItsThread()
    {
        List<Entity> marks =
            [ArcOf(10, 5, 1.2, 10, 280), .. Path((8, 5), (12, 5)), .. Path((10, 3), (10, 7))];

        Assert.Equal(
            marks.ToHashSet(), LeftOut(Plate, [new Circle(new Vector(10, 5), 1), .. marks]));
    }

    [Fact]
    public void ALineEndingAlongAFlatArc_IsLeftOutWithIt() =>
        AssertLeftOut([ArcOf(10, -20, 25, 80, 100), .. Path((10, 5), (10, 8))]);

    [Fact]
    public void AnArcAndItsCopy_AreLeftOut() =>
        AssertLeftOut([ArcOf(10, -20, 25, 82, 100), ArcOf(10, -20, 25, 82, 100)]);

    [Fact]
    public void ABentLeaderFromTheEdge_IsLeftOut() =>
        AssertLeftOut(Path((5, 0), (5, 3), (8, 3)));

    [Theory]
    [InlineData(0.01)]
    [InlineData(0.2)]
    [InlineData(1.5)]
    public void AHoleWithAGap_IsKept(double gap) => AssertKept(
        Path((5, 3 + gap), (5, 7), (9, 7), (9, 3), (5, 3)));

    [Fact]
    public void ARoundHoleWithAGap_IsKept() => AssertKept([ArcOf(6, 5, 1, 20, 350)]);

    // Its ends nearly meet, which a thread's do not.
    [Theory]
    [InlineData(353)]
    [InlineData(359)]
    public void AHoleDrawnAsAnArc_IsNotTheThreadOfItsCountersink(double end)
    {
        List<Entity> inside = [ArcOf(5, 5, 1, 0, end), new Circle(new Vector(5, 5), 1.3)];

        Assert.Empty(LeftOut(Plate, inside));
    }

    [Fact]
    public void TheThreadOfATappedHole_IsLeftOut()
    {
        var hole = new Circle(new Vector(6, 5), 1);
        var thread = ArcOf(6, 5, 1.2, 20, 290);

        Assert.Equal([thread], LeftOut(Plate, [hole, thread]));

        // One that is not around the hole, or much larger than it, may be another.
        Assert.Empty(LeftOut(Plate, [hole, ArcOf(6.2, 5, 1.2, 20, 290)]));
        Assert.Empty(LeftOut(Plate, [hole, ArcOf(6, 5, 2, 20, 290)]));
        Assert.Empty(LeftOut(Plate, [hole, ArcOf(6, 5, 0.5, 20, 290)]));
    }

    [Fact]
    public void AnOpeningWithoutOneSide_IsKept() =>
        AssertKept(Path((5, 3), (5, 6), (8, 6), (8, 3)));

    [Fact]
    public void HalfARoundHole_AndATriangleWithoutASide_AreKept()
    {
        AssertKept([ArcOf(6, 5, 1, 0, 180)]);
        AssertKept(Path((5, 3), (7, 6.4), (9, 3)));
    }

    [Fact]
    public void ARightAngle_IsLeftOut() => AssertLeftOut(Path((3, 3), (6, 3), (6, 6)));

    // Its line to the edge would say that something is there, were it left.
    [Fact]
    public void WhatIsJoinedToADamagedHole_IsKeptWithIt() => AssertKept(
        [.. Path((5, 3.5), (5, 7), (9, 7), (9, 3), (5, 3)), .. Path((9, 7), (12, 10))]);

    [Fact]
    public void AnOpeningWhoseCornersDoNotMeet_IsKept() => AssertKept(
    [
        .. Path((5.02, 3), (8.98, 3)), .. Path((9, 3.02), (9, 6.98)),
        .. Path((8.98, 7), (5.02, 7)), .. Path((5, 6.98), (5, 3.02)),
    ]);

    // The inner line of a chamfer with a gap in it, joined to the outline or not.
    [Fact]
    public void AChamferLineWithAGap_IsLeftOut()
    {
        var line = Path((0.1, 3), (0.1, 9.9), (19.9, 9.9), (19.9, 0.1), (0.1, 0.1), (0.1, 2.9));

        AssertLeftOut(line);
        AssertLeftOut([.. line, .. Path((0, 0), (0.1, 0.1)), .. Path((20, 10), (19.9, 9.9))]);
    }

    // An opening that leaves a frame, further in or not as even as a chamfer's line.
    [Fact]
    public void AFramesOpeningWithAGap_IsKept()
    {
        AssertKept(Path((1, 3), (1, 9), (19, 9), (19, 1), (1, 1), (1, 2)));
        AssertKept(Path(
            (0.05, 3), (0.05, 9.8), (19.9, 9.8), (19.9, 0.25), (0.05, 0.25), (0.05, 2)));

        // A long slot beside an edge, one way or the other.
        AssertKept(Path((9, 0.2), (1, 0.2), (1, 0.21), (19, 0.21), (19, 0.2), (10, 0.2)));
        AssertKept(Path((0.2, 4), (0.2, 0.7), (0.21, 0.7), (0.21, 9.3), (0.2, 9.3), (0.2, 6)));
    }

    // The bore of a ring is as far from the outside all around as a chamfer's line, but further.
    [Fact]
    public void ABoreWithAGap_IsKept() => Assert.Empty(LeftOut(
        [ArcOf(0, 0, 5, 0, 180), ArcOf(0, 0, 5, 180, 360)], [ArcOf(0, 0, 4, 10, 355)]));

    // As near to the outline all along as a chamfer's line, but only in one place.
    [Fact]
    public void AHoleWithAGapNearAnEdge_IsKept()
    {
        AssertKept([ArcOf(0.5, 0.5, 0.25, 1, 359)]);
        AssertKept([ArcOf(0.5, 5, 0.25, 5, 180), ArcOf(0.5, 5, 0.25, 180, 360)]);
        AssertKept(Path((9, 0.2), (5, 0.2), (5, 0.3), (15, 0.3), (15, 0.2), (9.5, 0.2)));
    }

    // A thin ring's bore runs as a chamfer's line would.
    [Fact]
    public void TheBoreOfAThinRing_IsKept() => Assert.Empty(LeftOut(
        [ArcOf(0, 0, 12, 0, 180), ArcOf(0, 0, 12, 180, 360)], [ArcOf(0, 0, 11.8, 20, 360)]));

    [Fact]
    public void AClosedOpeningThatTouchesTheOutline_IsKept()
    {
        AssertKept(Path((10, 0), (12, 2), (10, 4), (8, 2), (10, 0)));
        AssertKept(Path((10, 0), (12, 3), (8, 3), (10, 0)));
        AssertKept(Rect(5, 0, 4, 3));
        AssertKept([.. Rect(5, 0, 4, 3), .. Path((9, 3), (12, 6))]);
        AssertKept(Path((10, 0), (12, 2), (10, 4), (8, 2), (9.98, 0.02)));
    }

    // With the other lines left out, nothing would be open but the part cut wrong: miters can miss
    // a chamfer's line by a little, and any fold line will do.
    [Theory]
    [InlineData(0.06)]
    [InlineData(0.6)]
    [InlineData(2)]
    public void WithALargeClosedLine_NothingIsLeftOut(double inset)
    {
        var line = Rect(inset, inset, 20 - 2 * inset, 10 - 2 * inset);
        var end = 0.96 * inset;

        AssertKept([.. line, .. Path((0, 0), (end, end)), .. Path((20, 0), (20 - end, end))]);
        AssertKept([.. line, .. Path((5, 0), (5, 10))]);
        AssertKept([new Circle(new Vector(10, 5), 5.5), .. Path((10, 4), (10, 6))]);
        AssertKept([.. line.Skip(1), .. Path((inset, inset), (10, 0), (20 - inset, inset))]);
    }

    [Fact]
    public void WithASmallerClosedLine_OthersAreLeftOut()
    {
        var fold = Path((5, 0), (5, 10));

        Assert.Equal(fold.ToHashSet(), LeftOut(Plate, [.. Rect(6, 1, 6, 8), .. fold]));
        Assert.Equal(fold.ToHashSet(), LeftOut(Plate, [.. Rect(6, 1, 12, 3), .. fold]));
    }

    // They close, but what they close is the base.
    [Fact]
    public void FoldLinesThatMeetAtAPansNotches_AreLeftOut()
    {
        var pan = Path((2, 0), (18, 0), (18, 2), (20, 2), (20, 10), (18, 10), (18, 12), (2, 12),
            (2, 10), (0, 10), (0, 2), (2, 2), (2, 0));
        List<Entity> folds = [.. Rect(2, 2, 16, 8), .. Path((2, 0.5), (18, 0.5))];

        Assert.Equal(folds.ToHashSet(), LeftOut(pan, folds));
    }

    [Fact]
    public void AFoldLineAlsoInPieces_IsLeftOut() =>
        AssertLeftOut([.. Path((3, 0), (3, 10)), .. Path((3, 0), (3, 4), (3, 10))]);

    // The edge is drawn on through it, so the outline does not go around the notch.
    [Fact]
    public void ANotchWithTheEdgeDrawnThroughIt_IsKept()
    {
        AssertKept(Path((5, 0), (5, 3), (9, 3), (9, 0)));
        AssertKept(Path((3, 0), (3, 3), (0, 3)));
        AssertKept([ArcOf(10, 0, 2, 0, 180)]);
        AssertKept([.. Path((5, 0), (5, 2.98)), .. Path((5, 3), (9, 3), (9, 0))]);
        AssertKept(Path((5, 0.02), (5, 3), (9, 3), (9, 0)));
        AssertKept(Path((5, -0.02), (5, 3), (9, 3), (9, 0)));
    }

    [Fact]
    public void AChamferLineAlongSomeSides_IsLeftOut()
    {
        AssertLeftOut(Path((0, 0), (0.1, 0.1), (19.9, 0.1), (20, 0)));
        AssertLeftOut(Path((0, 0), (0.1, 0.1), (19.9, 0.1), (19.9, 9.9), (20, 10)));
    }

    [Fact]
    public void WhatCannotBeJoined_DoesNotThrow()
    {
        List<Entity> inside =
            [new Line(3, 3, 3, 3), new Line(double.NaN, 0, 1, 1), ArcOf(5, 5, 0, 0, 90)];

        Assert.Null(Record.Exception(() => LeftOut(Plate, inside)));
    }
}
