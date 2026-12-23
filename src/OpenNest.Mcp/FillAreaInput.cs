namespace OpenNest.Mcp;

/// <summary>
/// A rectangle on a plate for <c>fill_plate</c> to fill, in plate coordinates and the nest's units,
/// with the axes a plate's size has: a remnant inspect_plate prints can be given as it is.
/// </summary>
public sealed class FillAreaInput
{
    /// <summary>X of the left edge.</summary>
    public double X { get; set; }

    /// <summary>Y of the bottom edge.</summary>
    public double Y { get; set; }

    /// <summary>The Y extent.</summary>
    public double Width { get; set; }

    /// <summary>The X extent.</summary>
    public double Length { get; set; }
}
