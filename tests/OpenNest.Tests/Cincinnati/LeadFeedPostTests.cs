using OpenNest.CNC;
using OpenNest.Geometry;
using OpenNest.Posts.Cincinnati;

namespace OpenNest.Tests.Cincinnati;

/// <summary>
/// The Cincinnati post ignores a lead's Feed %: the machine's lead macros set lead feeds.
/// </summary>
public class LeadFeedPostTests
{
    private static Program SquareWithLeads(double leadPercent, bool leads = true)
    {
        var program = new Program();
        program.Codes.Add(new RapidMove(0, 1));
        if (leads)
            program.Codes.Add(
                new LinearMove(1, 1) { Layer = LayerType.Leadin, FeedPercent = leadPercent });
        else
            program.Codes.Add(new RapidMove(1, 1));
        program.Codes.Add(new LinearMove(5, 1));
        program.Codes.Add(new LinearMove(5, 5));
        program.Codes.Add(new LinearMove(1, 5));
        program.Codes.Add(new LinearMove(1, 1));
        if (leads)
            program.Codes.Add(
                new LinearMove(1, 0) { Layer = LayerType.Leadout, FeedPercent = leadPercent });
        return program;
    }

    private static byte[] Post(double leadPercent, bool leads = true)
    {
        var nest = new Nest();
        var drawing = new Drawing("part", SquareWithLeads(leadPercent, leads));
        nest.Drawings.Add(drawing);
        var plate = new Plate(48, 96);
        plate.Parts.Add(new Part(drawing, new Vector(2, 2)));
        nest.Plates.Add(plate);

        var config = new CincinnatiPostConfig { RequireLibraries = false };
        var post = new CincinnatiPostProcessor(config) { Clock = PostClock.Fixed };
        var stream = new MemoryStream();
        post.Post(nest, stream);
        return stream.ToArray();
    }

    [Fact]
    public void ALeadsFeedPercentLeavesTheOutputUnchanged()
    {
        var full = Post(100);

        // The leads reach the output (it differs without them), but their Feed % does not.
        Assert.NotEqual(Post(100, leads: false), full);
        Assert.Equal(full, Post(50));
    }
}
