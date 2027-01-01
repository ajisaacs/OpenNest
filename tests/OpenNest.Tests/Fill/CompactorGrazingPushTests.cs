using System;
using System.Collections.Generic;
using OpenNest.CNC;
using OpenNest.Engine.Fill;
using OpenNest.Geometry;
using Xunit;

namespace OpenNest.Tests.Fill;

/// <summary>
/// Pushing a part past places that only look like walls: a rounded corner it grazes by less
/// than drawing rounding, and a contour whose last cut runs on past its start.
/// </summary>
public class CompactorGrazingPushTests
{
    // How far a converted contour's last cut runs past its start.
    private const double Overcut = 0.03;

    private static Part Rectangle(double x, double y, double width, double height) =>
        new(TestHelpers.MakeRectDrawing(width, height), new Vector(x, y));

    private static Plate PlateWith(double spacing, params Part[] parts)
    {
        var plate = new Plate(200, 200) { PartSpacing = spacing };
        foreach (var part in parts)
            plate.Parts.Add(part);
        return plate;
    }

    private static double Push(Plate plate, PushDirection direction, Part moving) =>
        Compactor.Push(new List<Part> { moving }, plate, direction);

    // A rectangle with rounded corners, its coordinates kept to six places like a converted
    // drawing's: arcs then meet their neighbors' tops a hair high, low or tilted.
    private static Part Rounded(double x, double y, double width, double height, double radius)
    {
        static double Kept(double value) => System.Math.Round(value, 6);
        var program = new Program();
        void Line(double toX, double toY) =>
            program.Codes.Add(new LinearMove(new Vector(Kept(toX), Kept(toY))));
        void Arc(double toX, double toY, double centerX, double centerY) =>
            program.Codes.Add(new ArcMove(new Vector(Kept(toX), Kept(toY)),
                new Vector(Kept(centerX), Kept(centerY)), RotationType.CCW));

        // Off the origin by uneven amounts, so that rounding has something to round.
        const double left = 0.1234567;
        const double bottom = 0.7654321;
        var right = left + width;
        var top = bottom + height;
        program.Codes.Add(new RapidMove(new Vector(Kept(left + radius), Kept(bottom))));
        Line(right - radius, bottom);
        Arc(right, bottom + radius, right - radius, bottom + radius);
        Line(right, top - radius);
        Arc(right - radius, top, right - radius, top - radius);
        Line(left + radius, top);
        Arc(left, top - radius, left + radius, top - radius);
        Line(left, bottom + radius);
        Arc(left + radius, bottom, left + radius, bottom + radius);

        var part = new Part(new Drawing("rounded", program));
        part.Offset(x - part.BoundingBox.Left, y - part.BoundingBox.Bottom);
        return part;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.1)]
    [InlineData(0.3)]
    public void AlongARowOfRoundedCorners_ReachesThePlateEdge(double spacing)
    {
        foreach (var radius in new[] { 0.015, 0.0625, 0.25 })
        {
            for (var step = 0; step < 40; step++)
            {
                var height = 5 + 0.0371234 * step;
                var moving = Rounded(31, 60, 7.1234567, 2, 0.4);
                var plate = PlateWith(spacing,
                    Rounded(20, 20, 6.0123456 + 0.0271 * step, height, radius),
                    Rounded(30, 20, 5.0654321 + 0.0313 * step, height, radius),
                    Rounded(40, 20, 6.0987654, height, radius),
                    moving);
                Push(plate, PushDirection.Down, moving);

                Push(plate, PushDirection.Left, moving);
                Assert.Equal(0, moving.BoundingBox.Left, 6);

                Push(plate, PushDirection.Right, moving);
                Assert.Equal(plate.WorkArea().Right, moving.BoundingBox.Right, 6);
            }
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.3)]
    public void ARoundedCornerThatStandsInTheWay_StillStopsThePart(double spacing)
    {
        // The square reaches 0.001 into the path, far more than rounding.
        var plate = PlateWith(spacing, Rounded(20, 20.001, 10, 10, 0.25));
        var moving = Rounded(60, 30 + spacing, 10, 10, 0.25);

        Push(plate, PushDirection.Left, moving);

        Assert.InRange(moving.BoundingBox.Left, 29.5, 30.5 + spacing);
    }

    [Theory]
    [InlineData(5e-4, false)]
    [InlineData(5e-3, true)]
    public void AcrossTheTopOfADisc_IsAGrazeOnlyWhileShallow(double tilt, bool blocks)
    {
        // Two 5 radius discs touching that far before the top of the lower one.
        var lower = new List<Entity> { new Circle(new Vector(0, 0), 5) };
        var upper = new List<Entity> { new Circle(new Vector(0, 0), 5) };
        var normal = new Vector(-System.Math.Sin(tilt), System.Math.Cos(tilt));
        var contacts = new SlideContactClassifier(upper, lower) { PassesGrazes = true }
            .At(normal * 10 + new Vector(3, 4), new Vector(3, 4));
        var point = normal * 5 + new Vector(3, 4);

        Assert.Equal(blocks, contacts.Blocks(point, point, 1, 0));
    }

    [Fact]
    public void AcrossTheBottomOfARoundHole_IsNeverAGraze()
    {
        // A disc touching just past the bottom of a hole: the wall climbs ever more steeply.
        var ring = new List<Entity>
        {
            new Circle(new Vector(0, 0), 40), new Circle(new Vector(0, 0), 20),
        };
        var normal = new Vector(System.Math.Sin(5e-4), -System.Math.Cos(5e-4));
        var disc = new List<Entity> { new Circle(normal * 15, 5) };
        var contacts = new SlideContactClassifier(disc, ring) { PassesGrazes = true };

        Assert.True(contacts.Blocks(normal * 20, normal * 20, 1, 0));
    }

    // A rectangle whose right side, or left side for a cutout, is cut in three pieces that
    // run straight on but for the last digits.
    private static void AddPieced(Program program, double x, double y, double size, double bend)
    {
        program.Codes.Add(new RapidMove(new Vector(x + size, y + size / 2)));
        foreach (var (toX, toY) in new[]
        {
            (size, 0), (0, 0), (bend, size / 3), (0, size / 2), (0, size), (size, size),
            (size + bend, size * 0.75), (size, size / 2),
        })
            program.Codes.Add(new LinearMove(new Vector(x + toX, y + toY)));
    }

    [Fact]
    public void SidesCutInPieces_LetTheOtherPartSlide()
    {
        // The spacing offset must not add a round join there: it would be a full circle.
        for (var step = -8; step <= 8; step++)
        {
            var bend = step * 4e-15;
            var program = new Program();
            AddPieced(program, 0, 0, 60, bend);
            AddPieced(program, 10, 10, 40, bend);

            foreach (var x in new[] { 30.3, 80.3 })
            {
                var frame = new Part(new Drawing("pieces", program), new Vector(20, 20));
                var bar = Rectangle(x, 45, 5, 8);
                var inside = x < 80;

                Push(PlateWith(0.3, frame, bar), PushDirection.Down, bar);
                Assert.Equal(inside ? 30.3 : 0, bar.BoundingBox.Bottom, 6);

                // And the frame along the bar.
                Push(PlateWith(0.3, frame, bar), PushDirection.Down, frame);
                Assert.Equal(0, frame.BoundingBox.Bottom, 6);
            }
        }
    }

    [Fact]
    public void OverlappingAFrameWithAnOvercutOutside_ActsAsOnACleanOne()
    {
        for (var step = 0; step < 60; step++)
        {
            foreach (var direction in new[] { PushDirection.Down, PushDirection.Right })
            {
                var onOvercut = Rectangle(77.9 - 0.01 * step, 12.1 + 0.87 * step, 5.3, 6.4);
                var onClean = Rectangle(77.9 - 0.01 * step, 12.1 + 0.87 * step, 5.3, 6.4);

                Push(PlateWith(0.1, Frame(Contour.Outside, false), onOvercut),
                    direction, onOvercut);
                Push(PlateWith(0.1, Frame(null, false), onClean), direction, onClean);

                Assert.Equal(onClean.BoundingBox.Left, onOvercut.BoundingBox.Left, 6);
                Assert.Equal(onClean.BoundingBox.Bottom, onOvercut.BoundingBox.Bottom, 6);
            }
        }
    }

    [Fact]
    public void AnOutsideDrawnInTwoOpenPieces_StopsAtThePartWithEitherPiece()
    {
        // A 20 x 20 square whose pieces miss each other by 0.01; the left one is larger.
        var program = new Program();
        program.Codes.Add(new RapidMove(new Vector(12, 0)));
        foreach (var (x, y) in new[] { (0, 0), (0, 20), (12, 20) })
            program.Codes.Add(new LinearMove(new Vector(x, y)));
        program.Codes.Add(new RapidMove(new Vector(12.01, 20)));
        foreach (var (x, y) in new[] { (20.0, 20.0), (20, 0), (12.01, 0) })
            program.Codes.Add(new LinearMove(new Vector(x, y)));
        var moving = new Part(new Drawing("halves", program), new Vector(20, 20));
        var plate = PlateWith(0.3, Rectangle(60, 25, 10, 10), moving);

        Push(plate, PushDirection.Right, moving);

        Assert.Equal(60 - 0.3, moving.BoundingBox.Right, 6);
    }

    public enum Contour { Outside, Cutout, BoltHole }

    // A 60 x 60 frame at 20,10 whose cutout spans 30-70 by 20-60 on the plate. One contour is
    // cut from the middle of a side and runs on past its start; some converted drawings come
    // back to the start afterwards.
    private static Part Frame(Contour? overcut, bool comesBack)
    {
        var program = new Program();
        void Rectangle(double left, double bottom, double right, double top, bool runsOn)
        {
            var middle = (bottom + top) / 2;
            program.Codes.Add(new RapidMove(new Vector(right, middle)));
            program.Codes.Add(new LinearMove(new Vector(right, top)));
            program.Codes.Add(new LinearMove(new Vector(left, top)));
            program.Codes.Add(new LinearMove(new Vector(left, bottom)));
            program.Codes.Add(new LinearMove(new Vector(right, bottom)));
            program.Codes.Add(new LinearMove(new Vector(right, middle + (runsOn ? Overcut : 0))));
            if (runsOn && comesBack)
                program.Codes.Add(new LinearMove(new Vector(right, middle)));
        }

        Rectangle(0, 0, 60, 60, overcut == Contour.Outside);
        Rectangle(10, 10, 50, 50, overcut == Contour.Cutout);

        // A 1/4 bolt hole in the lower side, cut in two halves.
        var center = new Vector(30, 5);
        Vector At(double angle) =>
            center + new Vector(0.125 * System.Math.Cos(angle), 0.125 * System.Math.Sin(angle));
        var end = overcut == Contour.BoltHole ? 2 * System.Math.PI + 0.24 : 2 * System.Math.PI;
        program.Codes.Add(new RapidMove(At(0)));
        program.Codes.Add(new ArcMove(At(System.Math.PI), center, RotationType.CCW));
        program.Codes.Add(new ArcMove(At(end), center, RotationType.CCW));
        if (overcut == Contour.BoltHole && comesBack)
            program.Codes.Add(new ArcMove(At(0), center, RotationType.CW));
        return new Part(new Drawing("frame", program), new Vector(20, 10));
    }

    public static TheoryData<Contour, bool, double> Overcuts()
    {
        var cases = new TheoryData<Contour, bool, double>();
        foreach (var contour in Enum.GetValues<Contour>())
            foreach (var comesBack in new[] { true, false })
                foreach (var spacing in new[] { 0, 0.1, 0.3 })
                    cases.Add(contour, comesBack, spacing);
        return cases;
    }

    [Theory]
    [MemberData(nameof(Overcuts))]
    public void InACutout_SlidesAlongAndAwayFromTheSideItRestsOn(
        Contour overcut, bool comesBack, double spacing)
    {
        // The cutout's right side is cut from 40 up; the bar spans that spot.
        foreach (var direction in new[]
            { PushDirection.Left, PushDirection.Down, PushDirection.Up })
        {
            var moving = Rectangle(70 - spacing - 20, 39, 20, 2);

            Push(PlateWith(spacing, Frame(overcut, comesBack), moving), direction, moving);

            var bounds = moving.BoundingBox;
            var room = direction switch
            {
                PushDirection.Left => bounds.Left - 30,
                PushDirection.Down => bounds.Bottom - 20,
                _ => 60 - bounds.Top,
            };
            Assert.Equal(spacing, room, 6);
        }
    }

    [Theory]
    [MemberData(nameof(Overcuts))]
    public void BesideTheOutside_SlidesAlongAndStillStopsAtIt(
        Contour overcut, bool comesBack, double spacing)
    {
        foreach (var direction in new[] { PushDirection.Down, PushDirection.Up })
        {
            var resting = Rectangle(80 + spacing, 39, 20, 2);
            var plate = PlateWith(spacing, Frame(overcut, comesBack), resting);

            Push(plate, direction, resting);

            var bounds = resting.BoundingBox;
            Assert.Equal(0, direction == PushDirection.Down
                ? bounds.Bottom : plate.WorkArea().Top - bounds.Top, 6);
        }

        var arriving = Rectangle(120, 39, 20, 2);
        Push(PlateWith(spacing, Frame(overcut, comesBack), arriving), PushDirection.Left, arriving);
        Assert.Equal(80 + spacing, arriving.BoundingBox.Left, 6);
    }

    [Theory]
    [MemberData(nameof(Overcuts))]
    public void CloserThanTheSpacingToASide_NeverGetsCloser(
        Contour overcut, bool comesBack, double spacing)
    {
        var moving = Rectangle(70 - spacing / 3 - 20, 39, 20, 2);
        var plate = PlateWith(spacing, Frame(overcut, comesBack), moving);

        for (var press = 0; press < 4; press++)
            Push(plate, PushDirection.Right, moving);

        Assert.Equal(70 - spacing / 3, moving.BoundingBox.Right, 6);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheFrameItself_CanBePushedOffAPartInItsCutout(bool comesBack)
    {
        var bar = Rectangle(50, 39, 20, 2);
        var frame = Frame(Contour.Cutout, comesBack);

        Push(PlateWith(0, bar, frame), PushDirection.Right, frame);

        Assert.Equal(50, frame.BoundingBox.Left + 10, 6);
    }
}
