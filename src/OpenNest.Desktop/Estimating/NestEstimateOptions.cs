using System.Collections.Generic;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Data;

namespace OpenNest.Desktop.Estimating;

/// <summary>What <see cref="NestEstimator.Estimate"/> times a nest with. See docs/nest-estimates.md.</summary>
public sealed record NestEstimateOptions
{
    /// <summary>
    /// The feeds, rapid and pierce time to start from, in the nest's units (this PC's saved
    /// cut-time values, for example); null takes <see cref="CutParameters.Default"/>'s values in
    /// the nest's units. The machine's process rates for the nest's thickness replace the ones
    /// it sets, its acceleration replaces the motion, and etch moves are always timed.
    /// </summary>
    public CutParameters CutParameters { get; init; }

    /// <summary>The nest's machine (its process rates and acceleration), or null for none.</summary>
    public MachineConfig Machine { get; init; }

    /// <summary>
    /// Plan Cutting's settings for plates planned for the estimate; null uses each plate's
    /// saved settings, else the machine's leads for the nest's thickness.
    /// </summary>
    public CuttingParameters CuttingParameters { get; init; }

    /// <summary>
    /// Plan a plate without a current cutting plan on a copy of the nest before timing it
    /// (true by default); false times it as it is.
    /// </summary>
    public bool PlanUnplanned { get; init; } = true;

    /// <summary>The zero-based plates to estimate; null estimates every plate.</summary>
    public IReadOnlyList<int> PlateIndices { get; init; }
}
