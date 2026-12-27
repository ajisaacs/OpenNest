namespace OpenNest.IO.Tests;

/// <summary>
/// The headless import hands back the note a file read from a paper-space layout gets, and a
/// sheet outline is never read from a layout.
/// </summary>
public sealed class LayoutNoticeTests : IDisposable
{
    private readonly string directory =
        Path.Combine(Path.GetTempPath(), "opennest-layout-notice-" + Guid.NewGuid().ToString("N"));

    public LayoutNoticeTests() => Directory.CreateDirectory(directory);

    public void Dispose() => Directory.Delete(directory, recursive: true);

    private string File(string name) => Path.Combine(directory, name);

    [Fact]
    public void ImportDrawing_HandsBackTheLayoutNote_AndImportsTheSameDrawing()
    {
        var path = LayoutOnlyDxf.Write(File("PT01.dxf"), 10, 4);

        var drawing = CadImporter.ImportDrawing(path, null, out var warnings);

        Assert.Equal(LayoutOnlyDxf.Note, Assert.Single(warnings));
        var box = drawing.Program.BoundingBox();
        Assert.Equal((10, 4), (box.Length, box.Width));
        var plain = CadImporter.ImportDrawing(path);
        Assert.Equal(plain.Program.ToString(), drawing.Program.ToString());
    }

    [Fact]
    public void ImportDrawing_OfAModelSpaceFile_HandsBackNoWarning()
    {
        var path = LayoutOnlyDxf.WriteInModelSpace(File("PT02.dxf"), 10, 4);

        CadImporter.ImportDrawing(path, null, out var warnings);

        Assert.Empty(warnings);
    }

    [Fact]
    public void ImportSheetOutline_RefusesAFileReadFromALayout_NamingTheLayout()
    {
        var path = LayoutOnlyDxf.Write(File("sheet.dxf"), 96, 48);

        var error = Assert.Throws<InvalidDataException>(() => CadImporter.ImportSheetOutline(path));

        Assert.Equal(
            "model space is empty, and the layout \"Sheet2\" is a whole drawing sheet, not a "
                + "sheet outline. Draw the outline in model space.",
            error.Message);
    }

    [Fact]
    public void ImportSheetOutline_ReadsAnOutlineDrawnInModelSpace()
    {
        var path = LayoutOnlyDxf.WriteInModelSpace(File("sheet.dxf"), 96, 48);

        var outline = CadImporter.ImportSheetOutline(path);

        Assert.Equal((96, 48), (outline.Size.Length, outline.Size.Width));
        Assert.Empty(outline.Obstacles);
    }
}
