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
}
