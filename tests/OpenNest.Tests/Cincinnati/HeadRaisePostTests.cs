using System.Text;
using OpenNest.CNC;
using OpenNest.CutOffs;
using OpenNest.Geometry;
using OpenNest.Posts.Cincinnati;
using OpenNest.Posts.CincinnatiCIFiber;

namespace OpenNest.Tests.Cincinnati;

/// <summary>
/// Both Cincinnati posts raise the head before a rapid Plan Cutting marked to pass over parts
/// already cut, whatever the operator's head-raise settings; the CI Fiber post adds nothing while
/// its head-raise block is not set, since the machine lifts the head after every cut.
/// </summary>
public class HeadRaisePostTests
{
    private const string RaiseCode = "M210 (RAISE HEAD)";

    [Theory]
    [InlineData(M47Mode.None)]
    [InlineData(M47Mode.BlockDelete)]
    [InlineData(M47Mode.Auto)]
    public void ClPost_RaisesBeforeAMarkedRapid_WhateverTheM47Mode(M47Mode mode)
    {
        var lines = ClLines(Nest(markSecond: true), mode);

        var second = lines.FindIndex(l => l.Contains("G0 X10.75 Y1"));
        Assert.True(second > 0, string.Join("\n", lines));
        Assert.Equal("M47", lines[second - 1]);
    }

    [Fact]
    public void ClPost_WithoutAMarker_FollowsTheM47Mode()
    {
        var lines = ClLines(Nest(markSecond: false), M47Mode.None);

        var second = lines.FindIndex(l => l.Contains("G0 X10.75 Y1"));
        Assert.True(second > 0, string.Join("\n", lines));
        Assert.DoesNotContain("M47", lines[second - 1]);
    }

    [Fact]
    public void CiFiberPost_WritesTheRaiseBeforeOnlyTheMarkedRapid()
    {
        var post = new CIFiberPostProcessor(new CIFiberPostConfig { HeadRaiseCode = RaiseCode });
        using var stream = new MemoryStream();
        post.Post(Nest(markSecond: true), stream);
        var lines = Lines(stream);

        var raise = Assert.Single(lines, l => l == RaiseCode);
        Assert.Equal("G0X10.75Y1", lines[lines.IndexOf(raise) + 1]);
    }

    [Theory]
    [InlineData("L20", "/L \"L20\"")]
    [InlineData("/L \"L20\"", "/L \"L20\"")]
    [InlineData("M47", "M47")]
    [InlineData("L RAISE.NC", "L RAISE.NC")]
    [InlineData("RAISE.NC", "L RAISE.NC")]
    public void CiFiberPost_CallsARaiseMacroByName_AndWritesOtherCodesAsTyped(string code, string written)
    {
        var lines = CiFiberLines(Nest(markSecond: true), code);

        Assert.Equal(written, lines[lines.IndexOf("G0X10.75Y1") - 1]);
    }

    [Fact]
    public void CiFiberPost_WithoutARaiseCode_LeavesAMarkedRapidToTheCutEndsLift()
    {
        var marked = CiFiberLines(Nest(markSecond: true), "");

        // The cut before the marked rapid ends in ZHSOFF, which lifts the head.
        var second = marked.IndexOf("G0X10.75Y1");
        Assert.True(second > 0, string.Join("\n", marked));
        Assert.Equal("/L \"ZHSOFF\"", marked.Take(second).Last(l => l.Contains("ZHSOFF") || l.StartsWith("G1")));
        Assert.Equal(CiFiberLines(Nest(markSecond: false), ""), marked);
        Assert.Equal(marked, CiFiberLines(Nest(markSecond: true), "  "));
    }

    private static List<string> CiFiberLines(Nest nest, string raiseCode)
    {
        var post = new CIFiberPostProcessor(new CIFiberPostConfig { HeadRaiseCode = raiseCode })
        {
            Clock = () => new DateTime(2026, 1, 2, 3, 4, 5),
        };
        using var stream = new MemoryStream();
        post.Post(nest, stream);
        return Lines(stream);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ClPost_RaisesBeforeAMarkedHoleCall(bool marked)
    {
        var lines = ClLines(Nest(markSecond: marked, holedSecond: true), M47Mode.None);

        var call = lines.FindIndex(l => l.Contains("G52 X12 Y1"));
        Assert.True(call > 0, string.Join("\n", lines));
        Assert.Equal(marked, lines[call - 1] == "M47");
    }

    [Fact]
    public void CiFiberPost_WritesTheRaiseBeforeAMarkedHoleCallsRapid()
    {
        var post = new CIFiberPostProcessor(new CIFiberPostConfig { HeadRaiseCode = RaiseCode });
        using var stream = new MemoryStream();
        post.Post(Nest(markSecond: true, holedSecond: true), stream);
        var lines = Lines(stream);

        var raise = Assert.Single(lines, l => l == RaiseCode);
        Assert.Equal("G0X12Y1", lines[lines.IndexOf(raise) + 1]);
    }

    [Fact]
    public void BothPosts_RaiseBeforeAMarkedCutOffSegment()
    {
        // The second line's arrival rapid is marked, as its definition records it.
        var nest = new Nest("RAISE");
        var plate = new Plate(60, 120);
        nest.Plates.Add(plate);
        plate.CutOffs.Add(new CutOff(new Vector(40, 0), CutOffAxis.Vertical));
        plate.CutOffs.Add(new CutOff(new Vector(80, 0), CutOffAxis.Vertical) { SafetyRaises = [true] });
        plate.RegenerateCutOffs(new CutOffSettings());

        var cl = ClLines(nest, M47Mode.None);
        var second = cl.FindIndex(l => l.Contains("G0 X80 Y0"));
        Assert.True(second > 0, string.Join("\n", cl));
        Assert.StartsWith("M47", cl[second - 1]);

        var post = new CIFiberPostProcessor(new CIFiberPostConfig { HeadRaiseCode = RaiseCode });
        using var stream = new MemoryStream();
        post.Post(nest, stream);
        var lines = Lines(stream);
        var raise = Assert.Single(lines, l => l == RaiseCode);
        Assert.Equal("G0X80Y0", lines[lines.IndexOf(raise) + 1]);
    }

    // Two squares side by side, each with a line lead-in on its left; the second one's rapid
    // marked. With holedSecond the second starts with a round hole cut as a sub-program, and the
    // mark goes on its call.
    private static Nest Nest(bool markSecond, bool holedSecond = false)
    {
        var nest = new Nest("RAISE");
        var plate = new Plate(60, 120);
        nest.Plates.Add(plate);
        foreach (var x in new[] { 1.0, 11.0 })
        {
            var part = new Part(new Drawing("square", Square()), new Vector(x, 0));
            var program = LeadIn();
            if (holedSecond && x > 1)
                program.Codes.Insert(0, new SubProgramCall { Id = 1, Program = Hole(), Offset = new Vector(1, 1) });
            if (markSecond && x > 1)
                program = HeadRaise.Mark(program, [0]);
            Assert.True(part.RestoreLeadInProgram(program, true));
            plate.Parts.Add(part);
        }
        return nest;
    }

    private static Program Square()
    {
        var p = new Program();
        p.MoveTo(0, 0); p.LineTo(0, 2); p.LineTo(2, 2); p.LineTo(2, 0); p.LineTo(0, 0);
        return p;
    }

    private static Program LeadIn()
    {
        var p = new Program();
        p.MoveTo(-0.25, 1);
        p.Codes.Add(new LinearMove(0, 1) { Layer = LayerType.Leadin });
        p.LineTo(0, 2); p.LineTo(2, 2); p.LineTo(2, 0); p.LineTo(0, 0); p.LineTo(0, 1);
        return p;
    }

    // A round hole of radius 0.25 around its sub-program's origin, entered from its center.
    private static Program Hole()
    {
        var p = new Program();
        p.MoveTo(0, 0);
        p.Codes.Add(new LinearMove(0.25, 0) { Layer = LayerType.Leadin });
        p.ArcTo(0.25, 0, 0, 0, RotationType.CCW);
        return p;
    }

    private static List<string> ClLines(Nest nest, M47Mode mode)
    {
        var post = new CincinnatiPostProcessor(new CincinnatiPostConfig { RequireLibraries = false, ExteriorM47 = mode, InteriorM47 = mode });
        using var stream = new MemoryStream();
        post.Post(nest, stream);
        return Lines(stream);
    }

    private static List<string> Lines(MemoryStream stream) =>
        Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n").Split('\n').Select(l => l.Trim()).ToList();
}
