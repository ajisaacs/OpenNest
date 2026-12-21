using OpenNest.CNC;
using OpenNest.CutOffs;
using OpenNest.Geometry;

namespace OpenNest.Tests;

/// <summary>
/// <see cref="FreeAreaFinder"/>: the area tools' box keeps the part spacing from the parts'
/// outlines rather than their bounding boxes, so it reaches into a notch, a pocket or a cutout.
/// </summary>
public class FreeAreaFinderTests
{
    private const double Spacing = 0.5;

    /// <summary>Room the box may give up beside material: flattening and the offset's padding.</summary>
    private const double Slack = 0.02;

    /// <summary>A 96 x 48 sheet (X x Y) with a 6 x 4 L at (10, 10): a 6 x 2 base with a 3 x 2
    /// block on its right half, so its notch is above the base and left of the block.</summary>
    private static Plate LPlate()
    {
        var program = new Program();
        program.MoveTo(0, 0);
        program.LineTo(6, 0);
        program.LineTo(6, 4);
        program.LineTo(3, 4);
        program.LineTo(3, 2);
        program.LineTo(0, 2);
        program.LineTo(0, 0);
        var plate = new Plate(48, 96) { PartSpacing = Spacing };
        plate.Parts.Add(new Part(new Drawing("L", program), new Vector(10, 10)));
        return plate;
    }

    private static Part Square(double x, double y, double size)
    {
        var program = new Program();
        program.MoveTo(0, 0);
        program.LineTo(size, 0);
        program.LineTo(size, size);
        program.LineTo(0, size);
        program.LineTo(0, 0);
        return new Part(new Drawing("Square", program), new Vector(x, y));
    }

    [Fact]
    public void UpAndDownFirst_ReachesIntoTheNotchOfAnLShapedPart()
    {
        // The point is inside the L's bounding box but clear of its material.
        var box = new FreeAreaFinder(LPlate()).LargestBox(new Vector(11, 13.5), sidewaysFirst: false);

        // From the base to the sheet's top, then from the sheet's left edge to the block.
        Assert.InRange(box.Bottom, 12.5, 12.5 + Slack);
        Assert.Equal(48, box.Top, 6);
        Assert.Equal(0, box.Left, 6);
        Assert.InRange(box.Right, 12.5 - Slack, 12.5);
    }

    [Fact]
    public void SidewaysFirst_GrowsAcrossThePointsRowBeforeUpAndDown()
    {
        var plate = LPlate();
        plate.Parts.Add(Square(0, 20, 2));
        var finder = new FreeAreaFinder(plate);
        var point = new Vector(11, 13.5);

        // Up and down first, the column runs to the sheet's top and the square then stops it on the left.
        var upAndDown = finder.LargestBox(point, sidewaysFirst: false);
        Assert.InRange(upAndDown.Left, 2.5 - Slack, 2.5 + Slack);
        Assert.Equal(48, upAndDown.Top, 6);

        // Sideways first, the row runs to the sheet's left edge and the square then stops it above.
        var sideways = finder.LargestBox(point, sidewaysFirst: true);
        Assert.Equal(0, sideways.Left, 6);
        Assert.InRange(sideways.Right, 12.5 - Slack, 12.5);
        Assert.InRange(sideways.Bottom, 12.5, 12.5 + Slack);
        Assert.InRange(sideways.Top, 19.5 - Slack, 19.5);
    }

    [Theory]
    [InlineData(11, 11)] // on the base
    [InlineData(11, 12.2)] // within the spacing of the base
    [InlineData(-1, 30)] // off the sheet
    public void APointOnOrBesideMaterialOrOffTheSheet_HasNoBox(double x, double y)
    {
        var box = new FreeAreaFinder(LPlate()).LargestBox(new Vector(x, y), sidewaysFirst: false);

        Assert.Same(Box.Empty, box);
    }

    [Fact]
    public void ACutout_IsOpenLessTheSpacing()
    {
        // A 10 x 10 frame at (20, 20) around a 6 x 6 cutout.
        var program = new Program();
        program.MoveTo(0, 0);
        program.LineTo(10, 0);
        program.LineTo(10, 10);
        program.LineTo(0, 10);
        program.LineTo(0, 0);
        program.MoveTo(2, 2);
        program.LineTo(2, 8);
        program.LineTo(8, 8);
        program.LineTo(8, 2);
        program.LineTo(2, 2);
        var plate = new Plate(48, 96) { PartSpacing = Spacing };
        plate.Parts.Add(new Part(new Drawing("Frame", program), new Vector(20, 20)));

        var box = new FreeAreaFinder(plate).LargestBox(new Vector(25, 25), sidewaysFirst: false);

        Assert.InRange(box.Left, 22.5, 22.5 + Slack);
        Assert.InRange(box.Right, 27.5 - Slack, 27.5);
        Assert.InRange(box.Bottom, 22.5, 22.5 + Slack);
        Assert.InRange(box.Top, 27.5 - Slack, 27.5);
    }

    [Fact]
    public void AConcaveArc_KeepsTheSpacing()
    {
        // A 4 x 4 square at the origin whose top-right corner is taken by a quarter circle of
        // radius 2 around (4, 4): the material curves away from the point, so a chord drawn
        // across the arc would cut into it.
        var program = new Program();
        program.MoveTo(0, 0);
        program.LineTo(4, 0);
        program.LineTo(4, 2);
        program.ArcTo(2, 4, 4, 4, RotationType.CW);
        program.LineTo(0, 4);
        program.LineTo(0, 0);
        var plate = new Plate(48, 96) { PartSpacing = Spacing };
        plate.Parts.Add(new Part(new Drawing("Scallop", program), new Vector(10, 10)));
        var center = new Vector(14, 14);

        foreach (var point in new[] { new Vector(13.2, 12.9), new Vector(12.9, 13.2), new Vector(13.6, 13.6) })
        {
            foreach (var sideways in new[] { false, true })
            {
                var box = new FreeAreaFinder(plate).LargestBox(point, sideways);

                Assert.NotSame(Box.Empty, box);
                // Below and left of the arc's center, every corner must stay the spacing inside the circle.
                foreach (var corner in new[] { new Vector(box.Left, box.Bottom), new Vector(box.Left, box.Top), new Vector(box.Right, box.Bottom) })
                {
                    if (corner.X < 14 && corner.Y < 14)
                        Assert.True(corner.DistanceTo(center) <= 2 - Spacing, $"{corner} from {point}");
                }
            }
        }
    }

    [Fact]
    public void ARotatedCorner_HoldsTheBoxOnlyTheSpacingAway()
    {
        // A 2 x 2 square turned 45 degrees: its top corner at (11, 12) points straight up.
        var program = new Program();
        program.MoveTo(1, 0);
        program.LineTo(2, 1);
        program.LineTo(1, 2);
        program.LineTo(0, 1);
        program.LineTo(1, 0);
        var plate = new Plate(48, 96) { PartSpacing = Spacing };
        plate.Parts.Add(new Part(new Drawing("Diamond", program), new Vector(10, 10)));

        var box = new FreeAreaFinder(plate).LargestBox(new Vector(11, 15), sidewaysFirst: false);

        // The corner is cut flat at the spacing, as the old bounding box was, not mitered past it.
        Assert.InRange(box.Bottom, 12.5, 12.5 + Slack);
    }

    [Fact]
    public void ACutOffLine_StopsTheBoxAtTheSpacing()
    {
        var plate = new Plate(48, 96) { PartSpacing = Spacing };
        plate.CutOffs.Add(new CutOff(new Vector(50, 0), CutOffAxis.Vertical));

        var box = new FreeAreaFinder(plate).LargestBox(new Vector(40, 30), sidewaysFirst: false);

        Assert.Equal(49.5, box.Right, 6);
        Assert.Equal(0, box.Left, 6);
    }
}
