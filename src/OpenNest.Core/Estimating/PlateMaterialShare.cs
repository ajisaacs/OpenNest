using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenNest.Estimating;

/// <summary>A part's share of its sheet: <see cref="Area"/> over the plate's total part area.</summary>
public sealed record PartMaterialShare(int PartIndex, Part Part, double Area, double Share);

/// <summary>
/// How a plate's sheet is split over its non-cut-off parts: each part carries
/// <see cref="Drawing.Area"/> over the sum of those parts' areas, so scrap is carried in proportion.
/// Shares are per copy and sum to 1; a sheet cost multiplies by <see cref="Quantity"/> for every
/// copy. When the parts' areas sum to zero (or cannot be read), the sheet is split equally. An
/// empty plate (or one holding only cut-offs) has no shares.
/// <para>
/// <see cref="Drawing.Area"/> is the outer shape minus every other shape, which undercounts a
/// drawing with several separate bodies or islands inside holes; the nest report's utilization
/// reads it the same way. See docs/nest-estimates.md.
/// </para>
/// </summary>
public sealed class PlateMaterialShare
{
    private PlateMaterialShare(IReadOnlyList<PartMaterialShare> parts, double partArea, double plateArea,
        double utilization, int quantity)
    {
        Parts = parts;
        PartArea = partArea;
        PlateArea = plateArea;
        Utilization = utilization;
        Quantity = quantity;
    }

    /// <summary>The plate's non-cut-off parts in plate order.</summary>
    public IReadOnlyList<PartMaterialShare> Parts { get; }

    /// <summary>
    /// The sum of the non-cut-off parts' <see cref="Drawing.Area"/> the shares divide; an area that
    /// is negative or not finite counts as zero.
    /// </summary>
    public double PartArea { get; }

    /// <summary>The sheet's area (<see cref="Plate.Area"/>, inside its outline when it has one).</summary>
    public double PlateArea { get; }

    /// <summary>
    /// <see cref="Plate.Utilization"/>: part area over sheet area, as the nest report shows it.
    /// </summary>
    public double Utilization { get; }

    /// <summary>The plate's <see cref="Plate.Quantity"/>.</summary>
    public int Quantity { get; }

    public static PlateMaterialShare From(Plate plate)
    {
        ArgumentNullException.ThrowIfNull(plate);
        var parts = plate.Parts;
        var real = Enumerable.Range(0, parts.Count).Where(i => parts[i].BaseDrawing?.IsCutOff != true).ToArray();
        var areas = real.Select(i => PlateTimeBreakdown.UsableArea(parts[i].BaseDrawing)).ToArray();
        var total = areas.Sum();
        var equal = !(total > 0) || !double.IsFinite(total);

        var shares = new List<PartMaterialShare>(real.Length);
        for (var k = 0; k < real.Length; k++)
            shares.Add(new PartMaterialShare(real[k], parts[real[k]], areas[k],
                equal ? 1.0 / real.Length : areas[k] / total));

        return new PlateMaterialShare(shares, total, plate.Area(), plate.Utilization(), plate.Quantity);
    }
}
