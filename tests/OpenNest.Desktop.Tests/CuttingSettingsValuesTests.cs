using OpenNest.CNC.CuttingStrategy;
using OpenNest.Forms;
using OpenNest.Support;

namespace OpenNest.Desktop.Tests;

public class CuttingSettingsValuesTests
{
    [Fact]
    public void HeatStartLimit_InFahrenheit_ShowsTheRiseAndSavesCelsius()
    {
        var values = new CuttingSettingsValues(TemperatureUnit.Fahrenheit);
        values.Load(new CuttingParameters { HeatStartLimit = 50 });

        // A rise converts by 1.8 alone: 50 °C above ambient is 90 °F above it.
        Assert.Equal(90m, values.HeatStartLimit);
        Assert.Equal(1800m, values.HeatStartLimitSpec.Maximum);
        Assert.Equal(10m, values.HeatStartLimitSpec.Increment);

        values.HeatStartLimit = 45;
        Assert.Equal(25, values.Build().HeatStartLimit, 9);
    }

    [Fact]
    public void HeatStartLimit_InFahrenheit_KeepsAnUneditedLimitExactly()
    {
        var values = new CuttingSettingsValues(TemperatureUnit.Fahrenheit);
        values.Load(new CuttingParameters { HeatStartLimit = 37 });

        Assert.Equal(67m, values.HeatStartLimit);
        Assert.Equal(37, values.Build().HeatStartLimit);
    }

    [Fact]
    public void HeatStartLimit_InCelsius_StepsByFive()
    {
        var values = new CuttingSettingsValues(TemperatureUnit.Celsius);
        Assert.Equal(1000m, values.HeatStartLimitSpec.Maximum);
        Assert.Equal(5m, values.HeatStartLimitSpec.Increment);
        values.Load(new CuttingParameters { HeatStartLimit = 40 });
        Assert.Equal(40m, values.HeatStartLimit);
    }

    [Fact]
    public void LongRapidRaiseDistance_ShownRounded_KeepsTheLoadedValueExactly()
    {
        var values = new CuttingSettingsValues(TemperatureUnit.Celsius);
        var exact = 12.000012345;
        values.Load(new CuttingParameters { LongRapidRaiseDistance = exact });

        Assert.Equal(exact, values.Build().LongRapidRaiseDistance);

        values.LongRapidRaiseDistance = 20;
        Assert.Equal(20, values.Build().LongRapidRaiseDistance);
    }

    [Fact]
    public void Build_KeepsTheSettingsTheEditorHasNoFieldFor()
    {
        var values = new CuttingSettingsValues(TemperatureUnit.Celsius);
        values.Load(new CuttingParameters
        {
            MachineName = "CL-980",
            MaterialName = "Stainless Steel",
            Grade = "304",
            Thickness = 0.075,
            CutProcess = "N2",
            Kerf = 0.008,
            ExternalLeadIn = new ArcLeadIn { Radius = 0.0625 },
            ExternalLeadOut = new NoLeadOut(),
            SupportTabs = true,
            TabConfig = new NormalTab { Size = 0.25 },
        });

        var built = values.Build();

        // Without the stamp, the machine's leads would replace these edits on the next open.
        Assert.Equal("CL-980", built.MachineName);
        Assert.Equal("Stainless Steel", built.MaterialName);
        Assert.Equal("304", built.Grade);
        Assert.Equal(0.075, built.Thickness);
        Assert.Equal("N2", built.CutProcess);
        Assert.Equal(0.008, built.Kerf);
        Assert.IsType<NoLeadOut>(built.ExternalLeadOut);
        Assert.True(built.SupportTabs);
    }

    [Fact]
    public void TabBySize_RoundTripsWithItsRange_AndTabsOnEveryPartStayOff()
    {
        var values = new CuttingSettingsValues(TemperatureUnit.Celsius);
        values.Load(new CuttingParameters
        {
            SupportTabs = true,
            TabBySize = true,
            TabSizeMinWidth = 0.5,
            TabSizeMaxWidth = 3,
            TabConfig = new NormalTab { Size = 0.03 },
        });

        var built = values.Build();

        Assert.True(built.SupportTabs);
        Assert.True(built.TabBySize);
        Assert.False(built.TabsEnabled);
        Assert.IsType<NormalTab>(built.TabConfig);
        Assert.Equal(0.03, built.TabConfig.Size, 9);
        Assert.Equal(0.5, built.TabSizeMinWidth);
        Assert.Equal(3, built.TabSizeMaxWidth);
    }

    [Fact]
    public void Values_OutsideTheirBoxes_AreClamped()
    {
        var values = new CuttingSettingsValues(TemperatureUnit.Celsius);
        values.Load(new CuttingParameters
        {
            TabSizeMaxWidth = 1e9,
            PierceDiameter = -3,
            LeadInAngleIncrement = 500,
        });

        Assert.Equal((decimal)SupportTabSettings.TabEveryPartMaxWidth, values.TabSizeMaxWidth);
        Assert.Equal(0m, values.PierceDiameter);
        Assert.Equal(90m, values.LeadInAngleIncrement);
        // A value that is not a number shows as the box's minimum.
        Assert.Equal(1m, CuttingSettingsValues.LeadInAngleIncrementSpec.Clamp(double.NaN));
        Assert.Equal(0m, CuttingSettingsValues.PierceClearanceSpec.Clamp(double.PositiveInfinity));
    }

    [Fact]
    public void LabelMode_RoundTrips_AndOneThatNamesNoChoiceShowsAsOff()
    {
        var values = new CuttingSettingsValues(TemperatureUnit.Celsius);
        values.Load(new CuttingParameters());
        Assert.Equal(PartLabelMode.Off, values.Build().LabelMode);
        foreach (var mode in new[] { PartLabelMode.PartNumber,
            PartLabelMode.PartNumberAndBendGroups, PartLabelMode.Off })
        {
            values.Load(new CuttingParameters { LabelMode = mode });
            Assert.Equal(mode, values.Build().LabelMode);
        }

        values.Load(new CuttingParameters { LabelMode = (PartLabelMode)7 });
        Assert.Equal(PartLabelMode.Off, values.LabelMode);
        Assert.Equal(PartLabelMode.Off, values.Build().LabelMode);
    }

    [Fact]
    public void BendLabelHeight_IsEditableOnlyWithBendGroups_AndRoundTrips()
    {
        var values = new CuttingSettingsValues(TemperatureUnit.Celsius);
        values.Load(new CuttingParameters());
        Assert.Equal(0, values.Build().BendLabelHeight);
        Assert.False(values.BendLabelHeightEnabled);

        values.Load(new CuttingParameters
        {
            LabelMode = PartLabelMode.PartNumberAndBendGroups,
            BendLabelHeight = 0.375
        });
        Assert.True(values.BendLabelHeightEnabled);
        Assert.Equal(0.375, values.Build().BendLabelHeight);

        values.BendLabelHeight = 0.25m;
        Assert.Equal(0.25, values.Build().BendLabelHeight);
    }

    [Fact]
    public void BendLabelHeight_BelowTheMinimum_IsRaisedToIt_ButZeroStaysAutomatic()
    {
        var values = new CuttingSettingsValues(TemperatureUnit.Celsius);
        values.Load(new CuttingParameters { LabelMode = PartLabelMode.PartNumberAndBendGroups });

        // A small size typed from above the minimum goes up to it.
        values.BendLabelHeight = 0.5m;
        values.BendLabelHeight = 0.125m;
        Assert.Equal(0.25m, values.BendLabelHeight);
        Assert.Equal(0.25, values.Build().BendLabelHeight);

        // A step down from the minimum reaches 0, automatic, so the arrows can get there.
        values.BendLabelHeight = 0.25m - 0.0625m;
        Assert.Equal(0m, values.BendLabelHeight);
        Assert.Equal(0, values.Build().BendLabelHeight);

        // And a step up from 0 goes to the minimum.
        values.BendLabelHeight = 0.0625m;
        Assert.Equal(0.25m, values.BendLabelHeight);

        // In millimeters the minimum is 6 mm.
        values.LengthUnits = Units.Millimeters;
        values.BendLabelHeight = 8;
        values.BendLabelHeight = 0.5m;
        Assert.Equal(6, values.Build().BendLabelHeight);
        values.BendLabelHeight = 8;
        Assert.Equal(8, values.Build().BendLabelHeight);
    }

    [Fact]
    public void LengthUnits_RaiseASizeShownBelowTheNewMinimum()
    {
        var values = new CuttingSettingsValues(TemperatureUnit.Celsius);
        values.Load(new CuttingParameters
        {
            LabelMode = PartLabelMode.PartNumberAndBendGroups,
            BendLabelHeight = 3
        });
        Assert.Equal(3m, values.BendLabelHeight);

        values.LengthUnits = Units.Millimeters;

        Assert.Equal(6m, values.BendLabelHeight);
    }

    [Fact]
    public void BendLabelHeight_LoadedJustUnderTheMinimum_ShowsRaisedButSavesUnchanged()
    {
        // 6 mm from a millimeter machine, scaled into an inch nest: just under a quarter inch.
        var scaled = 6 / 25.4;
        var values = new CuttingSettingsValues(TemperatureUnit.Celsius);
        values.Load(new CuttingParameters
        {
            LabelMode = PartLabelMode.PartNumberAndBendGroups,
            BendLabelHeight = scaled
        });

        Assert.Equal(0.25m, values.BendLabelHeight);
        Assert.Equal(scaled, values.Build().BendLabelHeight);

        values.BendLabelHeight = 0.5m;
        Assert.Equal(0.5, values.Build().BendLabelHeight);
    }

    [Fact]
    public void TabEveryPart_LoadsAsTabsBySizeOverEveryWidth_WithoutChangingTheCallers()
    {
        var saved = new CuttingParameters
        {
            TabsEnabled = true,
            TabConfig = new NormalTab { Size = 0.03 },
            TabSizeMaxWidth = 2,
        };
        var values = new CuttingSettingsValues(TemperatureUnit.Celsius);
        values.Load(saved);

        var built = values.Build();

        Assert.False(built.TabsEnabled);
        Assert.True(built.SupportTabs);
        Assert.True(built.TabBySize);
        Assert.Equal(0, built.TabSizeMinWidth);
        Assert.Equal(SupportTabSettings.TabEveryPartMaxWidth, built.TabSizeMaxWidth);
        Assert.True(saved.TabsEnabled);
        Assert.False(saved.SupportTabs);
    }

    [Fact]
    public void Build_NeverSharesTheLoadedLeads()
    {
        var lead = new LineLeadIn { Length = 0.3, ApproachAngle = 45 };
        var values = new CuttingSettingsValues(TemperatureUnit.Celsius);
        values.Load(new CuttingParameters { ExternalLeadIn = lead });

        Assert.NotSame(lead, values.ExternalLeadIn);
        Assert.Equal(0.3, ((LineLeadIn)values.Build().ExternalLeadIn).Length);
    }

    [Fact]
    public void Settings_SummarizeLeadsAndTabs()
    {
        var parameters = new CuttingParameters
        {
            ExternalLeadIn = new LineArcLeadIn(),
            InternalLeadIn = null,
            SupportTabs = true,
            TabBySize = true,
        };
        Assert.Equal("Outside: line arc · Holes: none · Tabs: by size",
            CuttingPlanText.Settings(parameters));

        parameters.TabBySize = false;
        parameters.InternalLeadIn = new CleanHoleLeadIn();
        Assert.Equal("Outside: line arc · Holes: clean hole · Tabs: support grid",
            CuttingPlanText.Settings(parameters));

        parameters.SupportTabs = false;
        parameters.ExternalLeadIn = new NoLeadIn();
        Assert.Equal("Outside: none · Holes: clean hole · Tabs: off",
            CuttingPlanText.Settings(parameters));
        Assert.Equal("line", CuttingPlanText.DescribeLeadIn(new LineLeadIn()));
        Assert.Equal("arc", CuttingPlanText.DescribeLeadIn(new ArcLeadIn()));
        Assert.Equal("line line", CuttingPlanText.DescribeLeadIn(new LineLineLeadIn()));
    }
}
