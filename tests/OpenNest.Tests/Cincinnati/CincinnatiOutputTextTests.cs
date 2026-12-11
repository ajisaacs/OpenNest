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
