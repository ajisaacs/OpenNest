using System.Linq;
using OpenNest.Geometry;

namespace OpenNest.Tests.Geometry;

/// <summary>
/// Outlines with a corner exactly on the line between two others, such as an L whose notch is half
/// its size. Once the part is turned and moved, rounding puts that corner a hair to either side of
/// the line, and ear clipping could cut a triangle across the notch. Parts in the notch then read
/// as overlapping.
/// </summary>
public class NotchTriangulationTests
{
    private static Polygon Ring(IEnumerable<Vector> points)
    {
        var polygon = new Polygon();
        foreach (var point in points)
            polygon.Vertices.Add(point);
        polygon.Close();
        return polygon;
    }

    private static void AssertCovers(Polygon outline, string what)
    {
        var covered = ConvexDecomposition.Triangulate(outline).Sum(t => System.Math.Abs(t.Area()));
        var area = System.Math.Abs(outline.Area());

        Assert.True(System.Math.Abs(covered - area) < 1e-6, $"{what}: {covered} of {area}");
    }

    /// <summary>The L as Lattice placed it, to the last digit.</summary>
    [Fact]
    public void HalfNotchedL_IsNotCutAcrossItsNotch()
    {
        AssertCovers(Ring(
        [
            new(0.5000000000000004, 6.438000000000001),
            new(2.9060000000000006, 6.438000000000001),
            new(2.906, 5.0785),
            new(5.312000000000001, 5.0785),
            new(5.311999999999999, 3.719),
            new(0.49999999999999994, 3.7190000000000007),
        ]), "half-notched L");
    }

    public static TheoryData<string, double[]> Shapes() => new()
    {
        { "half-notched L", [0, 0, 4, 0, 4, 4, 2, 4, 2, 2, 0, 2] },
        { "L notched in proportion", [0, 0, 4, 0, 4, 4, 3, 4, 3, 3, 0, 3] },
        { "stair", [0, 0, 3, 0, 3, 3, 2, 3, 2, 2, 1, 2, 1, 1, 0, 1] },
        { "plus", [1, 0, 2, 0, 2, 1, 3, 1, 3, 2, 2, 2, 2, 3, 1, 3, 1, 2, 0, 2, 0, 1, 1, 1] },
    };

    /// <summary>Every starting corner, at round sizes and places as layouts have them.</summary>
    [Theory]
    [MemberData(nameof(Shapes))]
    public void TheTrianglesCoverTheOutline_WhereverItIsPlaced(string shape, double[] corners)
    {
        // This seed puts every shape where the corner once fell outside both triangles.
        var random = new Random(17);
        for (var i = 0; i < 16000; i++)
        {
            var width = System.Math.Round(0.25 + random.NextDouble() * 5, random.Next(1, 5));
            var height = System.Math.Round(0.25 + random.NextDouble() * 5, random.Next(1, 5));
            var place = new Vector(
                System.Math.Round(random.NextDouble() * 100, random.Next(4)),
                System.Math.Round(random.NextDouble() * 60, random.Next(4)));
            var angle = random.Next(24) * System.Math.PI / 12;
            var points = corners.Chunk(2)
                .Select(corner => new Vector(corner[0] * width, corner[1] * height))
                .Select(corner => corner.Rotate(angle) + place)
                .ToArray();
            var start = random.Next(points.Length);

            AssertCovers(Ring(points.Skip(start).Concat(points.Take(start))), $"{shape} {i}");
        }
    }
}
