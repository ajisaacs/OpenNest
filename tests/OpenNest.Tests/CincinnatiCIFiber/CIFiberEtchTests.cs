using System;
using System.Linq;
using OpenNest.CNC;
using OpenNest.Geometry;
using OpenNest.Posts.CincinnatiCIFiber;

namespace OpenNest.Tests.CincinnatiCIFiber;

/// <summary>
/// Etch marks through the CI Fiber post: left out by default, and otherwise written with their own
/// macros before the part's cuts, never with the cut macros.
/// </summary>
public class CIFiberEtchTests
{
    private static CIFiberPostConfig Etching() => new() { SkipScribe = false };

    private static void AddMark(Program program, params Vector[] points)
    {
        program.Codes.Add(new RapidMove(points[0]));
        foreach (var point in points.Skip(1))
            program.Codes.Add(new LinearMove(point) { Layer = LayerType.Scribe });
    }

    private static void AddSquare(Program program)
    {
        program.Codes.Add(new RapidMove(new Vector(0, -0.5)));
        program.Codes.Add(new LinearMove(Vector.Zero) { Layer = LayerType.Leadin });
        foreach (var corner in new[] { new Vector(0, 10), new Vector(10, 10), new Vector(10, 0), Vector.Zero })
            program.Codes.Add(new LinearMove(corner) { Layer = LayerType.Cut });
    }

    private static Nest NestOf(Program program)
    {
        var plate = new Plate(60, 120);
        plate.Parts.Add(new Part(new Drawing("SYN-ETCH", program), new Vector(1, 1)));
        var nest = new Nest("N26-0001") { Thickness = 0.06, Material = new Material("Mild Steel") };
        nest.Plates.Add(plate);
        return nest;
    }

    private static string[] PartBody(string output)
    {
        var lines = output.Split('\n');
        var start = Array.IndexOf(lines, "V.E.R4=1") + 1;
        return lines[start..Array.IndexOf(lines, "( PART END )")];
    }

    [Fact]
    public void Marks_AreWrittenFirst_WithTheEtchMacros()
    {
        var program = new Program(Mode.Absolute);
        AddMark(program, new Vector(2, 2), new Vector(4, 2), new Vector(4, 3));
        AddSquare(program);
        var post = new CIFiberPostProcessor(Etching());
        var nest = NestOf(program);

        const string expected = """
            N1:
            /L "L1"
            V.E.R3=1
            G0X3Y3
            /L "L7"
            G1X5Y3
            G1X5Y4
            /L "ZHSOFF"
            N2:
            /L "L0"
            V.E.R3=2
            G0X1Y0.5
            /L "L4"
            G41
            G1X1Y1
            /L "L6"
            G1X1Y11
            G1X11Y11
            G1X11Y1
            G1X1Y1
            /L "ZHSOFF"
            """;
        Assert.Equal(expected.ReplaceLineEndings("\n").Split('\n'), PartBody(CIFiberReplay.Post(nest, post.Config)));
        Assert.Null(((IPostVerificationSupport)post).PlacedProgramOrderChange(nest));
    }

    [Fact]
    public void MarkPlacedAfterACut_IsMovedFirst_AndVerificationIsTold()
    {
        var program = new Program(Mode.Absolute);
        AddSquare(program);
        AddMark(program, new Vector(2, 2), new Vector(4, 2));
        var nest = NestOf(program);

        var body = PartBody(CIFiberReplay.Post(nest, Etching()));

        Assert.Equal(new[] { "N1:", "/L \"L1\"", "V.E.R3=1", "G0X3Y3", "/L \"L7\"", "G1X5Y3" }, body.Take(6));
        IPostVerificationSupport etching = new CIFiberPostProcessor(Etching());
        IPostVerificationSupport leavingOut = new CIFiberPostProcessor(new CIFiberPostConfig());
        Assert.Contains("plate 1, part 1", etching.PlacedProgramOrderChange(nest));
        Assert.Null(leavingOut.PlacedProgramOrderChange(nest));
    }

    [Fact]
    public void MarkWithALeadIn_StartsAtTheMark()
    {
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(new Vector(2, 1.5)));
        program.Codes.Add(new LinearMove(new Vector(2, 2)) { Layer = LayerType.Leadin });
        program.Codes.Add(new ArcMove(new Vector(2, 2), new Vector(2, 3), RotationType.CCW) { Layer = LayerType.Scribe });
        AddSquare(program);

        var body = PartBody(CIFiberReplay.Post(NestOf(program), Etching()));

        Assert.Equal(new[] { "G0X3Y3", "/L \"L7\"", "G3X3Y3I0J1", "/L \"ZHSOFF\"" }, body.Skip(3).Take(4));
    }

    [Fact]
    public void EtchSetupThenEtch_AreCalledByName_NeverABareNumber()
    {
        var program = new Program(Mode.Absolute);
        AddMark(program, new Vector(2, 2), new Vector(4, 2));
        AddMark(program, new Vector(6, 2), new Vector(6, 4));
        AddSquare(program);

        var lines = CIFiberReplay.Post(NestOf(program), Etching()).Split('\n');

        Assert.DoesNotContain("/L \"7\"", lines);
        Assert.DoesNotContain("/L \"1\"", lines);
        var setups = Enumerable.Range(0, lines.Length).Where(i => lines[i] == "/L \"L1\"").ToArray();
        Assert.Equal(2, setups.Length);
        // L1 before the rapid to each mark, L7 after it.
        Assert.All(setups, i => Assert.Equal("/L \"L7\"", lines[i + 3]));
        Assert.All(setups, i => Assert.StartsWith("G0X", lines[i + 2]));
    }

    [Fact]
    public void MacroNames_AreConfigurable()
    {
        var program = new Program(Mode.Absolute);
        AddMark(program, new Vector(2, 2), new Vector(4, 2));
        AddSquare(program);
        var config = new CIFiberPostConfig { SkipScribe = false, LayerEtchStart = "E1", LayerEtch = "E7" };

        var body = PartBody(CIFiberReplay.Post(NestOf(program), config));

        Assert.Equal("/L \"E1\"", body[1]);
        Assert.Equal("/L \"E7\"", body[4]);
    }

    [Fact]
    public void Marks_AreLeftOutByDefault()
    {
        var program = new Program(Mode.Absolute);
        AddMark(program, new Vector(2, 2), new Vector(4, 2));
        AddSquare(program);

        var output = CIFiberReplay.Post(NestOf(program));

        Assert.DoesNotContain("L7", output);
        Assert.DoesNotContain("G0X3Y3", output);
        Assert.Contains("N1:", output);
        Assert.DoesNotContain("N2:", output);
    }

    [Fact]
    public void LeavingOutAMark_KeepsItsHeadRaiseForTheNextCut()
    {
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new Comment(HeadRaise.Marker));
        AddMark(program, new Vector(2, 2), new Vector(4, 2));
        AddSquare(program);
        var nest = NestOf(program);

        var skipped = PartBody(CIFiberReplay.Post(nest, new CIFiberPostConfig { HeadRaiseCode = "RAISE" }));
        var etched = PartBody(CIFiberReplay.Post(nest, new CIFiberPostConfig { HeadRaiseCode = "RAISE", SkipScribe = false }));

        Assert.Equal(new[] { "RAISE", "G0X1Y0.5" }, skipped.Skip(3).Take(2));
        Assert.Equal(new[] { "RAISE", "G0X3Y3" }, etched.Skip(3).Take(2));
        Assert.Single(etched, "RAISE");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MarkJoinedToACut_IsRefused(bool skipScribe)
    {
        var program = new Program(Mode.Absolute);
        AddSquare(program);
        program.Codes.Add(new LinearMove(new Vector(3, 3)) { Layer = LayerType.Scribe });

        var ex = Assert.Throws<InvalidOperationException>(() =>
            CIFiberReplay.Post(NestOf(program), new CIFiberPostConfig { SkipScribe = skipScribe }));

        Assert.Contains("SYN-ETCH", ex.Message);
    }
}
