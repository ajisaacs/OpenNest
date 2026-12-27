using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Objects;
using ACadSharp.Tables;
using CSMath;
using OpenNest.Dimensions;
using CadCircle = ACadSharp.Entities.Circle;
using CadLine = ACadSharp.Entities.Line;

namespace OpenNest.IO.Tests;

/// <summary>
/// A file drawn entirely in a paper-space layout, with nothing in model space, imports the
/// layout's geometry and checks the layout's dimensions against it. A file with model-space
/// geometry imports model space only.
/// </summary>
public class PaperSpaceImportTests
{
    private static void AddRectangle(BlockRecord block, double width, double height)
    {
        var points = new[]
        {
            new XYZ(0, 0, 0),
            new XYZ(width, 0, 0),
            new XYZ(width, height, 0),
            new XYZ(0, height, 0),
        };
        for (var i = 0; i < points.Length; i++)
            block.Entities.Add(new CadLine(points[i], points[(i + 1) % points.Length]));
    }

    private static void AddHole(BlockRecord block) =>
        block.Entities.Add(new CadCircle { Center = new XYZ(3, 2, 0), Radius = 0.75 });

    private static DimensionLinear Width(double width, string text = null) => new()
    {
        FirstPoint = new XYZ(0, 0, 0),
        SecondPoint = new XYZ(width, 0, 0),
        DefinitionPoint = new XYZ(width, -1, 0),
        Text = text,
    };

    private static DimensionDiameter Hole() => new()
    {
        DefinitionPoint = new XYZ(3.75, 2, 0),
        AngleVertex = new XYZ(2.25, 2, 0),
    };

    // A 10 x 4 plate with a hole and two dimensions, all drawn in the first layout.
    private static CadDocument LayoutDrawing()
    {
        var doc = new CadDocument();
        AddRectangle(doc.PaperSpace, 10, 4);
        AddHole(doc.PaperSpace);
        doc.PaperSpace.Entities.Add(Width(10));
        doc.PaperSpace.Entities.Add(Hole());
        return doc;
    }

    // A second layout's block is named as CAD programs name it.
    private static BlockRecord AddLayout(CadDocument doc, string name)
    {
        var layout = new Layout(name, "*Paper_Space0");
        doc.Layouts.Add(layout);
        return layout.AssociatedBlock;
    }

    private static T ThroughFile<T>(CadDocument doc, Func<string, T> read)
    {
        var path = Path.Combine(Path.GetTempPath(), $"opennest-paper-space-{Guid.NewGuid()}.dxf");
        try
        {
            DxfWriter.Write(path, doc, false);
            return read(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static CadImportResult Import(CadDocument doc) =>
        ThroughFile(doc, path => CadImporter.Import(path));

    private static void AssertModelSpaceWasRead(CadImportResult result)
    {
        Assert.Null(result.Layout);
        Assert.Empty(result.Warnings);
        Assert.Empty(result.Entities);
        Assert.Empty(result.RawEntities);
    }

    [Fact]
    public void EmptyModelSpace_ImportsTheLayoutThatHoldsTheDrawing()
    {
        var result = Import(LayoutDrawing());

        Assert.Equal(5, result.Entities.Count);
        Assert.Equal(5, result.RawEntities.Count);
        Assert.Equal(10, result.Bounds.Right, 9);
        Assert.Equal(4, result.Bounds.Top, 9);
        Assert.Equal(5, result.Entities.Select(e => e.Id).Distinct().Count());
        Assert.DoesNotContain(result.Entities, e => e.Id == Guid.Empty);
    }

    [Fact]
    public void EmptyModelSpace_ChecksTheLayoutsDimensionsAgainstItsGeometry()
    {
        var result = Import(LayoutDrawing());

        Assert.Equal(2, result.SourceDimensions.Count);
        Assert.All(result.SourceDimensions, d => Assert.Null(d.Space));
        Assert.Equal(2, result.CheckDimensions().Verified);
        Assert.Equal(0, result.CheckDimensions().Differing);
    }

    [Fact]
    public void EmptyModelSpace_NamesTheLayoutItRead()
    {
        var result = Import(LayoutDrawing());

        Assert.False(string.IsNullOrEmpty(result.Layout));
        var warning = Assert.Single(result.Warnings);
        Assert.Equal($"Read from the layout \"{result.Layout}\": model space is empty.", warning);
    }

    [Fact]
    public void EmptyModelSpace_BuildsADrawingFromTheLayout()
    {
        var drawing = ThroughFile(LayoutDrawing(), path => CadImporter.ImportDrawing(path));

        Assert.Equal(5, drawing.SourceEntities.Count);
        Assert.True(drawing.Program.Codes.Count > 0);
    }

    [Fact]
    public void EmptyModelSpace_GeometryReadersUseTheLayoutToo()
    {
        var geometry = ThroughFile(LayoutDrawing(), path => Dxf.GetGeometry(path));

        Assert.Equal(5, geometry.Count);
    }

    [Fact]
    public void ModelGeometry_IsImportedAndTheLayoutIgnored()
    {
        var doc = LayoutDrawing();
        AddRectangle(doc.ModelSpace, 6, 3);
        doc.ModelSpace.Entities.Add(Width(6));

        var result = Import(doc);

        Assert.Null(result.Layout);
        Assert.Empty(result.Warnings);
        Assert.Equal(4, result.Entities.Count);
        Assert.Equal(6, result.Bounds.Right, 9);
        Assert.Equal(3, result.Bounds.Top, 9);
        Assert.Single(result.SourceDimensions, d => d.Space == null);
        Assert.Equal(2, result.SourceDimensions.Count(d => d.Space != null));
        Assert.Equal(1, result.CheckDimensions().Verified);
    }

    [Fact]
    public void ModelGeometryOnAnUncutLayer_StillKeepsTheLayoutIgnored()
    {
        var doc = LayoutDrawing();
        var bend = new Layer("BEND");
        doc.Layers.Add(bend);
        doc.ModelSpace.Entities.Add(
            new CadLine(new XYZ(0, 0, 0), new XYZ(5, 0, 0)) { Layer = bend }
        );

        var result = Import(doc);

        Assert.Null(result.Layout);
        Assert.Empty(result.Entities);
        Assert.Single(result.RawEntities);
    }

    [Fact]
    public void TwoLayouts_TheOneWithMoreGeometryIsRead()
    {
        var doc = new CadDocument();
        AddRectangle(doc.PaperSpace, 6, 3);
        var second = AddLayout(doc, "Sheet2");
        AddRectangle(second, 10, 4);
        AddHole(second);

        var result = Import(doc);

        Assert.Equal("Sheet2", result.Layout);
        Assert.Equal(5, result.Entities.Count);
        Assert.Equal(10, result.Bounds.Right, 9);
    }

    [Fact]
    public void TwoLayoutsWithTheSameAmountOfGeometry_TheFirstIsRead()
    {
        var doc = new CadDocument();
        AddRectangle(doc.PaperSpace, 6, 3);
        AddRectangle(AddLayout(doc, "Sheet2"), 10, 4);

        var result = Import(doc);

        Assert.NotEqual("Sheet2", result.Layout);
        Assert.Equal(6, result.Bounds.Right, 9);
    }

    [Fact]
    public void DimensionsOfALayoutThatIsNotRead_KeepTheirSpace()
    {
        var doc = LayoutDrawing();
        var second = AddLayout(doc, "Sheet2");
        AddRectangle(second, 8, 2);
        second.Entities.Add(Width(8));
        doc.ModelSpace.Entities.Add(Width(10));

        var result = Import(doc);

        Assert.Equal(4, result.SourceDimensions.Count);
        Assert.Equal(2, result.SourceDimensions.Count(d => d.Space == null));
        Assert.Equal(2, result.CheckDimensions().Verified);
        Assert.Equal(2, result.CheckDimensions().NotVerified);
    }

    [Fact]
    public void LayoutWithOnlyText_IsNotADrawing()
    {
        var doc = new CadDocument();
        doc.PaperSpace.Entities.Add(
            new MText { Value = "SEE SHEET 2", InsertPoint = new XYZ(1, 1, 0), Height = 0.2 }
        );
        doc.PaperSpace.Entities.Add(Width(10));

        var result = Import(doc);

        AssertModelSpaceWasRead(result);
        Assert.All(result.SourceDimensions, d => Assert.NotNull(d.Space));
    }

    [Fact]
    public void LayoutWithOnlyItsSheetViewport_IsRead()
    {
        var doc = LayoutDrawing();
        doc.PaperSpace.Entities.Add(
            new Viewport { Center = new XYZ(6, 4, 0), Width = 12, Height = 8 }
        );

        var result = Import(doc);

        Assert.NotNull(result.Layout);
        Assert.Equal(5, result.Entities.Count);
    }

    [Fact]
    public void LayoutWithAViewportOntoModelSpace_IsNotRead()
    {
        // A layout's first viewport is the sheet itself; the second looks onto model space.
        var doc = LayoutDrawing();
        doc.PaperSpace.Entities.Add(
            new Viewport { Center = new XYZ(6, 4, 0), Width = 12, Height = 8 }
        );
        doc.PaperSpace.Entities.Add(
            new Viewport { Center = new XYZ(5, 2, 0), Width = 8, Height = 3 }
        );

        var result = Import(doc);

        AssertModelSpaceWasRead(result);
        Assert.All(result.SourceDimensions, d => Assert.NotNull(d.Space));
    }

    [Fact]
    public void ModelSpaceHoldingABlockInsert_KeepsTheLayoutIgnored()
    {
        var doc = LayoutDrawing();
        var block = new BlockRecord("VIEW");
        AddRectangle(block, 2, 1);
        doc.BlockRecords.Add(block);
        doc.ModelSpace.Entities.Add(new Insert(block));

        var result = Import(doc);

        // Model space was read: its insert is offered as the part, and nothing of the layout.
        Assert.Null(result.Layout);
        Assert.Empty(result.Entities);
        Assert.Empty(result.RawEntities);
        Assert.Equal("VIEW", Assert.Single(result.BlockParts).Name);
        Assert.StartsWith(
            "The drawing has no closed outline of its own", Assert.Single(result.Warnings));
    }

    [Fact]
    public void BlockThatIsNotALayout_IsNeverRead()
    {
        var doc = new CadDocument();
        var block = new BlockRecord("VIEW");
        AddRectangle(block, 2, 1);
        doc.BlockRecords.Add(block);

        AssertModelSpaceWasRead(Import(doc));
    }

    [Fact]
    public void NegativeStyleFactor_AppliesToTheDimensionsOfTheLayoutRead()
    {
        var doc = new CadDocument();
        AddRectangle(doc.PaperSpace, 10, 4);
        var half = new DimensionStyle("HALF") { LinearScaleFactor = -2 };
        doc.DimensionStyles.Add(half);
        var width = Width(10, "20.00");
        width.Style = half;
        doc.PaperSpace.Entities.Add(width);

        // The DXF writer leaves out typed text, so the dimensions come from the document.
        var result = Import(doc);
        result.SourceDimensions = DxfDimensions.Read(doc);

        var dimension = Assert.Single(result.SourceDimensions);
        Assert.Null(dimension.Space);
        Assert.Equal(2, dimension.Scale, 9);
        Assert.Equal(1, result.CheckDimensions().Verified);
        Assert.Equal(0, result.CheckDimensions().Differing);
    }

    [Fact]
    public void BendLineInTheLayout_IsDetectedAsABend()
    {
        var doc = LayoutDrawing();
        var bend = new Layer("BEND");
        doc.Layers.Add(bend);
        var center = new LineType("CENTER");
        doc.LineTypes.Add(center);
        doc.PaperSpace.Entities.Add(
            new CadLine(new XYZ(5, 0, 0), new XYZ(5, 4, 0)) { Layer = bend, LineType = center }
        );

        var result = Import(doc);

        Assert.Single(result.Bends);
        Assert.Equal(5, result.Entities.Count(e => e.Layer?.Name != "BEND"));
    }

    [Fact]
    public void DrawingEntities_AreTheLayoutsWhenTheLayoutIsRead()
    {
        var doc = LayoutDrawing();
        var note = new MText { Value = "BREAK ALL EDGES" };
        doc.PaperSpace.Entities.Add(note);
        doc.Entities.Add(new MText { Value = "LEFT IN MODEL SPACE" });

        Assert.Contains(note, Dxf.DrawingEntities(doc));
        Assert.DoesNotContain(doc.Entities.Single(), Dxf.DrawingEntities(doc));
    }

    [Fact]
    public void DrawingEntities_AreModelSpacesWhenItHoldsTheDrawing()
    {
        var doc = LayoutDrawing();
        AddRectangle(doc.ModelSpace, 6, 3);

        Assert.Equal(doc.Entities, Dxf.DrawingEntities(doc));
    }
}
