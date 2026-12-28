using System.IO;
using System.Text;
using OpenNest.CNC;
using OpenNest.Diagnostics;
using OpenNest.Geometry;
using OpenNest.Posts.Cincinnati;
using OpenNest.Posts.CincinnatiCIFiber;

namespace OpenNest.Tests.Cincinnati;

/// <summary>
/// Posts never write a display-only part, while pre-post verification still holds the cut parts
/// to it as material (docs/display-only-parts.md).
/// </summary>
public class DisplayOnlyPostTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CincinnatiPost_WritesTheSameProgramAsWithoutTheDisplayOnlyPart(bool partSubprograms)
    {
        var config = new CincinnatiPostConfig { RequireLibraries = false, UsePartSubprograms = partSubprograms };

        Assert.Equal(Post(new CincinnatiPostProcessor(config) { Clock = PostClock.Fixed }, Nest(withDisplayOnly: false)),
            Post(new CincinnatiPostProcessor(config) { Clock = PostClock.Fixed }, Nest(withDisplayOnly: true)));
    }

    [Fact]
    public void CiFiberPost_WritesTheSameProgramAsWithoutTheDisplayOnlyPart()
    {
        // CI Fiber refuses a contour without a lead-in, so the unplanned display-only part
        // would fail the post if it were written.
        Assert.Equal(Post(CiFiber(), WithLeadIns(Nest(withDisplayOnly: false))),
            Post(CiFiber(), WithLeadIns(Nest(withDisplayOnly: true))));
    }

    private static CIFiberPostProcessor CiFiber() =>
        new(new CIFiberPostConfig()) { Clock = PostClock.Fixed };

    private static Nest WithLeadIns(Nest nest)
    {
        nest.Plates[0].Parts[0].ApplyLeadIns(OpenNest.Tests.CuttingPlanning.ExplicitContourTests.Parameters(), Vector.Zero);
        return nest;
    }

    [Fact]
    public void APlateOfOnlyDisplayOnlyPartsIsNotPosted()
    {
        var nest = Nest(withDisplayOnly: true);
        var second = new Plate(48, 96) { Quantity = 1 };
        second.Parts.Add(new Part(nest.Drawings.Last(), new Vector(5, 5)) { DisplayOnly = true });
        nest.Plates.Add(second);

        Assert.Equal(
            new[] { "N26-0001.cnc" },
            new CIFiberPostProcessor(new CIFiberPostConfig { OneProgramPerSheet = true })
                .GetOutputFiles(nest, "N26-0001.cnc"));
    }

    [Fact]
    public void Verification_StillFindsACutPartOverlappingADisplayOnlyOne()
    {
        var nest = Nest(withDisplayOnly: true);
        var plate = nest.Plates[0];
        var displayOnly = plate.Parts[1];
        plate.Parts[0].Location = displayOnly.Location + new Vector(1, 1);

        var report = PostVerificationAnalyzer.Analyze(nest);

        Assert.Contains(report.Findings, f => f.Kind == PostVerificationKind.Overlap
            && new[] { f.PartNumber, f.OtherPartNumber }.Contains(2));
        // Its own program is never checked as cut work.
        Assert.DoesNotContain(report.Findings, f => f.Kind != PostVerificationKind.Overlap
            && f.PartNumber == 2 && f.OtherPartNumber == null);
    }

    private static string Post(IPostProcessor post, Nest nest)
    {
        using var stream = new MemoryStream();
        post.Post(nest, stream);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static Nest Nest(bool withDisplayOnly)
    {
        var nest = new Nest("N26-0001");
        var cut = new Drawing("SYN-01", Square(2));
        var shown = new Drawing("SYN-02", Square(3));
        nest.Drawings.Add(cut);
        nest.Drawings.Add(shown);
        var plate = new Plate(48, 96) { Quantity = 1 };
        plate.Parts.Add(new Part(cut, new Vector(10, 10)));
        if (withDisplayOnly)
            plate.Parts.Add(new Part(shown, new Vector(30, 30)) { DisplayOnly = true });
        nest.Plates.Add(plate);
        return nest;
    }

    private static Program Square(double size)
    {
        var program = new Program();
        program.Codes.Add(new RapidMove(0, 0));
        program.Codes.Add(new LinearMove(size, 0));
        program.Codes.Add(new LinearMove(size, size));
        program.Codes.Add(new LinearMove(0, size));
        program.Codes.Add(new LinearMove(0, 0));
        return program;
    }
}
