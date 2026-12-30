using OpenNest.Geometry;

namespace OpenNest.Tests.Geometry;

/// <summary>
/// Views whose outline other lines are joined to. Files list lines in any order and draw them
/// either way around, so each case is tried in many.
/// </summary>
public class OuterBoundaryTests
{
    private const int Orders = 200;

    private static List<Entity> Path(params (double X, double Y)[] points) =>
        points.Zip(points.Skip(1), (a, b) => (Entity)new Line(a.X, a.Y, b.X, b.Y)).ToList();

    private static List<Entity> Rect(double x, double y, double w, double h) =>
        Path((x, y), (x + w, y), (x + w, y + h), (x, y + h), (x, y));

    private static double Cos(double degrees) => System.Math.Cos(degrees * System.Math.PI / 180);

    private static double Sin(double degrees) => System.Math.Sin(degrees * System.Math.PI / 180);

    private static Arc ArcOf(double x, double y, double radius, double from, double to) =>
        new(x, y, radius, from * System.Math.PI / 180, to * System.Math.PI / 180);

    // The areas of the views, largest first, which must not depend on the order of the file.
    // Arcs are measured flattened, so a little low.
    private static List<double> Areas(params IEnumerable<Entity>[] drawn)
    {
        var entities = drawn.SelectMany(e => e).ToList();
        List<double> first = null;
        for (var seed = 0; seed < Orders; seed++)
        {
            var random = new Random(seed);
            var copy = entities.Select(e => e.Clone()).ToArray();
            if (seed > 0)
            {
                random.Shuffle(copy);
                foreach (var entity in copy.Where(_ => random.Next(2) == 0))
                    entity.Reverse();
            }

            var views = DrawingViews.Find(copy, []).Views;

            Assert.All(views, view => Assert.True(view.Outline.IsClosed()));
            Assert.All(
                views.SelectMany(view => view.Outline.Entities), e => Assert.Contains(e, copy));
            var areas = views.Select(view => System.Math.Round(view.Area, 2)).ToList();
            first ??= areas;
            Assert.Equal(first, areas);
        }
        return first;
    }

    // Right wherever the order of the file gives nothing. Where it gives an outline, that can be
    // the part as well, and is kept.
    private static void AssertRightOrAsBefore(double area, params IEnumerable<Entity>[] drawn)
    {
        var entities = drawn.SelectMany(e => e).ToList();
        var right = 0;
        for (var seed = 0; seed < Orders; seed++)
        {
            var random = new Random(seed);
            var copy = entities.Select(e => e.Clone()).ToArray();
            random.Shuffle(copy);
            var before = AreasOf(ShapeBuilder.GetShapes(copy.Select(e => e.Clone())));

            var found = AreasOf(OuterBoundary.Find(copy));

            if (found is [var only] && System.Math.Abs(only - area) < 0.01)
                right++;
            else
                Assert.Equal(before, found);
            Assert.NotEmpty(found);
        }
        Assert.True(right > Orders / 10, $"right in {right} of {Orders} orders");
    }

    private static void AssertFoundOnlyAsBefore(List<Entity> drawn)
    {
        for (var seed = 0; seed < Orders; seed++)
        {
            var copy = drawn.Select(e => e.Clone()).ToArray();
            new Random(seed).Shuffle(copy);
            var before = AreasOf(ShapeBuilder.GetShapes(copy.Select(e => e.Clone())));

            Assert.Equal(before, AreasOf(OuterBoundary.Find(copy)));
        }
    }

    private static List<double> AreasOf(IEnumerable<Shape> shapes) =>
        shapes.Where(shape => shape.IsClosed())
            .Select(shape => System.Math.Round(shape.Area(), 2)).Order().ToList();

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    public void AChamferLineAndItsMiters_AreInsideThePlate(int miters)
    {
        var corners = new[]
        {
            Path((0, 0), (0.25, 0.25)), Path((10, 0), (9.75, 0.25)),
            Path((10, 6), (9.75, 5.75)), Path((0, 6), (0.25, 5.75)),
        };

        AssertRightOrAsBefore(60,
            Rect(0, 0, 10, 6), Rect(0.25, 0.25, 9.5, 5.5),
            corners.Take(miters).SelectMany(miter => miter));
    }

    // Also where the order of the file gives the inner line.
    [Fact]
    public void AChamferLineWithAllItsMiters_IsNeverThePart() =>
        Assert.Equal([60], Areas(
            Rect(0, 0, 10, 6), Rect(0.25, 0.25, 9.5, 5.5), Path((0, 0), (0.25, 0.25)),
            Path((10, 0), (9.75, 0.25)), Path((10, 6), (9.75, 5.75)), Path((0, 6), (0.25, 5.75))));

    [Fact]
    public void ADiagonal_LeavesThePlateWhole() =>
        AssertRightOrAsBefore(60, Rect(0, 0, 10, 6), Path((10, 0), (0, 6)));

    [Fact]
    public void LooseLinesAtItsCorners_LeaveThePlateAsItIs() =>
        Assert.Equal([60], Areas(
            Rect(0, 0, 10, 6), Path((0, 0), (-2, -1), (-3, -1)), Path((10, 6), (8, 5)),
            Path((10, 0), (11, -1)), Path((0, 6), (-1, 7))));

    // Its inner line closes, and offered as the part it would be a little too small.
    [Fact]
    public void AChamferLineInsideAnOpenEdge_IsNotOfferedAsThePart()
    {
        var edge = Path((0, 0.01), (0, 6), (10, 6), (10, 0), (0, 0));
        var line = Rect(0.25, 0.25, 9.5, 5.5);
        List<Entity> miters = [.. Path((10, 6), (9.75, 5.75)), .. Path((10, 0), (9.75, 0.25))];

        Assert.Empty(DrawingViews.Find([.. miters, .. edge, .. line], []).Views);
    }

    [Fact]
    public void OutlinesThatMeetAtACorner_AreViewsOfTheirOwn() =>
        Assert.Equal([60, 0.5], Areas(
            Rect(0, 0, 10, 6), Path((0, 0), (-1, 0), (0, -1), (0, 0))));

    [Fact]
    public void OutlinesALineJoins_AreViewsOfTheirOwn() =>
        Assert.Equal([60, 12], Areas(
            Rect(0, 0, 10, 6), Path((10, 6), (14, 8)), Rect(14, 8, 4, 3)));

    [Fact]
    public void AChamferLineInsideAnEdgeWithASideMissing_IsNotOfferedAsThePart()
    {
        var edge = Path((0, 6), (10, 6), (10, 0), (0, 0));
        var line = Rect(0.25, 0.25, 9.5, 5.5);
        List<Entity> miters = [.. Path((10, 6), (9.75, 5.75)), .. Path((10, 0), (9.75, 0.25))];

        Assert.Empty(DrawingViews.Find([.. miters, .. edge, .. line], []).Views);
    }

    // With all of its miters, only the side with the gap comes loose, and a missing one nothing.
    [Theory]
    [InlineData(10, 6, 0.25)]
    [InlineData(6, 6, 0.25)]
    [InlineData(40, 2, 0.25)]
    [InlineData(10, 10, 2)]
    public void AnOpenOrMissingSideWithItsMiters_IsNotOfferedTooSmall(
        double w, double h, double c)
    {
        List<Entity> inside =
        [
            .. Rect(c, c, w - 2 * c, h - 2 * c),
            .. Path((0, 0), (c, c)), .. Path((w, 0), (w - c, c)),
            .. Path((w, h), (w - c, h - c)), .. Path((0, h), (c, h - c)),
        ];
        List<Entity> atACorner = [.. Path((0, 0), (w, 0), (w, h), (0, h), (0, 0.00015)), .. inside];
        List<Entity> alongASide =
            [.. Path((0, h / 2), (0, 0), (w, 0), (w, h), (0, h), (0, h / 2 + 0.01)), .. inside];

        List<Entity> without = [.. Path((0, 0), (w, 0), (w, h), (0, h)), .. inside];

        Assert.Empty(OuterBoundary.Find(atACorner));
        Assert.Empty(OuterBoundary.Find(alongASide));
        Assert.Empty(OuterBoundary.Find(without));
    }

    // Lines projected from it to the next view, or a dimension drawn as lines, enclose more.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void APartFoundInTheOrderOfTheFile_StaysAsItIs(double away)
    {
        List<Entity> drawn =
        [
            .. Rect(0, 0, 10, 6), .. Path((0, 6), (0, 6 + away)), .. Path((10, 6), (10, 6 + away)),
            .. Path((0, 6 + away), (10, 6 + away)),
        ];

        Assert.Equal(60, Assert.Single(OuterBoundary.Find(drawn)).Area(), 6);
    }

    // The usual two dimensions, and a view much larger than the part.
    [Fact]
    public void APartWithItsLengthAndWidthDrawnOn_StaysAsItIs()
    {
        List<Entity> dimensioned =
        [
            .. Rect(0, 0, 10, 6), .. Path((0, 6), (0, 7), (10, 7), (10, 6)),
            .. Path((10, 0), (11, 0), (11, 6), (10, 6)),
        ];
        List<Entity> projected =
        [
            .. Rect(0, 0, 10, 2), .. Rect(0, 8, 10, 0.5),
            .. Path((0, 2), (0, 8)), .. Path((10, 2), (10, 8)),
        ];
        List<Entity> tab =
        [
            .. Path((7, 8), (3, 8), (3, 6), (0, 6), (0, 0), (10, 0), (10, 6), (7, 6), (7, 8)),
            .. Path((0, 0), (0, -1), (10, -1), (10, 0)), .. Path((0, 0), (-1, 0), (-1, 8), (3, 8)),
        ];

        Assert.Equal(60, Assert.Single(OuterBoundary.Find(dimensioned)).Area(), 6);
        Assert.Equal(68, Assert.Single(OuterBoundary.Find(tab)).Area(), 6);
        Assert.Equal(20, OuterBoundary.Find(projected).Max(shape => shape.Area()), 6);
    }

    // The side is hardly longer than the chamfer is wide.
    [Fact]
    public void AGapInACutCorner_IsNotOfferedTooSmall() =>
        Assert.Empty(OuterBoundary.Find(
        [
            .. Path((9.75, 0), (0, 0), (0, 6), (10, 6), (10, 0.25), (9.7502, 0.0002)),
            .. Path((9.6464, 0.25), (0.25, 0.25), (0.25, 5.75), (9.75, 5.75), (9.75, 0.3536)),
            .. Path((9.75, 0.3536), (9.6464, 0.25)),
            .. Path((9.75, 0), (9.6464, 0.25)), .. Path((10, 0.25), (9.75, 0.3536)),
            .. Path((0, 0), (0.25, 0.25)), .. Path((0, 6), (0.25, 5.75)),
            .. Path((10, 6), (9.75, 5.75)),
        ]));

    // The chamfer's line ends on the sides, which are drawn in pieces there.
    [Fact]
    public void AMissingEndBesideAChamferLine_IsNotOfferedTooSmall()
    {
        List<Entity> straight =
        [
            .. Path((0, 0), (0.25, 0), (10, 0), (10, 6), (0.25, 6), (0, 6)),
            .. Path((0.25, 0), (0.25, 6)),
        ];
        Assert.Empty(OuterBoundary.Find(straight));
    }

    // Following more would take seconds, and no part has as many.
    [Fact]
    public void MoreThanThreeThousandLines_AreJoinedInTheOrderOfTheFile()
    {
        var round = Enumerable.Range(0, 3001)
            .Select(i => (100 * Cos(i * 360.0 / 3000), 100 * Sin(i * 360.0 / 3000))).ToArray();
        List<Entity> drawn = [.. Path(round), .. Path((100, 0), (120, 0))];

        Assert.Empty(OuterBoundary.Find(drawn));
        List<Entity> fewer = [.. Path(round).Skip(2), .. Path(round[0], round[2]), drawn[^1]];
        Assert.Single(OuterBoundary.Find(fewer));
    }

    // Joined to its edge by one miter only, all of the open edge is loose.
    [Fact]
    public void AnOpenEdgeAroundAChamferLine_IsNotOfferedAsThatLine() =>
        Assert.Empty(OuterBoundary.Find(
        [
            .. Path((0, 6), (0.25, 5.75)),
            .. Path((0, 2), (0, 0), (10, 0), (10, 6), (0, 6), (0, 2.01)),
            .. Rect(0.25, 0.25, 9.5, 5.5),
        ]));

    // Deeper than a chamfer goes, so its lines inside are only that.
    [Fact]
    public void ADeepNotchWithLinesInsideFromItsCorners_IsFollowed() =>
        AssertRightOrAsBefore(52,
            Path((0, 0), (10, 0), (10, 6), (6, 6), (6, 2), (4, 2), (4, 6), (0, 6), (0, 0)),
            Path((4, 2), (3, 1)), Path((6, 2), (7, 1)), Path((3, 1), (7, 1)));

    // What is left of a trimmed line, along one of its sides.
    [Fact]
    public void AStubAtACorner_ChangesNothing() =>
        Assert.Equal([60], Areas(
            Rect(0, 0, 10, 6), Path((10, 0), (9.8, -0.02)), Path((10, 6), (8, 5))));

    // The ends at one corner can be too far apart without the short line between them.
    [Fact]
    public void AnOutlineThatDoesNotQuiteClose_IsNoView() =>
        Assert.All(
            OuterBoundary.Find(
            [
                .. Path((0, 0), (10, 0), (10, 6), (0, 6), (0, 0.00019)),
                .. Path((0, 0.00014), (0, 0.00005)), .. Path((10, 6), (8, 5)),
            ]),
            shape => Assert.True(shape.IsClosed()));

    // A line across a corner: the order of the file gives the corner, which is no part.
    [Fact]
    public void ASmallOutlineFoundFirst_IsNotThePart()
    {
        List<Entity> drawn =
        [
            .. Path((0, 0), (1, 0), (0, 1), (0, 0)),
            .. Path((1, 0), (10, 0), (10, 6), (0, 6), (0, 1)),
        ];

        Assert.Equal(60, Assert.Single(OuterBoundary.Find(drawn)).Area(), 6);
    }

    // Along the top and back again by its second copy, then across: no outline runs that way.
    [Fact]
    public void AnOutlineThatPassesACornerTwice_IsNotThePart()
    {
        List<Entity> drawn =
        [
            .. Path((10, 0), (10, 6), (0, 6), (10, 6), (0, 0), (10, 0)), .. Path((0, 6), (0, 0)),
        ];

        Assert.Equal(60, Assert.Single(OuterBoundary.Find(drawn)).Area(), 6);
    }

    // No arc of it starts where the outline is first reached, and each is cut more than once.
    [Fact]
    public void ACircleOfArcsThatOverlap_IsFollowed() =>
        Assert.Equal([System.Math.Round(4 * System.Math.PI, 2)], Areas(
        [
            ArcOf(0, 0, 2, 60, 105), ArcOf(0, 0, 2, 105, 150), ArcOf(0, 0, 2, 195, 240),
            ArcOf(0, 0, 2, 195, 105), ArcOf(0, 0, 2, 150, 60),
        ]));

    // The top is on the outside only beside the tab, and the part cannot hold a piece of it. The
    // square at the other corner is not offered in its place.
    [Fact]
    public void AnOutsideOnlyPartOfALineIsOn_IsNotFollowed()
    {
        List<Entity> drawn =
        [
            .. Path((0, 0), (10, 0), (13, 0), (13, -3), (10, -3), (10, 0), (10, 6), (0, 6)),
            .. Path((0, 6), (0, 8), (4, 8), (4, 6)), .. Path((0, 6), (0, 0)),
        ];

        Assert.Empty(OuterBoundary.Find(drawn));
    }

    // Arcs with ends more than a full turn apart close nothing that can be followed.
    [Fact]
    public void ArcsOfMoreThanATurn_DoNotThrow()
    {
        List<Entity> drawn = [ArcOf(1, 1, 1, 315, 630), ArcOf(1, 1, 1, 495, -90)];

        Assert.Null(Record.Exception(() => OuterBoundary.Find(drawn)));
        drawn.Reverse();
        Assert.Null(Record.Exception(() => OuterBoundary.Find(drawn)));
    }

    // At a corner that goes in and the next that goes out, they lead the same way, but inside.
    [Fact]
    public void MitersThatMissTheChamferLineOfATee_ChangeNothing()
    {
        (double X, double Y)[] tee =
            [(8, 0), (12, 0), (12, 8), (20, 8), (20, 12), (0, 12), (0, 8), (8, 8)];
        (double X, double Y)[] inner =
        [
            (8.125, 0.125), (11.875, 0.125), (11.875, 8.125), (19.875, 8.125),
            (19.875, 11.875), (0.125, 11.875), (0.125, 8.125), (8.125, 8.125),
        ];
        var miters = tee.Zip(inner, (a, b) =>
            Path(a, (a.X + 0.99 * (b.X - a.X), a.Y + 0.99 * (b.Y - a.Y)))).ToArray();

        Assert.Equal(
            112,
            Areas([Path([.. tee, tee[0]]), Path([.. inner, inner[0]]), .. miters])[0],
            6);
    }

    // At an inside corner the chamfer's line that leads on past it runs inside, as a miter does.
    // Where the end is at 30 degrees, it halves the corner like one as well.
    [Theory]
    [InlineData(0)]
    [InlineData(30)]
    public void ATeeWithoutTheEndOfItsStem_IsFoundOnlyAsBefore(double slope)
    {
        var (rise, up) = (Sin(slope) / Sin(90 - slope), 0.25 / Sin(90 - slope));
        var (left, right) = ((6.25, 0.25 * rise + up), (13.75, 7.75 * rise + up));
        List<Entity> tee =
        [
            .. Path((6, 0), (6, 12), (0, 12), (0, 18), (20, 18), (20, 12), (14, 12),
                (14, 8 * rise)),
            .. Path((6.25, 12), left, right, (13.75, 12)),
            .. Path((6, 0), left), .. Path((14, 8 * rise), right),
        ];
        AssertFoundOnlyAsBefore(tee);
    }

    // Outside of what is found they are what is left of the edge, though they halve its corners.
    [Fact]
    public void MitersOfATeeWithoutItsEdge_AreFoundOnlyAsBefore()
    {
        var line = Path((8.125, 0.125), (11.875, 0.125), (11.875, 8.125), (19.875, 8.125),
            (19.875, 11.875), (0.125, 11.875), (0.125, 8.125), (8.125, 8.125), (8.125, 0.125));
        List<Entity> tee =
        [
            .. line, .. Path((8, 0), (8.125, 0.125)), .. Path((12, 0), (11.875, 0.125)),
            .. Path((12, 8), (11.875, 8.125)), .. Path((20, 8), (19.875, 8.125)),
            .. Path((20, 12), (19.875, 11.875)), .. Path((0, 12), (0.125, 11.875)),
            .. Path((0, 8), (0.125, 8.125)), .. Path((8, 8), (8.125, 8.125)),
        ];
        AssertFoundOnlyAsBefore(tee);
    }

    // A block insert turns its arcs past a full turn.
    [Fact]
    public void ATurnedRoundEnd_IsFollowed()
    {
        List<Entity> slot =
        [
            .. Path((0, 0), (10, 0), (10, 4), (0, 4)), ArcOf(0, 2, 2, 90, 270),
            ArcOf(0, 2, 2, 90, 180), ArcOf(0, 2, 2, 180, 270), .. Path((-2, 2), (3, 2)),
        ];
        slot.ForEach(entity => entity.Rotate(1.5 * System.Math.PI));

        Assert.Equal([System.Math.Round(40 + 2 * System.Math.PI, 2)], Areas(slot));
    }

    // The left end reaches past every corner, so no corner is the outermost point.
    [Fact]
    public void ARoundEnd_IsFollowed()
    {
        var slot = Path((0, 0), (10, 0), (10, 4), (0, 4)).Append(ArcOf(0, 2, 2, 90, 270));
        var chord = Path((0, 4), (0, 0));

        AssertRightOrAsBefore(40 + 2 * System.Math.PI, slot, chord);
    }

    // Both leave the corner the same way; only the bend of the arc tells which is outside.
    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    public void AnArcAndALineTangentToIt_AreToldApart(double radius)
    {
        var side = radius * System.Math.Sin(System.Math.PI / 6);
        var rise = radius - radius * System.Math.Cos(System.Math.PI / 6);
        var arc = ArcOf(0, radius, radius, 270, 300);
        // As a file rounded to a few places has it: the line starts out just inside the arc.
        var under = Path((0, 0), (side, 0.00005), (side, rise));
        var above = Path((side, rise), (side, radius), (0, radius), (0, 0));

        var whole = System.Math.Round(side * radius, 2);

        Assert.Equal([whole], Areas([arc], under, above));
    }

    // Arcs of one circle that only partly cover each other, with a line at each of their ends.
    [Fact]
    public void ARoundSideDrawnWholeAndInPieces_IsOneSide() =>
        AssertRightOrAsBefore(4 * System.Math.PI,
            [ArcOf(0, 0, 2, 30, 330), ArcOf(0, 0, 2, 30, 100), ArcOf(0, 0, 2, 100, 210)],
            [ArcOf(0, 0, 2, 210, 330), ArcOf(0, 0, 2, 330, 30)],
            Path((2 * Cos(100), 2 * Sin(100)), (0, 0), (2 * Cos(210), 2 * Sin(210))));

    // An arc that bulges across a side: where it does, the outside is part of a line only.
    [Fact]
    public void AnArcAcrossASide_LeavesTheOutlinesAsTheyWere()
    {
        List<Entity> drawn = [.. Rect(0, 0, 10, 6), ArcOf(5, 0, 5, 180, 360)];
        List<Entity> across =
        [
            .. Rect(20, 0, 10, 6), .. Path((20, 0), (22, 5)), .. Path((28, 5), (30, 0)),
            ArcOf(25, 5, 3, 0, 180),
        ];

        AssertRightOrAsBefore(60 + 12.5 * System.Math.PI, drawn);
        Assert.Equal(
            ShapeBuilder.GetShapes(across.Select(e => e.Clone()))
                .Where(shape => shape.IsClosed()).Select(shape => shape.Area()).Order(),
            OuterBoundary.Find(across).Select(shape => shape.Area()).Order());
    }

    // Its direction and first line too: only what others are joined to is followed anew.
    [Fact]
    public void AnOutlineNothingMeets_IsFoundInTheOrderOfTheFile()
    {
        var plate = Path((10, 0), (10, 6), (0, 6), (0, 0), (10, 0));

        Assert.Equal(plate, Assert.Single(OuterBoundary.Find(plate)).Entities);
    }

    [Fact]
    public void ASideDrawnWholeAndInPieces_IsOneSide() =>
        Assert.Equal([60], Areas(Rect(0, 0, 10, 6), Path((0, 0), (4, 0), (10, 0))));

    // Rounded over the sharp corner it was sketched with: the arc leaves both sides on the way.
    [Fact]
    public void ACornerDrawnSharpAndRounded_IsSharp() =>
        AssertRightOrAsBefore(60,
            Rect(0, 0, 10, 6),
            Path((0, 0), (9, 0)), Path((10, 1), (10, 6)), [ArcOf(9, 1, 1, 270, 360)]);

    // The same, where one of the sides is an arc and reaches further than any corner.
    [Fact]
    public void ACornerOnAnArcDrawnSharpAndRounded_IsSharp()
    {
        var end = new Vector(0, 4);
        var before = ArcOf(0, 2, 2, 120, 270);

        AssertRightOrAsBefore(40 + 2 * System.Math.PI,
            Path((0, 0), (10, 0), (10, 4), (0, 4)), [ArcOf(0, 2, 2, 90, 270), before],
            [new Line(before.StartPoint(), new Vector(1, 4)), new Line(new Vector(1, 4), end)]);
    }

    // As a bend line along the foot of a tab is.
    [Fact]
    public void ALineAcrossTheFootOfATab_LeavesTheTabOn() =>
        AssertRightOrAsBefore(68,
            Path((0, 0), (10, 0), (10, 6), (7, 6), (7, 8), (3, 8), (3, 6), (0, 6), (0, 0)),
            Path((0, 6), (10, 6)));

    // The outside cannot be followed from corner to corner where the lines cross, so these are
    // found as they always were: in the order of the file.
    [Fact]
    public void OutlinesThatCross_AreFoundInTheOrderOfTheFile()
    {
        var first = Rect(0, 0, 10, 6);
        var second = Path((15, 3), (15, 9), (5, 9), (5, 3), (15, 3));

        var views = DrawingViews.Find([.. first, .. second, .. Path((10, 0), (5, 3))], []).Views;

        Assert.Equal([60, 60], views.Select(view => System.Math.Round(view.Area, 2)));
    }

    [Fact]
    public void ALooseLineAlongASide_ChangesNothing() =>
        Assert.Equal([60], Areas(Rect(0, 0, 10, 6), Path((0, 0), (4, 0)), Path((10, 6), (10, 2))));

    [Fact]
    public void ALooseLineDrawnTwice_IsNoView() =>
        Assert.Equal([60], Areas(
            Rect(0, 0, 10, 6), Path((0, 0), (-2, -1)), Path((0, 0), (-2, -1))));

    // Its two sides leave the point in all but the same direction.
    [Fact]
    public void ANeedle_IsFollowedToItsPointAndBack() =>
        Assert.Equal([60], Areas(
            Path((0, 0), (10, 0), (10, 3), (20, 3.0001), (10, 3.0002), (10, 6), (0, 6), (0, 0)),
            Path((10, 6), (8, 5))));

    [Fact]
    public void ASideDrawnTwice_IsOneSide() =>
        Assert.Equal([60], Areas(Rect(0, 0, 10, 6), Path((0, 0), (10, 0)), Path((0, 0), (0, 6))));

    [Fact]
    public void AHalfRoundDrawnTwice_IsOneHalfRound() =>
        Assert.Equal([System.Math.Round(2 * System.Math.PI, 2)], Areas(
            [ArcOf(0, 0, 2, 0, 180), ArcOf(0, 0, 2, 0, 180)], Path((-2, 0), (2, 0))));

    // A slit cut in and back out is one curve once import drops its second copy.
    [Fact]
    public void ACurvedSlitFromACorner_IsInsideThePart() =>
        Assert.Equal([60], Areas(
            Path((0, 0), (10, 0), (10, 4), (10, 6), (0, 6), (0, 0)), [ArcOf(8, 4, 2, 270, 360)]));

    // Shorter than the distance at which two ends count as one.
    [Fact]
    public void ALineTooShortToSee_ChangesNothing() =>
        Assert.Equal([60], Areas(
            Path((0, 0), (10, 0), (10, 6), (0, 6), (0, 0.00005), (0, 0)), Path((10, 6), (8, 5))));

    // Barely longer than that, with a line joined to each of its ends.
    [Theory]
    [InlineData(0.00012)]
    [InlineData(0.0003)]
    [InlineData(0.002)]
    public void ATinyCorner_IsFollowed(double size) =>
        AssertRightOrAsBefore(60,
            Path((0, 0), (10 - size, 0), (10, size), (10, 6), (0, 6), (0, 0)),
            Path((10 - size, 0), (5, 3), (10, size)));

    // Without it the outline would be open: the lines beside it end too far apart.
    [Fact]
    public void ALineTooShortToSee_CanCloseAnOutline() =>
        Assert.Equal([60], Areas(
            Path((0, 0), (10, 0), (10, 6), (0, 6), (0, 0.00019)),
            Path((0, 0.00014), (0, 0.00005))));

    [Fact]
    public void AnOutlineThatNeverCloses_IsNoView() =>
        Assert.Empty(Areas(
            Path((0, 0), (10, 0), (10, 6), (0, 6), (0, 0.01)), Path((10, 6), (8, 5))));

    [Fact]
    public void ABorderALineTouches_IsStillAFrame()
    {
        var plate = Rect(5, 5, 6, 4);
        var texts = Enumerable.Range(0, 5).Select(i => new Vector(20, 1 + i * 0.5)).ToList();

        var views = DrawingViews.Find(
            [.. Rect(0, 0, 22, 17), .. Path((0, 0), (-0.5, -0.5)), .. plate],
            [new Vector(5, 5), new Vector(11, 5)], texts);

        Assert.Single(views.Frames);
        Assert.Equal(24, views.Proposed.Area, 6);
    }
}
