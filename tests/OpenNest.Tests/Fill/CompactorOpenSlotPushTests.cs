using System.Collections.Generic;
using OpenNest.CNC;
using OpenNest.Engine.Fill;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Tests.Fill;

/// <summary>
/// Pushing a part lying across an open slot toward the slot's floor. One that covers the slot
/// from side to side could never sit on that floor, so it leaves through the material it is in;
/// one with a corner in the slot stops at the floor.
/// </summary>
public class CompactorOpenSlotPushTests
{
    private const double FloorHeight = 4;

    public static TheoryData<string, double, bool> Slots()
    {
        var cases = new TheoryData<string, double, bool>();
        foreach (var floor in new[]
            { "corner", "mid-floor", "fillets", "round", "notch", "bump", "V" })
            foreach (var spacing in new[] { 0, 0.25 })
                foreach (var moveTheBar in new[] { true, false })
                    cases.Add(floor, spacing, moveTheBar);
        return cases;
    }

    // A 10 x 10 U with legs 3 wide; its slot, 3 to 7, is open at the top and has its floor at 4.
    private static Part U(string floor)
    {
        var program = new Program();
        void Line(double x, double y) => program.LineTo(x, y);
        void Arc(double x, double y, double centerX, double centerY) => program.Codes.Add(
            new ArcMove(new Vector(x, y), new Vector(centerX, centerY), RotationType.CCW));

        program.MoveTo(floor == "mid-floor" ? 5 : 3, floor == "mid-floor" ? 4 : 10);
        switch (floor)
        {
            case "corner":
                Line(3, 4);
                break;
            case "fillets":
                Line(3, 4.5);
                Arc(3.5, 4, 3.5, 4.5);
                Line(6.5, 4);
                Arc(7, 4.5, 6.5, 4.5);
                break;
            case "round":
                Line(3, 6);
                Arc(7, 6, 5, 6);
                break;
            case "notch":
                Line(3, 4);
                Line(4.5, 4);
                Line(4.5, 3);
                Line(5.5, 3);
                Line(5.5, 4);
                break;
            case "bump":
                Line(3, 4);
                Line(4.5, 4);
                Line(4.5, 5);
                Line(5.5, 5);
                Line(5.5, 4);
                break;
            case "V":
                Line(3, 5);
                Line(5, 4);
                Line(7, 5);
                break;
        }

        if (floor is "corner" or "mid-floor" or "notch" or "bump")
            Line(7, 4);
        Line(7, 10);
        Line(10, 10);
        Line(10, 0);
        Line(0, 0);
        Line(0, 10);
        Line(3, 10);
        if (floor == "mid-floor")
        {
            Line(3, 4);
            Line(5, 4);
        }

        return new Part(new Drawing(floor, program), new Vector(20, 20));
    }

    private static Part Bar(double left, double width) =>
        new(TestHelpers.MakeRectDrawing(width, 1), new Vector(20 + left, 27.5));

    private static Plate PlateWith(double spacing, params Part[] parts)
    {
        var plate = new Plate(60, 60) { PartSpacing = spacing };
        foreach (var part in parts)
        {
            part.UpdateBounds();
            plate.Parts.Add(part);
        }
        return plate;
    }

    private static double AboveTheFloor(Part bar, Part u) =>
        bar.BoundingBox.Bottom - u.BoundingBox.Bottom - FloorHeight;

    private static void PushToTheFloor(Plate plate, Part bar, Part u, bool moveTheBar) =>
        Compactor.Push(new List<Part> { moveTheBar ? bar : u }, plate,
            moveTheBar ? PushDirection.Down : PushDirection.Up);

    [Theory]
    [MemberData(nameof(Slots))]
    public void AcrossTheWholeSlot_LeavesThroughTheFloor(
        string floor, double spacing, bool moveTheBar)
    {
        var u = U(floor);
        var bar = Bar(2, 6);
        var plate = PlateWith(spacing, u, bar);

        PushToTheFloor(plate, bar, u, moveTheBar);

        if (moveTheBar)
            Assert.Equal(0, bar.BoundingBox.Bottom, 6);
        else
            Assert.Equal(60, u.BoundingBox.Top, 6);
    }

    [Theory]
    [InlineData("corner")]
    [InlineData("mid-floor")]
    [InlineData("fillets")]
    [InlineData("notch")]
    public void WithACornerInTheSlot_StopsAtTheFloor(string floor)
    {
        foreach (var spacing in new[] { 0, 0.25 })
        {
            foreach (var moveTheBar in new[] { true, false })
            {
                // In one leg only, on either side, its other end over the floor.
                foreach (var left in new[] { 1.25, 5.75 })
                {
                    var u = U(floor);
                    var bar = Bar(left, 3);
                    var plate = PlateWith(spacing, u, bar);

                    PushToTheFloor(plate, bar, u, moveTheBar);

                    Assert.Equal(spacing, AboveTheFloor(bar, u), 6);
                }
            }
        }
    }

    [Theory]
    [InlineData("corner")]
    [InlineData("mid-floor")]
    [InlineData("fillets")]
    public void ATongueThatFitsTheSlot_StopsAtTheFloor(string floor)
    {
        // The second fills the slot from side to side.
        foreach (var (width, spacing) in new[] { (2.0, 0.25), (4.0, 0.0) })
        {
            if (width == 4 && floor == "fillets")
                continue;
            foreach (var moveTheBar in new[] { true, false })
                PushATongue(floor, width, spacing, moveTheBar);
        }

        static void PushATongue(string floor, double width, double spacing, bool moveTheBar)
        {
            // A T upside down in the slot, its crossbar already in both legs.
            var program = new Program();
            program.MoveTo(0, 2);
            program.LineTo(4 - width / 2, 2);
            program.LineTo(4 - width / 2, 0);
            program.LineTo(4 + width / 2, 0);
            program.LineTo(4 + width / 2, 2);
            program.LineTo(8, 2);
            program.LineTo(8, 3);
            program.LineTo(0, 3);
            program.LineTo(0, 2);
            var tee = new Part(new Drawing("tee", program), new Vector(21, 27));
            var u = U(floor);
            var plate = PlateWith(spacing, u, tee);

            PushToTheFloor(plate, tee, u, moveTheBar);

            Assert.Equal(spacing, AboveTheFloor(tee, u), 6);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.25)]
    public void BothEndsInTheSidesOfARoundHole_LeavesPastItsBottom(double spacing)
    {
        // The hole, 8 across, could hold the bar higher up; here it is 5.3 wide.
        var program = TestHelpers.MakeRectDrawing(12, 12).Program;
        program.Codes.Add(new RapidMove(new Vector(10, 6)));
        program.Codes.Add(
            new ArcMove(new Vector(10, 6), new Vector(6, 6), RotationType.CCW));
        var ring = new Part(new Drawing("ring", program), new Vector(20, 20));
        var bar = new Part(TestHelpers.MakeRectDrawing(7, 1), new Vector(22.5, 23));
        var plate = PlateWith(spacing, ring, bar);

        Compactor.Push(new List<Part> { bar }, plate, PushDirection.Down);

        Assert.Equal(0, bar.BoundingBox.Bottom, 6);
    }

    [Theory]
    [InlineData("mid-floor")]
    [InlineData("fillets")]
    [InlineData("round")]
    public void AcrossTheWholeSlot_LeavesAtAnyAngle(string floor)
    {
        for (var degrees = 7; degrees < 360; degrees += 31)
        {
            var angle = Angle.ToRadians(degrees);
            var center = new Vector(30, 30);
            var u = U(floor);
            var bar = Bar(2, 6);
            foreach (var part in new[] { u, bar })
                part.Rotate(angle, center);
            var plate = PlateWith(0.25, u, bar);
            var clear = new Plate(60, 60) { PartSpacing = 0.25 };
            var alone = (Part)bar.Clone();
            clear.Parts.Add(alone);

            var moved = Compactor.Push(new List<Part> { bar }, plate, angle - Angle.HalfPI);

            Assert.Equal(
                Compactor.Push(new List<Part> { alone }, clear, angle - Angle.HalfPI), moved, 6);
        }
    }
}
