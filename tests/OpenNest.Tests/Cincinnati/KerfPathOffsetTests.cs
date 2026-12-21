using System.Globalization;
using System.Linq;
using OpenNest.CNC;
using OpenNest.Geometry;
using OpenNest.Posts.Cincinnati;

namespace OpenNest.Tests.Cincinnati;

/// <summary>
/// <see cref="KerfPathOffset"/>: the exact offset path for outside and inside corners, arcs
/// and lead-ins, and the paths it refuses rather than post nominal.
/// </summary>
public class KerfPathOffsetTests
{
    private const string Part = "1001 A01 PT01";

    private static string Describe(ICode code) => code switch
    {
        RapidMove r => $"R {N(r.EndPoint.X)} {N(r.EndPoint.Y)}",
        LinearMove l => $"L {N(l.EndPoint.X)} {N(l.EndPoint.Y)} {l.Layer}",
        ArcMove a => $"A {N(a.EndPoint.X)} {N(a.EndPoint.Y)} C {N(a.CenterPoint.X)} "
            + $"{N(a.CenterPoint.Y)} {a.Rotation} {a.Layer}",
        _ => code.GetType().Name,
    };

    private static string N(double value) =>
        (System.Math.Round(value, 9) + 0.0).ToString("0.#########", CultureInfo.InvariantCulture);

    private static string[] Offset(List<ICode> codes, KerfType side, double distance) =>
        KerfPathOffset.Offset(codes, side, distance, Part).Select(Describe).ToArray();

    private static List<ICode> Path(Vector pierce, params Vector[] points)
    {
        var codes = new List<ICode> { new RapidMove(pierce) };
        codes.Add(new LinearMove(points[0]) { Layer = LayerType.Leadin });
        codes.AddRange(points.Skip(1).Select(p => new LinearMove(p) { Layer = LayerType.Cut }));
        return codes;
    }

    [Fact]
    public void ClockwisePerimeter_OffsetsOutward_WithRoundedCornersAndUnchangedSides()
    {
        var codes = Path(new Vector(0, -0.5), Vector.Zero, new Vector(0, 10), new Vector(10, 10),
            new Vector(10, 0), Vector.Zero);

        Assert.Equal(new[]
        {
            "R 0 -0.5",
            "L -0.1 0 Leadin",
            "L -0.1 10 Cut",
            "A 0 10.1 C 0 10 CW Cut",
            "L 10 10.1 Cut",
            "A 10.1 10 C 10 10 CW Cut",
            "L 10.1 0 Cut",
            "A 10 -0.1 C 10 0 CW Cut",
            "L 0 -0.1 Cut",
        }, Offset(codes, KerfType.Left, 0.1));
    }

    [Fact]
    public void CounterClockwiseHole_OffsetsInward_AndPiercesWhereItWasPlanned()
    {
        var codes = new List<ICode>
        {
            new RapidMove(new Vector(-0.5, -0.5)),
            new ArcMove(new Vector(0, -1), new Vector(0, -0.5), RotationType.CCW)
            {
                Layer = LayerType.Leadin,
            },
            new ArcMove(new Vector(0, -1), Vector.Zero, RotationType.CCW) { Layer = LayerType.Cut },
        };

        Assert.Equal(new[]
        {
            "R -0.5 -0.5",
            "L -0.4 -0.5 Leadin",
            "A 0 -0.9 C 0 -0.5 CCW Leadin",
            "A 0 -0.9 C 0 0 CCW Cut",
        }, Offset(codes, KerfType.Left, 0.1));
    }

    [Fact]
    public void InsideCorners_TrimBothNeighbors_IncludingTheClosingCorner()
    {
        var codes = Path(new Vector(0.5, 0.5), Vector.Zero, new Vector(2, 0), new Vector(2, 2),
            new Vector(0, 2), Vector.Zero);

        Assert.Equal(new[]
        {
            "R 0.5 0.5",
            $"L {N(0.1 + 0.1 * System.Math.Sqrt(2))} 0.1 Leadin",
            "L 1.9 0.1 Cut",
            "L 1.9 1.9 Cut",
            "L 0.1 1.9 Cut",
            "L 0.1 0.1 Cut",
        }, Offset(codes, KerfType.Left, 0.1));
    }

    [Fact]
    public void RightSide_OffsetsToTheRightOfTravel()
    {
        var codes = Path(new Vector(0.5, 0.5), Vector.Zero, new Vector(0, 2), new Vector(2, 2),
            new Vector(2, 0), Vector.Zero);

        Assert.Equal(new[]
        {
            "R 0.5 0.5",
            $"L 0.1 {N(0.1 + 0.1 * System.Math.Sqrt(2))} Leadin",
            "L 0.1 1.9 Cut",
            "L 1.9 1.9 Cut",
            "L 1.9 0.1 Cut",
            "L 0.1 0.1 Cut",
        }, Offset(codes, KerfType.Right, 0.1));
    }

    private static void AssertRefused(List<ICode> codes, double distance, string cause)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            KerfPathOffset.Offset(codes, KerfType.Left, distance, Part));
        Assert.Contains(Part, error.Message);
        Assert.Contains(cause, error.Message);
        Assert.Contains("Kerf compensation to ControllerSide", error.Message);
    }

    [Fact]
    public void HoleNoLargerThanHalfTheKerf_IsRefused()
    {
        var codes = new List<ICode>
        {
            new RapidMove(Vector.Zero),
            new LinearMove(new Vector(0, -0.1)) { Layer = LayerType.Leadin },
            new ArcMove(new Vector(0, -0.1), Vector.Zero, RotationType.CCW),
        };

        AssertRefused(codes, 0.1, "radius 0.1");
    }

    [Fact]
    public void SlotNarrowerThanTheKerf_IsRefused()
    {
        var codes = Path(new Vector(0.5, 0.07), Vector.Zero, new Vector(2, 0),
            new Vector(2, 0.15), new Vector(0, 0.15), Vector.Zero);

        AssertRefused(codes, 0.1, "narrower than the kerf");
    }

    [Fact]
    public void ProgramVariables_AreRefused()
    {
        var codes = Path(new Vector(0, -0.5), Vector.Zero, new Vector(0, 10), new Vector(10, 10));
        ((Motion)codes[3]).VariableRefs = new Dictionary<string, string> { ["X"] = "width" };

        AssertRefused(codes, 0.1, "program variables");
    }

    [Fact]
    public void RapidInsideTheCut_IsRefused()
    {
        var codes = Path(new Vector(0, -0.5), Vector.Zero, new Vector(0, 10));
        codes.Add(new RapidMove(new Vector(0, 11)));
        codes.Add(new LinearMove(new Vector(0, 12)));

        AssertRefused(codes, 0.1, "rapid inside its cut");
    }
}
