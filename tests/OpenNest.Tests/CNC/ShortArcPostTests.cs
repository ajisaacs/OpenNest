using System.Linq;
using OpenNest.CNC;
using OpenNest.Geometry;
using OpenNest.Tests.Cincinnati;
using OpenNest.Tests.CincinnatiCIFiber;

namespace OpenNest.Tests.CNC;

/// <summary>
/// An arc shorter than the posted decimals ends, once rounded, where it starts, which a control
/// reads as a full circle: the Cincinnati posts must write it as a line.
/// </summary>
public class ShortArcPostTests
{
    /// <summary>A 10 x 10 square with an arc of the given sweep on a 0.5 in radius in its lower edge.</summary>
    private static Nest NestWithArc(double sweep)
    {
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(new Vector(5, -0.5)));
        program.Codes.Add(new LinearMove(new Vector(5, 0)) { Layer = LayerType.Leadin });
        program.Codes.Add(new ArcMove(
            new Vector(5 + 0.5 * System.Math.Sin(sweep), 0.5 - 0.5 * System.Math.Cos(sweep)),
            new Vector(5, 0.5), RotationType.CCW));
        foreach (var corner in new[] { new Vector(10, 0), new Vector(10, 10), new Vector(0, 10), Vector.Zero, new Vector(5, 0) })
            program.Codes.Add(new LinearMove(corner) { Layer = LayerType.Cut });

        var plate = new Plate(60, 120);
        plate.Parts.Add(new Part(new Drawing("1001-88R", program), new Vector(1, 2)));
        var nest = new Nest("N26-0001") { Thickness = 0.06, Material = new Material("Mild Steel") };
        nest.Plates.Add(plate);
        return nest;
    }

    [Theory]
    [InlineData(0.00004, 0)] // 0.00002 in long
    [InlineData(0.01, 1)]
    public void CIFiber_PostsAnArcOnlyWhenItSurvivesRounding(double sweep, int arcs)
    {
        var run = CIFiberReplay.Run(CIFiberReplay.Post(NestWithArc(sweep)));

        Assert.Equal(arcs, run.Moves.Count(move => move.Center != null));
        Assert.Equal(7, run.Moves.Count);
    }

    [Fact]
    public void CIFiber_PostsAFullCircleWhoseEndsRoundApart_AsAFullCircle()
    {
        // 0.03125 is a tie at four decimals, so the smallest difference rounds the ends apart.
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(new Vector(4.5, 5)));
        program.Codes.Add(new LinearMove(new Vector(5.03125, 5)) { Layer = LayerType.Leadin });
        program.Codes.Add(new ArcMove(new Vector(5.03125 - 1e-12, 5), new Vector(4.5, 5), RotationType.CCW));
        var nest = NestWithArc(0.01);
        nest.Plates[0].Parts.Clear();
        nest.Plates[0].Parts.Add(new Part(new Drawing("1001-88R", program), Vector.Zero));

        Assert.Contains("G3X5.0313Y5I-0.5313J0", CIFiberReplay.Post(nest));
    }

    [Theory]
    [InlineData(0.00004, 0, false)]
    [InlineData(0.00004, 0, true)]
    [InlineData(0.01, 1, false)]
    public void CincinnatiCL_PostsAnArcOnlyWhenItSurvivesRounding(double sweep, int arcs, bool partSubprograms)
    {
        var run = CincinnatiReplay.Run(CincinnatiReplay.Post(NestWithArc(sweep), partSubprograms));

        Assert.Equal(arcs, run.Moves.Count(move => move.Center != null));
        Assert.Empty(run.FullCircles);
    }
}
