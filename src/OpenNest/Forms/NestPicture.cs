using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using OpenNest.Controls;

namespace OpenNest.Forms;

/// <summary>Draws the picture that stands for a nest in Recent Nests: its first plate with parts.</summary>
internal static class NestPicture
{
    // Twice the size it is shown at, so thin outlines stay smooth when it is scaled down.
    internal static readonly Size PixelSize = new(336, 252);

    /// <summary>The picture as a PNG, or null when the nest has no plate or it cannot be drawn.</summary>
    public static byte[] Render(Nest nest)
    {
        var plate = nest.Plates.FirstOrDefault(p => p.Parts.Count > 0) ?? nest.Plates.FirstOrDefault();
        if (plate == null)
            return null;

        try
        {
            return Render(plate);
        }
        catch (Exception ex)
        {
            // A picture is never worth failing the open or save it follows.
            System.Diagnostics.Trace.TraceWarning($"Picture of nest '{nest.Name}' failed: {ex.Message}");
            return null;
        }
    }

    private static byte[] Render(Plate plate)
    {
        using var view = new PlateView
        {
            Size = PixelSize,
            AllowSelect = false,
            AllowDrop = false,
            DrawOrigin = false,
            DrawBounds = false,
            ShowOverlapStatus = false,
            Plate = plate,
        };
        view.ZoomToFit();
        using var picture = new Bitmap(PixelSize.Width, PixelSize.Height);
        view.DrawToBitmap(picture, new Rectangle(Point.Empty, PixelSize));
        using var stream = new MemoryStream();
        picture.Save(stream, ImageFormat.Png);
        return stream.ToArray();
    }
}
