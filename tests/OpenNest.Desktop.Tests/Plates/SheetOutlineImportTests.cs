using OpenNest.IO.Tests;

namespace OpenNest.Desktop.Tests.Plates;

public sealed class SheetOutlineImportTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "opennest-outline-" + Guid.NewGuid().ToString("N"));

    public SheetOutlineImportTests() => Directory.CreateDirectory(directory);

    public void Dispose() => Directory.Delete(directory, recursive: true);

    private string Write(string name, string svg)
    {
        var path = Path.Combine(directory, name);
        File.WriteAllText(path, svg);
        return path;
    }

    // A 96 x 48 sheet with a 10 x 10 hole.
    private const string Body =
        "<path d='M0 0 H96 V48 H0 Z'/><path d='M20 20 H30 V30 H20 Z'/>";

    [Fact]
    public void Read_TakesTheLargestContourAsTheSheetAndTheOthersAsObstacles()
    {
        var path = Write("sheet.svg",
            $"<svg xmlns='http://www.w3.org/2000/svg' width='96in' height='48in' viewBox='0 0 96 48'>{Body}</svg>");

        Assert.Null(SvgScale.SizeToAsk(path));
        var outline = SheetOutlineImport.Read(path, Units.Inches);

        Assert.Equal(96, outline.Size.Length, 3);
        Assert.Equal(48, outline.Size.Width, 3);
        Assert.Single(outline.Obstacles);
    }

    [Fact]
    public void AnSvgWithoutAStatedSize_AsksForItsScale()
    {
        var path = Write("bare.svg", $"<svg xmlns='http://www.w3.org/2000/svg'>{Body}</svg>");

        var size = SvgScale.SizeToAsk(path);

        Assert.NotNull(size);
        var outline = SheetOutlineImport.Read(path, Units.Inches, svgUserUnitsPerInch: 1);
        Assert.Equal(96, outline.Size.Length, 3);
    }

    [Fact]
    public void AFileWithNoClosedContour_IsAReadFailure()
    {
        var path = Write("line.svg",
            "<svg xmlns='http://www.w3.org/2000/svg' width='10in' height='10in' viewBox='0 0 10 10'><path d='M0 0 L10 10'/></svg>");

        var error = Record.Exception(() => SheetOutlineImport.Read(path, Units.Inches));

        Assert.NotNull(error);
        Assert.True(SheetOutlineImport.IsReadFailure(error));
        Assert.StartsWith("The file does not hold a sheet outline: ", SheetOutlineImport.FailureText(error));
    }

    [Fact]
    public void ADxfIsNeverAskedForAScale() =>
        Assert.Null(SvgScale.SizeToAsk(Path.Combine(directory, "sheet.dxf")));

    [Fact]
    public void ImportedSizeText_ShowsTheSizeInTheNestsUnits()
    {
        Assert.Equal("Imported size: 1.000 x 0.500 in", SvgScale.ImportedSizeText(96, 48, 96, Units.Inches));
        Assert.Equal("Imported size: 25.4 x 12.7 mm", SvgScale.ImportedSizeText(96, 48, 96, Units.Millimeters));
    }

    [Fact]
    public void AFileDrawnInALayout_IsRefusedNamingTheLayout()
    {
        var path = LayoutOnlyDxf.Write(Path.Combine(directory, "sheet.dxf"), 96, 48);

        var error = Record.Exception(() => SheetOutlineImport.Read(path, Units.Inches));

        Assert.NotNull(error);
        Assert.True(SheetOutlineImport.IsReadFailure(error));
        Assert.Equal(
            "The file does not hold a sheet outline: model space is empty, and the layout "
                + "\"Sheet2\" is a whole drawing sheet, not a sheet outline. Draw the outline in "
                + "model space.",
            SheetOutlineImport.FailureText(error));
    }

    [Fact]
    public void AnOutlineDrawnInModelSpace_IsRead()
    {
        var path = LayoutOnlyDxf.WriteInModelSpace(Path.Combine(directory, "sheet.dxf"), 96, 48);

        var outline = SheetOutlineImport.Read(path, Units.Inches);

        Assert.Equal(96, outline.Size.Length, 3);
        Assert.Empty(outline.Obstacles);
    }
}
