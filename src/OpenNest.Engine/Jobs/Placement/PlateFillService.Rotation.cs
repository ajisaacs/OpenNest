using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenNest.Engine.Fill;
using OpenNest.Geometry;

namespace OpenNest.Engine.Jobs.Placement;

public static partial class PlateFillService
{
    /// <summary>Rotations tried from a range of limits; wider ranges are sampled evenly.</summary>
    private const int MaxLimitedRotations = 72;

    /// <summary>
    /// Copies of <paramref name="item"/> in plain lattices that keep <paramref name="rotation"/>,
    /// for limits the strategies' own layouts break: their pairs and quick layouts for a copy or
    /// two turn parts as they like. Up to the item's quantity (0 for no limit) go in
    /// <paramref name="area"/>, or, beside <paramref name="accepted"/>, in the free rectangles those
    /// leave there, largest first. Every part is certified clear of the plate's parts, the accepted
    /// ones and the clamps. Proposes only; nothing passed in is changed.
    /// </summary>
    public static List<Part> FillWithinRotation(Plate plate, NestItem item, RotationPolicy rotation, Box area,
        IReadOnlyList<Part> accepted, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(plate);
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(rotation);
        ArgumentNullException.ThrowIfNull(accepted);
        var angles = rotation.EnumerateAngles(MaxLimitedRotations);
        var placed = new List<Part>();
        foreach (var region in RegionsBeside(plate, area, accepted))
        {
            var others = accepted.Concat(placed).ToList();
            var best = new List<Part>();
            foreach (var angle in angles)
                foreach (var direction in new[] { NestDirection.Horizontal, NestDirection.Vertical })
                {
                    token.ThrowIfCancellationRequested();
                    var lattice = new FillLinear(region, plate.PartSpacing).Fill(item.Drawing, angle, direction)
                        .Where(part => rotation.Allows(part.Rotation))
                        .ToList();
                    if (lattice.Count <= best.Count)
                        continue;
                    var clear = CertifyClear(plate, region, lattice, others, null);
                    if (clear.Count > best.Count)
                        best = clear;
                }
            placed.AddRange(best);
            if (item.Quantity > 0 && placed.Count >= item.Quantity)
                return placed.Take(item.Quantity).ToList();
        }
        return placed;
    }

    private static IReadOnlyList<Box> RegionsBeside(Plate plate, Box area, IReadOnlyList<Part> accepted) =>
        accepted.Count == 0
            ? new[] { area }
            : new RemnantFinder(area, accepted.Select(part => part.BoundingBox.Offset(plate.PartSpacing)).ToList()).FindRemnants();
}
