using System;
using System.Collections.Generic;
using OpenNest.Data;
using OpenNest.Geometry;

namespace OpenNest.Desktop.Estimating;

/// <summary>
/// One line of a set to estimate: a drawing and how many of it. The group a line nests in
/// (material, grade, thickness, units, cut type, as Make Nests groups library drawings) comes
/// from the values set here, else the drawing's library link (<see cref="Drawing.Library"/>),
/// else its own material; a line with no material or thickness is unassigned, as in Make Nests.
/// The drawing is copied, never changed.
/// </summary>
public sealed record SetEstimateItem(Drawing Drawing, int Quantity)
{
    /// <summary>Material name; null takes the library link's, else the drawing's material.</summary>
    public string MaterialName { get; init; }

    /// <summary>Material grade; null takes the library link's, else the drawing's material.</summary>
    public string MaterialGrade { get; init; }

    /// <summary>Thickness in <see cref="Units"/>; null takes the library link's, else none (unassigned).</summary>
    public double? Thickness { get; init; }

    /// <summary>The units the drawing is drawn in; null takes the library link's, else inches.</summary>
    public Units? Units { get; init; }

    /// <summary>Cut type; null takes the library link's, else laser.</summary>
    public CutType? CutType { get; init; }
}

/// <summary>
/// The library part of a set to estimate, as Make Nests takes it: sets read from the server
/// with how many kits of each, and library drawings on their own with how many of each. They are
/// grouped by <see cref="SetReleasePlan.Build(IReadOnlyList{SetReleasePlanLine}, IReadOnlyList{SetReleaseDrawingLine}, bool)"/>
/// with Make Nests' own limits: a drawing listed by several sets, or by a set and on its own,
/// is one line with the quantities summed.
/// </summary>
/// <param name="Sets">Sets read from the server, so every member carries its drawing's current record; may be empty.</param>
/// <param name="Drawings">Library drawings on their own, as read from the library; may be empty.</param>
public sealed record SetEstimateLibrary(IReadOnlyList<SetReleasePlanLine> Sets, IReadOnlyList<SetReleaseDrawingLine> Drawings)
{
    /// <summary>Include archived library drawings; false leaves them out, as Make Nests does unless they are ticked back in.</summary>
    public bool IncludeArchived { get; init; }

    /// <summary>
    /// Each library drawing's geometry read from its package, by library drawing id (as
    /// <see cref="LibraryDrawingInsert"/> reads it). Every drawing of a group that will be nested
    /// needs one; a group that is refused needs none (see <see cref="NestEstimator.PlanSet"/>).
    /// </summary>
    public IReadOnlyDictionary<Guid, Drawing> Packages { get; init; }
}

/// <summary>Where a set estimate is.</summary>
public enum SetEstimateStage
{
    /// <summary>Auto Nest is running on the group's throwaway nest.</summary>
    Nesting,

    /// <summary>The group's nest is being planned and timed.</summary>
    Estimating,
}

/// <summary>
/// Progress of <see cref="NestEstimator.EstimateSet"/>: which group and what it is doing.
/// <see cref="GroupIndex"/> is zero-based over every group in <see cref="SetEstimate.Groups"/>
/// order and <see cref="GroupCount"/> counts them all, refused groups included, though a refused
/// group reports nothing.
/// </summary>
public sealed record SetEstimateProgress(int GroupIndex, int GroupCount, string GroupKey, SetEstimateStage Stage);

/// <summary>
/// What <see cref="NestEstimator.EstimateSet"/> nests and prices a set with. Every value left
/// null is what Make Nests itself uses, read from this PC's stored settings without writing
/// any (the nest server's shared copies in Database mode); a caller that sets them all reads no
/// settings at all. See docs/nest-estimates.md.
/// </summary>
public sealed record SetEstimateOptions
{
    /// <summary>
    /// The nest defaults each group's nest starts from (plate size, spacing, the default machine),
    /// as File &gt; New makes Make Nests' nests; null reads the stored ones.
    /// </summary>
    public NestDefaults NestDefaults { get; init; }

    /// <summary>
    /// The machines on file: the defaults' machine (else the first by name) is each group's
    /// machine, giving its spacing, Plate Sizes, process rates and leads; null reads the saved
    /// ones (never writing the built-in machine); empty means no machine.
    /// </summary>
    public IReadOnlyList<MachineConfig> Machines { get; init; }

    /// <summary>
    /// A machine's support grid (null for none), as <see cref="MachineSettingsSource.LoadSupportGridSettings"/>
    /// reads it; null takes the machine's own (<see cref="MachineConfig.SupportGrid"/>), or, when
    /// <see cref="Machines"/> is null too, the stored settings' (with the legacy file's fallback).
    /// </summary>
    public Func<MachineConfig, SupportGridSettings> SupportGrid { get; init; }

    /// <summary>The whole-job engine; null uses the engine last chosen on the desktop, as Make Nests does.</summary>
    public string EngineName { get; init; }

    /// <summary>
    /// The desktop's engine choice used when <see cref="EngineName"/> is null; null reads the
    /// stored one (<see cref="EngineSelectionSettings.DefaultPath"/>). An engine it names that is
    /// not available falls back to Default with a warning, as the desktop does.
    /// </summary>
    public EngineSelectionSettings EngineSelection { get; init; }

    /// <summary>
    /// A wall-clock limit for each Auto Nest solve and its cutout pre-pass, keeping the best valid layout found by then
    /// (<see cref="Engine.NestingEngines.DeadlineNestingEngine"/>); null runs the engine to the
    /// end, as Make Nests does. A limited solve depends on the clock.
    /// </summary>
    public TimeSpan? TimeLimit { get; init; }

    /// <summary>
    /// Sheet sizes for every group, width by length in the group's units: one size is the only
    /// sheet, several are offered together as plate-size options. Null or empty uses Make Nests'
    /// stock: the machine's Plate Sizes for the group's material and thickness, else the nest
    /// defaults' plate size.
    /// </summary>
    public IReadOnlyList<Size> SheetSizes { get; init; }

    /// <summary>Sheet sizes for single groups by their key (<see cref="SetReleasePlan.GroupKey"/>); they win over <see cref="SheetSizes"/>.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<Size>> GroupSheetSizes { get; init; }

    /// <summary>
    /// How each group's nest is timed and priced (<see cref="NestEstimator.Estimate"/>): feeds,
    /// Plan Cutting settings, shop rates and material catalogs. Its machine and plate indices are
    /// ignored: each group uses its own machine and every plate. Its cut parameters, when set, must
    /// be in every nested group's units, and its cutting parameters (which carry no units) need
    /// every nested group in one unit system; leave both null for a set whose nested groups mix units.
    /// </summary>
    public NestEstimateOptions Estimate { get; init; }
}
