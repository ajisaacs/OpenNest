using System.Text;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.CutOffs;
using OpenNest.Geometry;
using OpenNest.Posts.Cincinnati;
using OpenNest.Posts.CincinnatiCIFiber;
using OpenNest.Shapes;

namespace OpenNest.Tests.Cincinnati;

/// <summary>
/// Both Cincinnati posts etch the drops' grain marks (docs/grain-marks.md) before anything on the
/// sheet is cut, and write nothing for them when the plate's settings leave them off; marks placed
/// by hand are etched the same way, setting or not.
/// </summary>
public class GrainMarkPostTests
{
    [Fact]
    public void ClPost_EtchesTheGrainMarksFirst()
    {
        var lines = ClLines(Nest(on: true));

        var grain = lines.FindIndex(line => line.Contains("GRAIN"));
        var part = lines.FindIndex(line => line.Contains("SQ"));
        Assert.True(grain >= 0 && grain < part, string.Join("\n", lines));
        // The first feature is an etch.
        Assert.Equal("G85", lines.First(line => line is "G84" or "G85"));
    }

    [Fact]
    public void ClPost_Off_WritesNoGrainMark()
    {
        var lines = ClLines(Nest(on: false));

        Assert.DoesNotContain(lines, line => line.Contains("GRAIN"));
        Assert.DoesNotContain("G85", lines);
    }

    [Fact]
    public void ClPost_GivesTheLongRapidOnToTheFirstPartTheSafetyRaise()
    {
        const string safety = "M47 P2000 (Safety Headraise)";
        var lines = ClLines(Nest(on: true));

        // The marks lie on the tail, far from the part near the origin: the rapid back from them to
        // the part takes the safety raise (the sheet starts with the head raised for the one out).
        var part = lines.FindIndex(line => line == "( PART: SQ )");
        Assert.True(safety == lines[part - 2], string.Join("\n", lines));
        Assert.Equal(1, lines.Count(line => line == safety));
        Assert.DoesNotContain(safety, ClLines(Nest(on: false)));
    }

    [Fact]
    public void CiFiberPost_RaisesTheHeadForTheLongRapidsAroundTheGrainMarks()
    {
        var config = new CIFiberPostConfig { SkipScribe = false, HeadRaiseCode = "M47" };
        var lines = CiFiberLines(Nest(on: true), config);

        // Out to the tail's mark from the origin, and back from it to the part.
        Assert.Equal(2, lines.Count(line => line == "M47"));
        Assert.Empty(CiFiberLines(Nest(on: false), config).Where(line => line == "M47"));
    }

    [Fact]
    public void CiFiberPost_WithoutAHeadRaiseCode_WritesTheGrainMarksWithNoRaise()
    {
        var raised = CiFiberLines(Nest(on: true), new CIFiberPostConfig { SkipScribe = false, HeadRaiseCode = "M47" });
        var plain = CiFiberLines(Nest(on: true), new CIFiberPostConfig { SkipScribe = false });

        // The third line of the header is the time.
        Assert.Equal(raised.Where((line, i) => i != 2 && line != "M47"), plain.Where((_, i) => i != 2));
    }

    [Fact]
    public void CiFiberPost_EtchesTheGrainMarksBeforeTheFirstPartIsCut()
    {
        var config = new CIFiberPostConfig { SkipScribe = false, HeadRaiseCode = "M47" };
        var lines = CiFiberLines(Nest(on: true), config);

        var etch = $"/L \"{config.LayerEtchStart}\"";
        var first = lines.IndexOf("N1:");
        Assert.True(first >= 0, string.Join("\n", lines));
        Assert.True(etch == lines[first + 1], string.Join("\n", lines));
        // Part numbering is unchanged: the marks lead the first part.
        Assert.Equal(1, lines.Count(line => line == "( Part #1 )"));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)] // Etch marks left out, as the post does until its etch macros are confirmed.
    public void CiFiberPost_OffOrLeavingOutEtchMarks_WritesNoGrainMark(bool on, bool skipScribe)
    {
        var config = new CIFiberPostConfig { SkipScribe = skipScribe };
        var lines = CiFiberLines(Nest(on), config);

        Assert.DoesNotContain($"/L \"{config.LayerEtchStart}\"", lines);
    }

    [Fact]
    public void BothPosts_EtchAPlacedMarkWithTheDropSettingOff()
    {
        var nest = Nest(on: false);
        nest.Plates[0].GrainMarkSpots.Add(new Vector(30, 20));

        var cl = ClLines(nest);
        var grain = cl.FindIndex(line => line.Contains("GRAIN"));
        Assert.True(grain >= 0 && grain < cl.FindIndex(line => line.Contains("SQ")), string.Join("\n", cl));
        Assert.Equal("G85", cl.First(line => line is "G84" or "G85"));

        var config = new CIFiberPostConfig { SkipScribe = false, HeadRaiseCode = "M47" };
        var fiber = CiFiberLines(nest, config);
        var first = fiber.IndexOf("N1:");
        Assert.True($"/L \"{config.LayerEtchStart}\"" == fiber[first + 1], string.Join("\n", fiber));
    }

    // A 60 x 120 sheet (Y x X) with one part and a separator freeing the tail beyond X 40.
    private static Nest Nest(bool on)
    {
        var nest = new Nest("MARKPOST") { Thickness = 0.06, Material = new Material("Mild Steel") };
        var plate = new Plate(60, 120)
        {
            EdgeSpacing = new Spacing(0.25, 0.25),
            CuttingParameters = new CuttingParameters
            {
                ExternalLeadIn = new LineLeadIn { Length = 0.125, ApproachAngle = 90 },
                EtchGrainMarks = on,
            },
        };
        nest.Plates.Add(plate);
        plate.Parts.Add(new Part(new RectangleShape { Name = "SQ", Length = 10, Width = 10 }.GetDrawing(),
            new Vector(1, 1)));
        TestLeadIns.Apply(plate);
        plate.CutOffs.Add(new CutOff(new Vector(40, 0), CutOffAxis.Vertical));
        plate.RegenerateCutOffs(new CutOffSettings());
        return nest;
    }

    private static List<string> ClLines(Nest nest)
    {
        var post = new CincinnatiPostProcessor(new CincinnatiPostConfig { RequireLibraries = false });
        using var stream = new MemoryStream();
        post.Post(nest, stream);
        return Lines(stream);
    }

    private static List<string> CiFiberLines(Nest nest, CIFiberPostConfig config)
    {
        var post = new CIFiberPostProcessor(config);
        using var stream = new MemoryStream();
        post.Post(nest, stream);
        return Lines(stream);
    }

    private static List<string> Lines(MemoryStream stream) =>
        Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n").Split('\n').Select(l => l.Trim()).ToList();
}
