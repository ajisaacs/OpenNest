using System;
using System.IO;
using System.Linq;
using System.Text;
using OpenNest.CNC;
using OpenNest.Geometry;
using OpenNest.Posts.Cincinnati;
using OpenNest.Posts.CincinnatiCIFiber;
using OpenNest.Posts.HyperthermPhoenix;

namespace OpenNest.Tests;

/// <summary>The header line naming the version, revision and user a program was posted with.</summary>
public class PostSourceTests
{
    private static readonly PostSource Source = new("0.9.1", "pat") { Revision = 12 };

    [Theory]
    [InlineData("pat", 12, false, "OPENNEST 0.9.1 REV 12 BY pat")]
    [InlineData("pat", 12, true, "OPENNEST 0.9.1 REV 12 EDITED BY pat")]
    [InlineData("pat", 0, true, "OPENNEST 0.9.1 BY pat")]
    [InlineData(" ", 12, false, "OPENNEST 0.9.1 REV 12")]
    [InlineData("p(a)t\r\nM07 \u00e9", 0, false, "OPENNEST 0.9.1 BY p[a]t--M07 -")]
    public void Comment_NamesWhatIsKnown_AndStaysOneAsciiComment(string user, int revision, bool edited, string expected) =>
        Assert.Equal(expected, new PostSource("0.9.1", user) { Revision = revision, Edited = edited }.Comment);

    public static TheoryData<string, string> Posts => new()
    {
        { "phoenix", "(OPENNEST 0.9.1 REV 12 BY pat)" },
        { "cifiber", "( OPENNEST 0.9.1 REV 12 BY pat )" },
        { "cl", "( OPENNEST 0.9.1 REV 12 BY pat )" },
    };

    [Theory]
    [MemberData(nameof(Posts))]
    public void EachPost_AddsOnlyTheLine_AfterTheDate(string name, string line)
    {
        var nest = SquareNest();
        var plain = Lines(PostNamed(name), nest);
        var post = PostNamed(name);
        ((IPostProcessorSourceAware)post).UseSource(nest, Source);

        var posted = Lines(post, nest);

        Assert.Equal(line, posted[name == "phoenix" ? 2 : 3]);
        // The date line can change between the two posts.
        var date = name == "phoenix" ? 1 : 2;
        Assert.Equal(plain.Where((_, i) => i != date), posted.Where((l, i) => l != line && i != date));
    }

    [Theory]
    [MemberData(nameof(Posts))]
    public void AnotherNest_DoesNotGetTheSource(string name, string line)
    {
        var post = PostNamed(name);
        ((IPostProcessorSourceAware)post).UseSource(SquareNest(), Source);

        Assert.DoesNotContain(line, Lines(post, SquareNest()));
    }

    private static IPostProcessor PostNamed(string name) => name switch
    {
        "phoenix" => new PhoenixPostProcessor(new PhoenixPostConfig()),
        "cifiber" => new CIFiberPostProcessor(new CIFiberPostConfig()),
        _ => new CincinnatiPostProcessor(new CincinnatiPostConfig { SelectedLibrary = "MS250O2.lib" }),
    };

    private static string[] Lines(IPostProcessor post, Nest nest)
    {
        using var stream = new MemoryStream();
        post.Post(nest, stream);
        return Encoding.ASCII.GetString(stream.ToArray()).Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
    }

    private static Nest SquareNest()
    {
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(new Vector(-0.25, 5)));
        program.Codes.Add(new LinearMove(new Vector(0, 5)) { Layer = LayerType.Leadin });
        foreach (var corner in new[]
            { new Vector(0, 10), new Vector(10, 10), new Vector(10, 0), Vector.Zero, new Vector(0, 5) })
            program.Codes.Add(new LinearMove(corner) { Layer = LayerType.Cut });

        var plate = new Plate(60, 60);
        plate.Parts.Add(new Part(new Drawing("1001-88R", program), new Vector(1, 1)));
        var nest = new Nest("N26-0001") { Thickness = 0.25, Material = new Material("Mild Steel") };
        nest.Plates.Add(plate);
        return nest;
    }
}
