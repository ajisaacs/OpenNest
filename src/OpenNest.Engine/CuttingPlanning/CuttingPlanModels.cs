using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.CNC.Thermal;
using OpenNest.CutOffs;
using OpenNest.Diagnostics;
using OpenNest.Geometry;
using OpenNest.Support;

namespace OpenNest.Engine.CuttingPlanning;

/// <summary>
/// Caller-side direct-XY input. Regeneration requires explicit confirmed parameters.
/// Keep sources/settings stable during Capture. Only plate-scoped requests (<see cref="ForPlate"/>)
/// record the state that CuttingPlanService.Apply checks; a detached part list cannot be applied.
/// </summary>
public sealed class CuttingPlanRequest
{
    public CuttingPlanRequest(IEnumerable<Part> parts, Vector startPoint = default, int expansionBudget = 20000,
        CuttingParameters confirmedParameters = null, IEnumerable<Part> eligibleParts = null,
        bool preservePartOrder = false, int maxEntries = 16)
    {
        Parts = parts == null ? null : Array.AsReadOnly(parts.ToArray());
        StartPoint = startPoint;
        ExpansionBudget = expansionBudget;
        ConfirmedParameters = confirmedParameters;
        EligibleParts = eligibleParts == null ? null : Array.AsReadOnly(eligibleParts.ToArray());
        PreservePartOrder = preservePartOrder;
        MaxEntries = maxEntries;
    }

    /// <summary>
    /// Plate scope: plans the plate's current cut parts (display-only parts are left out) and captures its exact state, so a Ready
    /// result can later be applied through CuttingPlanService.Apply. A factory rather than a
    /// constructor overload, so <c>new CuttingPlanRequest(null)</c> stays unambiguous.
    /// </summary>
    public static CuttingPlanRequest ForPlate(Plate plate, Vector startPoint = default, int expansionBudget = 20000,
        CuttingParameters confirmedParameters = null, IEnumerable<Part> eligibleParts = null,
        bool preservePartOrder = false, int maxEntries = 16, Units units = Units.Inches, CutParameters cutTimes = null,
        ThermalMaterial thermalMaterial = null) =>
        new(plate?.CutParts, startPoint, expansionBudget, confirmedParameters, eligibleParts,
            preservePartOrder, maxEntries)
        {
            Plate = plate,
            SupportBed = plate?.SupportBed,
            SupportQuadrant = plate?.Quadrant ?? 1,
            Units = units,
            CutTimes = cutTimes,
            ThermalMaterial = thermalMaterial,
        };

    /// <summary>The plate scope, or null for a detached part list that cannot be applied.</summary>
    public Plate Plate { get; private init; }

    /// <summary>
    /// The bed the parts rest on once cut free (the plate's own for <see cref="ForPlate"/>), or
    /// null. With it and <see cref="CuttingParameters.SupportTabs"/>, each regenerated part the
    /// bed cannot hold level is tabbed where the tab steadies it (docs/support-tabs.md).
    /// </summary>
    public SupportBed SupportBed { get; init; }

    /// <summary>The sheet quadrant that places <see cref="SupportBed"/> on the parts' coordinates.</summary>
    public int SupportQuadrant { get; init; } = 1;

    /// <summary>
    /// The units the parts are drawn in (the nest's), which size the bend letters etched beside
    /// bend lines (docs/label-box.md).
    /// </summary>
    public Units Units { get; init; } = Units.Inches;

    /// <summary>
    /// The feeds, rapid rate and pierce time the cut is timed with, in <see cref="Units"/>, for a
    /// heat-aware part order (<see cref="CuttingParameters.HeatStartLimit"/>); null takes
    /// <see cref="CutParameters.Default"/>.
    /// </summary>
    public CutParameters CutTimes { get; init; }

    /// <summary>
    /// The sheet's thermal properties for a heat-aware part order, usually from the machine's
    /// material settings; null takes the preset for the confirmed material name and grade.
    /// </summary>
    public ThermalMaterial ThermalMaterial { get; init; }
    public CuttingParameters ConfirmedParameters { get; }
    public IReadOnlyList<Part> EligibleParts { get; }
    public bool PreservePartOrder { get; }
    public int MaxEntries { get; }
    internal Action<int> ExpansionObserver { get; init; }
    public IReadOnlyList<Part> Parts { get; }
    public Vector StartPoint { get; }
    public int ExpansionBudget { get; }
}

/// <summary>Owned worker input. SourcePart references are identity handles only, never worker data.</summary>
public sealed class CuttingPlanSnapshot
{
    internal CuttingPlanSnapshot(IEnumerable<FixedProgramPlacement> placements, Vector startPoint,
        int expansionBudget, CuttingPlanStatus? failure = null, IEnumerable<CuttingPlanFinding> findings = null,
        bool regeneration = false, bool preservePartOrder = false, int maxEntries = 16,
        Action<int> expansionObserver = null, PlateCuttingState plateState = null,
        CuttingParameters ownedParameters = null, CuttingDependencyGraph dependencies = null, bool bestEffort = false)
    {
        BestEffort = bestEffort;
        PlateState = plateState;
        OwnedParameters = ownedParameters;
        Placements = Array.AsReadOnly(placements.ToArray());
        Dependencies = dependencies ?? CuttingDependencyGraph.Empty(Placements.Count);
        StartPoint = startPoint;
        ExpansionBudget = expansionBudget;
        Failure = failure;
        Findings = Array.AsReadOnly((findings ?? []).ToArray());
        Regeneration = regeneration;
        PreservePartOrder = preservePartOrder;
        MaxEntries = maxEntries;
        ExpansionObserver = expansionObserver;
    }

    /// <summary>
    /// An empty rapid checker for this capture. A tabbed part counts as steady once cut, so
    /// rapids may cross it as its retained material allows; with <see cref="AvoidsTabbedParts"/>
    /// its outside is an obstacle all the same.
    /// </summary>
    /// <param name="planning">For the search and what places cut-offs in its plan: the parts in
    /// <see cref="HeatJumps"/> are then reached with the head raised. Replay leaves it off and reads
    /// the marks the plan's programs carry instead.</param>
    internal ReleasedContourState NewReleasedState(bool planning = false) =>
        new(reportMissingLeadIns: false, null, CommonLineMembers.Count == 0 ? null : CommonLineMembers.Contains)
        {
            AvoidTabbedPart = AvoidsTabbedParts ? part => !CrossableTabbedParts.Contains(part) : null,
            RaisesArrival = planning && Heat != null ? part => HeatJumps.Contains(part - 1) : null,
        };

    /// <summary>
    /// Whether rapids keep off tabbed parts already cut, as they do off parts cut free. Planning
    /// tries this first (<see cref="WithTabbedPartsAvoided"/>) and lets rapids cross only the
    /// tabbed parts it finds no way around (<see cref="CrossableTabbedParts"/>).
    /// </summary>
    internal bool AvoidsTabbedParts { get; init; }

    /// <summary>
    /// With <see cref="AvoidsTabbedParts"/>, the part numbers (source ordinal + 1) of the tabbed
    /// parts rapids may still pass over. The one search planning this capture adds the parts it
    /// finds no route around (<see cref="AllowCrossing"/>); its checkers, cut-off placement and the
    /// replay of its plan all read this same set. Nothing else may change it.
    /// </summary>
    internal HashSet<int> CrossableTabbedParts { get; init; } = [];

    /// <summary>
    /// Lets rapids pass over tabbed part <paramref name="partNumber"/> from here on. False when
    /// this capture does not avoid tabbed parts or the part was crossable already.
    /// </summary>
    internal bool AllowCrossing(int partNumber) =>
        AvoidsTabbedParts && PassesOverTabbedParts && CrossableTabbedParts.Add(partNumber);

    /// <summary>
    /// With <see cref="AvoidsTabbedParts"/>, whether the search may make a tabbed part it finds no
    /// way around crossable (<see cref="AllowCrossing"/>). Without it a tabbed part is an obstacle
    /// like a part cut free: an approach crossing it teaches an order rule instead
    /// (<see cref="WithTabbedPartsKeptClear"/>).
    /// </summary>
    internal bool PassesOverTabbedParts { get; init; } = true;

    /// <summary>Whether any regenerated part's outside is tabbed, so avoiding tabbed parts changes the search.</summary>
    internal bool HasTabbedParts => Placements.Any(placement => placement.Prepared is { PerimeterTabbed: true });

    /// <summary>The same capture planned with rapids kept off tabbed parts already cut.</summary>
    internal CuttingPlanSnapshot WithTabbedPartsAvoided() =>
        Copy(ExpansionBudget, MaxEntries, PreservePartOrder, AcceptsTabLeadOuts, startAvoidingTabbedParts: true);

    /// <summary>
    /// The same capture planned with tabbed parts already cut as obstacles that are never passed
    /// over: the search reorders around them as it does around parts cut free.
    /// </summary>
    internal CuttingPlanSnapshot WithTabbedPartsKeptClear() =>
        Copy(ExpansionBudget, MaxEntries, PreservePartOrder, AcceptsTabLeadOuts, startAvoidingTabbedParts: true,
            passesOverTabbedParts: false);

    /// <summary>
    /// Part numbers (source ordinal + 1) of the members of common-line groups cut once
    /// (docs/common-line-cutting.md): each member's open remainder cuts free its outside, which is a
    /// rapid obstacle once its program ends.
    /// </summary>
    internal IReadOnlySet<int> CommonLineMembers { get; init; } = new HashSet<int>();

    /// <summary>
    /// The prerequisites that are common-line order (source ordinals: the member that cuts a shared
    /// line before its partner), for naming them in findings.
    /// </summary>
    internal IReadOnlySet<(int Part, int Prerequisite)> CommonLineOrder { get; init; } = new HashSet<(int, int)>();

    /// <summary>Whole-part prerequisites by source ordinal (cutoffs, inner parts before hosts).</summary>
    internal CuttingDependencyGraph Dependencies { get; }
    /// <summary>Exact captured plate state for plate-scoped requests; null for detached part lists.</summary>
    internal PlateCuttingState PlateState { get; }
    /// <summary>Owned copy of the confirmed parameters taken at capture; never the caller's object.</summary>
    internal CuttingParameters OwnedParameters { get; }
    /// <summary>Every lead-in pierce keeps this from all material; 0 without a pierce diameter.</summary>
    internal double PierceZoneRadius => OwnedParameters?.GetPierceZoneRadius() ?? 0;
    internal bool BestEffort { get; }
    internal bool Regeneration { get; }
    internal bool PreservePartOrder { get; }
    internal int MaxEntries { get; }
    internal Action<int> ExpansionObserver { get; }
    public IReadOnlyList<FixedProgramPlacement> Placements { get; }
    public Vector StartPoint { get; }
    public int ExpansionBudget { get; }
    internal CuttingPlanStatus? Failure { get; }
    internal IReadOnlyList<CuttingPlanFinding> Findings { get; }

    /// <summary>
    /// Support tabs are on but go by size (the request had no support bed, or its settings tab by
    /// size) and its settings set no size range, so capture tabbed no part; the plan carries a
    /// note saying so.
    /// </summary>
    internal bool SupportTabsSkipped { get; init; }

    /// <summary>What a heat-aware part order weighs; null orders by travel alone.</summary>
    internal CuttingHeat Heat { get; init; }

    /// <summary>Each placement as the heat-aware order sees it, built once by the search that needs it.</summary>
    internal CuttingHeatItem[] HeatItems { get; set; }

    /// <summary>
    /// The parts (source ordinals) the heat-aware order jumps to across parts already cut: the
    /// search reaches each with the head raised, and the plan marks that rapid (docs/plate-heat-map.md).
    /// Owned by the one search planning this capture; a copy starts empty.
    /// </summary>
    internal HashSet<int> HeatJumps { get; } = [];

    /// <summary>Whether the heat start limit has moved the part order of this search's plan so far.</summary>
    internal bool HeatMoved { get; set; }

    // A worker-only search variant over the same owned capture. Never recapture the live plate:
    // both proposals retain the identical freshness record and confirmed settings.
    internal CuttingPlanSnapshot WithSearchLimits(int expansionBudget, int maxEntries) =>
        Copy(expansionBudget, maxEntries, PreservePartOrder, AcceptsTabLeadOuts);

    /// <summary>
    /// The same capture planned again accepting tab lead-outs: a regenerated tabbed outside whose
    /// configured lead-out may cut its tab free is kept, warned about
    /// (<see cref="PostVerificationKind.TabLeadOut"/>) and counted as cut free, instead of refused.
    /// </summary>
    internal CuttingPlanSnapshot WithTabLeadOuts() =>
        Copy(ExpansionBudget, MaxEntries, PreservePartOrder, acceptsTabLeadOuts: true);

    /// <summary>Whether this capture accepts tab lead-outs (see <see cref="WithTabLeadOuts"/>).</summary>
    internal bool AcceptsTabLeadOuts { get; init; }

    /// <summary>Whether the checker may report <paramref name="placement"/>'s tab lead-outs as warnings.</summary>
    internal bool WarnsTabLeadOuts(FixedProgramPlacement placement) => AcceptsTabLeadOuts && placement.Prepared != null;

    /// <summary>The same capture planned along its current part order.</summary>
    internal CuttingPlanSnapshot WithPreservedOrder() =>
        Copy(ExpansionBudget, MaxEntries, preservePartOrder: true, AcceptsTabLeadOuts);

    /// <summary>
    /// This capture with the given search settings; every other value, init properties included,
    /// is carried over. The copy owns its own <see cref="CrossableTabbedParts"/>, which starts
    /// empty when <paramref name="startAvoidingTabbedParts"/> turns <see cref="AvoidsTabbedParts"/> on.
    /// </summary>
    private CuttingPlanSnapshot Copy(int expansionBudget, int maxEntries, bool preservePartOrder,
        bool acceptsTabLeadOuts, bool startAvoidingTabbedParts = false, bool? passesOverTabbedParts = null) =>
        new(Placements, StartPoint, expansionBudget, Failure, Findings, Regeneration,
            preservePartOrder, maxEntries, ExpansionObserver, PlateState, OwnedParameters,
            Dependencies, BestEffort)
        {
            SupportTabsSkipped = SupportTabsSkipped,
            Heat = Heat,
            CommonLineMembers = CommonLineMembers,
            CommonLineOrder = CommonLineOrder,
            AcceptsTabLeadOuts = acceptsTabLeadOuts,
            AvoidsTabbedParts = startAvoidingTabbedParts || AvoidsTabbedParts,
            CrossableTabbedParts = startAvoidingTabbedParts ? [] : [.. CrossableTabbedParts],
            PassesOverTabbedParts = passesOverTabbedParts ?? PassesOverTabbedParts,
        };
}

public sealed class FixedProgramPlacement
{
    internal FixedProgramPlacement(Part sourcePart, int sourceOrdinal, Vector location,
        double rotation, bool leadInsLocked, OwnedExecution execution, Program program = null,
        PreparedContours prepared = null, LeadMaterialSnapshot material = null,
        IReadOnlyList<ContourChoice> choices = null)
    {
        SourcePart = sourcePart;
        SourceOrdinal = sourceOrdinal;
        Location = location;
        Rotation = rotation;
        LeadInsLocked = leadInsLocked;
        Execution = execution;
        this.program = program;
        Prepared = prepared;
        Material = material;
        ContourChoices = Array.AsReadOnly((choices ?? []).ToArray());
    }

    private readonly Program program;
    internal PreparedContours Prepared { get; }
    internal LeadMaterialSnapshot Material { get; }
    public IReadOnlyList<ContourChoice> ContourChoices { get; }
    public bool IsRegenerated => ContourChoices.Count != 0;
    /// <summary>Returns an independent deep copy; never an alias to captured/proposed code.</summary>
    public Program CopyProgram() => program == null ? null : OwnedProgramCopy.Copy(program);
    internal SelectedContourProgram SelectedProgram { get; private init; }

    /// <summary>
    /// Where the head came from when this proposal was emitted, local; its scribes were ordered
    /// from there. Null for a placement not proposed from an arrival.
    /// </summary>
    internal Vector? Approach { get; private init; }

    /// <summary>
    /// The motions of <paramref name="execution"/> (this placement's own program read with its
    /// incoming rapid first) that are a fixed emission, accepted as given in regeneration mode:
    /// everything a locked program does after the planner's rapid into it, and the lead-in, cut,
    /// lead-out and tab of every drawing-pinned contour in a regenerated program, whose
    /// <paramref name="choices"/> (default: this proposal's) were emitted. The rapids between
    /// contours stay the planner's. Null when nothing is fixed. Cutoffs and unlocked programs a
    /// caller left ineligible keep their strict checks.
    /// </summary>
    internal Func<int, bool> FixedMotions(OwnedExecution execution, IReadOnlyList<ContourChoice> choices = null)
    {
        if (IsCutOff)
            return null;
        if (Prepared != null)
        {
            var pins = PinsByMotion(execution, choices);
            return pins == null ? null : motion => pins[motion] != null;
        }
        if (!LeadInsLocked)
            return null;
        var opensWithRapid = execution.Motions.Count != 0 && execution.Motions[0].Rapid;
        return motion => motion > 0 || !opensWithRapid;
    }

    /// <summary>
    /// For each motion of a regenerated program emitted from <paramref name="choices"/>, the
    /// one-based drawing pin whose contour it cuts (lead-ins, cuts, lead-outs; never the rapid
    /// into the contour), or null. Null overall when no choice is pinned, or when the motions do
    /// not split into one group per choice after the scribes, so nothing is treated as fixed.
    /// </summary>
    internal int?[] PinsByMotion(OwnedExecution execution, IReadOnlyList<ContourChoice> choices = null)
    {
        choices ??= ContourChoices;
        if (Prepared == null || !choices.Any(c => Prepared.IsPinned(c.ContourOrdinal)))
            return null;
        var pins = new int?[execution.Motions.Count];
        var breakCuts = BreakCutMotions.Mask(execution.Motions);
        var tabbedPieces = Prepared.OpeningPieceCount;
        var group = -1;
        var opening = true; // Inside the rapids that open a group.
        int? pin = null;
        for (var index = 0; index < execution.Motions.Count; index++)
        {
            var motion = execution.Motions[index];
            if (motion.Rapid)
            {
                if (!opening)
                    opening = true;
                continue;
            }
            // Break cuts are emitted after the scribes and before any contour.
            if (breakCuts[index])
            {
                if (group >= 0)
                    return null;
                opening = true;
                continue;
            }
            if (opening)
            {
                opening = false;
                // Scribes are emitted first, before any contour.
                if (motion.Layer == LayerType.Scribe)
                {
                    pin = null;
                    if (group >= 0)
                        return null;
                    continue;
                }
                // Then the tabbed cutouts' pieces and a pocket owner's common lines, one lead-in
                // and cut group each.
                if (tabbedPieces > 0)
                {
                    pin = null;
                    if (group >= 0)
                        return null;
                    tabbedPieces--;
                    continue;
                }
                // A common-line perimeter, cut last, is several groups: its shared cuts, then its pieces.
                if (++group >= choices.Count)
                {
                    if (!Prepared.IsCommonLinePerimeter || choices[^1].ContourOrdinal != Prepared.PerimeterOrdinal)
                        return null;
                    group = choices.Count - 1;
                }
                pin = Prepared.PinNumberOf(choices[group].ContourOrdinal);
            }
            pins[index] = pin;
        }
        return group == choices.Count - 1 ? pins : null;
    }

    // A proposal made again (a raised rapid marked) keeps the approach its scribes were ordered from.
    internal FixedProgramPlacement Propose(Program proposed, OwnedExecution execution, IReadOnlyList<ContourChoice> choices,
        System.Threading.CancellationToken token = default) => Propose(proposed, execution, choices, Approach, token);

    /// <param name="approach">Where the head comes from, local: the scribes were ordered from it.</param>
    internal FixedProgramPlacement Propose(Program proposed, OwnedExecution execution, IReadOnlyList<ContourChoice> choices,
        Vector? approach, System.Threading.CancellationToken token)
    {
        SelectedContourProgram selected = null;
        try
        {
            // The expected program is constructed from owned choices/settings, NEVER
            // from proposed or its cached execution. Counterfeit payloads remain subject
            // to independent final checks, including callers of this internal test seam.
            selected = Prepared?.CaptureSelectedProgram(choices, Location, approach, token);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or InvalidOperationException or ArithmeticException)
        {
            // Invalid metadata is a refused proposal, not an exception from final replay.
        }
        return new(SourcePart, SourceOrdinal, Location, Rotation, LeadInsLocked, execution,
            OwnedProgramCopy.Copy(proposed, token), Prepared, Material, choices)
        {
            SelectedProgram = selected,
            Approach = approach,
            IsCutOff = IsCutOff,
            SeparatesSheet = SeparatesSheet,
            ReversesCutOff = ReversesCutOff
        };
    }

    /// <summary>A cutoff: always a fixed open-cut program, never material or regenerated.</summary>
    public bool IsCutOff { get; internal init; }

    /// <summary>A cutoff that splits the whole sheet; it is cut after every other placement.</summary>
    public bool SeparatesSheet { get; internal init; }

    /// <summary>
    /// For a cutoff segment reaching the far sheet edge with a head-locked overcut, the same
    /// segment cut the other way at that edge (<see cref="CutOff.ReverseAtFarEdge"/>); the search
    /// may propose it in place of this placement. Null for everything else.
    /// </summary>
    internal FixedProgramPlacement Reversed { get; init; }

    /// <summary>Whether this proposal cuts its cutoff segment the other way from the placed program.</summary>
    public bool ReversesCutOff { get; internal init; }

    public Part SourcePart { get; }
    public int SourceOrdinal { get; }
    public Vector Location { get; }
    public double Rotation { get; }
    public bool LeadInsLocked { get; }
    public OwnedExecution Execution { get; }
}

public enum CuttingPlanStatus
{
    Ready,
    ConstraintConflict,
    UnsupportedGeometry,
    InvalidInput,
    NoSolutionWithinBudget,
    Canceled,
    /// <summary>Usable owned programs, but geometric safety checks did not pass. Never Ready.</summary>
    BestEffort
}

/// <summary>Ordinals are zero-based source positions, not proposed sequence positions.</summary>
public sealed record CuttingPlanFinding(int? SourceOrdinal, Part SourcePart,
    int? OtherSourceOrdinal, Part OtherSourcePart, PostVerificationKind? Kind, string Message)
{
    /// <summary>
    /// The check's own finding, for its world-coordinate markers (location, rapid, contacts).
    /// Its part numbers are check positions, not source ordinals. Null when the check gave none.
    /// Not part of equality: repeated rejections of the same problem stay one finding.
    /// </summary>
    public PostVerificationFinding Witness { get; init; }

    /// <summary>
    /// For a <see cref="PostVerificationKind.FixedLead"/> warning, what the fixed emission is and
    /// what it hits; null otherwise. Not part of equality (the message already names both).
    /// </summary>
    public FixedLeadWarning FixedLead { get; init; }

    public bool Equals(CuttingPlanFinding other) => other is not null
        && SourceOrdinal == other.SourceOrdinal && Equals(SourcePart, other.SourcePart)
        && OtherSourceOrdinal == other.OtherSourceOrdinal && Equals(OtherSourcePart, other.OtherSourcePart)
        && Kind == other.Kind && Message == other.Message;

    public override int GetHashCode() =>
        HashCode.Combine(SourceOrdinal, SourcePart, OtherSourceOrdinal, OtherSourcePart, Kind, Message);
}

/// <summary>
/// A violation inside a fixed emission, accepted as given rather than refused (D1a); the part is
/// the finding's source part. <see cref="ContourNumber"/> is one-based in the part's program
/// (null when the whole program is concerned); <see cref="PinNumber"/> is the one-based drawing
/// pin, or null for a locked program; <see cref="ObstacleSourceOrdinal"/> is the other part hit,
/// or null for the part's own material, a released contour named in the message, or an
/// uncertifiable gap.
/// </summary>
public sealed record FixedLeadWarning(int? ContourNumber, int? PinNumber, int? ObstacleSourceOrdinal);

/// <summary>
/// A replayed direct-XY proposal, optionally with regenerated programs, that respects the
/// captured cutoff/containment prerequisites. Not physical safety or posting consent. Apply
/// installs it only for a plate-scoped request whose plate is unchanged. BestEffort is explicitly
/// unverified and requires batch warning acceptance; other failures contain no proposals. A
/// BestEffort result that is also <see cref="IndependentlyReplayed"/> passed every strict check
/// except inside fixed emissions, whose violations are its FixedLead warnings.
/// </summary>
public sealed class CuttingPlanResult
{
    internal CuttingPlanResult(CuttingPlanStatus status, IEnumerable<FixedProgramPlacement> order = null,
        IEnumerable<CuttingPlanFinding> findings = null, int expansions = 0,
        double rapidDistance = 0, bool independentlyReplayed = false)
    {
        Status = status;
        ProposedOrder = Array.AsReadOnly((order ?? []).ToArray());
        Findings = Array.AsReadOnly((findings ?? []).ToArray());
        Expansions = expansions;
        RapidDistance = rapidDistance;
        IndependentlyReplayed = independentlyReplayed;
    }

    public CuttingPlanStatus Status { get; }
    public IReadOnlyList<FixedProgramPlacement> ProposedOrder { get; }
    public IReadOnlyList<CuttingPlanFinding> Findings { get; }
    public int Expansions { get; }
    public double RapidDistance { get; }
    public bool IndependentlyReplayed { get; }

    /// <summary>
    /// The violations of a safest-route fallback: no route passed every check within the search
    /// limit, so this BestEffort is the replayed route that breaks the fewest. Null otherwise.
    /// </summary>
    internal RouteSeverity? SafestRoute { get; init; }

    /// <summary>Whether this is a safest-route fallback rather than a route that passed every check.</summary>
    public bool IsSafestRouteFallback => SafestRoute != null;

    /// <summary>
    /// The rapids that raise the head over parts already cut, each listed in <see cref="Findings"/>.
    /// Only a safest-route fallback marks them, when no search kept every rapid head-down.
    /// </summary>
    public int HeadRaises { get; init; }

    /// <summary>
    /// Rapids a heat-aware order (<see cref="CuttingParameters.HeatStartLimit"/>) raises the head on to
    /// jump across cut parts to a cooler area; designed, not a fallback, and not in <see cref="HeadRaises"/>.
    /// </summary>
    public int HeatRaises { get; init; }

    /// <summary>
    /// Rapids longer than <see cref="CuttingParameters.LongRapidRaiseDistance"/>, marked for the
    /// safety raise over warped plate (<see cref="HeadRaise.SafetyMarker"/>); designed, not a fallback.
    /// A rapid also raised over cut parts counts here and in <see cref="HeadRaises"/> or <see cref="HeatRaises"/>.
    /// </summary>
    public int LongRapidRaises { get; init; }

    /// <summary>The captured input this result was planned from; binds Apply to its freshness record.</summary>
    internal CuttingPlanSnapshot Snapshot { get; set; }
}
