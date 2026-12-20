using System.Globalization;
using OpenNest.Forms;

namespace OpenNest.WinForms.Tests.Forms;

public class MainStatusBarTests
{
    [Fact]
    public void FormatMaterial_ShowsNameAndThicknessWithUnits()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            Assert.Equal("Material: A36 · 0.25 in", MainStatusBar.FormatMaterial("A36", null, 0.25, Units.Inches));
            Assert.Equal("Material: 304 SS · 3 mm", MainStatusBar.FormatMaterial(" 304 SS ", "", 3, Units.Millimeters));
            Assert.Equal("Material: A36", MainStatusBar.FormatMaterial("A36", null, 0, Units.Inches));
            Assert.Equal("Material: 0.1875 in", MainStatusBar.FormatMaterial(null, null, 0.1875, Units.Inches));
            Assert.Equal("Material: (none)", MainStatusBar.FormatMaterial("", " ", 0, Units.Inches));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void FormatMaterial_ShowsGradeAfterName()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            Assert.Equal("Material: Steel A36 · 0.25 in", MainStatusBar.FormatMaterial("Steel", " A36 ", 0.25, Units.Inches));
            Assert.Equal("Material: Aluminum 5052", MainStatusBar.FormatMaterial("Aluminum", "5052", 0, Units.Inches));
            Assert.Equal("Material: 304 · 3 mm", MainStatusBar.FormatMaterial(null, "304", 3, Units.Millimeters));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void FormatMachine_ShowsTheNestsMachine()
    {
        Assert.Equal("Machine: CL-980", MainStatusBar.FormatMachine(new NestMachine(Guid.NewGuid(), " CL-980 ")));
        Assert.Equal("Machine: (unnamed)", MainStatusBar.FormatMachine(new NestMachine(Guid.NewGuid(), "")));
        Assert.Equal("Machine: (none)", MainStatusBar.FormatMachine(null));
    }

    [Fact]
    public void MaterialLook_IsRedWhileUnset_AmberWithoutMachineSettings()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            var machine = new Data.MachineConfig
            {
                Name = "Laser 1",
                Materials =
                {
                    new Data.MaterialConfig
                    {
                        Name = "Mild Steel", Grade = "HR", Thicknesses = { new Data.ThicknessConfig { Value = 0.135 } },
                    },
                },
            };
            var nest = new Nest { Material = new Material("Mild Steel", "HR"), Units = Units.Inches };

            Assert.Equal(System.Drawing.Color.Red, MainStatusBar.MaterialLook(nest, machine).Color);

            nest.Thickness = 0.135;
            Assert.Equal((System.Drawing.SystemColors.ControlText, MainStatusText.MaterialToolTip),
                MainStatusBar.MaterialLook(nest, machine));
            // Without the nest's machine nothing says the settings are missing.
            Assert.Equal(System.Drawing.SystemColors.ControlText, MainStatusBar.MaterialLook(nest, null).Color);

            nest.Thickness = 0.1793;
            nest.ThicknessName = "7 ga";
            var (color, toolTip) = MainStatusBar.MaterialLook(nest, machine);
            Assert.Equal(MainStatusBar.WarningColor, color);
            Assert.StartsWith("Laser 1 has no Mild Steel HR in 7 ga (0.1793 in)", toolTip);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void SettingColor_IsRedWhileUnset()
    {
        Assert.Equal(System.Drawing.Color.Red, MainStatusBar.SettingColor(false));
        Assert.Equal(System.Drawing.SystemColors.ControlText, MainStatusBar.SettingColor(true));
    }
}
