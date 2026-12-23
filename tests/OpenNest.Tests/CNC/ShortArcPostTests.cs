using System.IO;
using System.Linq;
using System.Text;
using OpenNest.CNC;
using OpenNest.Geometry;
using OpenNest.Posts.HyperthermPhoenix;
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

    /// <summary>
    /// A short arc that starts just past a rounding tie and ends just before it, straight out from
    /// its center: rounded, it starts and ends at the same angle.
    /// </summary>
    private static Nest LevelArc(double tie, double shift, double sweep, double centerY)
    {
        var center = new Vector(tie + shift - 0.5, centerY);
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(new Vector(3, 3)));
        program.Codes.Add(new LinearMove(center + new Vector(0.5, 0)) { Layer = LayerType.Leadin });
        program.Codes.Add(new ArcMove(
            center + new Vector(0.5 * System.Math.Cos(sweep), 0.5 * System.Math.Sin(sweep)), center, RotationType.CCW));
        program.Codes.Add(new LinearMove(new Vector(8, 8)) { Layer = LayerType.Cut });
        return NestOf(program);
    }

    [Fact]
    public void ArcThatRoundsLevelWithItsStart_IsPostedAsALine()
    {
        var coarse = LevelArc(5.0625, 1e-8, 0.0006, 5.0001);
        coarse.Thickness = 0.25;
        var fine = LevelArc(5.06255, 5e-10, 0.00007, 5.00001);

        Assert.Contains("\r\nG01X-.001Y0.\r\n", PostPhoenix(coarse));
        Assert.Contains("\nG1X5.0625Y5\n", CIFiberReplay.Post(fine));
        Assert.DoesNotContain("G3 X", CincinnatiReplay.Post(fine, false));
    }

    private static string PostPhoenix(Nest nest)
    {
        using var stream = new MemoryStream();
        new PhoenixPostProcessor(new PhoenixPostConfig { MaxTableX = 0 }).Post(nest, stream);
        return Encoding.ASCII.GetString(stream.ToArray());
    }

    [Theory]
    [InlineData(5.0625, 1e-12)]
    [InlineData(5.0625, -1e-12)]
    public void Phoenix_PostsAFullCircleWhoseEndsRoundApart_AsAFullCircle(double x, double gap)
    {
        // 5.0625 is a tie at three decimals.
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(new Vector(4.5, 5)));
        program.Codes.Add(new LinearMove(new Vector(x, 5)) { Layer = LayerType.Leadin });
        program.Codes.Add(new ArcMove(new Vector(x - gap, 5), new Vector(4.5, 5), RotationType.CCW));
        var nest = NestOf(program);
        nest.Thickness = 0.25;

        Assert.Equal(4, PostPhoenix(nest).Split("\r\n").Count(line => line.StartsWith("G03")));
    }

    private static Nest NestOf(Program program)
    {
        var nest = NestWithArc(0.01);
        nest.Plates[0].Parts.Clear();
        nest.Plates[0].Parts.Add(new Part(new Drawing("1001-88R", program), Vector.Zero));
        return nest;
    }

    [Fact]
    public void CIFiber_PostsAFullCircleWhoseEndsRoundApart_AsAFullCircle()
    {
        // 0.03125 is a tie at four decimals, so the smallest difference rounds the ends apart.
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(new Vector(4.5, 5)));
        program.Codes.Add(new LinearMove(new Vector(5.03125, 5)) { Layer = LayerType.Leadin });
        program.Codes.Add(new ArcMove(new Vector(5.03125 - 1e-12, 5), new Vector(4.5, 5), RotationType.CCW));
        var nest = NestOf(program);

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
