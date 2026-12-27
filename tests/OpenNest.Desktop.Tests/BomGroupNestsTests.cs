using OpenNest.Data;
using OpenNest.Geometry;
using OpenNest.IO.Bom;

namespace OpenNest.Desktop.Tests;

/// <summary>The plate sizes, spacing and material a BOM import gives each group's nest.</summary>
public class BomGroupNestsTests
{
    private static readonly NestDefaults Defaults = new() { Size = new Size(48, 96), PartSpacing = 1 };

    private static readonly MachineConfig Machine = new()
    {
        Name = "Fiber 1",
        Materials =
        {
            new MaterialConfig
            {
                Name = "Mild Steel",
                Grade = "A36",
                Thicknesses = { new ThicknessConfig { Value = 0.25, PartSpacing = 0.375, PlateSizes = { "60x120", "72x144" } } },
            },
        },
    };

    private static BomImportGroup Group(double thickness) => new("mild steel a36", thickness, []);

    [Fact]
    public void PlateSettings_AreTheMachinesForTheMaterialAndGradeTheTextNames()
    {
        var material = BomGroupNests.MaterialOf(Group(0.25), [Machine]);

        var plate = BomGroupNests.PlateSettings(Group(0.25), material, Defaults, Machine, out var listed);

        Assert.Equal(("Mild Steel", "A36"), (material.Name, material.Grade));
        Assert.Equal(0.375, plate.PartSpacing);
        Assert.Equal((60.0, 120.0), (plate.PlateWidth, plate.PlateLength));
        Assert.Equal(2, plate.PlateSizes.Count);
        Assert.Equal(2, listed.Count);
    }

    [Fact]
    public void PlateSettings_AreTheDefaults_WhenTheMachineHasNoSuchThickness()
    {
        var plate = BomGroupNests.PlateSettings(Group(0.5), new Material("Mild Steel", "A36"), Defaults, Machine, out var listed);

        Assert.Empty(listed);
        Assert.Equal(1, plate.PartSpacing);
        Assert.Equal((48.0, 96.0), (plate.PlateWidth, plate.PlateLength));
        Assert.Single(plate.PlateSizes);
    }

    [Fact]
    public void ImportReport_ListsFailedDrawingsThenNotes_AndIsNullWithNeither()
    {
        Assert.Null(BomGroupNests.ImportReport(2, [], []));
        Assert.Equal(
            "1 nest created.\n\n2 drawings could not be imported:\nPT01: not found\nPT02: bad\n\n"
                + "Check these drawings:\nPT03: read from a layout",
            BomGroupNests.ImportReport(
                1, ["PT01: not found", "PT02: bad"], ["PT03: read from a layout"]));
        Assert.Equal(
            "2 nests created.\n\n1 drawing could not be imported:\nPT01: not found",
            BomGroupNests.ImportReport(2, ["PT01: not found"], []));
        Assert.Equal(
            "2 nests created.\n\nCheck these drawings:\nPT03: read from a layout",
            BomGroupNests.ImportReport(2, [], ["PT03: read from a layout"]));
    }
}
