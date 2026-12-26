using System.Linq;

namespace OpenNest.Engine.Jobs;

/// <summary>The sheet edge a layout leaves its free strip against.</summary>
public enum SheetEdge
{
    Right,
    Left,
    Top,
    Bottom,
}

/// <summary>
/// The free strip a sheet's parts leave: the distance from the parts to the sheet edge they
/// were packed away from. Parts packed in vertical strips advance along the sheet's length
/// and leave it against the right edge (left in quadrants 2 and 3); horizontal strips leave
/// it against the top (bottom in quadrants 3 and 4). Of the two, the strip with more area is
/// the one reported.
/// </summary>
public readonly record struct SheetRemnant(SheetEdge Edge, double Distance, double Area)
{
    /// <summary>True when the strip runs the sheet's full height (vertical strips).</summary>
    public bool AlongLength => Edge is SheetEdge.Right or SheetEdge.Left;

    /// <summary>Null for an empty sheet and for an outlined one, which has no such edge.</summary>
    public static SheetRemnant? Of(ProposedPlate plate)
    {
        var stock = plate?.Stock;
        if (stock == null || stock.Outline != null || plate.Parts.Count + plate.Occupants.Count == 0)
            return null;
        var parts = plate.Parts.Concat(plate.Occupants).ToList();
        var length = stock.Size.Length;
        var width = stock.Size.Width;
        // Sheet extents around the origin, as the plate view places them for this quadrant.
        var fromRight = stock.Quadrant is 2 or 3;
        var fromTop = stock.Quadrant is 3 or 4;
        var x = fromRight ? -length : 0;
        var y = fromTop ? -width : 0;
        var left = parts.Min(p => p.BoundingBox.Left);
        var right = parts.Max(p => p.BoundingBox.Right);
        var bottom = parts.Min(p => p.BoundingBox.Bottom);
        var top = parts.Max(p => p.BoundingBox.Top);
        var alongLength = System.Math.Max(0, fromRight ? left - x : x + length - right);
        var alongWidth = System.Math.Max(0, fromTop ? bottom - y : y + width - top);
        return alongLength * width >= alongWidth * length
            ? new SheetRemnant(fromRight ? SheetEdge.Left : SheetEdge.Right, alongLength, alongLength * width)
            : new SheetRemnant(fromTop ? SheetEdge.Bottom : SheetEdge.Top, alongWidth, alongWidth * length);
    }

    public override string ToString() => $"{Distance:0.##} to {EdgeName}";

    private string EdgeName => Edge switch
    {
        SheetEdge.Right => "right edge",
        SheetEdge.Left => "left edge",
        SheetEdge.Top => "top",
        _ => "bottom",
    };
}
