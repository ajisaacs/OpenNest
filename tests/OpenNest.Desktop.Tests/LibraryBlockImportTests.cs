using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;
using CSMath;
using OpenNest.Data;

namespace OpenNest.Desktop.Tests;

public sealed class LibraryBlockImportTests : IDisposable
{
    private readonly string path =
        Path.Combine(Path.GetTempPath(), $"opennest-library-block-{Guid.NewGuid():N}.dxf");

    public void Dispose() => File.Delete(path);

    [Fact]
    public void FileDrawnOnlyInABlock_IsRefused_SayingTheBlockWasLeftOut()
    {
        DxfWriter.Write(path, DiskInABlock(), false);

        var row = Read();

        Assert.StartsWith(
            "could not import: the file has no cut geometry. The drawing has no closed outline",
            row.ImportError);
        Assert.Contains("one block that could be the part was left out", row.ImportError);
    }

    [Fact]
    public void EmptyFile_IsRefused_WithNothingMoreToSay()
    {
        DxfWriter.Write(path, new CadDocument(), false);

        Assert.Equal("could not import: the file has no cut geometry.", Read().ImportError);
    }

    // Reading a file asks the library for nothing.
    private LibraryImportRow Read() =>
        new LibraryFileImport(
            new RemoteDrawingLibrary(new HttpClient(), "http://localhost"),
            "http://localhost",
            "Synthetic operator").Read(path);

    private static CadDocument DiskInABlock()
    {
        var document = new CadDocument();
        var block = new BlockRecord("DISK");
        block.Entities.Add(new Circle { Radius = 3 });
        document.BlockRecords.Add(block);
        document.ModelSpace.Entities.Add(new Insert(block) { InsertPoint = new XYZ(4, 4, 0) });
        return document;
    }
}
