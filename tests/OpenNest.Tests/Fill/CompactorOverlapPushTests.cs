using System.Collections.Generic;
using OpenNest.CNC;
using OpenNest.Engine.Fill;
using OpenNest.Geometry;
using Xunit;

namespace OpenNest.Tests.Fill;

/// <summary>
/// Pushing a part that already overlaps another one: the material it is in does not hold it,
/// but the walls still ahead of it do.
/// </summary>
public class CompactorOverlapPushTests
{
    private const double FrameLeft = 20;
    private const double FrameBottom = 10;

    // A 60 x 60 frame with 10 wide sides, so its cutout spans 30-70 by 20-60 on the plate.
    private const double CutoutLeft = FrameLeft + 10;
    private const double CutoutRight = FrameLeft + 50;
    private const double CutoutBottom = FrameBottom + 10;

    private static Part Rectangle(double x, double y, double width, double height) =>
        new(TestHelpers.MakeRectDrawing(width, height), new Vector(x, y));

    private static void AddRectangle(
        Program program, double x, double y, double width, double height)
    {
        program.Codes.Add(new RapidMove(new Vector(x, y)));
        program.Codes.Add(new LinearMove(new Vector(x + width, y)));
        program.Codes.Add(new LinearMove(new Vector(x + width, y + height)));
        program.Codes.Add(new LinearMove(new Vector(x, y + height)));
        program.Codes.Add(new LinearMove(new Vector(x, y)));
    }

    private static Part Frame()
    {
        var program = TestHelpers.MakeRectDrawing(60, 60).Program;
        AddRectangle(program, 10, 10, 40, 40);
        return new Part(new Drawing("frame", program), new Vector(FrameLeft, FrameBottom));
    }

    private static Plate PlateWith(double spacing, params Part[] parts)
    {
        var plate = new Plate(200, 200) { PartSpacing = spacing };
        foreach (var part in parts)
            plate.Parts.Add(part);
        return plate;
    }

    private static double Push(Plate plate, PushDirection direction, params Part[] moving) =>
        Compactor.Push(new List<Part>(moving), plate, direction);

    [Theory]
    [InlineData(0, PushDirection.Left, PushDirection.Down)]
    [InlineData(0, PushDirection.Down, PushDirection.Left)]
    [InlineData(0.3, PushDirection.Left, PushDirection.Down)]
    [InlineData(0.3, PushDirection.Down, PushDirection.Left)]
    public void OverlappingACutoutsSide_StopsAtTheWallsAhead(
        double spacing, PushDirection first, PushDirection second)
    {
        // Its right end is 2 into the frame's right side.
        var moving = Rectangle(CutoutRight - 18, 40, 20, 2);
        var plate = PlateWith(spacing, Frame(), moving);

        Push(plate, first, moving);
        Push(plate, second, moving);

        Assert.Equal(CutoutLeft + spacing, moving.BoundingBox.Left, 6);
        Assert.Equal(CutoutBottom + spacing, moving.BoundingBox.Bottom, 6);
        Assert.Equal(0, Push(plate, first, moving), 6);
        Assert.Equal(0, Push(plate, second, moving), 6);
    }

    [Fact]
    public void PushedDeeperIntoTheOverlappedSide_LeavesThroughIt()
    {
        var moving = Rectangle(CutoutRight - 18, 40, 20, 2);
        var plate = PlateWith(0.3, Frame(), moving);

        Push(plate, PushDirection.Right, moving);

        Assert.Equal(plate.WorkArea().Right, moving.BoundingBox.Right, 6);
    }

    [Theory]
    [InlineData(PushDirection.Left)]
    [InlineData(PushDirection.Down)]
    public void OnTopOfASolidPart_PushesOffIt(PushDirection direction)
    {
        var moving = Rectangle(45, 45, 10, 10);
        var plate = PlateWith(0.3, Rectangle(40, 40, 10, 10), moving);

        Push(plate, direction, moving);

        var bounds = moving.BoundingBox;
        Assert.Equal(0, direction == PushDirection.Left ? bounds.Left : bounds.Bottom, 6);
    }

    [Theory]
    [InlineData(PushDirection.Left)]
    [InlineData(PushDirection.Right)]
    [InlineData(PushDirection.Down)]
    [InlineData(PushDirection.Up)]
    public void OnTopOfASolidPartEnteredMidSide_PushesOffIt(PushDirection direction)
    {
        // Relative moves, as converted files hold them: the last point misses the first by the
        // last digits, and half the part was left out of the overlap test.
        var program = new Program(Mode.Incremental);
        program.Codes.Add(new RapidMove(new Vector(1.0891, 1.6334)));
        var moves = new (double X, double Y)[]
            { (1.1386, 0), (0, 3.6322), (-5.0366, 0), (0, -3.6322), (3.898, 0) };
        foreach (var (x, y) in moves)
            program.Codes.Add(new LinearMove(new Vector(x, y)));
        var solid = new Part(new Drawing("solid", program), new Vector(15, 15));
        solid.UpdateBounds();

        foreach (var along in new[] { 0.1, 0.5, 0.9 })
        {
            foreach (var up in new[] { 0.1, 0.5, 0.9 })
            {
                var moving = Rectangle(
                    solid.Left + along * solid.BoundingBox.Length - 0.5,
                    solid.Bottom + up * solid.BoundingBox.Width - 0.5, 1, 1);
                var plate = PlateWith(0.25, solid, moving);

                Push(plate, direction, moving);

                var bounds = moving.BoundingBox;
                var toEdge = direction switch
                {
                    PushDirection.Left => bounds.Left,
                    PushDirection.Right => 200 - bounds.Right,
                    PushDirection.Down => bounds.Bottom,
                    _ => 200 - bounds.Top,
                };
                Assert.Equal(0, toEdge, 6);
            }
        }
    }

    // Holes a 20 x 10 bar's leading side, or its corner, passes over inside a solid plate.
    public static TheoryData<string, double, bool> SmallHoles()
    {
        var cases = new TheoryData<string, double, bool>();
        foreach (var hole in new[] { "round", "long and low", "tall and narrow" })
            foreach (var spacing in new[] { 0, 0.3 })
                foreach (var moveTheBar in new[] { true, false })
                    cases.Add(hole, spacing, moveTheBar);
        return cases;
    }

    private static Part PlateWithHole(string hole)
    {
        var program = TestHelpers.MakeRectDrawing(40, 40).Program;
        switch (hole)
        {
            case "round":
                program.Codes.Add(new RapidMove(new Vector(14, 20)));
                program.Codes.Add(
                    new ArcMove(new Vector(14, 20), new Vector(12, 20), RotationType.CCW));
                break;
            case "long and low":
                AddRectangle(program, 2, 13, 26, 4);
                break;
            default:
                AddRectangle(program, 10, 13, 4, 14);
                break;
        }
        return new Part(new Drawing(hole, program), new Vector(30, 30));
    }

    [Theory]
    [MemberData(nameof(SmallHoles))]
    public void HolesTooSmallForTheOtherPart_DoNotHoldIt(
        string hole, double spacing, bool moveTheBar)
    {
        var solid = PlateWithHole(hole);
        var bar = Rectangle(60, 45, 20, 10);
        var plate = PlateWith(spacing, solid, bar);

        if (moveTheBar)
        {
            Push(plate, PushDirection.Left, bar);
            Assert.Equal(0, bar.BoundingBox.Left, 6);
        }
        else
        {
            Push(plate, PushDirection.Right, solid);
            Assert.Equal(plate.WorkArea().Right, solid.BoundingBox.Right, 6);
        }
    }

    [Theory]
    [InlineData(SettleOrder.ClosestToCorner, 0)]
    [InlineData(SettleOrder.HorizontalFirst, 0)]
    [InlineData(SettleOrder.VerticalFirst, 0)]
    [InlineData(SettleOrder.ClosestToCorner, 0.3)]
    [InlineData(SettleOrder.HorizontalFirst, 0.3)]
    [InlineData(SettleOrder.VerticalFirst, 0.3)]
    public void ACopyPlacedOverACutoutsSide_SettlesInTheCutoutsCorner(
        SettleOrder order, double spacing)
    {
        var copy = Rectangle(CutoutRight - 18, 40, 20, 2);
        var plate = PlateWith(spacing, Frame());

        Compactor.SettlePlacement(
            new List<Part> { copy }, plate, PushDirection.Left, PushDirection.Down, order: order);

        Assert.Equal(CutoutLeft + spacing, copy.BoundingBox.Left, 6);
        Assert.Equal(CutoutBottom + spacing, copy.BoundingBox.Bottom, 6);
    }

    [Theory]
    [InlineData(8, 30, 0)]
    [InlineData(8, 30, 0.3)]
    [InlineData(20, 9, 0)]
    [InlineData(20, 9, 0.3)]
    [InlineData(8, 9, 0)]
    [InlineData(8, 9, 0.3)]
    public void ACopyPlacedOverTheNearSides_BacksOffThemAndSettlesInTheCorner(
        double x, double y, double spacing)
    {
        foreach (var order in new[]
            { SettleOrder.ClosestToCorner, SettleOrder.HorizontalFirst, SettleOrder.VerticalFirst })
        {
            // In the plate's corner, so there is no room past those sides; cutout 10-50.
            var frame = Frame();
            frame.Offset(-FrameLeft, -FrameBottom);
            var copy = Rectangle(x, y, 20, 2);

            Compactor.SettlePlacement(new List<Part> { copy }, PlateWith(spacing, frame),
                PushDirection.Left, PushDirection.Down, order: order);

            Assert.Equal(10 + spacing, copy.BoundingBox.Left, 6);
            Assert.Equal(10 + spacing, copy.BoundingBox.Bottom, 6);
        }
    }

    [Fact]
    public void ACopyPlacedOnASolidPart_SettlesClearOfIt()
    {
        var copy = Rectangle(45, 45, 10, 10);
        var plate = PlateWith(0.3, Rectangle(40, 40, 10, 10));

        Compactor.SettlePlacement(
            new List<Part> { copy }, plate, PushDirection.Left, PushDirection.Down);

        Assert.Equal(0, copy.BoundingBox.Left, 6);
        Assert.Equal(0, copy.BoundingBox.Bottom, 6);
    }

    [Fact]
    public void StartsOverlapped_IsKeptWhenTheBoundariesAreMoved()
    {
        // A 10 x 10 square, 5 into another one, sliding left out through its far wall.
        var square = PartGeometry.GetPartEntities(Rectangle(0, 0, 10, 10));
        var contacts = new SlideContactClassifier(square, square) { StartsOverlapped = true }
            .At(new Vector(15, 2), new Vector(10, 0));
        var movingCorner = new Vector(15, 2);

        // The lower left corner reaches that wall from inside the other square's material.
        Assert.False(contacts.Blocks(movingCorner, new Vector(10, 2), -1, 0));
    }

    [Fact]
    public void MovingTheFrameOffAPartInItsCutout_StopsAtTheOppositeWall()
    {
        // The frame's right side covers the end of a fixed bar; pushing the frame right
        // frees the bar and brings the frame's left side up to it.
        var bar = Rectangle(CutoutRight - 18, 40, 20, 2);
        var frame = Frame();
        var plate = PlateWith(0.3, bar, frame);

        Push(plate, PushDirection.Right, frame);

        Assert.Equal(bar.BoundingBox.Left - 0.3, frame.BoundingBox.Left + 10, 6);
    }

    [Fact]
    public void AnotherSelectedPartClearOfTheFrame_IsStillStoppedByIt()
    {
        // The upper bar overlaps the frame; the lower one, 3 from the left wall, does not.
        var overlapping = Rectangle(CutoutRight - 18, 40, 20, 2);
        var clear = Rectangle(CutoutLeft + 3, 30, 20, 2);
        var plate = PlateWith(0.3, Frame(), overlapping, clear);

        Push(plate, PushDirection.Left, overlapping, clear);

        Assert.Equal(CutoutLeft + 0.3, clear.BoundingBox.Left, 6);
    }
}
