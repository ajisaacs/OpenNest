using System.Collections.Generic;
using System.Linq;

namespace OpenNest.Diagnostics;

/// <summary>
/// Tread plate that may come out wrong or hurt the machine: a side nobody set, a sheet asked to
/// lie both ways up, and tread up under a head not known to follow it. See docs/tread-plate.md.
/// </summary>
internal static class TreadSideReview
{
    /// <summary>What the nest alone shows about one plate.</summary>
    public static void Add(Material material, Plate plate, int plateNumber,
        List<PostVerificationFinding> findings)
    {
        if (!TreadPlate.IsTreadPlate(material))
            return;

        var drawings = TreadPlate.DrawingsCutFrom(plate);
        foreach (var drawing in drawings.Where(drawing =>
            drawing.TreadSide == TreadSide.NotSet && TreadPlate.SideMatters(drawing)))
            findings.Add(Finding(plate, plateNumber, drawing,
                $"'{drawing.Name}' comes out wrong if the tread is on the other side, and its tread side is "
                + "not set. Set it in the drawing's properties."));

        var sides = TreadPlate.SidesThatMatter(drawings);
        if (sides.Contains(TreadSide.Up) && sides.Contains(TreadSide.Down))
            findings.Add(new(PostVerificationKind.TreadSide, plateNumber, null, null,
                "Some parts need the tread up and others down, but the sheet can lie only one way. Tread up: "
                + $"{Names(drawings, TreadSide.Up)}. Tread down: {Names(drawings, TreadSide.Down)}. "
                + "Flip one kind in the CAD Converter, or nest them on separate plates."));
    }

    /// <summary>
    /// Each plate with parts cut tread up, for a machine not marked as able to
    /// (<see cref="PostMachineValues.CutsTreadUp"/>).
    /// </summary>
    public static IEnumerable<PostVerificationFinding> TreadUp(Nest nest, PostMachineValues machineValues)
    {
        if (machineValues is null or { CutsTreadUp: true } || !TreadPlate.IsTreadPlate(nest.Material))
            yield break;

        for (var i = 0; i < (nest.Plates?.Count ?? 0); i++)
        {
            if (nest.Plates[i]?.Parts == null)
                continue;
            var up = TreadPlate.DrawingsCutFrom(nest.Plates[i])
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
            .Where(drawing => drawing.TreadSide == side && TreadPlate.SideMatters(drawing))
            .Select(drawing => $"'{drawing.Name}'"));
}
