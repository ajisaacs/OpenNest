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
    public void ShowProcess_ShowsTheAmperage_WarnsWithoutAPost_AndHidesForALaser()
    {
        var label = MainStatusBar.CreateProcessLabel();
        Assert.False(label.Available);
        var nest = new Nest { Material = new Material("Mild Steel"), Thickness = 0.5 };
        var plasma = new Data.MachineConfig { Name = "Plasma", Type = Data.MachineType.Plasma, PostProcessor = "Post" };

        MainStatusBar.ShowProcess(label, CutProcessStatus.For(nest, plasma, new OneAmperage()));
        Assert.True(label.Available);
        Assert.Equal("130 A", label.Text);
        Assert.Equal(System.Drawing.SystemColors.ControlText, label.ForeColor);

        plasma.PostProcessor = null;
        MainStatusBar.ShowProcess(label, CutProcessStatus.For(nest, plasma, null));
        Assert.Equal("No post", label.Text);
        Assert.Equal(MainStatusBar.WarningColor, label.ForeColor);

        MainStatusBar.ShowProcess(label, CutProcessStatus.For(nest, new Data.MachineConfig(), null));
        Assert.False(label.Available);
    }

    [Fact]
    public void ProcessMenu_PicksAProfile_AndOpensItsSettings_EvenWhenItIsTheOnlyOne()
    {
        var thickness = new Data.ThicknessConfig { Value = 0.5, Profiles = [new() { AssistGas = "O2" }, new() { AssistGas = "N2" }] };
        var laser = new Data.MachineConfig
        {
            Materials = { new Data.MaterialConfig { Name = "Mild Steel", Thicknesses = { thickness } } },
        };
        var nest = new Nest { Material = new Material("Mild Steel"), Thickness = 0.5, CutProcess = "N2" };
        var clicked = new System.Collections.Generic.List<string>();
        System.Windows.Forms.ContextMenuStrip? Menu(IPostProcessChoices post) => MainStatusBar.CreateProcessMenu(
            CutProcessStatus.For(nest, laser, post), clicked.Add, () => clicked.Add("settings"));

        using (var menu = Menu(new Data.MachineCutProfiles(laser)))
        {
            Assert.Equal(["O2", "N2", "", "Show in Machine Configuration..."],
                menu!.Items.Cast<System.Windows.Forms.ToolStripItem>().Select(item => item.Text));
            Assert.True(((System.Windows.Forms.ToolStripMenuItem)menu.Items[1]).Checked);
            menu.Items[0].PerformClick();
            menu.Items[3].PerformClick();
            Assert.Equal(["O2", "settings"], clicked);
        }

        thickness.Profiles.RemoveAt(0);
        using (var menu = Menu(new Data.MachineCutProfiles(laser)))
            Assert.Equal("Show in Machine Configuration...", Assert.Single(menu!.Items.Cast<System.Windows.Forms.ToolStripItem>()).Text);
        nest.CutProcess = "";
        Assert.Null(Menu(new OneAmperage()));
    }

    private sealed class OneAmperage : IPostProcessChoices
    {
        public System.Collections.Generic.IReadOnlyList<PostProcessChoice> ProcessChoices(string material, double thickness, Units units) =>
            [new PostProcessChoice("130/1", "130 A")];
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
