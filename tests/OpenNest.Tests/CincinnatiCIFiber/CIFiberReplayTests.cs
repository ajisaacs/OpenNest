using System.Linq;
using OpenNest.CNC;
using OpenNest.CNC.Posting;
using OpenNest.Geometry;
using OpenNest.Tests.Cincinnati;

namespace OpenNest.Tests.CincinnatiCIFiber;

/// <summary>
/// A square with a hole through the CI Fiber post: the replayed G-code must cut the same
/// contours the shared extraction describes, keep the kerf in the scrap, and be the same
/// whichever mode the part and hole programs are stored in.
/// </summary>
public class CIFiberReplayTests
{
    private static readonly Vector Location = new(1, 2);

    private static Nest SquareWithHole(Mode partMode = Mode.Absolute, Mode holeMode = Mode.Incremental, bool reversed = false)
    {
        var hole = new Program(Mode.Absolute);
        hole.Codes.Add(new RapidMove(new Vector(0, -0.6)));
        hole.Codes.Add(new LinearMove(new Vector(0, -0.5)) { Layer = LayerType.Leadin });
        hole.Codes.Add(new ArcMove(new Vector(0, -0.5), Vector.Zero, reversed ? RotationType.CW : RotationType.CCW)
        {
            Layer = LayerType.Cut,
        });
        hole.Mode = holeMode;

        var pgm = new Program(Mode.Absolute);
        pgm.Codes.Add(new SubProgramCall { Id = 1, Program = hole, Offset = new Vector(5, 5) });
        pgm.Codes.Add(new RapidMove(new Vector(0, -0.5)));
        pgm.Codes.Add(new LinearMove(new Vector(0, 0)) { Layer = LayerType.Leadin });
        var corners = reversed
            ? new[] { new Vector(10, 0), new Vector(10, 10), new Vector(0, 10), Vector.Zero }
            : new[] { new Vector(0, 10), new Vector(10, 10), new Vector(10, 0), Vector.Zero };
        foreach (var corner in corners)
            pgm.Codes.Add(new LinearMove(corner) { Layer = LayerType.Cut });
        pgm.Mode = partMode;

        var plate = new Plate(60, 120);
        plate.Parts.Add(new Part(new Drawing("square-hole", pgm), Location));
        var nest = new Nest("N") { Thickness = 0.06, Material = new Material("Mild Steel") };
        nest.Plates.Add(plate);
        return nest;
    }

    [Fact]
    public void SquareWithHole_CutsTheSharedContoursOnTheSheet()
    {
        var nest = SquareWithHole();
        var contours = PostContours.Extract(nest.Plates[0].Parts[0]);

        var run = CIFiberReplay.Run(CIFiberReplay.Post(nest));

        Assert.Equal(contours.Count, run.Pierces.Count);
        for (var i = 0; i < contours.Count; i++)
            Assert.True(CincinnatiReplay.Near(contours[i].Pierce, run.Pierces[i]), $"Pierce {i} is {run.Pierces[i]}, expected {contours[i].Pierce}");

        var expected = contours.SelectMany(c => new[] { c.LeadIn }.Concat(c.LeadInExtra).Concat(c.Cuts)).ToList();
        Assert.Equal(expected.Count, run.Moves.Count);
        for (var i = 0; i < expected.Count; i++)
        {
            Assert.True(CincinnatiReplay.Near(expected[i].EndPoint, run.Moves[i].To),
                $"Move {i} ends at {run.Moves[i].To}, expected {expected[i].EndPoint}");
            if (expected[i] is ArcMove arc)
            {
                Assert.True(CincinnatiReplay.Near(arc.CenterPoint, run.Moves[i].Center!.Value));
                Assert.Equal(arc.Rotation == RotationType.CW, run.Moves[i].Clockwise);
            }
        }
    }

    [Theory]
    [InlineData(false, "G41")]
    [InlineData(true, "G42")]
    public void KerfSide_KeepsThePartOutOfTheKerf(bool reversed, string expected)
    {
        var run = CIFiberReplay.Run(CIFiberReplay.Post(SquareWithHole(reversed: reversed)));

        Assert.Equal(2, run.Pierces.Count);
        Assert.All(run.Moves, move => Assert.Equal(expected, move.Compensation));
        var checkedCuts = 0;
        foreach (var move in run.Moves.Where((m, i) => i > 0 && run.Moves[i - 1].Pierce == m.Pierce))
        {
            ReplayAssert.PartOnCompensatedSide(move, InPart);
            checkedCuts++;
        }
        Assert.Equal(5, checkedCuts);
    }

    [Theory]
    [InlineData(Mode.Incremental, Mode.Absolute)]
    [InlineData(Mode.Incremental, Mode.Incremental)]
    [InlineData(Mode.Absolute, Mode.Absolute)]
    public void AbsoluteAndIncrementalPrograms_PostTheSameProgram(Mode partMode, Mode holeMode)
    {
        var expected = WithoutDate(CIFiberReplay.Post(SquareWithHole(Mode.Absolute, Mode.Incremental)));

        var actual = WithoutDate(CIFiberReplay.Post(SquareWithHole(partMode, holeMode)));

        Assert.Equal(expected, actual);
    }

    // The header's third line is the posting time.
    private static string WithoutDate(string output) =>
        string.Join('\n', output.Split('\n').Where((_, i) => i != 2));

    private static bool InPart(Vector p) =>
        p.X > Location.X && p.X < Location.X + 10
        && p.Y > Location.Y && p.Y < Location.Y + 10
        && p.DistanceTo(Location + new Vector(5, 5)) > 0.5;
}
