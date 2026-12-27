using System;
using System.Collections.Generic;

namespace OpenNest.Engine.Jobs.Placement;

/// <summary>A part used to fill the space left on the plates.</summary>
/// <param name="Item">The drawing and its rotation limits; the quantity is ignored.</param>
/// <param name="Ratio">Copies of the part in one set, at least 1.</param>
public sealed record FillerPart(NestItem Item, int Ratio);

/// <summary>What <see cref="FillerSearch"/> found.</summary>
/// <param name="Layout">The proposed parts, plate by plate.</param>
/// <param name="Sets">Whole sets placed, counting every physical copy of a plate.</param>
public sealed record FillerFillResult(LeftoverFillResult Layout, int Sets)
{
    /// <summary>Nothing placed.</summary>
    public static FillerFillResult Empty { get; } = new(LeftoverFillResult.Empty, 0);

    /// <summary>Copies of each filler placed past the last whole set, by drawing reference.
    /// <paramref name="fillers"/> are those the search ran with.</summary>
    public IReadOnlyDictionary<Drawing, int> Extras(IReadOnlyList<FillerPart> fillers)
    {
        ArgumentNullException.ThrowIfNull(fillers);
        var placed = Layout.Placed();
        var extras = new Dictionary<Drawing, int>(ReferenceEqualityComparer.Instance);
        foreach (var filler in fillers)
        {
            var drawing = filler.Item.Drawing;
            extras[drawing] = placed.GetValueOrDefault(drawing) - Sets * filler.Ratio;
        }
        return extras;
    }
}
