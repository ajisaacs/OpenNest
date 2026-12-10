namespace OpenNest.Mcp;

/// <summary>A rectangle on a plate for <c>fill_plate</c> to fill, in the nest's units.</summary>
public sealed class FillAreaInput
{
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Length { get; set; }
}
