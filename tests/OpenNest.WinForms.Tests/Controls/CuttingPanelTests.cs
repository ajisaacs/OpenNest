using OpenNest.CNC.CuttingStrategy;
using OpenNest.Controls;

namespace OpenNest.WinForms.Tests.Controls;

public class CuttingPanelTests
{
    [Fact]
    public void HeatStartLimit_InFahrenheit_ShowsTheRiseAndSavesCelsius()
    {
        StaTestThread.Run(() => WithTemperatureUnit("Fahrenheit", () =>
        {
            using var panel = new CuttingPanel();
            panel.LoadFromParameters(new CuttingParameters { HeatStartLimit = 50 });

            // A rise converts by 1.8 alone: 50 °C above ambient is 90 °F above it.
            Assert.Equal(90m, panel.HeatStartLimitBox.Value);

            panel.HeatStartLimitBox.Value = 45;
            Assert.Equal(25, panel.BuildParameters().HeatStartLimit, 9);
        }), TimeSpan.FromSeconds(30), "The cutting panel did not convert the heat limit.");
    }

    [Fact]
    public void HeatStartLimit_InFahrenheit_KeepsAnUneditedLimitExactly()
    {
        StaTestThread.Run(() => WithTemperatureUnit("Fahrenheit", () =>
        {
            using var panel = new CuttingPanel();
            panel.LoadFromParameters(new CuttingParameters { HeatStartLimit = 37 });

            Assert.Equal(67m, panel.HeatStartLimitBox.Value);
            Assert.Equal(37, panel.BuildParameters().HeatStartLimit);
        }), TimeSpan.FromSeconds(30), "The cutting panel changed an unedited heat limit.");
    }

    private static void WithTemperatureUnit(string unit, Action action)
    {
        var saved = OpenNest.Properties.Settings.Default.TemperatureUnit;
        try
        {
            OpenNest.Properties.Settings.Default.TemperatureUnit = unit;
            action();
        }
        finally
        {
            OpenNest.Properties.Settings.Default.TemperatureUnit = saved;
        }
    }

    [Fact]
    public void BuildParameters_KeepsTheSettingsThePanelHasNoFieldFor()
    {
        StaTestThread.Run(() =>
        {
            using var panel = new CuttingPanel();
            panel.LoadFromParameters(new CuttingParameters
            {
                MachineName = "CL-980",
                MaterialName = "Stainless Steel",
                Grade = "304",
                Thickness = 0.075,
                Kerf = 0.008,
                ExternalLeadIn = new ArcLeadIn { Radius = 0.0625 },
                ExternalLeadOut = new NoLeadOut(),
                SupportTabs = true,
                TabConfig = new NormalTab { Size = 0.25 },
            });

            var built = panel.BuildParameters();

            // Without the stamp, the machine's leads would replace these edits on the next open.
            Assert.Equal("CL-980", built.MachineName);
            Assert.Equal("Stainless Steel", built.MaterialName);
            Assert.Equal("304", built.Grade);
            Assert.Equal(0.075, built.Thickness);
            Assert.Equal(0.008, built.Kerf);
            Assert.IsType<NoLeadOut>(built.ExternalLeadOut);
            Assert.True(built.SupportTabs);
        }, TimeSpan.FromSeconds(30), "The cutting panel did not build its parameters.");
    }

    [Fact]
    public void TabBySize_RoundTripsWithItsRange()
    {
        StaTestThread.Run(() =>
        {
            using var panel = new CuttingPanel();
            panel.LoadFromParameters(new CuttingParameters
            {
                SupportTabs = true,
                TabBySize = true,
                TabSizeMinWidth = 0.5,
                TabSizeMaxWidth = 3,
                TabConfig = new NormalTab { Size = 0.03 },
            });

            var built = panel.BuildParameters();

            Assert.True(built.SupportTabs);
            Assert.True(built.TabBySize);
            Assert.False(built.TabsEnabled);
            Assert.Equal(0.5, built.TabSizeMinWidth);
            Assert.Equal(3, built.TabSizeMaxWidth);
        }, TimeSpan.FromSeconds(30), "The cutting panel did not build tabs by size.");
    }

    [Fact]
    public void LabelMode_IsOffByDefault_AndRoundTrips()
    {
        StaTestThread.Run(() =>
        {
            using var panel = new CuttingPanel();
            panel.LoadFromParameters(new CuttingParameters());
            Assert.Equal(PartLabelMode.Off, panel.BuildParameters().LabelMode);

            foreach (var mode in new[] { PartLabelMode.PartNumber, PartLabelMode.PartNumberAndBendGroups, PartLabelMode.Off })
            {
                panel.LoadFromParameters(new CuttingParameters { LabelMode = mode });
                Assert.Equal(mode, panel.BuildParameters().LabelMode);
            }
        }, TimeSpan.FromSeconds(30), "The cutting panel did not round-trip the part label option.");
    }

    [Fact]
    public void BendLabelHeight_RoundTrips_AndIsEditableOnlyWithBendGroups()
    {
        StaTestThread.Run(() =>
        {
            using var panel = new CuttingPanel();
            panel.LoadFromParameters(new CuttingParameters());
            Assert.Equal(0, panel.BuildParameters().BendLabelHeight);
            Assert.False(panel.BendLabelHeightBox.Enabled);

            panel.LoadFromParameters(new CuttingParameters
            { LabelMode = PartLabelMode.PartNumberAndBendGroups, BendLabelHeight = 0.375 });
            Assert.True(panel.BendLabelHeightBox.Enabled);
            Assert.Equal(0.375, panel.BuildParameters().BendLabelHeight);

            panel.BendLabelHeightBox.Value = 0.25m;
            Assert.Equal(0.25, panel.BuildParameters().BendLabelHeight);
        }, TimeSpan.FromSeconds(30), "The cutting panel did not round-trip the bend letter size.");
    }

    [Fact]
    public void BendLabelHeight_BelowTheMinimum_IsRaisedToIt_ButZeroStaysAutomatic()
    {
        StaTestThread.Run(() =>
        {
            using var panel = new CuttingPanel();
            panel.LoadFromParameters(new CuttingParameters { LabelMode = PartLabelMode.PartNumberAndBendGroups });

            // A small size typed from above the minimum goes up to it.
            panel.BendLabelHeightBox.Value = 0.5m;
            panel.BendLabelHeightBox.Value = 0.125m;
            Assert.Equal(0.25m, panel.BendLabelHeightBox.Value);
            Assert.Equal(0.25, panel.BuildParameters().BendLabelHeight);

            // A step down from the minimum reaches 0, automatic, so the arrows can get there.
            panel.BendLabelHeightBox.DownButton();
            Assert.Equal(0m, panel.BendLabelHeightBox.Value);
            Assert.Equal(0, panel.BuildParameters().BendLabelHeight);

            // And a step up from 0 goes to the minimum.
            panel.BendLabelHeightBox.UpButton();
            Assert.Equal(0.25m, panel.BendLabelHeightBox.Value);

            // In millimeters the minimum is 6 mm.
            panel.LengthUnits = Units.Millimeters;
            panel.BendLabelHeightBox.Value = 8;
            panel.BendLabelHeightBox.Value = 0.5m;
            Assert.Equal(6, panel.BuildParameters().BendLabelHeight);
            panel.BendLabelHeightBox.Value = 8;
            Assert.Equal(8, panel.BuildParameters().BendLabelHeight);
        }, TimeSpan.FromSeconds(30), "The cutting panel did not hold the bend letter size's minimum.");
    }

    [Fact]
    public void BendLabelHeight_LoadedJustUnderTheMinimum_ShowsRaisedButSavesUnchanged()
    {
        StaTestThread.Run(() =>
        {
            // 6 mm from a millimeter machine, scaled into an inch nest: just under a quarter inch.
            var scaled = 6 / 25.4;
            using var panel = new CuttingPanel();
            panel.LoadFromParameters(new CuttingParameters
            { LabelMode = PartLabelMode.PartNumberAndBendGroups, BendLabelHeight = scaled });

            Assert.Equal(0.25m, panel.BendLabelHeightBox.Value);
            Assert.Equal(scaled, panel.BuildParameters().BendLabelHeight);

            panel.BendLabelHeightBox.Value = 0.5m;
            Assert.Equal(0.5, panel.BuildParameters().BendLabelHeight);
        }, TimeSpan.FromSeconds(30), "The cutting panel rewrote an unedited bend letter size.");
    }

    [Fact]
    public void LabelMode_ThatNamesNoChoice_ShowsAsOff()
    {
        StaTestThread.Run(() =>
        {
            using var panel = new CuttingPanel();
            panel.LoadFromParameters(new CuttingParameters { LabelMode = (PartLabelMode)7 });
            Assert.Equal(PartLabelMode.Off, panel.BuildParameters().LabelMode);
        }, TimeSpan.FromSeconds(30), "The cutting panel did not load an unknown part label mode as Off.");
    }

    [Fact]
    public void TabEveryPart_LoadsAsTabsBySizeOverEveryWidth()
    {
        StaTestThread.Run(() =>
        {
            using var panel = new CuttingPanel();
            var saved = new CuttingParameters
            {
                TabsEnabled = true,
                TabConfig = new NormalTab { Size = 0.03 },
                TabSizeMaxWidth = 2,
            };
            panel.LoadFromParameters(saved);

            var built = panel.BuildParameters();

            Assert.False(built.TabsEnabled);
            Assert.True(built.SupportTabs);
            Assert.True(built.TabBySize);
            Assert.Equal(0, built.TabSizeMinWidth);
            Assert.Equal(OpenNest.Support.SupportTabSettings.TabEveryPartMaxWidth, built.TabSizeMaxWidth);
            // The caller's settings are not changed.
            Assert.True(saved.TabsEnabled);
            Assert.False(saved.SupportTabs);
        }, TimeSpan.FromSeconds(30), "The cutting panel did not migrate Tab every part.");
    }
}
