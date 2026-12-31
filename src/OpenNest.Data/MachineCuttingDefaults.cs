using OpenNest.CNC.CuttingStrategy;
using OpenNest.CutOffs;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Data;

/// <summary>
/// The lead-ins, lead-outs, kerf and cut-off a machine configuration has on file for a nest's
/// material and thickness, converted to the nest's units. Outside cuts take the thickness's
/// lead-in and lead-out; inside cuts (circles included) take its inside ones, or the outside
/// ones when it has none. A Clean Hole lead-in is for holes only, so on outside cuts it leaves
/// the external lead-in as it was, and a Line + Line lead-in, whose second segment the
/// configuration does not hold, leaves the lead-in it would set as it was.
/// </summary>
public static class MachineCuttingDefaults
{
    private const double MillimetersPerInch = 25.4;

    // Thicknesses are typed or imported to three decimals (PEP stores 3/16 as 0.188), so this
    // matches those and ones converted between units; gauges are far further apart.
    private const double ThicknessToleranceInches = 0.001;

    /// <summary>
    /// The thickness settings of <paramref name="machine"/> for the nest's material (its grade
    /// when one is set, otherwise the first grade on file) and thickness, or null when the
    /// machine has none.
    /// </summary>
    public static ThicknessConfig? Find(MachineConfig? machine, Nest nest)
    {
        ArgumentNullException.ThrowIfNull(nest);
        return Find(machine, nest.Material?.Name, nest.Material?.Grade, nest.Thickness, nest.Units);
    }

    /// <summary>
    /// What a post reads from the nest's machine (<see cref="IPostProcessorMachineAware"/>): the
    /// assist gas of <paramref name="machine"/>'s thickness for the nest's material, the cut
    /// profile the nest is cut with (whose gas wins) and the material's density from
    /// <paramref name="machine"/>, then from <paramref name="catalog"/>
    /// (<see cref="MaterialDensityLookup"/>). Blank and zero where nothing is on file.
    /// </summary>
    public static PostMachineValues PostValuesFor(Nest nest, MachineConfig? machine, IEnumerable<MaterialConfig>? catalog)
    {
        ArgumentNullException.ThrowIfNull(nest);
        var thickness = Find(machine, nest);
        var gas = thickness?.AssistGas?.Trim() ?? "";
        var density = MaterialDensityLookup.Resolve(nest.Material?.Name, nest.Material?.Grade, machine, catalog);
        var key = nest.CutProcess?.Trim() ?? "";

        // The nest's profile, never another: a picked one the machine lacks (no thickness on file
        // for the nest included) is refused by the laser posts. Plasma posts read their own.
        if (MachineCutProfiles.Pick(thickness, key) is not { } profile)
            return new PostMachineValues(gas, density)
            {
                MissingCutProfile = key,
                CutsTreadUp = machine?.CutsTreadUp == true,
                PlatesWithOtherLeads = PlatesWithOtherLeads(machine, nest),
            };
        var profileGas = profile.AssistGas.Trim();
        return new PostMachineValues(profileGas.Length > 0 ? profileGas : gas, density)
        {
            CutProfile = new PostCutProfile(profile.Key, profile.Lens.Trim(), profile.Nozzle.Trim(),
                profileGas, profile.Library.Trim()),
            CutsTreadUp = machine?.CutsTreadUp == true,
            PlatesWithOtherLeads = PlatesWithOtherLeads(machine, nest),
        };
    }

    /// <summary>
    /// The thickness settings of <paramref name="machine"/> for <paramref name="materialName"/>
    /// (<paramref name="grade"/> when set, otherwise the first grade on file) and
    /// <paramref name="value"/> in <paramref name="units"/>, or null when the machine has none.
    /// </summary>
    public static ThicknessConfig? Find(MachineConfig? machine, string? materialName, string? grade, double value, Units units)
    {
        if (machine == null || string.IsNullOrWhiteSpace(materialName) || !double.IsFinite(value) || value <= 0)
            return null;

        var material = string.IsNullOrWhiteSpace(grade) ? machine.GetMaterial(materialName) : machine.GetMaterial(materialName, grade);
        if (material == null)
            return null;

        var thickness = value * Scale(units, machine.Units);
        var tolerance = ThicknessToleranceInches * Scale(Units.Inches, machine.Units);
        return material.Thicknesses
            .Where(t => System.Math.Abs(t.Value - thickness) <= tolerance)
            .OrderBy(t => System.Math.Abs(t.Value - thickness))
            .FirstOrDefault();
    }

    /// <summary>The machine's kerf for the nest, in the nest's units; null when it has no settings for it.</summary>
    public static double? KerfFor(MachineConfig? machine, Nest nest) =>
        Find(machine, nest) is { } settings ? settings.Kerf * Scale(machine!.Units, nest.Units) : null;

    /// <summary>
    /// The built-in cutting parameters with their lengths, which are written in inches, in
    /// <paramref name="units"/>; for an inch nest exactly <c>new CuttingParameters()</c>.
    /// </summary>
    public static CuttingParameters BuiltIn(Units units)
    {
        var parameters = new CuttingParameters();
        var scale = Scale(Units.Inches, units);
        if (scale == 1)
            return parameters;
        parameters.ExternalLeadIn = Scaled(parameters.ExternalLeadIn, scale);
        parameters.ExternalLeadOut = Scaled(parameters.ExternalLeadOut, scale);
        parameters.InternalLeadIn = Scaled(parameters.InternalLeadIn, scale);
        parameters.InternalLeadOut = Scaled(parameters.InternalLeadOut, scale);
        parameters.PierceClearance *= scale;
        parameters.LongRapidRaiseDistance *= scale;
        return parameters;
    }

    /// <summary>
    /// Replaces the lead-ins, lead-outs and kerf of <paramref name="parameters"/> with the
    /// machine's for the nest, and its lead-in angle rounding, tabs and pierce when the thickness
    /// sets them (<see cref="ThicknessConfig.Cutting"/>), and records the machine, material and
    /// thickness they came from. Returns false, changing nothing, when the machine has no
    /// settings for the nest.
    /// </summary>
    public static bool ApplyTo(CuttingParameters parameters, MachineConfig? machine, Nest nest)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        if (Find(machine, nest) is not { } settings)
            return false;

        var scale = Scale(machine!.Units, nest.Units);
        ApplyLeads(parameters, LeadsFor(machine, nest)!, settings.Kerf * scale, scale);
        parameters.Kerf = settings.Kerf * scale;
        if (settings.Cutting is { } cutting)
            ApplyCutting(parameters, cutting, scale);
        parameters.LongRapidRaiseDistance = LongRapidRaiseDistance(settings.Cutting, scale, Scale(Units.Inches, nest.Units));
        parameters.MachineName = machine.Name;
        parameters.MaterialName = nest.Material.Name;
        parameters.Grade = nest.Material.Grade;
        parameters.Thickness = nest.Thickness;
        parameters.CutProcess = LeadProcess(machine, nest);
        return true;
    }

    /// <summary>
    /// The leads <paramref name="machine"/> has on file for the nest: its cut profile's when that
    /// has its own, else the thickness's. Null when the machine has no settings for the nest.
    /// </summary>
    public static LeadSetConfig? LeadsFor(MachineConfig? machine, Nest nest) =>
        Find(machine, nest) is { } settings
            ? ProfileOf(machine!, settings, nest)?.Leads ?? LeadSetConfig.Of(settings)
            : null;

    /// <summary>
    /// The cut profile the nest's leads depend on, by key: the one it is cut with when any profile
    /// of its thickness has leads of its own. Null when they all share the thickness's leads.
    /// </summary>
    public static string? LeadProcess(MachineConfig? machine, Nest nest) =>
        Find(machine, nest) is { } settings && MachineCutProfiles.Profiles(settings).Any(profile => profile.Leads != null)
            ? ProfileOf(machine!, settings, nest)?.Key
            : null;

    // A plasma's processes are its post's, so its profiles are never read.
    private static CutProfileConfig? ProfileOf(MachineConfig machine, ThicknessConfig settings, Nest nest) =>
        machine.Type == MachineType.Plasma ? null : MachineCutProfiles.Pick(settings, nest.CutProcess);

    /// <summary>
    /// Stores the leads, lead-in angle rounding, tabs and pierce of <paramref name="parameters"/>
    /// (in the nest's units) on the machine's thickness for the nest, in the machine's units: the
    /// inverse of <see cref="ApplyTo(CuttingParameters, MachineConfig?, Nest)"/>. The leads go to
    /// the nest's cut profile, each profile first getting its own copy of what they shared
    /// (<see cref="MachineCutProfiles.Complete"/>), or to a thickness without profiles. Kerf, cut-off,
    /// spacing and plate sizes are kept. Inside cuts that match the outside ones keep following
    /// them. Returns false, changing nothing, when the machine has no settings for the nest or the
    /// leads are not for the profile it is cut with (<see cref="CanStoreLeads"/>).
    /// </summary>
    public static bool WriteTo(MachineConfig? machine, Nest nest, CuttingParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        if (Find(machine, nest) is not { } settings || !CanStoreLeads(parameters, machine!, settings, nest))
            return false;

        var scale = Scale(nest.Units, machine!.Units);
        // A lead the configuration cannot hold (Line + Line, which it never applies) leaves the
        // lead as it was; so does a Clean Hole on outside cuts, which is for holes only.
        var leads = LeadsFor(machine, nest)!;
        var insideFrom = leads.InsideLeadIn ?? leads.LeadIn;
        var outsideIn = parameters.ExternalLeadIn is LineLineLeadIn or CleanHoleLeadIn
            ? leads.LeadIn
            : ToConfig(Scaled(parameters.ExternalLeadIn, scale), leads.LeadIn);
        var outsideOut = ToConfig(Scaled(parameters.ExternalLeadOut, scale), leads.LeadOut);
        var insideIn = parameters.InternalLeadIn is LineLineLeadIn
            ? insideFrom
            : ToConfig(Scaled(parameters.InternalLeadIn, scale), insideFrom);
        var insideOut = ToConfig(Scaled(parameters.InternalLeadOut, scale), leads.InsideLeadOut ?? leads.LeadOut);
        var follows = SameLead(insideIn, outsideIn) && SameLead(insideOut, outsideOut);
        var edited = new LeadSetConfig
        {
            LeadIn = outsideIn,
            LeadOut = outsideOut,
            InsideLeadIn = follows ? null : insideIn,
            InsideLeadOut = follows ? null : insideOut,
            Unknown = leads.Unknown,
        };
        if (ProfileOf(machine, settings, nest) is { } profile)
        {
            MachineCutProfiles.Complete(settings);
            profile.Leads = edited;
        }
        else
        {
            edited.StoreOn(settings);
        }
        settings.Cutting = ToCuttingConfig(parameters, scale, settings.Cutting);
        return true;
    }

    // Whether the leads belong where they would be stored: not recorded for another profile, nor
    // for a nest naming a profile the thickness lacks, whose edit would land on every other's leads.
    private static bool CanStoreLeads(CuttingParameters parameters, MachineConfig machine, ThicknessConfig settings, Nest nest)
    {
        if (IsRecorded(parameters) && !HasLeadsFor(parameters, machine, nest))
            return false;
        var hasProfiles = machine.Type != MachineType.Plasma && MachineCutProfiles.Profiles(settings).Count > 0;
        return !hasProfiles || ProfileOf(machine, settings, nest) != null;
    }

    /// <summary>
    /// The thickness's lead-in angle rounding, tabs and pierce as cutting parameters in the
    /// machine's units, for editing them; <see cref="ThicknessCuttingConfig"/>'s defaults when it
    /// sets none.
    /// </summary>
    public static CuttingParameters CuttingOf(ThicknessCuttingConfig? cutting, UnitSystem units = UnitSystem.Inches)
    {
        var parameters = new CuttingParameters();
        ApplyCutting(parameters, cutting ?? new ThicknessCuttingConfig(), 1);
        parameters.LongRapidRaiseDistance = LongRapidRaiseDistance(cutting, 1, Scale(Units.Inches, units));
        return parameters;
    }

    // The thickness's long-rapid raise distance scaled to the target units; 12 in when it sets none.
    private static double LongRapidRaiseDistance(ThicknessCuttingConfig? cutting, double scale, double inchScale) =>
        cutting?.LongRapidRaiseDistance is { } distance
            ? double.IsFinite(distance) && distance > 0 ? distance * scale : 0
            : CuttingParameters.DefaultLongRapidRaiseDistance * inchScale;

    /// <summary>The thickness settings form of <paramref name="parameters"/>' rounding, tabs and pierce, unscaled.</summary>
    public static ThicknessCuttingConfig ToCuttingConfig(CuttingParameters parameters, ThicknessCuttingConfig? previous = null) =>
        ToCuttingConfig(parameters, 1, previous);

    private static ThicknessCuttingConfig ToCuttingConfig(CuttingParameters parameters, double scale, ThicknessCuttingConfig? previous) =>
        new()
        {
            RoundLeadInAngles = parameters.RoundLeadInAngles,
            LeadInAngleIncrement = parameters.LeadInAngleIncrement,
            Tabs = parameters.SupportTabs,
            TabBySize = parameters.TabBySize,
            TabSize = (parameters.TabConfig?.Size ?? previous?.TabSize ?? new ThicknessCuttingConfig().TabSize) * scale,
            TabSizeMinWidth = parameters.TabSizeMinWidth * scale,
            TabSizeMaxWidth = parameters.TabSizeMaxWidth * scale,
            SliceTippingSlugs = parameters.SliceTippingSlugs,
            LabelMode = parameters.LabelMode,
            BendLabelHeight = parameters.BendLabelHeight * scale,
            EtchGrainMarks = parameters.EtchGrainMarks,
            HeatStartLimit = parameters.HeatStartLimit,
            LongRapidRaiseDistance = parameters.LongRapidRaiseDistance * scale,
            PierceClearance = parameters.PierceClearance * scale,
            PierceDiameter = parameters.PierceDiameter * scale,
            Unknown = previous?.Unknown,
        };

    private static void ApplyCutting(CuttingParameters parameters, ThicknessCuttingConfig cutting, double scale)
    {
        parameters.RoundLeadInAngles = cutting.RoundLeadInAngles;
        parameters.LeadInAngleIncrement = cutting.LeadInAngleIncrement;
        parameters.SupportTabs = cutting.Tabs;
        parameters.TabBySize = cutting.TabBySize;
        // The thickness's tabs replace any retired "Tab every part" the fallback still carries.
        parameters.TabsEnabled = false;
        parameters.TabConfig = new NormalTab { Size = cutting.TabSize * scale };
        parameters.TabSizeMinWidth = cutting.TabSizeMinWidth * scale;
        parameters.TabSizeMaxWidth = cutting.TabSizeMaxWidth * scale;
        parameters.SliceTippingSlugs = cutting.SliceTippingSlugs;
        parameters.LabelMode = cutting.ResolvedLabelMode;
        parameters.BendLabelHeight = double.IsFinite(cutting.BendLabelHeight) && cutting.BendLabelHeight > 0
            ? cutting.BendLabelHeight * scale : 0;
        parameters.EtchGrainMarks = cutting.EtchGrainMarks;
        parameters.HeatStartLimit = double.IsFinite(cutting.HeatStartLimit) && cutting.HeatStartLimit > 0 ? cutting.HeatStartLimit : 0;
        parameters.PierceClearance = cutting.PierceClearance * scale;
        parameters.PierceDiameter = cutting.PierceDiameter * scale;
    }

    // Equal for the fields the lead's type uses; ToConfig carries the others over from before.
    private static bool SameLead(LeadConfig a, LeadConfig b)
    {
        if (a.Type != b.Type)
            return false;
        var (length, angle, radius) = a.Type switch
        {
            "Line" => (true, true, false),
            "Arc" => (false, false, true),
            "Line + Arc" => (true, true, true),
            "Clean Hole" => (true, false, true),
            "Line + Line" => (true, true, false),
            _ => (false, false, false),
        };
        // Within tolerance: converting to a nest's units and back can change the last digit.
        return (!length || a.Length.IsEqualTo(b.Length))
            && (!angle || a.Angle.IsEqualTo(b.Angle))
            && (!radius || a.Radius.IsEqualTo(b.Radius))
            && FeedOf(a).Equals(FeedOf(b));
    }

    // The feed a configuration gives its lead: its own when valid, else the full cut feed.
    private static double FeedOf(LeadConfig? lead) =>
        lead?.FeedPercent is { } percent && LeadFeed.IsValid(percent) ? percent : LeadFeed.Full;

    // The configuration's form of a lead's feed: null at the default (not written) or when
    // invalid.
    private static double? FeedConfig(double percent) =>
        LeadFeed.IsValid(percent) && !percent.Equals(LeadFeed.Full) ? percent : null;

    private static LeadIn WithFeed(LeadIn lead, double percent)
    {
        lead.FeedPercent = percent;
        return lead;
    }

    private static LeadOut WithFeed(LeadOut lead, double percent)
    {
        lead.FeedPercent = percent;
        return lead;
    }

    // A lead with its lengths converted; angles and the arc sweep are not lengths. It keeps its
    // feed.
    private static LeadIn Scaled(LeadIn leadIn, double scale) =>
        scale == 1 ? leadIn : WithFeed(ScaledShape(leadIn, scale), leadIn.FeedPercent);

    private static LeadIn ScaledShape(LeadIn leadIn, double scale) => leadIn switch
    {
        LineLeadIn line => new LineLeadIn { Length = line.Length * scale, ApproachAngle = line.ApproachAngle },
        ArcLeadIn arc => new ArcLeadIn { Radius = arc.Radius * scale, SweepAngle = arc.SweepAngle },
        LineArcLeadIn lineArc => new LineArcLeadIn
        {
            LineLength = lineArc.LineLength * scale,
            ArcRadius = lineArc.ArcRadius * scale,
            ApproachAngle = lineArc.ApproachAngle,
        },
        CleanHoleLeadIn cleanHole => new CleanHoleLeadIn
        {
            LineLength = cleanHole.LineLength * scale,
            ArcRadius = cleanHole.ArcRadius * scale,
            Kerf = cleanHole.Kerf * scale,
        },
        LineLineLeadIn lineLine => new LineLineLeadIn
        {
            Length1 = lineLine.Length1 * scale,
            ApproachAngle1 = lineLine.ApproachAngle1,
            Length2 = lineLine.Length2 * scale,
            ApproachAngle2 = lineLine.ApproachAngle2,
        },
        _ => leadIn,
    };

    private static LeadOut Scaled(LeadOut leadOut, double scale) =>
        scale == 1 ? leadOut : WithFeed(ScaledShape(leadOut, scale), leadOut.FeedPercent);

    private static LeadOut ScaledShape(LeadOut leadOut, double scale) => leadOut switch
    {
        LineLeadOut line => new LineLeadOut { Length = line.Length * scale, ApproachAngle = line.ApproachAngle },
        ArcLeadOut arc => new ArcLeadOut { Radius = arc.Radius * scale },
        _ => leadOut,
    };

    /// <summary>
    /// Gives the nest's plate defaults the part and edge spacing the machine has for its
    /// material and thickness. Spacing the machine leaves unset stays as it was. Returns false,
    /// changing nothing, when the machine sets neither.
    /// </summary>
    public static bool ApplySpacingTo(Nest nest, MachineConfig? machine)
    {
        ArgumentNullException.ThrowIfNull(nest);
        var settings = Find(machine, nest);
        if (settings?.PartSpacing == null && settings?.EdgeSpacing == null)
            return false;

        var scale = Scale(machine!.Units, nest.Units);
        if (settings.PartSpacing is { } partSpacing)
            nest.PlateDefaults.PartSpacing = partSpacing * scale;
        if (settings.EdgeSpacing is { } edge)
            nest.PlateDefaults.EdgeSpacing = new Spacing(edge.Left * scale, edge.Bottom * scale, edge.Right * scale, edge.Top * scale);
        return true;
    }

    /// <summary>
    /// The plate sizes the machine lists for the nest's material and thickness (its Plate Sizes
    /// tab), as plate-size options in the nest's units with the shorter side as the width, in
    /// the order listed; empty when it lists none or has no settings for the nest. A standard
    /// size ("60x120", <see cref="PlateSizes"/>) is in inches; a custom one is in the machine's
    /// units. A label that is not two positive dimensions, or repeats an earlier size, is skipped.
    /// </summary>
    public static List<PlateOption> PlateOptionsFor(MachineConfig? machine, Nest nest)
    {
        ArgumentNullException.ThrowIfNull(nest);
        return PlateOptionsFor(machine, nest.Material?.Name, nest.Material?.Grade, nest.Thickness, nest.Units);
    }

    /// <summary>
    /// <see cref="PlateOptionsFor(MachineConfig?, Nest)"/> for <paramref name="materialName"/>
    /// (<paramref name="grade"/> when set, otherwise the first grade on file) and
    /// <paramref name="thickness"/>, in <paramref name="units"/>.
    /// </summary>
    public static List<PlateOption> PlateOptionsFor(MachineConfig? machine, string? materialName, string? grade,
        double thickness, Units units)
    {
        var options = new List<PlateOption>();
        if (Find(machine, materialName, grade, thickness, units)?.PlateSizes is not { Count: > 0 } labels)
            return options;

        foreach (var label in labels)
        {
            double width, length, scale;
            if (OpenNest.Shapes.PlateSizes.TryGet(label, out var standard))
                (width, length, scale) = (standard.Width, standard.Length, Scale(Units.Inches, units));
            else if (TryParsePlateSize(label, out width, out length))
                scale = Scale(machine!.Units, units);
            else
                continue;

            var (shorter, longer) = (System.Math.Min(width, length) * scale, System.Math.Max(width, length) * scale);
            if (options.Any(o => System.Math.Abs(o.Width - shorter) <= OpenNest.Math.Tolerance.Epsilon
                && System.Math.Abs(o.Length - longer) <= OpenNest.Math.Tolerance.Epsilon))
                continue;
            options.Add(new PlateOption { Width = shorter, Length = longer });
        }
        return options;
    }

    /// <summary>
    /// Gives the nest the machine's plate sizes for its material and thickness as its plate-size
    /// options (<see cref="PlateOptionsFor(MachineConfig?, Nest)"/>), replacing any it had, so Auto Nest chooses among
    /// them. Returns false, changing nothing, when the machine lists none for the nest.
    /// </summary>
    public static bool ApplyPlateSizesTo(Nest nest, MachineConfig? machine)
    {
        var options = PlateOptionsFor(machine, nest);
        if (options.Count == 0)
            return false;
        nest.PlateOptions = options;
        return true;
    }

    // "50x100", "50 x 100" or "50X100": two positive finite dimensions.
    private static bool TryParsePlateSize(string? label, out double width, out double length)
    {
        width = length = 0;
        var parts = (label ?? "").Split(new[] { 'x', 'X', '×' }, StringSplitOptions.TrimEntries);
        return parts.Length == 2
            && double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out width)
            && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out length)
            && double.IsFinite(width) && double.IsFinite(length) && width > 0 && length > 0;
    }

    /// <summary>
    /// Runs <paramref name="edit"/>, then, when it changed the nest's material, grade or
    /// thickness, applies the machine's spacing for them (<see cref="ApplySpacingTo"/>). A
    /// spacing the edit changed itself is the user's choice and stays.
    /// </summary>
    public static void ApplySpacingAfter(Nest nest, MachineConfig? machine, Action edit)
    {
        ArgumentNullException.ThrowIfNull(nest);
        ArgumentNullException.ThrowIfNull(edit);
        var job = (nest.Material?.Name, nest.Material?.Grade, nest.Thickness);
        var plate = nest.PlateDefaults;
        var (partBefore, edgeBefore) = (plate.PartSpacing, plate.EdgeSpacing);

        edit();

        if (job == (nest.Material?.Name, nest.Material?.Grade, nest.Thickness))
            return;

        plate = nest.PlateDefaults;
        var (partEdited, edgeEdited) = (plate.PartSpacing, plate.EdgeSpacing);
        ApplySpacingTo(nest, machine);
        if (partEdited != partBefore)
            plate.PartSpacing = partEdited;
        if (!edgeEdited.Equals(edgeBefore))
            plate.EdgeSpacing = edgeEdited;
    }

    /// <summary>
    /// <paramref name="leads"/> cut with <paramref name="kerf"/>, in the machine's units, for previewing them:
    /// a lead the machine leaves as it was (Line + Line, or Clean Hole on outside cuts) is none.
    /// </summary>
    public static CuttingParameters LeadsOf(LeadSetConfig leads, double kerf)
    {
        ArgumentNullException.ThrowIfNull(leads);
        var parameters = new CuttingParameters { ExternalLeadIn = new NoLeadIn(), InternalLeadIn = new NoLeadIn() };
        ApplyLeads(parameters, leads, kerf, 1);
        parameters.Kerf = kerf;
        return parameters;
    }

    // kerf is in the parameters' units already; scale converts the leads to them.
    private static void ApplyLeads(CuttingParameters parameters, LeadSetConfig leads, double kerf, double scale)
    {
        // Each lead set gets its own instance, as the cutting panel builds them.
        if (ToLeadIn(leads.LeadIn, scale, kerf) is { } leadIn and not CleanHoleLeadIn)
            parameters.ExternalLeadIn = leadIn;
        if (ToLeadIn(leads.InsideLeadIn ?? leads.LeadIn, scale, kerf) is { } insideLeadIn)
            parameters.InternalLeadIn = insideLeadIn;
        parameters.ExternalLeadOut = ToLeadOut(leads.LeadOut, scale);
        parameters.InternalLeadOut = ToLeadOut(leads.InsideLeadOut ?? leads.LeadOut, scale);
    }

    /// <summary>
    /// Whether <paramref name="parameters"/> are stamped with the machine, material, grade,
    /// thickness and cut profile (<see cref="LeadProcess"/>) <see cref="ApplyTo(CuttingParameters, MachineConfig?, Nest)"/> would record for
    /// the nest: they started from the machine's settings for it, and any lead edits since are
    /// the user's choice for that same job, which the machine's settings must not replace.
    /// </summary>
    public static bool IsRecordedFor(CuttingParameters parameters, MachineConfig? machine, Nest nest)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentNullException.ThrowIfNull(nest);
        return Find(machine, nest) != null && IsRecordedFor(parameters, machine!.Name, nest)
            && HasLeadsFor(parameters, machine, nest);
    }

    /// <summary>
    /// Whether <paramref name="parameters"/> are stamped with <paramref name="machineName"/> and the
    /// nest's material, grade and thickness, whether or not that machine has settings for them now.
    /// </summary>
    public static bool IsRecordedFor(CuttingParameters parameters, string? machineName, Nest nest)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentNullException.ThrowIfNull(nest);
        var tolerance = ThicknessToleranceInches * Scale(Units.Inches, nest.Units);
        return string.Equals(parameters.MachineName ?? "", machineName ?? "", StringComparison.Ordinal)
            && string.Equals(parameters.MaterialName ?? "", nest.Material?.Name ?? "", StringComparison.Ordinal)
            && string.Equals(parameters.Grade ?? "", nest.Material?.Grade ?? "", StringComparison.Ordinal)
            && System.Math.Abs(parameters.Thickness - nest.Thickness) <= tolerance;
    }

    /// <summary>
    /// Whether the leads of <paramref name="parameters"/> were recorded for the cut profile the
    /// nest is cut with now, or for none when its profiles share the thickness's leads. Ones recorded
    /// for another still fit when the machine gives both the same leads, or gives the nest these
    /// ones; always true without a machine to compare with.
    /// </summary>
    public static bool HasLeadsFor(CuttingParameters parameters, MachineConfig? machine, Nest nest)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        if (machine == null)
            return true;
        var process = LeadProcess(machine, nest);
        if (string.Equals(parameters.CutProcess, process, StringComparison.Ordinal))
            return true;
        if (Find(machine, nest) is not { } settings)
            return false;

        var now = LeadsAndKerf(settings, ProfileOf(machine, settings, nest));
        return SameLeads(HeldLeads(parameters, Scale(nest.Units, machine.Units)), now)
            || (process != null && RecordedLeads(settings, parameters.CutProcess) is { } recorded && SameLeads(recorded, now));
    }

    // The leads the thickness gives the process they were recorded for: the ones its profiles
    // shared when none was recorded. Null for a profile it no longer has.
    private static (LeadSetConfig Leads, double Kerf)? RecordedLeads(ThicknessConfig settings, string? process)
    {
        if (process == null)
            return LeadsAndKerf(settings, null);
        return MachineCutProfiles.Pick(settings, process) is { } profile ? LeadsAndKerf(settings, profile) : null;
    }

    private static (LeadSetConfig Leads, double Kerf) LeadsAndKerf(ThicknessConfig settings, CutProfileConfig? profile) =>
        (profile?.Leads ?? LeadSetConfig.Of(settings), profile?.Kerf ?? settings.Kerf);

    // The leads the parameters hold, in the machine's units.
    private static (LeadSetConfig Leads, double Kerf) HeldLeads(CuttingParameters parameters, double scale)
    {
        var leads = new LeadSetConfig
        {
            LeadIn = ToConfig(Scaled(parameters.ExternalLeadIn, scale)),
            LeadOut = ToConfig(Scaled(parameters.ExternalLeadOut, scale)),
            InsideLeadIn = ToConfig(Scaled(parameters.InternalLeadIn, scale)),
            InsideLeadOut = ToConfig(Scaled(parameters.InternalLeadOut, scale)),
        };
        return (leads, ((parameters.InternalLeadIn as CleanHoleLeadIn)?.Kerf ?? parameters.Kerf) * scale);
    }

    // A clean hole lead-in is shaped by the kerf, so the same one with another kerf is another lead.
    private static bool SameLeads((LeadSetConfig Leads, double Kerf) a, (LeadSetConfig Leads, double Kerf) b)
    {
        var insideIn = a.Leads.InsideLeadIn ?? a.Leads.LeadIn;
        return SameLead(a.Leads.LeadIn, b.Leads.LeadIn)
            && SameLead(a.Leads.LeadOut, b.Leads.LeadOut)
            && SameLead(insideIn, b.Leads.InsideLeadIn ?? b.Leads.LeadIn)
            && SameLead(a.Leads.InsideLeadOut ?? a.Leads.LeadOut, b.Leads.InsideLeadOut ?? b.Leads.LeadOut)
            && (insideIn.Type != "Clean Hole" || a.Kerf.IsEqualTo(b.Kerf));
    }

    /// <summary>
    /// The numbers (from 1) of the plates whose recorded leads are not for the cut profile the nest
    /// is cut with now (<see cref="HasLeadsFor"/>); empty when all fit, and when the machine has no
    /// settings for the nest to plan them again with. Plates without lead-ins are left out.
    /// </summary>
    public static IReadOnlyList<int> PlatesWithOtherLeads(MachineConfig? machine, Nest nest)
    {
        ArgumentNullException.ThrowIfNull(nest);
        if (Find(machine, nest) == null)
            return [];
        var numbers = Enumerable.Range(1, nest.Plates.Count)
            .Where(number => nest.Plates[number - 1] is { CuttingParameters: { } parameters } plate
                && plate.Parts.Any(part => part.HasManualLeadIns)
                && IsRecorded(parameters) && !HasLeadsFor(parameters, machine, nest))
            .ToArray();
        return numbers.Length == 0 ? [] : numbers;
    }

    /// <summary>Whether <paramref name="parameters"/> say which job they came from; a settings file made by hand need not.</summary>
    public static bool IsRecorded(CuttingParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        return !string.IsNullOrWhiteSpace(parameters.MachineName) || !string.IsNullOrWhiteSpace(parameters.MaterialName);
    }

    /// <summary>
    /// Replaces the part clearance, overtravel, minimum segment and direction of
    /// <paramref name="settings"/> with the machine's for the nest; the head-lock choice is kept.
    /// Returns false, changing nothing, when the machine has no settings for the nest.
    /// </summary>
    public static bool ApplyTo(CutOffSettings settings, MachineConfig? machine, Nest nest)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (Find(machine, nest)?.CutOff is not { } cutOff)
            return false;

        var scale = Scale(machine!.Units, nest.Units);
        settings.PartClearance = cutOff.PartClearance * scale;
        settings.Overtravel = cutOff.Overtravel * scale;
        settings.MinSegmentLength = cutOff.MinSegmentLength * scale;
        if (Enum.TryParse<CutDirection>(cutOff.Direction, true, out var direction) && Enum.IsDefined(direction))
            settings.CutDirection = direction;
        return true;
    }

    /// <summary>
    /// The lead-in <paramref name="lead"/> describes, in the machine's units, with
    /// <paramref name="kerf"/> for a clean hole; null for a type it cannot build (Line + Line).
    /// </summary>
    public static LeadIn? LeadInOf(LeadConfig lead, double kerf) => ToLeadIn(lead, 1, kerf);

    /// <summary>The lead-out <paramref name="lead"/> describes, in the machine's units.</summary>
    public static LeadOut LeadOutOf(LeadConfig lead) => ToLeadOut(lead, 1);

    /// <summary>
    /// The machine configuration's form of <paramref name="leadIn"/>; what it cannot hold (an
    /// arc's sweep, a clean hole's kerf, a second line) is left out. Unset fields keep
    /// <paramref name="previous"/>'s values.
    /// </summary>
    public static LeadConfig ToConfig(LeadIn leadIn, LeadConfig? previous = null)
    {
        var config = Copy(previous);
        switch (leadIn)
        {
            case LineLeadIn line:
                (config.Type, config.Length, config.Angle) = ("Line", line.Length, line.ApproachAngle);
                break;
            case ArcLeadIn arc:
                (config.Type, config.Radius) = ("Arc", arc.Radius);
                break;
            case LineArcLeadIn lineArc:
                (config.Type, config.Length, config.Radius, config.Angle) =
                    ("Line + Arc", lineArc.LineLength, lineArc.ArcRadius, lineArc.ApproachAngle);
                break;
            case CleanHoleLeadIn cleanHole:
                (config.Type, config.Length, config.Radius) = ("Clean Hole", cleanHole.LineLength, cleanHole.ArcRadius);
                break;
            case LineLineLeadIn lineLine:
                (config.Type, config.Length, config.Angle) = ("Line + Line", lineLine.Length1, lineLine.ApproachAngle1);
                break;
            default:
                config.Type = "None";
                break;
        }
        config.FeedPercent = FeedConfig(leadIn.FeedPercent);
        return config;
    }

    /// <summary>The machine configuration's form of <paramref name="leadOut"/>.</summary>
    public static LeadConfig ToConfig(LeadOut leadOut, LeadConfig? previous = null)
    {
        var config = Copy(previous);
        switch (leadOut)
        {
            case LineLeadOut line:
                (config.Type, config.Length, config.Angle) = ("Line", line.Length, line.ApproachAngle);
                break;
            case ArcLeadOut arc:
                (config.Type, config.Radius) = ("Arc", arc.Radius);
                break;
            default:
                config.Type = "None";
                break;
        }
        config.FeedPercent = FeedConfig(leadOut.FeedPercent);
        return config;
    }

    private static LeadConfig Copy(LeadConfig? lead) => lead == null
        ? new LeadConfig()
        : new LeadConfig
        {
            Type = lead.Type,
            Length = lead.Length,
            Angle = lead.Angle,
            Radius = lead.Radius,
            FeedPercent = lead.FeedPercent,
        };

    // Lead types are the names Tools > Machine Configuration offers; null when one cannot be built.
    // A lead takes the configuration's feed when valid, else the full cut feed.
    private static LeadIn? ToLeadIn(LeadConfig? lead, double scale, double kerf) =>
        InShape(lead, scale, kerf) is { } leadIn ? WithFeed(leadIn, FeedOf(lead)) : null;

    private static LeadOut ToLeadOut(LeadConfig? lead, double scale) =>
        WithFeed(OutShape(lead, scale), FeedOf(lead));

    private static LeadIn? InShape(LeadConfig? lead, double scale, double kerf) => lead?.Type switch
    {
        null or "None" => new NoLeadIn(),
        "Line" => new LineLeadIn { Length = lead.Length * scale, ApproachAngle = lead.Angle },
        "Arc" => new ArcLeadIn { Radius = lead.Radius * scale },
        "Line + Arc" => new LineArcLeadIn
        {
            LineLength = lead.Length * scale,
            ArcRadius = lead.Radius * scale,
            ApproachAngle = lead.Angle,
        },
        "Clean Hole" => new CleanHoleLeadIn { LineLength = lead.Length * scale, ArcRadius = lead.Radius * scale, Kerf = kerf },
        _ => null,
    };

    private static LeadOut OutShape(LeadConfig? lead, double scale) => lead?.Type switch
    {
        "Line" => new LineLeadOut { Length = lead.Length * scale, ApproachAngle = lead.Angle },
        "Arc" => new ArcLeadOut { Radius = lead.Radius * scale },
        _ => new NoLeadOut(),
    };

    internal static double Scale(UnitSystem from, Units to) =>
        Scale(from == UnitSystem.Millimeters ? Units.Millimeters : Units.Inches, to);

    private static double Scale(Units from, UnitSystem to) =>
        Scale(from, to == UnitSystem.Millimeters ? Units.Millimeters : Units.Inches);

    private static double Scale(Units from, Units to) => (from, to) switch
    {
        (Units.Inches, Units.Millimeters) => MillimetersPerInch,
        (Units.Millimeters, Units.Inches) => 1 / MillimetersPerInch,
        _ => 1,
    };
}
