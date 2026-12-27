using System.Text;
using OpenNest.Geometry;
using OpenNest.Posts.Cincinnati;
using OpenNest.Posts.CincinnatiCIFiber;
using OpenNest.Tests.CuttingPlanning;

namespace OpenNest.Tests;

public class PostClockTests
{
    [Fact]
    public void TheCincinnatiHeaderHoldsThePostsClock() =>
        Assert.Contains("12-21-2026 08:30:00 AM", Post(
            new CincinnatiPostProcessor(new CincinnatiPostConfig { RequireLibraries = false }) { Clock = PostClock.Fixed }));

    [Fact]
    public void TheCiFiberHeaderHoldsThePostsClock() =>
        Assert.Contains("December 21, 2026   08:30 AM", Post(
            new CIFiberPostProcessor(new CIFiberPostConfig()) { Clock = PostClock.Fixed }));

    private static string Post(IPostProcessor post)
    {
        var drawing = new Drawing("part", Square());
        var part = new Part(drawing, new Vector(2, 2));
        part.ApplyLeadIns(ExplicitContourTests.Parameters(), Vector.Zero);
        var plate = new Plate(48, 96);
        plate.Parts.Add(part);
        var nest = new Nest();
        nest.Drawings.Add(drawing);
        nest.Plates.Add(plate);

        using var stream = new MemoryStream();
        post.Post(nest, stream);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static OpenNest.CNC.Program Square()
    {
        var program = new OpenNest.CNC.Program();
        program.MoveTo(0, 0);
        program.LineTo(5, 0);
        program.LineTo(5, 5);
        program.LineTo(0, 5);
        program.LineTo(0, 0);
        return program;
    }
}
