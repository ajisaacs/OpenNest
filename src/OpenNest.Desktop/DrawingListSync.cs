using System.Collections.Generic;

namespace OpenNest.Desktop;

/// <summary>
/// Which drawing the nest window's drawing list should select for the parts selected on the plate.
/// </summary>
public static class DrawingListSync
{
    /// <summary>
    /// The one drawing every part in <paramref name="parts"/> is made from, or null when they
    /// come from several drawings or there are none. Drawings are compared by reference, since
    /// two drawings with the same name are equal by <see cref="Drawing.Equals(object)"/>.
    /// </summary>
    public static Drawing SharedDrawing(IEnumerable<Part> parts)
    {
        Drawing drawing = null;
        foreach (var part in parts)
        {
            if (drawing == null)
                drawing = part.BaseDrawing;
            else if (!ReferenceEquals(drawing, part.BaseDrawing))
                return null;
        }

        return drawing;
    }
}
