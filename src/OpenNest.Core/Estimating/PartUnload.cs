using System;

namespace OpenNest.Estimating;

/// <summary>
/// The limits that pick a part's <see cref="UnloadHandling"/> from its weight and shape. A limit of
/// zero (the default) is off.
/// </summary>
public sealed record UnloadLimits
{
    /// <summary>A part heavier than this many pounds needs two people.</summary>
    public double TwoPeoplePounds { get; init; }

    /// <summary>A part heavier than this many pounds needs a crane.</summary>
    public double CranePounds { get; init; }

    /// <summary>
    /// A part whose long side divided by the sheet thickness is above this ratio is long and
    /// flimsy and needs two people however light it is.
    /// </summary>
    public double FlimsyRatio { get; init; }
}

/// <summary>
/// How a drawing's parts are unloaded and why: <see cref="Overridden"/> when the drawing sets it
/// (<see cref="Drawing.UnloadOverride"/>), otherwise from <see cref="Pounds"/> (null when the weight
/// is unknown) and <see cref="LengthRatio"/> (long side ÷ thickness; null without a thickness).
/// </summary>
public sealed record PartUnload(UnloadHandling Handling, bool Overridden, double? Pounds, double? LengthRatio)
{
    /// <summary>
    /// The class for a part weighing <paramref name="pounds"/> whose long side is
    /// <paramref name="longSide"/>, cut from <paramref name="thickness"/> (in the same units as the
    /// long side): <paramref name="unloadOverride"/> when set; else a crane above
    /// <see cref="UnloadLimits.CranePounds"/>, two people above <see cref="UnloadLimits.TwoPeoplePounds"/>
    /// or above <see cref="UnloadLimits.FlimsyRatio"/>, else one person. An unknown weight meets no
    /// weight limit.
    /// </summary>
    public static PartUnload Classify(double? pounds, double longSide, double thickness, UnloadLimits limits,
        UnloadHandling? unloadOverride = null)
    {
        ArgumentNullException.ThrowIfNull(limits);
        var weight = pounds is { } p && double.IsFinite(p) && p >= 0 ? p : (double?)null;
        double? ratio = double.IsFinite(longSide) && longSide > 0 && double.IsFinite(thickness) && thickness > 0
            ? longSide / thickness
            : null;
        if (unloadOverride is { } chosen)
            return new PartUnload(chosen, true, weight, ratio);

        var handling = UnloadHandling.OnePerson;
        if (Over(weight, limits.CranePounds))
            handling = UnloadHandling.Crane;
        else if (Over(weight, limits.TwoPeoplePounds) || Over(ratio, limits.FlimsyRatio))
            handling = UnloadHandling.TwoPeople;
        return new PartUnload(handling, false, weight, ratio);
    }

    private static bool Over(double? value, double limit) =>
        double.IsFinite(limit) && limit > 0 && value is { } v && v > limit;
}
