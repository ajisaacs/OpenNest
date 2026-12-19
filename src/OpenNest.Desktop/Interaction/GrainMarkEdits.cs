using System;
using OpenNest.Geometry;
using OpenNest.Labels;
using OpenNest.Undo;

namespace OpenNest.Desktop.Interaction;

/// <summary>
/// The plate view's hand-placed grain marks, toolkit-neutral: placing one where the user clicks
/// and moving or removing one, each one undo step. Only <see cref="Plate.GrainMarkSpots"/> changes; the mark
/// itself is drawn from the spot and the plate's grain (<see cref="GrainMarks.PlacedMark"/>). See
/// docs/grain-marks.md, "Marks placed by hand".
/// </summary>
public static class GrainMarkEdits
{
    public const string AddLabel = "Add Grain Mark";
    public const string RemoveLabel = "Remove Grain Mark";
    public const string MoveLabel = "Move Grain Mark";

    /// <summary>
    /// Places a grain mark centered on <paramref name="point"/>, as one "Add Grain Mark" step.
    /// False, changing nothing, when the mark would reach past the sheet's material
    /// (<see cref="GrainMarks.PlacedMarkFits"/>), where it would never be etched. With
    /// <paramref name="plates"/>, the nest's trailing empty sheet is settled in the same step: a
    /// marked plate is not blank (<see cref="Plate.IsBlank"/>), so a fresh sheet follows it.
    /// </summary>
    public static bool Add(Plate plate, Vector point, Func<string, ChangeScope> beginChange,
        PlateManager plates = null)
    {
        ArgumentNullException.ThrowIfNull(plate);
        ArgumentNullException.ThrowIfNull(beginChange);
        if (!OnSheet(plate, point))
            return false;
        using var change = beginChange(AddLabel);
        change.MarkChanged();
        plate.GrainMarkSpots.Add(point);
        plates?.EnsureSentinel();
        change.Complete();
        return true;
    }

    /// <summary>
    /// Removes the hand-placed mark at <paramref name="index"/> in
    /// <see cref="Plate.GrainMarkSpots"/>, as one "Remove Grain Mark" step. With
    /// <paramref name="plates"/>, a plate left blank at the nest's tail merges back into its
    /// trailing empty sheet in the same step.
    /// </summary>
    public static void Remove(Plate plate, int index, Func<string, ChangeScope> beginChange,
        PlateManager plates = null)
    {
        ArgumentNullException.ThrowIfNull(plate);
        ArgumentNullException.ThrowIfNull(beginChange);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, plate.GrainMarkSpots.Count);
        using var change = beginChange(RemoveLabel);
        change.MarkChanged();
        plate.GrainMarkSpots.RemoveAt(index);
        plates?.EnsureSentinel();
        change.Complete();
    }

    /// <summary>
    /// Moves the hand-placed mark at <paramref name="index"/> in <see cref="Plate.GrainMarkSpots"/>
    /// so it is centered on <paramref name="point"/>, as one "Move Grain Mark" step. The mark keeps
    /// its index, so whatever is numbered from the spots' order keeps its number. False, changing
    /// nothing, when the mark would reach past the sheet's material
    /// (<see cref="GrainMarks.PlacedMarkFits"/>) or is already there. With
    /// <paramref name="plates"/>, the nest's trailing empty sheet is settled in the same step, as
    /// <see cref="Add"/> and <see cref="Remove"/> do; a move leaves the plate marked, so it never
    /// changes which plates are blank (<see cref="Plate.IsBlank"/>).
    /// </summary>
    public static bool Move(Plate plate, int index, Vector point, Func<string, ChangeScope> beginChange,
        PlateManager plates = null)
    {
        ArgumentNullException.ThrowIfNull(plate);
        ArgumentNullException.ThrowIfNull(beginChange);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, plate.GrainMarkSpots.Count);
        if (plate.GrainMarkSpots[index] == point || !OnSheet(plate, point))
            return false;
        using var change = beginChange(MoveLabel);
        change.MarkChanged();
        plate.GrainMarkSpots[index] = point;
        plates?.EnsureSentinel();
        change.Complete();
        return true;
    }

    /// <summary>Whether a mark centered on <paramref name="point"/> lies wholly on the plate's material.</summary>
    public static bool OnSheet(Plate plate, Vector point) => GrainMarks.PlacedMarkFits(plate, point);
}
