using System;
using System.Collections.Generic;

namespace OpenNest.Estimating;

/// <summary>
/// One physical sheet in cut order: its cut time (null when unknown) and the operator minutes to
/// load it and to unload its parts.
/// </summary>
public readonly record struct PalletSheet(TimeSpan? Cut, double LoadMinutes, double UnloadMinutes);

/// <summary>
/// The machine idle a sheet's handling causes, in minutes: <see cref="Load"/> while the machine
/// waits for it to be loaded, <see cref="Unload"/> while it waits for its parts to be unloaded.
/// <see cref="Approximate"/> is true when a wait it shares in ran beside a sheet of unknown cut
/// time: that cut counts as zero, so the minutes are an upper bound.
/// </summary>
public readonly record struct PalletSheetIdle(double Load, double Unload, bool Approximate = false);

/// <summary>
/// Machine idle on a two-pallet (shuttle) table. While sheet <c>k</c> cuts, the operator unloads
/// sheet <c>k - 1</c> from the other pallet and loads sheet <c>k + 1</c>; when that takes longer
/// than sheet <c>k</c>'s cut, the machine waits the difference before the pallet change. The first
/// sheet is loaded before the program starts and the last sheet's parts are unloaded after it
/// ends, so neither holds up the machine. Each wait is split over the unload and the load that
/// caused it, in proportion to their minutes. A sheet whose cut time is unknown counts as cutting
/// in no time, so the handling beside it is all wait: an upper bound, flagged
/// <see cref="PalletSheetIdle.Approximate"/>, rather than an unknown that would blank its
/// neighbors' costs or a zero that would read as certain. See docs/nest-estimates.md.
/// </summary>
public static class PalletIdle
{
    /// <summary>The idle each of <paramref name="sheets"/> (in cut order) causes, one entry per sheet.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A sheet's handling minutes are negative or not finite.</exception>
    public static PalletSheetIdle[] For(IReadOnlyList<PalletSheet> sheets)
    {
        ArgumentNullException.ThrowIfNull(sheets);
        foreach (var sheet in sheets)
        {
            if (!IsMinutes(sheet.LoadMinutes) || !IsMinutes(sheet.UnloadMinutes))
                throw new ArgumentOutOfRangeException(nameof(sheets), "Handling minutes must be zero or more.");
        }

        var load = new double[sheets.Count];
        var unload = new double[sheets.Count];
        var approximate = new bool[sheets.Count];

        // The pallet change after sheet k cuts.
        for (var k = 0; k + 1 < sheets.Count; k++)
        {
            var unloading = k > 0 ? sheets[k - 1].UnloadMinutes : 0;
            var loading = sheets[k + 1].LoadMinutes;
            var work = unloading + loading;
            if (work <= 0)
                continue;
            // An unknown cut counts as zero: the whole handling is wait, an upper bound.
            var known = sheets[k].Cut.HasValue;
            var idle = work - (sheets[k].Cut?.TotalMinutes ?? 0);
            if (unloading > 0)
                approximate[k - 1] |= !known;
            if (loading > 0)
                approximate[k + 1] |= !known;
            if (!(idle > 0))
                continue;
            if (unloading > 0)
                unload[k - 1] += idle * unloading / work;
            if (loading > 0)
                load[k + 1] += idle * loading / work;
        }

        var result = new PalletSheetIdle[sheets.Count];
        for (var i = 0; i < sheets.Count; i++)
            result[i] = new PalletSheetIdle(load[i], unload[i], approximate[i]);
        return result;
    }

    private static bool IsMinutes(double minutes) => double.IsFinite(minutes) && minutes >= 0;
}
