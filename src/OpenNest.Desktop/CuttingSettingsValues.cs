using System;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.IO;
using OpenNest.Support;

namespace OpenNest.Desktop;

/// <summary>
/// The values the cutting settings editor shows (WinForms' cutting panel, Avalonia's Cutting
/// Settings dialog), toolkit-neutral: what each box holds, the ranges they allow, loading
/// parameters into them and building parameters back. Settings the editor has no field for
/// (kerf, the machine/material/thickness stamp, sequencing) come back unchanged from the
/// parameters last loaded, and a value whose box still shows the loaded one rounded keeps the
/// loaded value exactly, so opening and saving changes nothing that was not edited.
/// </summary>
public sealed class CuttingSettingsValues
{
    private const decimal LengthMaximum = 9999;
    private const int LengthDecimals = 4;

    public static readonly NumberSpec TabSizeSpec = Length(0.0625m);
    public static readonly NumberSpec TabSizeMinWidthSpec = Length(0.25m);
    public static readonly NumberSpec TabSizeMaxWidthSpec =
        new(0, (decimal)SupportTabSettings.TabEveryPartMaxWidth, 0.25m, LengthDecimals);
    public static readonly NumberSpec BendLabelHeightSpec = Length(0.0625m);
    public static readonly NumberSpec PierceClearanceSpec = Length(0.0625m);
    public static readonly NumberSpec PierceDiameterSpec = Length(0.0625m);
    public static readonly NumberSpec LongRapidRaiseDistanceSpec = Length(1);
    public static readonly NumberSpec LeadInAngleIncrementSpec = new(1, 90, 1, 0);

    private CuttingParameters loaded;
    private Units lengthUnits = Units.Inches;
    private decimal bendLabelHeight;

    /// <param name="temperatureUnit">The Options unit the heat start limit is shown in.</param>
    public CuttingSettingsValues(TemperatureUnit temperatureUnit)
    {
        TemperatureUnit = temperatureUnit;
        HeatStartLimitSpec = new NumberSpec(0,
            (decimal)TemperatureRise.FromCelsius(1000, temperatureUnit),
            temperatureUnit == TemperatureUnit.Fahrenheit ? 10 : 5, 0);
    }

    /// <summary>The unit the heat start limit is shown in; the parameters keep degrees
    /// Celsius.</summary>
    public TemperatureUnit TemperatureUnit { get; }

    /// <summary>The heat start limit box's range, in <see cref="TemperatureUnit"/>.</summary>
    public NumberSpec HeatStartLimitSpec { get; }

    public LeadIn ExternalLeadIn { get; set; } = new NoLeadIn();
    public LeadOut ExternalLeadOut { get; set; } = new NoLeadOut();
    public LeadIn InternalLeadIn { get; set; } = new NoLeadIn();
    public LeadOut InternalLeadOut { get; set; } = new NoLeadOut();

    public bool RoundLeadInAngles { get; set; }
    public decimal LeadInAngleIncrement { get; set; } = 5;

    /// <summary>"Add tabs to hold parts in the sheet".</summary>
    public bool SupportTabs { get; set; }
    public decimal TabSize { get; set; } = 0.25m;

    /// <summary>"Tab parts by size"; false tabs the parts the support grid can't hold
    /// level.</summary>
    public bool TabBySize { get; set; }
    public decimal TabSizeMinWidth { get; set; }
    public decimal TabSizeMaxWidth { get; set; }

    public bool SliceTippingSlugs { get; set; }
    public PartLabelMode LabelMode { get; set; } = PartLabelMode.Off;

    /// <summary>Whether the bend letter size is editable: only with bend groups etched.</summary>
    public bool BendLabelHeightEnabled => LabelMode == PartLabelMode.PartNumberAndBendGroups;

    /// <summary>
    /// The bend letter size shown; 0 is automatic. Any other size is at least
    /// <see cref="BendLabelMinimum"/>: a value below it goes up to it or, when stepped down from
    /// the minimum itself, on to 0, so the arrows reach automatic. A box shows this value back
    /// after setting it.
    /// </summary>
    public decimal BendLabelHeight
    {
        get => bendLabelHeight;
        set
        {
            var previous = bendLabelHeight;
            var minimum = BendLabelMinimum;
            bendLabelHeight = value > 0 && value < minimum
                ? previous == minimum ? 0 : minimum
                : value;
        }
    }

    public bool EtchGrainMarks { get; set; }
    public decimal PierceClearance { get; set; } = 0.0625m;
    public decimal PierceDiameter { get; set; }

    /// <summary>The heat start limit in <see cref="TemperatureUnit"/>; 0 is off.</summary>
    public decimal HeatStartLimit { get; set; }
    public decimal LongRapidRaiseDistance { get; set; } =
        (decimal)CuttingParameters.DefaultLongRapidRaiseDistance;

    /// <summary>
    /// The units the lengths are in (the nest's, or the machine's in Machine Configuration),
    /// which set the bend letter size's minimum. A size already shown below the new minimum is
    /// raised to it.
    /// </summary>
    public Units LengthUnits
    {
        get => lengthUnits;
        set
        {
            lengthUnits = value;
            if (bendLabelHeight > 0 && bendLabelHeight < BendLabelMinimum)
                bendLabelHeight = BendLabelMinimum;
        }
    }

    /// <summary>The smallest bend letter size other than automatic: a quarter inch, or 6
    /// mm.</summary>
    public decimal BendLabelMinimum => (decimal)Labels.BendLabels.MinimumHeight(lengthUnits);

    /// <summary>
    /// Why the values cannot be saved, or null when they can: a lead whose Feed % is outside
    /// 10-100.
    /// </summary>
    public string Validate()
    {
        (string Lead, double? Percent)[] feeds =
        [
            ("outside lead-in", ExternalLeadIn?.FeedPercent),
            ("outside lead-out", ExternalLeadOut?.FeedPercent),
            ("hole lead-in", InternalLeadIn?.FeedPercent),
            ("hole lead-out", InternalLeadOut?.FeedPercent),
        ];
        foreach (var (lead, percent) in feeds)
        {
            if (percent is { } value && !LeadFeed.IsValid(value))
                return $"The {lead}'s Feed % is {value:0.##}. Enter a value from "
                    + $"{LeadFeed.Minimum:0} to {LeadFeed.Full:0}.";
        }
        return null;
    }

    /// <summary>
    /// What a dialog's OK returns: the built parameters and a null problem, or no parameters
    /// and the <see cref="Validate"/> message to show while the dialog stays open.
    /// </summary>
    public string TryBuild(out CuttingParameters parameters)
    {
        var problem = Validate();
        parameters = problem == null ? Build() : null;
        return problem;
    }

    /// <summary>Shows a copy of <paramref name="parameters"/>; the caller's are never
    /// changed.</summary>
    public void Load(CuttingParameters parameters)
    {
        loaded = Copy(parameters);
        // Settings saved with "Tab every part" show as tabs by size over every width.
        SupportTabSettings.MigrateTabEveryPart(loaded);
        var p = loaded;

        ExternalLeadIn = p.ExternalLeadIn;
        ExternalLeadOut = p.ExternalLeadOut;
        InternalLeadIn = p.InternalLeadIn;
        InternalLeadOut = p.InternalLeadOut;
        SupportTabs = p.SupportTabs;
        TabBySize = p.TabBySize;
        // No tab settings keep the size shown before.
        if (p.TabConfig != null)
            TabSize = TabSizeSpec.Clamp(p.TabConfig.Size);
        TabSizeMinWidth = TabSizeMinWidthSpec.Clamp(p.TabSizeMinWidth);
        TabSizeMaxWidth = TabSizeMaxWidthSpec.Clamp(p.TabSizeMaxWidth);
        SliceTippingSlugs = p.SliceTippingSlugs;
        // A mode the list does not offer (set in code; files load it as Off) shows as Off.
        LabelMode = Enum.IsDefined(p.LabelMode) ? p.LabelMode : PartLabelMode.Off;
        bendLabelHeight = ShownBendLabelHeight(p.BendLabelHeight);
        EtchGrainMarks = p.EtchGrainMarks;
        PierceClearance = PierceClearanceSpec.Clamp(p.PierceClearance);
        PierceDiameter = PierceDiameterSpec.Clamp(p.PierceDiameter);
        HeatStartLimit = ShownHeatStartLimit(p.HeatStartLimit);
        LongRapidRaiseDistance = LongRapidRaiseDistanceSpec.Clamp(p.LongRapidRaiseDistance);
        RoundLeadInAngles = p.RoundLeadInAngles;
        LeadInAngleIncrement = LeadInAngleIncrementSpec.Clamp(p.LeadInAngleIncrement);
    }

    /// <summary>The parameters the values describe, over a copy of those last loaded.</summary>
    public CuttingParameters Build()
    {
        var parameters = loaded == null ? new CuttingParameters() : Copy(loaded);
        parameters.ExternalLeadIn = ExternalLeadIn;
        parameters.ExternalLeadOut = ExternalLeadOut;
        parameters.InternalLeadIn = InternalLeadIn;
        parameters.InternalLeadOut = InternalLeadOut;
        // Tabs on every part are retired: Plan Cutting and Place Lead-in enable a tab on the
        // copies they give the parts that need one.
        parameters.TabsEnabled = false;
        parameters.TabConfig = new NormalTab { Size = (double)TabSize };
        parameters.PierceClearance = (double)PierceClearance;
        parameters.PierceDiameter = (double)PierceDiameter;
        parameters.RoundLeadInAngles = RoundLeadInAngles;
        parameters.LeadInAngleIncrement = (double)LeadInAngleIncrement;
        parameters.SupportTabs = SupportTabs;
        parameters.TabBySize = TabBySize;
        parameters.TabSizeMinWidth = (double)TabSizeMinWidth;
        parameters.TabSizeMaxWidth = (double)TabSizeMaxWidth;
        parameters.SliceTippingSlugs = SliceTippingSlugs;
        parameters.LabelMode = LabelMode;
        parameters.BendLabelHeight = BuiltBendLabelHeight(parameters.BendLabelHeight);
        parameters.EtchGrainMarks = EtchGrainMarks;
        parameters.HeatStartLimit = HeatStartLimitCelsius(parameters.HeatStartLimit);
        parameters.LongRapidRaiseDistance = BuiltLongRapidRaiseDistance(
            parameters.LongRapidRaiseDistance);
        return parameters;
    }

    /// <summary>A deep copy, through the serializer so no lead or tab is shared.</summary>
    public static CuttingParameters Copy(CuttingParameters parameters) =>
        CuttingParametersSerializer.Deserialize(CuttingParametersSerializer.Serialize(parameters));

    // The loaded distance while the box still shows it rounded, so opening and saving keeps it
    // exact.
    private double BuiltLongRapidRaiseDistance(double loadedDistance) =>
        loaded != null && LongRapidRaiseDistance == LongRapidRaiseDistanceSpec.Clamp(loadedDistance)
            ? loadedDistance
            : (double)LongRapidRaiseDistance;

    // The size as the box shows it: raised to the minimum, as placement raises it.
    private decimal ShownBendLabelHeight(double size)
    {
        var shown = BendLabelHeightSpec.Clamp(size);
        return shown > 0 && shown < BendLabelMinimum ? BendLabelMinimum : shown;
    }

    // A box still showing the loaded size keeps it exactly: a size scaled from the machine's
    // units can fall just under the minimum, and raising it would rewrite the machine's value
    // when nothing was edited. Placement raises it all the same.
    private double BuiltBendLabelHeight(double loadedSize) =>
        loaded != null && bendLabelHeight == ShownBendLabelHeight(loadedSize)
            ? loadedSize
            : (double)bendLabelHeight;

    // The limit in the box's unit, rounded as the box shows it.
    private decimal ShownHeatStartLimit(double celsius) =>
        System.Math.Round(
            HeatStartLimitSpec.Clamp(TemperatureRise.FromCelsius(celsius, TemperatureUnit)),
            HeatStartLimitSpec.Decimals);

    // A box still showing the loaded limit keeps it exactly, so converting through whole
    // degrees Fahrenheit never changes a limit the user did not edit.
    private double HeatStartLimitCelsius(double loadedCelsius)
    {
        var inUnit = TemperatureRise.FromCelsius(loadedCelsius, TemperatureUnit);
        var inRange = double.IsFinite(inUnit) && InHeatRange((decimal)inUnit);
        return loaded != null && inRange && HeatStartLimit == ShownHeatStartLimit(loadedCelsius)
            ? loadedCelsius
            : TemperatureRise.ToCelsius((double)HeatStartLimit, TemperatureUnit);
    }

    private bool InHeatRange(decimal value) =>
        value >= HeatStartLimitSpec.Minimum && value <= HeatStartLimitSpec.Maximum;

    private static NumberSpec Length(decimal increment) => new(0, LengthMaximum, increment,
        LengthDecimals);
}
