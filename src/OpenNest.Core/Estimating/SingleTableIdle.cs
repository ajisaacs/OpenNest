using System;
using System.Collections.Generic;

namespace OpenNest.Estimating;

/// <summary>
/// Machine idle on a single table with no pallet changer. Nothing overlaps the cut: the machine
/// stands while each sheet is loaded and while its parts are unloaded, so every handling minute is
/// a minute of wait and each sheet's idle is its own load and unload minutes. A sheet's cut time
/// does not enter, so an untimed sheet's idle is still exact, never
/// <see cref="PalletSheetIdle.Approximate"/>. See docs/nest-estimates.md.
/// </summary>
public static class SingleTableIdle
{
    /// <summary>The idle each of <paramref name="sheets"/> (in cut order) causes, one entry per sheet.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A sheet's handling minutes are negative or not finite.</exception>
    public static PalletSheetIdle[] For(IReadOnlyList<PalletSheet> sheets)
    {
        ArgumentNullException.ThrowIfNull(sheets);
        var result = new PalletSheetIdle[sheets.Count];
        for (var i = 0; i < sheets.Count; i++)
        {
            var sheet = sheets[i];
            if (!IsMinutes(sheet.LoadMinutes) || !IsMinutes(sheet.UnloadMinutes))
                throw new ArgumentOutOfRangeException(nameof(sheets), "Handling minutes must be zero or more.");
            result[i] = new PalletSheetIdle(sheet.LoadMinutes, sheet.UnloadMinutes);
        }
        return result;
    }

    private static bool IsMinutes(double minutes) => double.IsFinite(minutes) && minutes >= 0;
}

/// <summary>Machine idle for a table type: <see cref="PalletIdle"/> or <see cref="SingleTableIdle"/>.</summary>
public static class MachineIdle
{
    /// <summary>
    /// The idle each of <paramref name="sheets"/> (in cut order) causes on a <paramref name="table"/>;
    /// a value that is not a known table type counts as <see cref="MachineTableType.TwoPallet"/>.
    /// </summary>
    public static PalletSheetIdle[] For(MachineTableType table, IReadOnlyList<PalletSheet> sheets) =>
        table == MachineTableType.SingleTable ? SingleTableIdle.For(sheets) : PalletIdle.For(sheets);
}
