using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.CNC.CuttingStrategy;

namespace OpenNest.Desktop;

/// <summary>
/// One number field of a lead type: its key, label, value before any is loaded and box.
/// </summary>
/// <param name="IsAngle">True for degrees; otherwise a length in the host's units.</param>
public sealed record LeadField(string Key, string Label, double Default, NumberSpec Spec,
    bool IsAngle);

/// <summary>
/// Which lead types and fields a host offers. A machine thickness holds no Line + Line, no arc
/// sweep (its arcs are half circles), takes a clean hole's kerf from the thickness and has no
/// clean hole outside.
/// </summary>
public sealed record LeadOptions(bool AllowCleanHole, bool AllowLineLine, bool ShowArcSweep,
    bool ShowCleanHoleKerf)
{
    public static readonly LeadOptions All = new(true, true, true, true);

    /// <summary>
    /// The options for <paramref name="contour"/>'s leads; with <paramref name="machineLeads"/>,
    /// only what a machine thickness can hold.
    /// </summary>
    public static LeadOptions For(bool machineLeads, ContourType contour) => new(
        AllowCleanHole: !machineLeads || contour != ContourType.External,
        AllowLineLine: !machineLeads,
        ShowArcSweep: !machineLeads,
        ShowCleanHoleKerf: !machineLeads);
}

/// <summary>
/// The lead-in and lead-out types the leads editors offer, the fields each type shows, and
/// building a lead from its fields' values, shared by both desktops.
/// </summary>
public static class LeadChoices
{
    public const string None = "None";
    public const string Line = "Line";
    public const string Arc = "Arc";
    public const string LineArc = "Line + Arc";
    public const string CleanHole = "Clean Hole";
    public const string LineLine = "Line + Line";

    // Field keys: the host finds each field's value by them.
    private const string Length = "Length";
    private const string ApproachAngle = "ApproachAngle";
    private const string Radius = "Radius";
    private const string SweepAngle = "SweepAngle";
    private const string LineLength = "LineLength";
    private const string ArcRadius = "ArcRadius";
    private const string Kerf = "Kerf";
    private const string Length1 = "Length1";
    private const string Angle1 = "Angle1";
    private const string Length2 = "Length2";
    private const string Angle2 = "Angle2";

    /// <summary>
    /// The key of a lead's Feed % in <see cref="Values(LeadIn)"/> and in the values
    /// <see cref="BuildLeadIn"/> reads. No type lists it as a field: each host shows one Feed %
    /// box per lead, whatever its type.
    /// </summary>
    public const string FeedPercent = "FeedPercent";

    /// <summary>
    /// A lead's Feed % box: 10-100 in steps of 5, with one decimal place so a stored fractional
    /// value such as 37.5 is not rounded when a dialog is opened and saved unchanged.
    /// </summary>
    public static readonly NumberSpec FeedPercentSpec =
        new((decimal)LeadFeed.Minimum, (decimal)LeadFeed.Full, 5, 1);

    private static readonly string[] AllLeadInTypes =
        [None, Line, Arc, LineArc, CleanHole, LineLine];

    public static IReadOnlyList<string> LeadOutTypes { get; } = [None, Line, Arc];

    private static readonly NumberSpec LengthSpec = new(0, 9999, 0.0625m, 4);
    private static readonly NumberSpec AngleSpec = new(0, 360, 5, 2);
    // Degrees of arc: 90 is a quarter circle, 180 a half circle.
    private static readonly NumberSpec SweepSpec = new(1, 180, 15, 2);

    /// <summary>The lead-in types <paramref name="options"/> offer, in list order.</summary>
    public static IReadOnlyList<string> LeadInTypes(LeadOptions options) =>
        AllLeadInTypes.Where(t => (options.AllowCleanHole || t != CleanHole)
            && (options.AllowLineLine || t != LineLine)).ToList();

    /// <summary>
    /// The list to show for a lead of type <paramref name="selected"/>: a type the list does not
    /// offer still shows, last, when it is the lead's.
    /// </summary>
    public static IReadOnlyList<string> Offered(IEnumerable<string> types, string selected)
    {
        var items = types.ToList();
        if (!items.Contains(selected))
            items.Add(selected);
        return items;
    }

    public static string TypeOf(LeadIn leadIn) => leadIn switch
    {
        LineLeadIn => Line,
        ArcLeadIn => Arc,
        LineArcLeadIn => LineArc,
        CleanHoleLeadIn => CleanHole,
        LineLineLeadIn => LineLine,
        _ => None,
    };

    public static string TypeOf(LeadOut leadOut) => leadOut switch
    {
        LineLeadOut => Line,
        ArcLeadOut => Arc,
        _ => None,
    };

    /// <summary>The fields a lead-in of <paramref name="type"/> shows, top to bottom.</summary>
    public static IReadOnlyList<LeadField> LeadInFields(string type, LeadOptions options) =>
        type switch
        {
            Line => LineFields(),
            Arc => ArcLeadInFields(options.ShowArcSweep),
            LineArc => LineArcFields(),
            CleanHole => CleanHoleFields(options.ShowCleanHoleKerf),
            LineLine => LineLineFields(),
            _ => [],
        };

    /// <summary>The fields a lead-out of <paramref name="type"/> shows, top to bottom.</summary>
    public static IReadOnlyList<LeadField> LeadOutFields(string type) => type switch
    {
        Line => LineFields(),
        Arc => [LengthField(Radius, "Radius:", 0.25)],
        _ => [],
    };

    /// <summary>
    /// A lead-in of <paramref name="type"/> from its fields' values; a field the host does not
    /// show (<paramref name="value"/> returns null) takes its default, and no
    /// <see cref="FeedPercent"/> value is <see cref="LeadFeed.Full"/>.
    /// </summary>
    public static LeadIn BuildLeadIn(string type, Func<string, double?> value)
    {
        double Field(string key) =>
            value(key) ?? LeadInFields(type, LeadOptions.All).First(f => f.Key == key).Default;
        LeadIn lead = type switch
        {
            Line => new LineLeadIn { Length = Field(Length), ApproachAngle = Field(ApproachAngle) },
            Arc => new ArcLeadIn { Radius = Field(Radius), SweepAngle = Field(SweepAngle) },
            LineArc => new LineArcLeadIn
            {
                LineLength = Field(LineLength),
                ArcRadius = Field(ArcRadius),
                ApproachAngle = Field(ApproachAngle),
            },
            CleanHole => new CleanHoleLeadIn
            {
                LineLength = Field(LineLength),
                ArcRadius = Field(ArcRadius),
                Kerf = Field(Kerf),
            },
            LineLine => new LineLineLeadIn
            {
                Length1 = Field(Length1),
                ApproachAngle1 = Field(Angle1),
                Length2 = Field(Length2),
                ApproachAngle2 = Field(Angle2),
            },
            _ => new NoLeadIn(),
        };
        lead.FeedPercent = value(FeedPercent) ?? LeadFeed.Full;
        return lead;
    }

    /// <summary>
    /// A lead-out of <paramref name="type"/> from its fields' values (see
    /// <see cref="BuildLeadIn"/>).
    /// </summary>
    public static LeadOut BuildLeadOut(string type, Func<string, double?> value)
    {
        double Field(string key) =>
            value(key) ?? LeadOutFields(type).First(f => f.Key == key).Default;
        LeadOut lead = type switch
        {
            Line => new LineLeadOut
            {
                Length = Field(Length),
                ApproachAngle = Field(ApproachAngle),
            },
            Arc => new ArcLeadOut { Radius = Field(Radius) },
            _ => new NoLeadOut(),
        };
        lead.FeedPercent = value(FeedPercent) ?? LeadFeed.Full;
        return lead;
    }

    /// <summary>
    /// The field values of <paramref name="leadIn"/>, by field key, with its
    /// <see cref="FeedPercent"/>.
    /// </summary>
    public static IReadOnlyDictionary<string, double> Values(LeadIn leadIn) =>
        WithFeed(ShapeValues(leadIn), leadIn?.FeedPercent);

    private static Dictionary<string, double> ShapeValues(LeadIn leadIn) => leadIn switch
    {
        LineLeadIn line => new Dictionary<string, double>
        {
            [Length] = line.Length,
            [ApproachAngle] = line.ApproachAngle,
        },
        ArcLeadIn arc => new Dictionary<string, double>
        {
            [Radius] = arc.Radius,
            [SweepAngle] = arc.SweepAngle,
        },
        LineArcLeadIn lineArc => new Dictionary<string, double>
        {
            [LineLength] = lineArc.LineLength,
            [ArcRadius] = lineArc.ArcRadius,
            [ApproachAngle] = lineArc.ApproachAngle,
        },
        CleanHoleLeadIn cleanHole => new Dictionary<string, double>
        {
            [LineLength] = cleanHole.LineLength,
            [ArcRadius] = cleanHole.ArcRadius,
            [Kerf] = cleanHole.Kerf,
        },
        LineLineLeadIn lineLine => new Dictionary<string, double>
        {
            [Length1] = lineLine.Length1,
            [Angle1] = lineLine.ApproachAngle1,
            [Length2] = lineLine.Length2,
            [Angle2] = lineLine.ApproachAngle2,
        },
        _ => new Dictionary<string, double>(),
    };

    /// <summary>
    /// The field values of <paramref name="leadOut"/>, by field key, with its
    /// <see cref="FeedPercent"/>.
    /// </summary>
    public static IReadOnlyDictionary<string, double> Values(LeadOut leadOut) =>
        WithFeed(ShapeValues(leadOut), leadOut?.FeedPercent);

    private static Dictionary<string, double> ShapeValues(LeadOut leadOut) => leadOut switch
    {
        LineLeadOut line => new Dictionary<string, double>
        {
            [Length] = line.Length,
            [ApproachAngle] = line.ApproachAngle,
        },
        ArcLeadOut arc => new Dictionary<string, double> { [Radius] = arc.Radius },
        _ => new Dictionary<string, double>(),
    };

    private static IReadOnlyDictionary<string, double> WithFeed(
        Dictionary<string, double> values, double? feedPercent)
    {
        values[FeedPercent] = feedPercent ?? LeadFeed.Full;
        return values;
    }

    // A line lead-in or lead-out.
    private static IReadOnlyList<LeadField> LineFields() =>
    [
        LengthField(Length, "Length:", 0.25),
        AngleField(ApproachAngle, "Approach angle:", 90),
    ];

    private static IReadOnlyList<LeadField> ArcLeadInFields(bool showSweep) =>
        showSweep
            ? [LengthField(Radius, "Radius:", 0.25), SweepField()]
            : [LengthField(Radius, "Radius:", 0.25)];

    private static IReadOnlyList<LeadField> LineArcFields() =>
    [
        LengthField(LineLength, "Line length:", 0.25),
        LengthField(ArcRadius, "Arc radius:", 0.125),
        AngleField(ApproachAngle, "Approach angle:", 135),
    ];

    // Without the kerf field, the host supplies the kerf.
    private static IReadOnlyList<LeadField> CleanHoleFields(bool showKerf)
    {
        List<LeadField> fields =
        [
            LengthField(LineLength, "Line length:", 0.25),
            LengthField(ArcRadius, "Arc radius:", 0.125),
        ];
        if (showKerf)
            fields.Add(LengthField(Kerf, "Kerf:", 0.06));
        return fields;
    }

    private static IReadOnlyList<LeadField> LineLineFields() =>
    [
        LengthField(Length1, "First length:", 0.25),
        AngleField(Angle1, "First angle:", 90),
        LengthField(Length2, "Second length:", 0.25),
        AngleField(Angle2, "Second angle:", 90),
    ];

    private static LeadField LengthField(string key, string label, double defaultValue) =>
        new(key, label, defaultValue, LengthSpec, IsAngle: false);

    private static LeadField AngleField(string key, string label, double defaultValue) =>
        new(key, label, defaultValue, AngleSpec, IsAngle: true);

    private static LeadField SweepField() =>
        new(SweepAngle, "Sweep angle:", ArcLeadIn.DefaultSweepAngle, SweepSpec, IsAngle: true);
}
