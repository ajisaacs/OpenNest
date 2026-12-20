using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.CommonLines;
using OpenNest.Data;

namespace OpenNest.Desktop;

/// <summary>
/// The Tools &gt; Nest Defaults dialog's lists and limits, toolkit-neutral: the machines by
/// name with the one new nests are assigned selected, the common-line choices, the boxes'
/// ranges and how a saved value is shown in them.
/// </summary>
public static class NestDefaultsChoices
{
    /// <summary>The smallest plate width or length the boxes take.</summary>
    public const double SizeMinimum = 0.001;

    /// <summary>The smallest spacing the boxes take.</summary>
    public const double SpacingMinimum = 0;

    /// <summary>The largest size or spacing the boxes take.</summary>
    public const double Maximum = 1000000;

    /// <summary>Decimals the boxes show.</summary>
    public const int Decimals = 4;

    public const string QuadrantHint = "Click a quadrant to select it.";

    public const string CommonLineToolTip =
        "The common-line usage new nests start with. Only drawings with \"Allow common line\" set in Drawing Properties take part.";

    public const string OneWayToolTip =
        "Whether new nests turn copies back the same way on each sheet after nesting, wherever they fit where they lay.";

    /// <summary>The common-line list, in the order the WinForms box shows it.</summary>
    public static IReadOnlyList<(string Text, CommonLineUsage Usage)> CommonLineUsages { get; } =
    [
        ("Off", CommonLineUsage.Off),
        ("When it adds parts", CommonLineUsage.WhenItAddsParts),
        ("Whenever available", CommonLineUsage.Whenever),
    ];

    /// <summary>The list index of <paramref name="usage"/>; an unknown usage shows as Off.</summary>
    public static int CommonLineIndex(CommonLineUsage usage)
    {
        for (var i = 0; i < CommonLineUsages.Count; i++)
        {
            if (CommonLineUsages[i].Usage == usage)
                return i;
        }
        return 0;
    }

    /// <summary>The usage at list index <paramref name="index"/>; none selected is Off.</summary>
    public static CommonLineUsage CommonLineAt(int index) =>
        index >= 0 && index < CommonLineUsages.Count ? CommonLineUsages[index].Usage : CommonLineUsage.Off;

    /// <summary>The machines to choose from, by name.</summary>
    public static IReadOnlyList<MachineConfig> SortedMachines(IEnumerable<MachineConfig> machines) =>
        (machines ?? Enumerable.Empty<MachineConfig>())
            .OrderBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    /// <summary>
    /// The machine id to save: the chosen machine's, or with none to choose (no machines on
    /// file) the <paramref name="savedMachineId"/> kept as it was.
    /// </summary>
    public static Guid? MachineIdToSave(MachineConfig chosen, Guid? savedMachineId) =>
        chosen?.Id ?? savedMachineId;

    /// <summary>
    /// <paramref name="value"/> as a box between <paramref name="minimum"/> and
    /// <paramref name="maximum"/> shows it: clamped, with NaN or infinity as the minimum.
    /// </summary>
    public static double Clamp(double value, double minimum, double maximum)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
            return minimum;
        return System.Math.Clamp(value, minimum, maximum);
    }
}
