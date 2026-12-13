using System;
using System.Collections.Generic;
using OpenNest.CNC;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Data;

namespace OpenNest.Desktop.Estimating;

/// <summary>What <see cref="NestEstimator.Estimate"/> times and prices a nest with. See docs/nest-estimates.md.</summary>
public sealed record NestEstimateOptions
{
    /// <summary>
    /// The feeds, rapid and pierce time to start from, in the nest's units (this PC's saved
    /// cut-time values, for example); null takes <see cref="CutParameters.Default"/>'s values in
    /// the nest's units. The machine's process rates for the nest's thickness and its rapid
    /// speed replace the ones it sets, its acceleration replaces the motion, and etch moves are
    /// always timed.
    /// </summary>
    public CutParameters CutParameters { get; init; }

    /// <summary>The nest's machine (its process rates, rapid speed and acceleration), or null for none.</summary>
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

    /// <summary>
    /// The shop rates money comes from; null reads the stored ones as the desktop does
    /// (<see cref="NestEstimator.LoadShopRates"/>: the nest server's in Database mode, else this
    /// PC's file), read only. Pass an empty <see cref="ShopRates"/> for no money.
    /// </summary>
    public ShopRates ShopRates { get; init; }

    /// <summary>
    /// Material catalogs (every machine's materials) a sheet's density is looked up in after the
    /// nest's material and <see cref="Machine"/>'s, as the nest report weighs sheets; null uses
    /// only those.
    /// </summary>
    public IEnumerable<MaterialConfig> Materials { get; init; }

    /// <summary>
    /// Builds a plate's cut simulation; null uses <see cref="CutSimulation.Build"/>. Tests set it
    /// to make a plate fail to time.
    /// </summary>
    internal Func<Plate, CutParameters, CutSimulation> Simulate { get; init; }
}
