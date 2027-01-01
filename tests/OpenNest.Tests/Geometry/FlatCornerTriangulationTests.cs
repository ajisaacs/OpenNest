using OpenNest.CNC;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Tests.Geometry;

/// <summary>
/// Outlines entered partway along a side, as converted files hold them: the last point can miss
/// the first by the last digits, or run on past it. Ear clipping stopped at either and left out
/// up to half the part, so an overlap with the missing half read as clear.
/// </summary>
public class FlatCornerTriangulationTests
{
    // Each start, then each move, relative to the last.
    public static TheoryData<string, double[]> Outlines() => new()
    {
        {
            "rectangle",
            [-1.28, -1.6901, -0.9032, 0, 0, 2.1523, 1.5835, 0, 0, -2.1523, -0.6803, 0]
        },
        {
            "U",
            [
                -1.8799, 1.036, -2.0968, 0, 0, 2.4677, 0.459, 0, 0, -1.7875,
                4.702, 0, 0, 1.7875, 0.459, 0, 0, -2.4677, -3.5232, 0,
            ]
        },
        {
            "rectangle, 0.03 past its start",
            [1.6449, 0.2122, 0, -1.9954, -2.4742, 0, 0, 2.2415, 2.4742, 0, 0, -0.2761]
        },
        {
            "L, 0.03 past its start and back",
            [
                -1.5302, 1.9022, 0, -2.8445, 4.0378, 0, 0, 1.8626,
                -2.6993, 0, 0, 1.7705, -1.3385, 0, 0, -0.8186, 0, 0.03,
            ]
        },
    };

    private static Program Relative(double[] moves)
    {
        var program = new Program(Mode.Incremental);
        program.Codes.Add(new RapidMove(new Vector(moves[0], moves[1])));
        for (var i = 2; i < moves.Length; i += 2)
            program.Codes.Add(new LinearMove(new Vector(moves[i], moves[i + 1])));
        return program;
    }

    [Theory]
    [MemberData(nameof(Outlines))]
    public void TheTrianglesCoverTheWholeOutline_AtEveryAngle(string shape, double[] moves)
    {
        for (var degrees = 0; degrees < 360; degrees++)
        {
            var part = new Part(new Drawing("part", Relative(moves)));
            part.Rotate(Angle.ToRadians(degrees));
            var outline = Part.BuildOverlapPolygon(
                new ShapeProfile(Part.MaterialEntities(part.Program)).Perimeter);

            var covered = Collision.Triangulate(outline).Sum(t => System.Math.Abs(t.Area()));

            Assert.True(
                System.Math.Abs(covered - System.Math.Abs(outline.Area())) < 1e-4,
                $"{shape} at {degrees} degrees: {covered} of {outline.Area()}");
        }
    }

    [Theory]
    [MemberData(nameof(Outlines))]
    public void ASmallPartAnywhereOnIt_Overlaps(string shape, double[] moves)
    {
        var part = new Part(new Drawing("part", Relative(moves)));
        var square = new Program();
        square.MoveTo(0, 0);
        square.LineTo(0.5, 0);
        square.LineTo(0.5, 0.5);
        square.LineTo(0, 0.5);
        square.LineTo(0, 0);
        var small = new Part(new Drawing("small", square));
        var outline = Part.BuildOverlapPolygon(
            new ShapeProfile(Part.MaterialEntities(part.Program)).Perimeter);
        var bounds = part.BoundingBox;
        var tested = 0;

        for (var i = 1; i < 10; i++)
        {
            for (var j = 1; j < 10; j++)
            {
                var at = new Vector(
                    bounds.Left + bounds.Length * i / 10, bounds.Bottom + bounds.Width * j / 10);
                if (!outline.ContainsPoint(at))
                    continue;

                small.Location = at - new Vector(0.25, 0.25);
                small.UpdateBounds();

                Assert.True(part.Intersects(small, out _), $"{shape} at {at}");
                Assert.True(new PartOverlapChecker().Overlaps(part, small), $"{shape} at {at}");
                tested++;
            }
        }

        Assert.True(tested > 15, $"{shape}: {tested} places");
    }
}
