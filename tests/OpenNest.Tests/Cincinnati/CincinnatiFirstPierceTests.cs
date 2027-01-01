using System.Linq;
using OpenNest.CNC;
using OpenNest.Geometry;

namespace OpenNest.Tests.Cincinnati;

/// <summary>
/// A program whose first cut has no rapid before it starts at its own origin, as nests converted
/// from other software have them. The post must pierce there, not where a later contour ends.
/// </summary>
public class CincinnatiFirstPierceTests
{
    private static readonly Vector Location = new(20, 10);

    /// <summary>An L cut from the origin with no rapid.</summary>
    private static Program Outline()
    {
        var program = new Program();
        program.LineTo(10, 0);
        program.LineTo(10, 2);
        program.LineTo(2, 2);
        program.LineTo(2, 8);
        program.LineTo(0, 8);
        program.LineTo(0, 0);
        return program;
    }

    private static Program OutlineThenHole()
    {
        var program = Outline();
        program.MoveTo(1.5, 1);
        program.ArcTo(1.5, 1, 1, 1, RotationType.CCW);
        return program;
    }

    private static CincinnatiReplay.Result Replay(Part part, bool partSubprograms)
    {
        var nest = new Nest("first pierce");
        nest.Drawings.Add(part.BaseDrawing);
        var plate = new Plate(48, 96);
        plate.Parts.Add(part);
        nest.Plates.Add(plate);
        return CincinnatiReplay.Run(CincinnatiReplay.Post(nest, partSubprograms));
    }

    private static Part PartOf(Program program) => new(new Drawing("part", program), Location);

    private static void AssertPierces(CincinnatiReplay.Result run, params Vector[] expected) =>
        Assert.Equal(
            expected.Select(point => Rounded(point + Location)),
            run.PierceLog.Select(pierce => Rounded(pierce.Point)));

    private static (double, double) Rounded(Vector point) =>
        (System.Math.Round(point.X, 3) + 0.0, System.Math.Round(point.Y, 3) + 0.0);

    private static double CutLength(CincinnatiReplay.Result run, int pierce) =>
        run.Moves.Where(move => move.Pierce == pierce && move.Center == null)
            .Sum(move => move.From.DistanceTo(move.To));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OutlineFollowedByAHole_IsPiercedAtItsOwnStart(bool partSubprograms)
    {
        var run = Replay(PartOf(OutlineThenHole()), partSubprograms);

        AssertPierces(run, new Vector(0, 0), new Vector(1.5, 1));
        Assert.Equal(36, CutLength(run, pierce: 1), precision: 3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TurnedPart_IsPiercedAtTheSameCorner(bool partSubprograms)
    {
        var part = PartOf(OutlineThenHole());
        part.Rotate(System.Math.PI / 2);

        var run = Replay(part, partSubprograms);

        var origin = part.Location - Location;
        AssertPierces(run, origin, origin + new Vector(-1, 1.5));
        Assert.Equal(36, CutLength(run, pierce: 1), precision: 3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IncrementalProgram_IsPiercedAtItsOwnStart(bool partSubprograms)
    {
        var program = OutlineThenHole();
        program.Mode = Mode.Incremental;

        var run = Replay(PartOf(program), partSubprograms);

        AssertPierces(run, new Vector(0, 0), new Vector(1.5, 1));
    }

    /// <summary>The outline stops at the tab, so its last point is not where it starts.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OutlineEndingInATab_KeepsTheTab(bool partSubprograms)
    {
        var program = Outline();
        program.Codes.RemoveAt(program.Codes.Count - 1);
        program.LineTo(0, 0.5);
        program.Codes.Add(new LinearMove(0, 0) { Suppressed = true });

        var run = Replay(PartOf(program), partSubprograms);

        AssertPierces(run, new Vector(0, 0));
        Assert.Equal(35.5, CutLength(run, pierce: 1), precision: 3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OpenFirstCut_IsCutFromEndToEnd(bool partSubprograms)
    {
        var program = new Program();
        program.LineTo(3, 0);
        program.MoveTo(0, 1);
        program.LineTo(3, 1);

        var run = Replay(PartOf(program), partSubprograms);

        AssertPierces(run, new Vector(0, 0), new Vector(0, 1));
        Assert.Equal(3, CutLength(run, pierce: 1), precision: 3);
    }

    /// <summary>A circle whose end was rounded a hair past its start is still cut whole.</summary>
    [Theory]
    [InlineData(false, 0.00002)]
    [InlineData(true, 0.00002)]
    [InlineData(false, 0.0004)]
    [InlineData(true, 0.0004)]
    [InlineData(false, -0.0004)]
    public void CircleThatNearlyCloses_IsCutWhole(bool partSubprograms, double endY)
    {
        var program = new Program();
        program.ArcTo(0, endY, -5, 0, RotationType.CCW);

        var run = Replay(PartOf(program), partSubprograms);

        Assert.Equal(5, Assert.Single(run.FullCircles).Radius, precision: 3);
    }

    /// <summary>
    /// With a hole call ahead of it, an outline is pierced where it closes, whether a hole call
    /// or a rapid to another hole comes next.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void OutlineAfterAHoleCall_IsPiercedWhereItCloses(bool partSubprograms, bool callNext)
    {
        var hole = new Program(Mode.Incremental);
        hole.MoveTo(0.5, 0);
        hole.ArcTo(0, 0, -0.5, 0, RotationType.CCW);
        var program = new Program();
        program.Codes.Add(new SubProgramCall { Program = hole, Offset = new Vector(5, 1) });
        program.LineTo(14, 0);
        program.LineTo(14, 8);
        program.LineTo(4, 8);
        program.LineTo(4, 0);
        if (callNext)
        {
            program.Codes.Add(new SubProgramCall { Program = hole, Offset = new Vector(5, 5) });
        }
        else
        {
            program.MoveTo(5.5, 5);
            program.ArcTo(5.5, 5, 5, 5, RotationType.CCW);
        }

        var run = Replay(PartOf(program), partSubprograms);

        AssertPierces(run, new Vector(5.5, 1), new Vector(4, 0), new Vector(5.5, 5));
        Assert.Equal(36, CutLength(run, pierce: 2), precision: 3);
    }

    /// <summary>A hole sub-program that opens with a cut starts at its own origin too.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HoleSubprogramWithTwoCuts_IsPiercedAtItsOwnStart(bool partSubprograms)
    {
        var hole = new Program();
        hole.LineTo(1, 0);
        hole.LineTo(1, 1);
        hole.LineTo(0, 0);
        hole.MoveTo(2, 0);
        hole.LineTo(3, 0);
        hole.LineTo(3, 1);
        hole.LineTo(2, 0);
        var program = new Program();
        program.Codes.Add(new SubProgramCall { Program = hole, Offset = new Vector(1, 0.5) });
        program.MoveTo(0, 0);
        program.Codes.AddRange(Outline().Codes);

        var run = Replay(PartOf(program), partSubprograms);

        AssertPierces(run, new Vector(1, 0.5), new Vector(3, 0.5), new Vector(0, 0));
    }
}
