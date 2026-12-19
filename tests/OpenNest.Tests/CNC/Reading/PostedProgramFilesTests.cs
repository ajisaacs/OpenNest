using OpenNest.CNC.Reading;
using OpenNest.Geometry;
using OpenNest.Posts.CincinnatiCIFiber;
using OpenNest.Tests.CincinnatiCIFiber;

namespace OpenNest.Tests.CNC.Reading;

/// <summary>A program file's hash is taken from the bytes read, and a later change is noticed.</summary>
public class PostedProgramFilesTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "opennest-posted-files-" + Guid.NewGuid());

    public PostedProgramFilesTests() => Directory.CreateDirectory(directory);
    public void Dispose() => Directory.Delete(directory, true);

    private string PostedFile()
    {
        var program = new OpenNest.CNC.Program(OpenNest.CNC.Mode.Absolute);
        program.Codes.Add(new OpenNest.CNC.RapidMove(new Vector(0, -0.5)));
        program.Codes.Add(new OpenNest.CNC.LinearMove(Vector.Zero) { Layer = OpenNest.CNC.LayerType.Leadin });
        foreach (var corner in new[] { new Vector(0, 10), new Vector(10, 10), new Vector(10, 0), Vector.Zero })
            program.Codes.Add(new OpenNest.CNC.LinearMove(corner) { Layer = OpenNest.CNC.LayerType.Cut });
        var nest = new Nest("N26-0001") { Thickness = 0.06, Material = new Material("Mild Steel") };
        var plate = new Plate(60, 120);
        plate.Parts.Add(new Part(new Drawing("SYN-SQUARE", program), new Vector(1, 1)));
        nest.Plates.Add(plate);

        var path = Path.Combine(directory, "program.cnc");
        File.WriteAllText(path, CIFiberReplay.Post(nest));
        return path;
    }

    [Fact]
    public void Read_HashesTheBytesRead_AndNoticesALaterChange()
    {
        var path = PostedFile();
        var program = PostedProgramFiles.Read(new CIFiberPostProcessor(new CIFiberPostConfig()), path);

        Assert.Equal(64, program.Sha256.Length);
        Assert.Equal(PostedProgramFiles.Hash(path), program.Sha256);
        Assert.False(PostedProgramFiles.ChangedSince(program, path));
        Assert.Null(PostedProgramFiles.ChangeWarning(program, path));

        File.AppendAllText(path, "( SYN EDIT )\n");

        Assert.True(PostedProgramFiles.ChangedSince(program, path));
        Assert.Contains("changed after it was read", PostedProgramFiles.ChangeWarning(program, path));

        File.Delete(path);
        Assert.True(PostedProgramFiles.ChangedSince(program, path));
        Assert.Contains("unreadable", PostedProgramFiles.ChangeWarning(program, path));
    }

    [Fact]
    public void ProgramNotReadFromAFile_NeverCountsAsChanged() =>
        Assert.False(PostedProgramFiles.ChangedSince(new PostedProgram(), PostedFile()));
}
