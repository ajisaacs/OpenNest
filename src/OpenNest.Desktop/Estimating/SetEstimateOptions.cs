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

/// <summary>Where a set estimate is.</summary>
public enum SetEstimateStage
{
    /// <summary>Auto Nest is running on the group's throwaway nest.</summary>
    Nesting,

    /// <summary>The group's nest is being planned and timed.</summary>
    Estimating,
}

/// <summary>Progress of <see cref="NestEstimator.EstimateSet"/>: which group (zero-based, of the releasable ones) and what it is doing.</summary>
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
    /// A wall-clock limit for each Auto Nest solve, keeping the best valid layout found by then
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
    /// be in every nested group's units; leave them null for a set mixing units.
    /// </summary>
    public NestEstimateOptions Estimate { get; init; }
}
