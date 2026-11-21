using OpenNest.CNC;
using OpenNest.Converters;
using OpenNest.Engine.BestFit;
using OpenNest.Geometry;
using Xunit.Abstractions;

namespace OpenNest.Tests.BestFit;

/// <summary>
/// The pair search pushes part 2 along the axes only, so a pair that hooks together at an
/// angle needs the positions found on the loop of every touching position.
/// </summary>
public class BestFitContactLoopTests
{
    private const double Spacing = 0.313;
    private const double DiscRadius = 5.9687;
    private const double BiteRadius = 3.3437;
    private const double BiteDrop = 2.9245;

    private readonly ITestOutputHelper _output;

    public BestFitContactLoopTests(ITestOutputHelper output)
    {
        _output = output;
    }

    /// <summary>
    /// An 11.94-diameter disc with a 6.69-diameter round bite out of its bottom edge, leaving
    /// two horns either side of a mouth narrower than the bite.
    /// </summary>
    private static Drawing Crescent()
    {
        // Where the bite circle (centered BiteDrop below the disc's center) crosses the disc.
        var y =
            (BiteRadius * BiteRadius - DiscRadius * DiscRadius - BiteDrop * BiteDrop)
            / (2 * BiteDrop);
        var x = System.Math.Sqrt(DiscRadius * DiscRadius - y * y);

        var program = new Program();
        program.MoveTo(-DiscRadius, 0);
        program.ArcTo(x, y, 0, 0, RotationType.CW);
        program.ArcTo(-x, y, 0, -BiteDrop, RotationType.CCW);
        program.ArcTo(-DiscRadius, 0, 0, 0, RotationType.CW);
        return new Drawing("crescent", program);
    }

    [Fact]
    public void Crescents_HookAHornIntoEachOthersBite()
    {
        var results = new BestFitFinder(60, 120).FindBestFits(Crescent(), Spacing, stepSize: 0.25);

        var best = results.First(r => r.Keep);
        var candidate = best.Candidate;
        var part1 = Part.CreateAtOrigin(candidate.Drawing);
        var part2 = Part.CreateAtOrigin(candidate.Drawing, candidate.Part2Rotation);
        part2.Location = candidate.Part2Offset;
        var gap = Gap(Outline(part1), Outline(part2));

        _output.WriteLine($"best {best.BoundingWidth:F4} x {best.BoundingHeight:F4}, gap {gap:F5}");

        // Pushed straight together the horns stop short of each other's bite and the pair is
        // 21.4 long. Hooked, each horn sits in the other's bite and the pair is 19.8 long.
        Assert.True(best.BoundingWidth < 20, $"pair is {best.BoundingWidth:F4} long");
        Assert.Equal(2 * DiscRadius, best.BoundingHeight, 1);
        Assert.True(gap > Spacing - 0.0005, $"pair is {gap:F5} apart, under the {Spacing} spacing");
    }

    /// <summary>
    /// The part's material outline as fine chords, independent of the slide solver. The
    /// program's opening rapid is not material and would read as a spur on the outline.
    /// </summary>
    private static List<Vector> Outline(Part part)
    {
        var material = ConvertProgram
            .ToGeometry(part.Program)
            .Where(e => SpecialLayers.IsMaterial(e.Layer));
        var shape = ShapeBuilder.GetShapes(material)[0];
        var polygon = shape.ToPolygonWithTolerance(0.00005);
        polygon.Offset(part.Location);
        return polygon.Vertices;
    }

    private static double Gap(List<Vector> a, List<Vector> b)
    {
        var gap = double.MaxValue;

        foreach (var point in a)
            for (var i = 0; i + 1 < b.Count; i++)
                gap = System.Math.Min(gap, Distance(point, b[i], b[i + 1]));

        foreach (var point in b)
            for (var i = 0; i + 1 < a.Count; i++)
                gap = System.Math.Min(gap, Distance(point, a[i], a[i + 1]));

        return gap;
    }

    private static double Distance(Vector point, Vector from, Vector to)
    {
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        var lengthSquared = dx * dx + dy * dy;
        var t =
            lengthSquared < 1e-18
                ? 0
                : System.Math.Clamp(
                    ((point.X - from.X) * dx + (point.Y - from.Y) * dy) / lengthSquared,
                    0,
                    1
                );
        var x = from.X + t * dx - point.X;
        var y = from.Y + t * dy - point.Y;
        return System.Math.Sqrt(x * x + y * y);
    }
}
