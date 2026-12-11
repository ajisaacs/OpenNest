using System.Linq;
using System.Text.RegularExpressions;
using OpenNest.CNC;
using OpenNest.Geometry;

namespace OpenNest.Tests.Cincinnati;

/// <summary>
/// EM-574 p. 7-121: a complete circle is a G2/G3 with I and J and no X/Y, so the control
/// cannot read an end point a rounding step off the start as a tiny arc.
/// </summary>
public class CincinnatiFullCircleTests
{
    private static readonly Regex CircleBlock = new(@"^(G4[12] )?G[23] I\S+ J\S+( F\S+)?$");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FullCircles_PostWithoutEndCoordinates_AndReplayCutsWholeCircle(bool partSubprograms)
    {
        var nest = new Nest("N");
        var plate = new Plate(48, 96);
        var holed = HolePlacementRegressionTests.AddPart(plate, "Holed", 0.5, new Vector(10, 20));
        var disc = AddDisc(plate, "Disc", 2.0, new Vector(30, 40));
        nest.Plates.Add(plate);

        var output = CincinnatiReplay.Post(nest, partSubprograms);

        var arcs = output
            .Split('\n')
            .Select(l => l.Trim())
            .Where(l => Regex.IsMatch(l, @"^(N\d+ )?(G4[12] )?G[23] "))
            .Select(l => Regex.Replace(l, @"^N\d+ ", ""))
            .ToList();
        Assert.Equal(2, arcs.Count);
        Assert.All(arcs, a => Assert.Matches(CircleBlock, a));

        var run = CincinnatiReplay.Run(output);
        HolePlacementRegressionTests.AssertHole(run, holed, 0.5);
        Assert.Contains(
            run.FullCircles,
            c => c.Center.DistanceTo(disc.Location + new Vector(2, 2)) < 1e-3
                && System.Math.Abs(c.Radius - 2.0) < 1e-3
        );
        Assert.Equal(2, run.FullCircles.Count);
    }

    private static Part AddDisc(Plate plate, string name, double radius, Vector location)
    {
        var center = new Vector(radius, radius);
        var start = new Vector(center.X + radius, center.Y);
        var pgm = new Program(Mode.Absolute);
        pgm.Codes.Add(new RapidMove(start));
        pgm.Codes.Add(new ArcMove(start, center, RotationType.CCW));
        var part = new Part(new Drawing(name) { Program = pgm }) { Location = location };
        plate.Parts.Add(part);
        return part;
    }
}
