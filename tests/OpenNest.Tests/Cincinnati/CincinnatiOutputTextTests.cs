using System.IO;
using OpenNest.CNC;
using OpenNest.Geometry;
using OpenNest.Posts.Cincinnati;

namespace OpenNest.Tests.Cincinnati;

/// <summary>
/// The CL control reads ASCII text in the ISO format (EM-574 p.7-158), so the posted file
/// must hold nothing before the first block.
/// </summary>
public class CincinnatiOutputTextTests
{
    [Fact]
    public void Post_WritesNoByteOrderMark()
    {
        var bytes = PostBytes(CreateNest("TestNest", "Square"), usePartSubprograms: false);

        Assert.True(bytes.Length > 3);
        Assert.Equal((byte)'(', bytes[0]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Post_NamesWithParenthesesOrNonAscii_KeepEveryCommentClosedAndAscii(
        bool usePartSubprograms
    )
    {
        var nest = CreateNest("JOB (2)", "Base Plate (rev B)", "Bracket °", "Tab) (");
        nest.Material = new Material("Acme (304)", "2B (mill)");

        var bytes = PostBytes(nest, usePartSubprograms);

        var text = System.Text.Encoding.UTF8.GetString(bytes);
        foreach (var line in text.Split('\n'))
            AssertCommentsBalanced(line.TrimEnd('\r'));
        Assert.All(bytes, b => Assert.True(b < 0x80, $"non-ASCII byte 0x{b:X2}"));
        Assert.Contains("( NEST JOB [2] )", text);
        Assert.Contains("( PART: Base Plate [rev B] )", text);
        Assert.Contains("( PART: Bracket ? )", text);
        Assert.Contains("( Material = Acme [304], 2B [mill] )", text);
        Assert.Contains("(END OF JOB [2].001)", text);
    }

    [Fact]
    public void CommentText_ReplacesParenthesesAndNonAsciiOnly()
    {
        Assert.Equal("ANTI DIVE OFF", CoordinateFormatter.CommentText("ANTI DIVE OFF"));
        Assert.Equal("A [b] ? ?x", CoordinateFormatter.CommentText("A (b) \u00b0 \u0007x"));
        Assert.Equal("( PART: [1] )", CoordinateFormatter.Comment("PART: (1)"));
        Assert.Equal("(END OF [1])", CoordinateFormatter.InlineComment("END OF (1)"));
    }

    // EM-574 p.7-159: a comment runs from '(' to the next ')'. A ')' with no open comment,
    // or a '(' inside one, means a name ended the comment early.
    private static void AssertCommentsBalanced(string line)
    {
        var open = false;
        foreach (var c in line)
        {
            if (c == '(')
            {
                Assert.False(open, $"nested '(' in: {line}");
                open = true;
            }
            else if (c == ')')
            {
                Assert.True(open, $"')' outside a comment in: {line}");
                open = false;
            }
        }
        Assert.False(open, $"unclosed comment in: {line}");
    }

    private static byte[] PostBytes(Nest nest, bool usePartSubprograms)
    {
        var config = new CincinnatiPostConfig
        {
            RequireLibraries = false,
            PostedAccuracy = 4,
            UsePartSubprograms = usePartSubprograms,
        };
        using var ms = new MemoryStream();
        new CincinnatiPostProcessor(config).Post(nest, ms);
        return ms.ToArray();
    }

    private static Nest CreateNest(string nestName, params string[] drawingNames)
    {
        var nest = new Nest(nestName);
        var plate = new Plate(48.0, 96.0);
        for (var i = 0; i < drawingNames.Length; i++)
        {
            var drawing = new Drawing(drawingNames[i], CreateSquareProgram());
            nest.Drawings.Add(drawing);
            plate.Parts.Add(new Part(drawing, new Vector(5 + 10 * i, 5)));
        }
        nest.Plates.Add(plate);
        return nest;
    }

    private static Program CreateSquareProgram()
    {
        var pgm = new Program();
        pgm.Codes.Add(new RapidMove(0, 0));
        pgm.Codes.Add(new LinearMove(2, 0));
        pgm.Codes.Add(new LinearMove(2, 2));
        pgm.Codes.Add(new LinearMove(0, 2));
        pgm.Codes.Add(new LinearMove(0, 0));
        return pgm;
    }
}
