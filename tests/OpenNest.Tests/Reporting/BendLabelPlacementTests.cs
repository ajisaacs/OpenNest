using OpenNest.Reporting;
using PdfSharp.Drawing;

namespace OpenNest.Tests.Reporting;

public sealed class BendLabelPlacementTests
{
    private static readonly XRect Page = new(0, 0, 600, 600);

    // A 200 x 400 point rectangle, the part's outline.
    private static readonly IReadOnlyList<XPoint> Outline =
        [new(200, 100), new(400, 100), new(400, 500), new(200, 500), new(200, 100)];

    [Fact]
    public void Place_KeepsALabelThatFitsOnItsLine()
    {
        var spot = Assert.Single(BendLabelPlacement.Place(
            [(new XPoint(300, 480), new XPoint(300, 120), new XSize(100, 10))], [Outline], [], Page));

        Assert.NotNull(spot);
        Assert.Null(spot.Leader);
        Assert.Equal(new XPoint(300, 300), spot.Center);
        Assert.Equal(-90, spot.Angle);
    }

    [Fact]
    public void Place_MovesALabelLongerThanItsLineBesideItWithALeader()
    {
        // A short bend on a tab at the outline's left edge; its label is far longer than it.
        var tab = (IReadOnlyList<XPoint>)[new(200, 140), new(190, 140), new(190, 160), new(200, 160)];
        var spot = Assert.Single(BendLabelPlacement.Place(
            [(new XPoint(200, 160), new XPoint(200, 140), new XSize(100, 10))], [Outline, tab], [], Page));

        Assert.NotNull(spot);
        var leader = Assert.IsType<(XPoint From, XPoint To)>(spot.Leader);
        Assert.Equal(0, spot.Angle);
        Assert.Equal(new XPoint(200, 150), leader.From);
        Assert.True(Page.Contains(spot.Box));
        AssertClear(spot.Box, Outline);
        AssertClear(spot.Box, tab);
        AssertClear(spot.Box, [new XPoint(200, 160), new XPoint(200, 140)]);
        // The leader ends on the label's box.
        Assert.True(BendLabelPlacement.SegmentTouches(Inflate(spot.Box, 0.01), leader.To, leader.To));
    }

    [Fact]
    public void Place_MovesALabelThatWouldHideAHole()
    {
        // A slot across the bend's middle: a label there would cover it.
        var slot = (IReadOnlyList<XPoint>)[new(296, 290), new(304, 290), new(304, 310), new(296, 310), new(296, 290)];
        var spot = Assert.Single(BendLabelPlacement.Place(
            [(new XPoint(300, 480), new XPoint(300, 120), new XSize(100, 10))], [Outline, slot], [], Page));

        Assert.NotNull(spot);
        Assert.NotNull(spot.Leader);
        AssertClear(spot.Box, slot);
        AssertClear(spot.Box, Outline);
    }

    [Fact]
    public void Place_AvoidsDimensionLabelsAndEarlierLabels()
    {
        var dimension = new XRect(80, 140, 110, 20);
        var spots = BendLabelPlacement.Place(
            [
                (new XPoint(200, 160), new XPoint(200, 140), new XSize(100, 10)),
                (new XPoint(200, 175), new XPoint(200, 165), new XSize(100, 10)),
            ],
            [Outline], [dimension], Page);

        var first = Assert.IsType<BendLabelSpot>(spots[0]);
        var second = Assert.IsType<BendLabelSpot>(spots[1]);
        Assert.False(first.Box.IntersectsWith(dimension));
        Assert.False(second.Box.IntersectsWith(dimension));
        Assert.False(first.Box.IntersectsWith(second.Box));
    }

    [Fact]
    public void Place_LeavesALabelOnItsLineWhenNothingIsClear()
    {
        // Narrower than the label.
        var tight = new XRect(150, 100, 90, 100);
        var spot = Assert.Single(BendLabelPlacement.Place(
            [(new XPoint(200, 160), new XPoint(200, 140), new XSize(100, 10))], [Outline], [], tight));

        Assert.NotNull(spot);
        Assert.Null(spot.Leader);
        Assert.Equal(new XPoint(200, 150), spot.Center);
    }

    // A bend at 30° up to the right (page Y runs down), its middle at (250, 313.4).
    private static readonly (XPoint A, XPoint B, XSize Size) Slanted =
        (new XPoint(100, 400), new XPoint(400, 400 - 300 * System.Math.Tan(System.Math.PI / 6)), new XSize(100, 10));

    private static readonly IReadOnlyList<XPoint> Frame =
        [new(50, 150), new(450, 150), new(450, 450), new(50, 450), new(50, 150)];

    private static IReadOnlyList<XPoint> Dot(XPoint at) =>
        [new(at.X - 1, at.Y - 1), new(at.X + 1, at.Y - 1), new(at.X + 1, at.Y + 1), new(at.X - 1, at.Y + 1), new(at.X - 1, at.Y - 1)];

    [Fact]
    public void Place_KeepsASlantedLabelWhenOnlyAWronglyTurnedBoxWouldMeetAHole()
    {
        // 40 points from the middle along the mirror of the bend: inside a box turned +30°, clear of one turned -30°.
        var hole = Dot(new XPoint(250 + 40 * System.Math.Cos(System.Math.PI / 6), 313.4 + 40 * System.Math.Sin(System.Math.PI / 6)));
        var spot = Assert.Single(BendLabelPlacement.Place([Slanted], [Frame, hole], [], Page));

        Assert.NotNull(spot);
        Assert.Null(spot.Leader);
        Assert.Equal(-30, spot.Angle, 6);
    }

    [Fact]
    public void Place_MovesASlantedLabelThatWouldCoverAHoleOnItsLine()
    {
        // 40 points from the middle along the bend: inside the label's box turned along it.
        var hole = Dot(new XPoint(250 + 40 * System.Math.Cos(System.Math.PI / 6), 313.4 - 40 * System.Math.Sin(System.Math.PI / 6)));
        var spot = Assert.Single(BendLabelPlacement.Place([Slanted], [Frame, hole], [], Page));

        Assert.NotNull(spot);
        Assert.NotNull(spot.Leader);
        AssertClear(spot.Box, hole);
    }

    [Fact]
    public void Place_KeepsALaterLabelOffAnEarlierLeader()
    {
        var tab = (IReadOnlyList<XPoint>)[new(200, 140), new(190, 140), new(190, 160), new(200, 160)];
        var spots = BendLabelPlacement.Place(
            [
                (new XPoint(200, 160), new XPoint(200, 140), new XSize(100, 10)),
                (new XPoint(200, 185), new XPoint(200, 165), new XSize(100, 10)),
            ],
            [Outline, tab], [], Page);

        var first = Assert.IsType<BendLabelSpot>(spots[0]);
        var second = Assert.IsType<BendLabelSpot>(spots[1]);
        var leader = Assert.IsType<(XPoint From, XPoint To)>(first.Leader);
        Assert.False(BendLabelPlacement.SegmentTouches(second.Box, leader.From, leader.To));
        var other = Assert.IsType<(XPoint From, XPoint To)>(second.Leader);
        Assert.False(BendLabelPlacement.SegmentTouches(first.Box, other.From, other.To));
    }

    [Fact]
    public void Place_SkipsBendsWithoutText()
    {
        var spot = Assert.Single(BendLabelPlacement.Place(
            [(new XPoint(200, 160), new XPoint(200, 140), new XSize())], [Outline], [], Page));

        Assert.Null(spot);
    }

    [Fact]
    public void Polyline_FlattensArcsOntoTheirCircle()
    {
        var fit = new Fit(new ReportBounds(0, 0, 10, 10), 10, 0, 0);
        var circle = new ReportContour(
            [new ReportSegment(new ReportPoint(10, 5), new ReportPoint(10, 5), new ReportPoint(5, 5), 5, 0, 2 * System.Math.PI)],
            true);

        var points = BendLabelPlacement.Polyline(circle, fit);

        Assert.True(points.Count > 16);
        Assert.All(points, point => Assert.Equal(50, (point - new XPoint(50, 50)).Length, 6));
    }

    private static void AssertClear(XRect box, IReadOnlyList<XPoint> line)
    {
        for (var k = 1; k < line.Count; k++)
            Assert.False(BendLabelPlacement.SegmentTouches(box, line[k - 1], line[k]), $"Label box {box} touches {line[k - 1]}-{line[k]}.");
    }

    private static XRect Inflate(XRect rect, double by) =>
        new(rect.X - by, rect.Y - by, rect.Width + 2 * by, rect.Height + 2 * by);
}
