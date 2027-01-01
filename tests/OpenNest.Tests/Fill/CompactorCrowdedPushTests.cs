using System.Collections.Generic;
using OpenNest.CNC;
using OpenNest.Engine.Fill;
using OpenNest.Geometry;
using Xunit;

namespace OpenNest.Tests.Fill;

/// <summary>
/// Pushing a part that starts clear of another one but closer than the part spacing: it
/// slides along or away freely, never gets closer, and keeps the spacing from walls it reaches.
/// </summary>
public class CompactorCrowdedPushTests
{
    private const double Spacing = 0.3;

    // A 60 x 60 frame at 20,10 whose cutout spans 30-70 by 20-60 on the plate.
    private const double CutoutLeft = 30;
    private const double CutoutRight = 70;
    private const double CutoutBottom = 20;
    private const double CutoutTop = 60;

    private static Part Rectangle(double x, double y, double width, double height) =>
        new(TestHelpers.MakeRectDrawing(width, height), new Vector(x, y));

    private static Part Polygon(params Vector[] points)
    {
        var program = new Program();
        AddPolygon(program, points);
        return new Part(new Drawing("polygon", program));
    }

    private static void AddPolygon(Program program, params Vector[] points)
    {
        program.Codes.Add(new RapidMove(points[0]));
        for (var i = 1; i < points.Length; i++)
            program.Codes.Add(new LinearMove(points[i]));
        program.Codes.Add(new LinearMove(points[0]));
    }

    private static Part Frame()
    {
        var program = TestHelpers.MakeRectDrawing(60, 60).Program;
        AddPolygon(program, new Vector(10, 10), new Vector(50, 10),
            new Vector(50, 50), new Vector(10, 50));
        return new Part(new Drawing("frame", program), new Vector(20, 10));
    }

    private static Plate PlateWith(params Part[] parts)
    {
        var plate = new Plate(200, 200) { PartSpacing = Spacing };
        foreach (var part in parts)
            plate.Parts.Add(part);
        return plate;
    }

    private static double Push(Plate plate, PushDirection direction, Part moving) =>
        Compactor.Push(new List<Part> { moving }, plate, direction);

    [Theory]
    [InlineData(0)]
    [InlineData(0.0005)]
    [InlineData(0.1)]
    [InlineData(0.299)]
    [InlineData(0.2997)]
    public void NearACutoutsSide_ReachesTheOtherWallsAtTheSpacing(double gap)
    {
        foreach (var direction in new[] { PushDirection.Left, PushDirection.Down, PushDirection.Up })
        {
            var moving = Rectangle(CutoutRight - gap - 20, 40, 20, 2);
            Push(PlateWith(Frame(), moving), direction, moving);

            var bounds = moving.BoundingBox;
            var room = direction switch
            {
                PushDirection.Left => bounds.Left - CutoutLeft,
                PushDirection.Down => bounds.Bottom - CutoutBottom,
                _ => CutoutTop - bounds.Top,
            };
            Assert.Equal(Spacing, room, 6);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.1)]
    [InlineData(0.299)]
    [InlineData(0.29995)]
    [InlineData(0.299995)]
    public void PushedAtTheWallItIsNear_StaysWhereItIs(double gap)
    {
        var moving = Rectangle(CutoutRight - gap - 20, 40, 20, 2);
        var plate = PlateWith(Frame(), moving);

        for (var press = 0; press < 5; press++)
            Push(plate, PushDirection.Right, moving);

        Assert.Equal(CutoutRight - gap, moving.BoundingBox.Right, 9);
    }

    [Fact]
    public void TurnedPartNearACutoutsSide_ReachesTheOtherSideAtAnyAngle()
    {
        // A corner this close to a side reads as touching it or not by the last digit.
        for (var degrees = 1; degrees < 90; degrees++)
        {
            foreach (var gap in new[] { 0.05, 0.1, 0.15, 0.2, 0.25 })
            {
                var moving = Rectangle(0, 0, 14, 6);
                moving.Rotate(degrees * System.Math.PI / 180);
                moving.UpdateBounds();
                moving.Offset(CutoutRight - gap - moving.BoundingBox.Right, 40 - moving.BoundingBox.Bottom);

                Push(PlateWith(Frame(), moving), PushDirection.Left, moving);

                Assert.Equal(CutoutLeft + Spacing, moving.BoundingBox.Left, 6);
            }
        }
    }

    [Fact]
    public void AlongAWallThatClosesIn_DoesNotGetCloser()
    {
        // The wall's lower side rises toward the bar at 5 degrees as the bar moves left.
        var slope = System.Math.Tan(5 * System.Math.PI / 180);
        var wall = Polygon(new Vector(20, 20), new Vector(100, 20),
            new Vector(100, 40), new Vector(20, 40 + 80 * slope));
        var moving = Rectangle(80, 40 + 20 * slope + 0.2, 10, 2);
        var plate = PlateWith(wall, moving);

        var distance = Push(plate, PushDirection.Left, moving);

        Assert.InRange(distance, 0, 0.002);
    }

    [Fact]
    public void AlongAWallWithABump_StopsAtTheBump()
    {
        // 0.2 above the wall, whose bump rises 0.15: passing it would leave 0.05.
        var wall = Polygon(new Vector(20, 20), new Vector(100, 20), new Vector(100, 40),
            new Vector(50, 40), new Vector(50, 40.15), new Vector(45, 40.15), new Vector(45, 40),
            new Vector(20, 40));
        var moving = Rectangle(80, 40.2, 10, 2);
        var plate = PlateWith(wall, moving);

        Push(plate, PushDirection.Left, moving);

        Assert.InRange(moving.BoundingBox.Left, 50, 50 + Spacing);
    }

    [Theory]
    [InlineData(PushDirection.Left)]
    [InlineData(PushDirection.Up)]
    [InlineData(PushDirection.Down)]
    public void NearASeparatePart_SlidesAwayOrAlong(PushDirection direction)
    {
        var fixedPart = Rectangle(100, 90, 20, 20);
        var moving = Rectangle(100 - 0.1 - 10, 95, 10, 5);
        var plate = PlateWith(fixedPart, moving);

        Push(plate, direction, moving);

        var bounds = moving.BoundingBox;
        var edge = direction switch
        {
            PushDirection.Left => bounds.Left,
            PushDirection.Down => bounds.Bottom,
            _ => plate.WorkArea().Top - bounds.Top,
        };
        Assert.Equal(0, edge, 6);
    }

    [Theory]
    [InlineData(0.0004)]
    [InlineData(0.0009)]
    public void OverlappingByAHair_LeavesThatSide(double depth)
    {
        var moving = Rectangle(CutoutRight + depth - 20, 40, 20, 2);

        Push(PlateWith(Frame(), moving), PushDirection.Left, moving);

        Assert.Equal(CutoutLeft + Spacing, moving.BoundingBox.Left, 6);
    }
}
