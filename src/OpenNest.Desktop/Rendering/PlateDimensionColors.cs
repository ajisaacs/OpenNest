using System.Drawing;

namespace OpenNest.Desktop.Rendering;

/// <summary>
/// The colors both desktops draw the plate Dimension tool in. The plate view shows a light
/// sheet on a mid-gray background, so the lines and values are dark and saturated and each
/// value sits on a white box outlined in its own color, readable on either.
/// </summary>
public static class PlateDimensionColors
{
    /// <summary>Placed dimensions: blue.</summary>
    public static readonly Color Placed = Color.FromArgb(0, 90, 170);

    /// <summary>The dimension following the pointer, the hover highlight and the snap mark.</summary>
    public static readonly Color Preview = Color.FromArgb(200, 80, 0);

    /// <summary>The box behind each value.</summary>
    public static readonly Color LabelBack = Color.White;
}
