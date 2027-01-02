using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenNest.CNC;
using OpenNest.CNC.Posting;
using OpenNest.CNC.Reading;
using OpenNest.CutOffs;
using OpenNest.Geometry;
using OpenNest.Posts.CincinnatiCIFiber;

namespace OpenNest.Tests.CincinnatiCIFiber;

/// <summary>
/// "Lift less on short travels": which cuts get the lower head lift, where it is written, and that
/// a program lowering it anywhere else is refused.
/// </summary>
public class CIFiberShortTravelTests
{
    private const string LowLift = "/V.P.Z_LIFT=6.35";

    private static CIFiberPostConfig On(double upTo = 2) =>
        new() { LowerLiftOnShortTravels = true, ShortTravelUpTo = upTo };

    /// <summary>A 0.5 in hole that is pierced at its center and ends at its right side.</summary>
    private static void AddHole(Program program, double x, double y, bool raised = false)
    {
        if (raised)
            program.Codes.Add(new Comment(HeadRaise.Marker));
        program.Codes.Add(new RapidMove(new Vector(x, y)));
        program.Codes.Add(new LinearMove(new Vector(x + 0.25, y)) { Layer = LayerType.Leadin });
        program.Codes.Add(new ArcMove(new Vector(x + 0.25, y), new Vector(x, y), RotationType.CCW));
    }

    private static void AddOutside(Program program, double size = 10)
    {
        program.Codes.Add(new RapidMove(new Vector(0, -0.5)));
        program.Codes.Add(new LinearMove(Vector.Zero) { Layer = LayerType.Leadin });
        foreach (var corner in new[] { new Vector(0, size), new Vector(size, size), new Vector(size, 0), Vector.Zero })
            program.Codes.Add(new LinearMove(corner) { Layer = LayerType.Cut });
    }

    private static void AddMark(Program program, Vector from, Vector to)
    {
        program.Codes.Add(new RapidMove(from));
        program.Codes.Add(new LinearMove(to) { Layer = LayerType.Scribe });
    }

    private static Program Holes(params (double X, double Y)[] holes)
    {
        var program = new Program(Mode.Absolute);
        foreach (var (x, y) in holes)
            AddHole(program, x, y);
        AddOutside(program);
        return program;
    }

    private static Nest NestOf(params Program[] programs)
    {
        var plate = new Plate(60, 120);
        for (var i = 0; i < programs.Length; i++)
            plate.Parts.Add(new Part(new Drawing($"1001 A0{i + 1}", programs[i]), new Vector(1 + 12 * i, 2)));
        var nest = new Nest("N26-0001") { Thickness = 0.06, Material = new Material("Mild Steel") };
        nest.Plates.Add(plate);
        return nest;
    }

    private static string Post(Nest nest, CIFiberPostConfig config) =>
        string.Join("\n", CIFiberReplay.Post(nest, config).Split('\n').Where((_, i) => i != 2)); // without the clock

    /// <summary>The restart labels of the cuts the head lifts less after.</summary>
    private static List<int> LowCuts(string program)
    {
        var labels = new List<int>();
        var label = 0;
        foreach (var line in program.Split('\n'))
        {
            if (line.StartsWith('N') && line.EndsWith(':') && int.TryParse(line[1..^1], out var number))
                label = number;
            if (line == LowLift)
                labels.Add(label);
        }
        return labels;
    }

    [Fact]
    public void Defaults_AreOffWithAQuarterInch()
    {
        var config = new CIFiberPostConfig();

        Assert.False(config.LowerLiftOnShortTravels);
        Assert.Equal(0.25, config.ShortTravelLift);
        Assert.DoesNotContain("Z_LIFT", Post(NestOf(Holes((3, 5), (4, 5))), config));
    }

    [Fact]
    public void ShortTravel_SetsTheLiftBetweenTheSetupMacroAndTheRestartNumber()
    {
        var nest = NestOf(Holes((3, 5), (4, 5)));

        var on = Post(nest, On());

        Assert.Contains($"N1:\n/L \"L0\"\n{LowLift}\nV.E.R3=1\nG0X4Y7\n", on);
        Assert.Equal(new[] { 1 }, LowCuts(on)); // the outside's pierce is far from hole 2
        Assert.Equal(Post(nest, new CIFiberPostConfig()), on.Replace(LowLift + "\n", ""));
    }

    [Theory]
    [InlineData(0.75, true)]
    [InlineData(0.74, false)]
    public void TravelIsMeasuredFromTheEndOfTheCut(double upTo, bool low)
    {
        // Hole 1 ends at 3.25, and hole 2 is pierced at 4.
        Assert.Equal(low, LowCuts(Post(NestOf(Holes((3, 5), (4, 5))), On(upTo))).Contains(1));
    }

    [Fact]
    public void TravelBackOverTheHoleJustCut_KeepsTheFullLift() =>
        Assert.Empty(LowCuts(Post(NestOf(Holes((4, 5), (3, 5))), On())));

    [Fact]
    public void TravelOverAnEarlierHole_KeepsTheFullLift() =>
        // 2 is cut first; the travel from 1 to 3 then runs over it.
        Assert.Equal(new[] { 3 }, LowCuts(Post(NestOf(Holes((4, 5), (3, 5), (5, 5), (6, 5))), On())));

    [Fact]
    public void RapidMarkedToRaiseTheHead_KeepsTheFullLift()
    {
        var program = new Program(Mode.Absolute);
        AddHole(program, 3, 5);
        AddHole(program, 4, 5, raised: true);
        AddHole(program, 5, 5);
        AddOutside(program);

        Assert.Equal(new[] { 2 }, LowCuts(Post(NestOf(program), On())));
    }

    [Fact]
    public void MillimeterNest_ConvertsTheDistanceButNotTheLift()
    {
        var program = new Program(Mode.Absolute);
        AddHole(program, 50, 50);
        AddHole(program, 75, 50);
        AddOutside(program, 200);
        var nest = NestOf(program);
        nest.Units = Units.Millimeters;
        nest.Plates[0].Size = new Size(1000, 2000);
        var config = On(1);
        config.MaxTableX = config.MaxTableY = 0;

        Assert.Equal(new[] { 1 }, LowCuts(Post(nest, config))); // 24.75 mm
        config.ShortTravelUpTo = 0.9;
        Assert.Empty(LowCuts(Post(nest, config)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EtchMarks_KeepTheFullLift(bool leaveOut)
    {
        // The mark lies across the travel between the holes, but it is not a cut.
        var program = new Program(Mode.Absolute);
        AddMark(program, new Vector(3.5, 4.9), new Vector(3.5, 5.1));
        AddHole(program, 3, 5);
        AddHole(program, 4, 5);
        AddOutside(program);
        var config = On();
        config.SkipScribe = leaveOut;

        Assert.Equal(new[] { leaveOut ? 1 : 2 }, LowCuts(Post(NestOf(program), config)));
    }

    [Fact]
    public void TravelToAnEtchMark_KeepsTheFullLift()
    {
        var marked = new Program(Mode.Absolute);
        AddMark(marked, new Vector(2, 5), new Vector(2.5, 5));
        AddOutside(marked);
        var nest = NestOf(marked, Holes((3, 5)));
        var parts = nest.Plates[0].Parts;
        var right = parts[1];
        parts.RemoveAt(1);
        parts.Insert(0, right); // its outside ends at its left side, facing the marked part

        var config = On(200);
        Assert.Contains(2, LowCuts(Post(nest, config))); // to the marked part's outside
        config.SkipScribe = false;
        Assert.DoesNotContain(2, LowCuts(Post(nest, config))); // to its mark
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TravelToAndFromACommonLineRemainder_KeepsTheFullLift(bool remainder)
    {
        var program = new Program(Mode.Absolute);
        AddHole(program, 3, 5);
        program.Codes.Add(new RapidMove(new Vector(4, 5)));
        if (remainder)
            program.Codes.Add(new Comment(CommonLineCuts.ClockwiseRemainder));
        program.Codes.Add(new LinearMove(new Vector(4.25, 5)) { Layer = LayerType.Leadin });
        program.Codes.Add(new LinearMove(new Vector(4.25, 6)) { Layer = LayerType.Cut });
        AddHole(program, 5, 6);

        Assert.Equal(remainder ? [] : new[] { 1, 2 }, LowCuts(Post(NestOf(program), On())));
    }

    [Fact]
    public void TravelToAndFromACutOff_KeepsTheFullLift()
    {
        var nest = NestOf(Holes((3, 5)), Holes((3, 5)));
        var plate = nest.Plates[0];
        plate.CutOffs.Add(new CutOff(new Vector(12, 0), CutOffAxis.Vertical));
        plate.RegenerateCutOffs(new CutOffSettings());
        var cutOff = plate.Parts.Single(part => part.BaseDrawing.IsCutOff);
        plate.Parts.Remove(cutOff);
        plate.Parts.Insert(1, cutOff);

        // Every travel is short enough. 2 is the first outside, 3 the cut-off, 4 the second hole.
        var low = LowCuts(Post(nest, On(200)));

        Assert.DoesNotContain(2, low);
        Assert.DoesNotContain(3, low);
    }

    [Theory]
    [InlineData("/L \"L0\"\nV.E.R3=2\n", "/L \"L0\"\n/V.P.Z_LIFT=6.35\nV.E.R3=2\n")] // a travel that is not short
    [InlineData("/V.P.Z_LIFT=6.35\n", "/V.P.Z_LIFT=1\n")] // lower than the setting
    [InlineData("/V.P.Z_LIFT=6.35\n", "/V.P.Z_LIFT=900\n")]
    [InlineData("/V.P.Z_LIFT=6.35\n", "/V.P.Z_LIFT=-5\n")]
    [InlineData("/V.P.Z_LIFT=6.35\n", "/V.P.Z_LIFT=P1\n")]
    public void LiftNotAllowed_IsRefused(string old, string with)
    {
        var nest = NestOf(Holes((3, 5), (4, 5)));
        var program = CIFiberReplay.Post(nest, On());
        var check = new CIFiberReadBackCheck(On());
        check.EnsureMatches(nest, nest.Plates.ToList(), program);
        Assert.Contains(old, program);

        var error = Assert.Throws<InvalidOperationException>(
            () => check.EnsureMatches(nest, nest.Plates.ToList(), program.Replace(old, with)));

        Assert.Contains("sets a head lift", error.Message);
    }

    [Fact]
    public void LowerLift_IsRefusedWhenTheSettingIsOff()
    {
        var nest = NestOf(Holes((3, 5), (4, 5)));
        var program = CIFiberReplay.Post(nest, On());

        Assert.Throws<InvalidOperationException>(
            () => new CIFiberReadBackCheck(new CIFiberPostConfig()).EnsureMatches(nest, nest.Plates.ToList(), program));
    }

    [Fact]
    public void Reader_ReadsTheLiftWithoutAWarning()
    {
        var config = On();
        var text = CIFiberReplay.Post(NestOf(Holes((3, 5), (4, 5))), config);

        var read = new CIFiberProgramReader(config).Read(new StringReader(text), "N26-0001.nc");

        Assert.Equal(new double?[] { 6.35, null, null }, read.Sheets[0].Cuts.Select(cut => cut.LiftAfter));
        Assert.DoesNotContain(read.Warnings, warning => warning.Message.Contains("Z_LIFT"));
    }

    [Fact]
    public void Reader_KeepsRepeatsWithDifferentLiftsApart()
    {
        var config = On();
        config.OneProgramPerSheet = false;
        var nest = NestOf(Holes((3, 5), (4, 5)));
        nest.Plates[0].Quantity = 2;
        var text = CIFiberReplay.Post(nest, config);
        var at = text.IndexOf(LowLift, StringComparison.Ordinal);

        PostedProgram Read(string program) => new CIFiberProgramReader(config).Read(new StringReader(program), "N26-0001.nc");

        Assert.Single(Read(text).Sheets);
        Assert.Equal(2, Read(text.Remove(at, LowLift.Length)).Sheets.Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void LiftTooLowToTravelAt_IsRaisedToATenth(double lift) =>
        Assert.Equal(0.1, new CIFiberPostConfig { ShortTravelLift = lift }.ShortTravelLift);

    [Fact]
    public void LiftAboveWhatMostMaterialsHave_IsLimited() =>
        Assert.Equal(1, new CIFiberPostConfig { ShortTravelLift = 4 }.ShortTravelLift);

    [Fact]
    public void Settings_SurviveSavingAndOldSettingsStayOff()
    {
        var post = new CIFiberPostProcessor(new CIFiberPostConfig
        {
            LowerLiftOnShortTravels = true,
            ShortTravelLift = 0.4,
            ShortTravelUpTo = 3,
        });
        post.LoadConfig(post.SerializeConfig());
        Assert.Equal((true, 0.4, 3.0),
            (post.Config.LowerLiftOnShortTravels, post.Config.ShortTravelLift, post.Config.ShortTravelUpTo));

        post.LoadConfig("{}");
        Assert.Equal((false, 0.25, 2.0),
            (post.Config.LowerLiftOnShortTravels, post.Config.ShortTravelLift, post.Config.ShortTravelUpTo));
    }

    // ----- the geometry -----

    private static readonly Part SomePart = new(new Drawing("1001 A01", new Program()), Vector.Zero);

    [Fact]
    public void CutsSoFar_CountsTravelInsideACutPieceAsOverIt()
    {
        var cuts = new CutsSoFar();
        cuts.Add(SomePart, Vector.Zero, Square(10));

        Assert.True(cuts.PassesOver(new Vector(4, 4), new Vector(5, 5)));
        Assert.False(cuts.PassesOver(Vector.Zero, new Vector(-1, -1)));
        Assert.False(cuts.PassesOver(new Vector(11, 0), new Vector(11, 10)));
    }

    [Theory]
    [InlineData(false, 0.1)]
    [InlineData(true, 0.1)]
    [InlineData(false, 0.0005)] // a first move too short to have left the start
    [InlineData(false, 0)]
    public void CutsSoFar_TreatsThePiecesOfATabbedHoleAsOneCut(bool otherWay, double firstMove)
    {
        // A 1 x 1 hole with a tab in the middle of its top and bottom.
        Vector[] left = [new(-0.05, 0.5), new(-0.05 - firstMove, 0.5), new(-0.5, 0.5), new(-0.5, -0.5), new(-0.05, -0.5)];
        var right = left.Select(point => new Vector(-point.X, point.Y)).ToArray();
        if (otherWay)
            Array.Reverse(right);
        var cuts = new CutsSoFar();
        foreach (var piece in new[] { left, right })
            cuts.Add(SomePart, piece[0], piece.Skip(1).Select(point => new LinearMove(point) { Layer = LayerType.Cut }));

        Assert.True(cuts.PassesOver(new Vector(0.05, 0.5), new Vector(0, -1))); // in and out at the tabs
        Assert.True(cuts.PassesOver(new Vector(0, 0.2), new Vector(0, -0.2)));
        Assert.False(cuts.PassesOver(new Vector(0.05, 0.5), new Vector(0, 1)));
    }

    [Fact]
    public void CutsSoFar_KeepsTheOpenCutsOfTwoPartsApart()
    {
        var cuts = new CutsSoFar();
        foreach (var x in new[] { 0, 10 })
            cuts.Add(new Part(new Drawing("1001 A01", new Program()), Vector.Zero), new Vector(x, 0),
                [new LinearMove(new Vector(x, 1)), new LinearMove(new Vector(x + 1, 1))]);

        Assert.False(cuts.PassesOver(new Vector(5, 0), new Vector(5, 1)));
    }

    [Theory]
    [InlineData(LayerType.Leadout, false)] // as lead-outs and overcuts are planned
    [InlineData(LayerType.Cut, true)] // read as open, so the whole box counts
    public void CutsSoFar_AnOvercutNeverHidesTheSlug(LayerType layer, bool blocksNotch)
    {
        // An L, so its box also holds the notch.
        Vector[] path = [new(0, 5), new(0, 10), new(5, 10), new(5, 5), new(10, 5), new(10, 0), new(0, 0), new(0, 2)];
        var cuts = new CutsSoFar();
        cuts.Add(SomePart, new Vector(0, 2), path.Select(point => new LinearMove(point) { Layer = LayerType.Cut })
            .Append(new LinearMove(new Vector(0, 2.5)) { Layer = layer }));

        Assert.True(cuts.PassesOver(new Vector(2, 7), new Vector(3, 8)));
        Assert.Equal(blocksNotch, cuts.PassesOver(new Vector(7, 7), new Vector(9, 9)));
    }

    public static TheoryData<string, double[], double[]> PathsThatPassTheirStart => new()
    {
        { "near a sharp corner", [0.0015, 0, -3.462602, 2, -4, 0, 0, 0], [-3, 0.5, -2.5, 0.5] },
        { "two loops touching at the start", [1, 0, 1, 1, 0, 1, 0, 0, -1, 0, -1, -1, 0, -1, 0, 0], [-2, -0.5, 0.5, -0.5] },
        { "an open piece across its own start", [1, 0, 1, 1, 0, 1, 0, -3, -3, -3], [-1, -1, -1, -4] },
        { "a tiny jog", [0.0008, 0, -0.0008, 0, -2, 0, -2, 2, 0, 2, 0, 0], [-1.5, 1, -1, 1] },
        { "twice round", [2, 0, 2, 2, 0, 2, 0, 0, 2, 0, 2, 2, 0, 2, 0, 0], [0.5, 1, 1.5, 1] },
    };

    [Theory]
    [MemberData(nameof(PathsThatPassTheirStart))]
    public void CutsSoFar_SeesACutThatPassesItsStart(string path, double[] points, double[] travel)
    {
        var cuts = new CutsSoFar();
        cuts.Add(SomePart, Vector.Zero, points.Chunk(2)
            .Select(point => new LinearMove(new Vector(point[0], point[1])) { Layer = LayerType.Cut }));

        Assert.True(cuts.PassesOver(new Vector(travel[0], travel[1]), new Vector(travel[2], travel[3])), path);
    }

    [Fact]
    public void CutsSoFar_AnOvercutRoundACornerLeavesNoGap()
    {
        var cuts = new CutsSoFar();
        Vector[] path = [new(0, 0), new(0, 5), new(5, 5), new(5, 0), new(0, 0), new(0, 1)];
        cuts.Add(SomePart, new Vector(1, 0), path.Select(point => new LinearMove(point) { Layer = LayerType.Cut }));

        Assert.True(cuts.PassesOver(new Vector(0, 1), new Vector(0.2, 0.5)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void CutsSoFar_SeesAHoleOfSeveralInexactArcs(int arcs)
    {
        var points = Enumerable.Range(0, arcs + 1)
            .Select(i => 2 * System.Math.PI * (i % arcs) / arcs)
            .Select(angle => new Vector(System.Math.Round(2.00003 * System.Math.Cos(angle), 4),
                System.Math.Round(2.00007 * System.Math.Sin(angle) + 0.0001, 4))).ToList();
        var cuts = new CutsSoFar();
        cuts.Add(SomePart, points[0], points.Skip(1).Select(point => new ArcMove(point, Vector.Zero, RotationType.CCW)));

        Assert.True(cuts.PassesOver(points[0], new Vector(1.5, 1.4)));
        Assert.True(cuts.PassesOver(new Vector(-0.1, 0.1), new Vector(0.1, 0.2)));
        Assert.False(cuts.PassesOver(new Vector(2.1, 0), new Vector(3, 0)));
    }

    [Fact]
    public void HoleEndingInItsSlug_KeepsTheFullLift()
    {
        var program = new Program(Mode.Absolute);
        AddHole(program, 3, 5);
        program.Codes.Add(new LinearMove(new Vector(3.15, 5)) { Layer = LayerType.Leadout });
        AddHole(program, 4, 5);
        AddHole(program, 5, 5);
        AddOutside(program);

        Assert.Equal(new[] { 2 }, LowCuts(Post(NestOf(program), On())));
    }

    [Theory]
    [InlineData(1e-3)] // the end is off the radius
    [InlineData(1e-7)] // the ends of a full circle do not quite meet
    [InlineData(-1e-7)] // and here read as next to no arc at all
    public void CutsSoFar_StillSeesAnInexactCircle(double error)
    {
        var cuts = new CutsSoFar();
        cuts.Add(SomePart, new Vector(1, 0), [new ArcMove(new Vector(1, error), Vector.Zero, RotationType.CW)]);

        Assert.True(cuts.PassesOver(new Vector(-2, 0.1), new Vector(2, 0.1)));
        Assert.True(cuts.PassesOver(new Vector(-0.1, 0.1), new Vector(0.1, 0.2)));
        Assert.False(cuts.PassesOver(new Vector(3, 0), new Vector(4, 0)));
    }

    [Fact]
    public void CutsSoFar_LeavesOutTheLeadIn()
    {
        var cuts = new CutsSoFar();
        cuts.Add(SomePart, new Vector(0, -2), Square(10).Prepend(new LinearMove(Vector.Zero) { Layer = LayerType.Leadin }));

        Assert.False(cuts.PassesOver(new Vector(-1, -1), new Vector(1, -1)));
    }

    private static IEnumerable<Motion> Square(double size) =>
        new[] { new Vector(0, size), new Vector(size, size), new Vector(size, 0), Vector.Zero }
            .Select(corner => new LinearMove(corner) { Layer = LayerType.Cut });
}
