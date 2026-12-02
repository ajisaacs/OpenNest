using System.Collections;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Diagnostics;

namespace OpenNest.CNC.CuttingPlanning;

/// <summary>
/// An immutable list of placed materials with a grid over their extents, shared by every lead
/// check of one planning attempt. <see cref="LeadPathValidator"/> then visits only the materials
/// its full scan would query, in the same order, so a plate of thousands of parts does not walk
/// all of them for every lead. Its results are the full scan's.
/// </summary>
internal sealed class LeadMaterialSet : IReadOnlyList<LeadMaterialSnapshot>
{
    private readonly LeadMaterialSnapshot[] materials;
    private ExtentGrid grid;

    internal LeadMaterialSet(IEnumerable<LeadMaterialSnapshot> materials)
    {
        this.materials = materials.ToArray();
        HasNull = this.materials.Any(m => m == null);
        AllComplete = !HasNull && this.materials.All(m => m.IsComplete);
    }

    /// <summary>Whether any material is missing.</summary>
    internal bool HasNull { get; }

    /// <summary>Whether every material is present and complete, as the validator requires.</summary>
    internal bool AllComplete { get; }

    public int Count => materials.Length;

    public LeadMaterialSnapshot this[int index] => materials[index];

    public IEnumerator<LeadMaterialSnapshot> GetEnumerator() => ((IEnumerable<LeadMaterialSnapshot>)materials).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>The grid over the materials' extents, built on first use; null unless every material is complete.</summary>
    internal ExtentGrid Grid => AllComplete
        ? System.Threading.LazyInitializer.EnsureInitialized(ref grid, () => new ExtentGrid(materials.Select(m => m.Extent).ToArray()))
        : null;
}
