using OpenNest.Converters;
using OpenNest.Geometry;
using OpenNest.IO;
using OpenNest.IO.Bom;
using OpenNest.IO.Tests;

namespace OpenNest.Tests.Bom;

public sealed class BomNestBuilderTests : IDisposable
{
    private readonly string folder = Path.Combine(
        Path.GetTempPath(),
        "bom-nests-" + Guid.NewGuid().ToString("N")
    );

    public BomNestBuilderTests()
    {
        Directory.CreateDirectory(folder);
    }

    public void Dispose()
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public void Build_AppliesSavedDefaultsThenGroupSettings()
    {
        var group = Group(Row("PT01", qty: 5), Row("PT02", qty: null));
        var plate = Plate();

        var result = BomNestBuilder.Build(
            group,
            plate,
            "Job 42",
            nest =>
            {
                nest.Units = Units.Millimeters;
                nest.PlateDefaults.Quadrant = 3;
                nest.PlateDefaults.Size = new Size(1, 1);
                nest.PlateDefaults.PartSpacing = 9;
            }
        );

        Assert.Empty(result.Errors);
        Assert.Empty(result.Notes);
        var nest = Assert.IsType<Nest>(result.Nest);
        Assert.Equal("Job 42 - 0.25 Stainless", nest.Name);
        Assert.Equal(Units.Millimeters, nest.Units);
        Assert.Equal(3, nest.PlateDefaults.Quadrant);
        Assert.Equal(60, nest.PlateDefaults.Size.Width);
        Assert.Equal(120, nest.PlateDefaults.Size.Length);
        Assert.Equal(0.2, nest.PlateDefaults.PartSpacing);
        Assert.Equal(new[] { 0.1, 0.2, 0.3, 0.4 }, Edges(nest.PlateDefaults.EdgeSpacing));
        Assert.Equal(0.25, nest.Thickness);
        Assert.Equal("Stainless", nest.Material.Name);
        Assert.Single(nest.Plates);

        var drawings = nest.Drawings.OrderBy(d => d.Name).ToList();
        Assert.Equal(new[] { "PT01", "PT02" }, drawings.Select(d => d.Name));
        Assert.Equal(new[] { 5, 1 }, drawings.Select(d => d.Quantity.Required));
        Assert.All(drawings, d => Assert.Equal("Stainless", d.Material.Name));
    }

    [Fact]
    public void Build_CombinesRowsThatUseTheSameDrawing()
    {
        var first = Row("PT01", qty: 2);
        var second = Row("PT01", qty: 3);
        second.FileName = "pt01.dxf";

        var result = BomNestBuilder.Build(Group(first, second, Row("PT02", qty: 1)), Plate(), "Job", null);

        Assert.Empty(result.Errors);
        var nest = Assert.IsType<Nest>(result.Nest);
        var drawings = nest.Drawings.OrderBy(d => d.Name).ToList();
        Assert.Equal(new[] { "PT01", "PT02" }, drawings.Select(d => d.Name));
        Assert.Equal(new[] { 5, 1 }, drawings.Select(d => d.Quantity.Required));
    }

    [Fact]
    public void Build_ReportsMissingDrawingAndKeepsTheOthers()
    {
        var missing = Row("PT09");
        File.Delete(missing.DxfPath);

        var result = BomNestBuilder.Build(Group(Row("PT01"), missing), Plate(), "Job", null);

        Assert.Equal("PT09: DXF file not found", Assert.Single(result.Errors));
        var nest = Assert.IsType<Nest>(result.Nest);
        Assert.Equal("PT01", Assert.Single(nest.Drawings).Name);
    }

    [Fact]
    public void Build_TwoFilesOfOneName_ReportsTheSecondInsteadOfDroppingIt()
    {
        // As when a row's file was chosen by hand from another folder.
        var first = Row("PT01", qty: 2);
        var second = Row("PT01 rev B", qty: 3);
        var elsewhere = Directory.CreateDirectory(Path.Combine(folder, "elsewhere")).FullName;
        second.DxfPath = Path.Combine(elsewhere, "PT01.dxf");
        File.Copy(first.DxfPath, second.DxfPath);

        var result = BomNestBuilder.Build(Group(first, second), Plate(), "Job", null);

        Assert.Equal(
            "PT01 rev B: the nest already has a drawing named PT01, from another file",
            Assert.Single(result.Errors)
        );
        var nest = Assert.IsType<Nest>(result.Nest);
        Assert.Equal(2, Assert.Single(nest.Drawings).Quantity.Required);
    }

    [Fact]
    public void Build_WithNoImportedDrawing_ReturnsNoNest()
    {
        var unreadable = Row("PT01");
        File.WriteAllText(unreadable.DxfPath, "not a drawing");

        var result = BomNestBuilder.Build(Group(unreadable), Plate(), "Job", null);

        Assert.Null(result.Nest);
        Assert.StartsWith("PT01: ", Assert.Single(result.Errors));
    }

    [Fact]
    public void Build_SeveralPlateSizes_BecomeTheNestsPlateSizeOptions()
    {
        var plate = Plate();
        plate.PlateSizes = new List<PlateOption>
        {
            new() { Width = 60, Length = 120 },
            new() { Width = 48, Length = 96 },
        };

        var nest = BomNestBuilder.Build(Group(Row("PT01")), plate, "Job", null, new Material("Stainless", "304")).Nest;

        Assert.Equal(new[] { (60.0, 120.0), (48.0, 96.0) }, nest.PlateOptions.Select(o => (o.Width, o.Length)));
        Assert.NotSame(plate.PlateSizes[0], nest.PlateOptions[0]);
        Assert.Equal((60.0, 120.0), (nest.PlateDefaults.Size.Width, nest.PlateDefaults.Size.Length));
        Assert.Equal(("Stainless", "304"), (nest.Material.Name, nest.Material.Grade));
        Assert.Equal("304", nest.Drawings.Single().Material.Grade);
        Assert.Equal("Job - 0.25 Stainless", nest.Name);
    }

    [Fact]
    public void Build_OnePlateSize_LeavesTheNestWithNoOptions()
    {
        var plate = Plate();
        plate.PlateSizes = new List<PlateOption> { new() { Width = 60, Length = 120 } };

        var nest = BomNestBuilder.Build(Group(Row("PT01")), plate, "Job", null).Nest;

        Assert.Empty(nest.PlateOptions);
        Assert.Equal((60.0, 120.0), (nest.PlateDefaults.Size.Width, nest.PlateDefaults.Size.Length));
        Assert.Null(nest.Material.Grade);
    }

    [Fact]
    public void Build_NotesADrawingReadFromALayout_AndStillAddsIt()
    {
        var row = Row("PT07", qty: 3);
        LayoutOnlyDxf.Write(row.DxfPath, 10, 4);

        var result = BomNestBuilder.Build(Group(row), Plate(), "Job", null);

        Assert.Empty(result.Errors);
        Assert.Equal($"{row.FileName}: {LayoutOnlyDxf.Note}", Assert.Single(result.Notes));
        Assert.Equal(3, Assert.Single(result.Nest.Drawings).Quantity.Required);
    }

    private BomPartRow Row(string name, int? qty = 1) =>
        new()
        {
            FileName = name,
            Qty = qty,
            Material = "Stainless",
            Thickness = 0.25,
            DxfPath = WriteSquare(name),
        };

    private static BomImportGroup Group(params BomPartRow[] rows) => new("Stainless", 0.25, rows);

    private static BomGroupPlateSettings Plate() =>
        new()
        {
            PlateWidth = 60,
            PlateLength = 120,
            PartSpacing = 0.2,
            EdgeLeft = 0.1,
            EdgeBottom = 0.2,
            EdgeRight = 0.3,
            EdgeTop = 0.4,
        };

    private static double[] Edges(Spacing spacing) =>
        new[] { spacing.Left, spacing.Bottom, spacing.Right, spacing.Top };

    private string WriteSquare(string name)
    {
        var shape = new Shape();
        shape.Entities.Add(new Line(new Vector(0, 0), new Vector(2, 0)));
        shape.Entities.Add(new Line(new Vector(2, 0), new Vector(2, 2)));
        shape.Entities.Add(new Line(new Vector(2, 2), new Vector(0, 2)));
        shape.Entities.Add(new Line(new Vector(0, 2), new Vector(0, 0)));

        var path = Path.Combine(folder, name + ".dxf");
        Dxf.ExportProgram(ConvertGeometry.ToProgram(shape), path);
        return path;
    }
}
