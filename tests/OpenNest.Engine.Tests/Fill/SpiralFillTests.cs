using OpenNest.Engine.Jobs;
using OpenNest.Engine.Jobs.Placement;
using OpenNest.Geometry;

namespace OpenNest.Engine.Tests.Fill;

/// <summary>
/// A reported nest: 9 x 6.5 parts with two small chamfers on a 60 x 120 plate. The least-waste
/// rows and columns make a spiral that overlaps itself, so Fill stopped at two blocks and 109
/// parts, while a slacker spiral of four blocks and a center holds 112.
/// </summary>
public class SpiralFillTests
{
    private static Plate PinwheelPlate() =>
        new(new Size(60, 120))
        {
            PartSpacing = 0.25,
            EdgeSpacing = new Spacing(0.25, 0.25, 0.25, 0.25),
        };

    private static Drawing ChamferedPart()
    {
        double x = 9, y = 0;
        var program = new CNC.Program();
        program.MoveTo(x, y);
        foreach (var (dx, dy) in new (double, double)[]
            { (-8.5, 0), (-0.5, 0.5), (0, 6), (8.5, 0), (0.5, -0.5), (0, -6) })
            program.LineTo(x += dx, y += dy);

        return new Drawing("chamfered part", program);
    }

    [Fact]
    public void FillFindsTheSpiralTheLeastWasteCombinationCannotMake()
    {
        var plate = PinwheelPlate();
        var drawing = ChamferedPart();

        var parts = PlateFillService.FillItem("Fill", plate,
            new NestItem { Drawing = drawing, Quantity = 0 }, plate.WorkArea(), null,
            CancellationToken.None);

        Assert.Equal(112, parts.Count);
        Assert.Empty(NestLayoutCheck.Validate(new() { (plate, parts) },
            new Dictionary<Drawing, (string, int)> { [drawing] = ("chamfered part", 112) }));
    }

    private static Drawing Rectangle(double lengthX, double widthY)
    {
        var program = new CNC.Program();
        program.MoveTo(0, 0);
        program.LineTo(lengthX, 0);
        program.LineTo(lengthX, widthY);
        program.LineTo(0, widthY);
        program.LineTo(0, 0);
        return new Drawing("plain rectangle", program);
    }

    /// <summary>
    /// A 30.40 x 21.65 rectangle on a 60 x 120 plate: rows, columns, two blocks and a spiral of
    /// equal blocks all hold 8; a pinwheel with unequal blocks holds 9 (four turned and one
    /// upright along the bottom, three upright and one turned above), with or without a clamp
    /// rail along the bottom edge.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FillFindsAPinwheelWithUnequalBlocks(bool clamps)
    {
        var plate = PinwheelPlate();
        if (clamps)
            foreach (var center in new[] { 20.0, 40, 60, 80, 100 })
                plate.ClampZones.Add(new Clamps.ClampZone($"front-{center}", new Box(center - 0.75, 0, 1.5, 0.625)));
        var drawing = Rectangle(30.40, 21.65);

        var parts = PlateFillService.FillItem("Lattice", plate,
            new NestItem { Drawing = drawing, Quantity = 0 }, plate.WorkArea(), null,
            CancellationToken.None);

        Assert.Equal(9, parts.Count);
        Assert.Empty(NestLayoutCheck.Validate(new() { (plate, parts) },
            new Dictionary<Drawing, (string, int)> { [drawing] = ("plain rectangle", 9) }));
    }
}
