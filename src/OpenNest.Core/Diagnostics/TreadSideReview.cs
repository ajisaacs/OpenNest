using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenNest.Diagnostics;

/// <summary>
/// Tread plate that may come out wrong or hurt the machine: a side nobody set, a sheet asked to
/// lie both ways up, tread up under a head not known to follow it, and tread plate parts in a nest
/// whose material does not say so. See docs/tread-plate.md.
/// </summary>
internal static class TreadSideReview
{
    /// <summary>
    /// What the nest alone shows about one plate; <paramref name="sideMatters"/> is
    /// <see cref="TreadPlate.RememberSideMatters"/> shared by the plates.
    /// </summary>
    public static void Add(Nest nest, Plate plate, int plateNumber, Func<Drawing, bool> sideMatters,
        List<PostVerificationFinding> findings)
    {
        var drawings = TreadPlate.DrawingsCutFrom(nest, plate).Where(sideMatters).ToList();
        foreach (var drawing in drawings.Where(drawing => drawing.TreadSide == TreadSide.NotSet))
            findings.Add(Finding(plate, plateNumber, drawing,
                $"'{drawing.Name}' comes out wrong if the tread is on the other side, and its tread side is "
                + "not set. Set it in the drawing's properties."));

        var up = Names(drawings, TreadSide.Up);
        var down = Names(drawings, TreadSide.Down);
        if (up.Length > 0 && down.Length > 0)
            findings.Add(new(PostVerificationKind.TreadSide, plateNumber, null, null,
                "Some parts need the tread up and others down, but the sheet can lie only one way. Tread up: "
                + $"{up}. Tread down: {down}. "
                + "Flip one kind in the CAD Converter, or nest them on separate plates."));

        AddOtherMaterial(nest, plate, plateNumber, findings);
    }

    // Without the right material none of the other checks run, the crash warning included.
    private static void AddOtherMaterial(Nest nest, Plate plate, int plateNumber,
        List<PostVerificationFinding> findings)
    {
        var drawings = TreadPlate.SidesWithoutTreadPlate(nest, plate);
        if (drawings.Count == 0)
            return;

        var names = string.Join(", ", drawings.Select(drawing => $"'{drawing.Name}'"));
        findings.Add(Finding(plate, plateNumber, drawings[0],
            $"The nest's material is not tread plate, but these parts have a tread side set: {names}. If the "
            + "sheet is tread plate, set the material in Nest > Edit so the tread side is checked. If it is "
            + "not, post anyway."));
    }

    /// <summary>
    /// Each plate with parts cut tread up, for a machine not marked as able to
    /// (<see cref="PostMachineValues.CutsTreadUp"/>).
    /// </summary>
    public static IEnumerable<PostVerificationFinding> TreadUp(Nest nest, PostMachineValues machineValues)
    {
        if (machineValues is null or { CutsTreadUp: true })
            yield break;

        for (var i = 0; i < (nest.Plates?.Count ?? 0); i++)
        {
            if (nest.Plates[i]?.Parts == null)
                continue;
            var up = TreadPlate.DrawingsCutFrom(nest, nest.Plates[i])
                .FirstOrDefault(drawing => drawing.TreadSide == TreadSide.Up);
            if (up != null)
                yield return Finding(nest.Plates[i], i + 1, up,
                    "This plate is cut with the tread side up, and the machine is not marked as able to. A head "
                    + "that cannot follow the tread can crash. Flip the parts in the CAD Converter to cut them "
                    + "tread side down, or check Cuts tread side up in Tools > Machine Configuration.");
        }
    }

    private static PostVerificationFinding Finding(Plate plate, int plateNumber, Drawing drawing, string message)
    {
        var index = plate.Parts.ToList().FindIndex(part =>
            part is { DisplayOnly: false } && ReferenceEquals(part.BaseDrawing, drawing));
        return new(PostVerificationKind.TreadSide, plateNumber, index + 1, null, message);
    }

    private static string Names(IEnumerable<Drawing> drawings, TreadSide side) =>
        string.Join(", ", drawings
            .Where(drawing => drawing.TreadSide == side)
            .Select(drawing => $"'{drawing.Name}'"));
}
