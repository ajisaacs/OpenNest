using System;
using System.IO;
using System.Runtime.CompilerServices;
using Avalonia.Media.Imaging;
using OpenNest.Desktop.Rendering;
using SkiaSharp;

namespace OpenNest.Avalonia.Rendering
{
    /// <summary>
    /// A drawing's picture for the Drawings tab and the Drawing Properties dialog, drawn as the
    /// WinForms <c>Program.GetImage</c> draws it: the material filled in the drawing's color, the
    /// etches in the scheme's etch color and the cuts over them in the part outline color, fitted
    /// inside a 5 pixel margin with the y axis up. Lead-ins are not drawn.
    /// </summary>
    internal static class DrawingThumbnail
    {
        private sealed record Key(CNC.Program Program, uint Fill, uint Outline, uint Etch, int Width, int Height);

        private sealed record Entry(Key Key, Bitmap Image);

        // One picture per drawing, redrawn when its program, color, the scheme or the size changes.
        private static readonly ConditionalWeakTable<Drawing, Entry> Cache = new();

        /// <summary>
        /// <paramref name="drawing"/>'s picture <paramref name="width"/> by <paramref name="height"/>
        /// device-independent pixels, drawn at <paramref name="scaling"/> pixels each; null when
        /// it has nothing to draw.
        /// </summary>
        public static Bitmap For(Drawing drawing, int width, int height, double scaling = 1)
        {
            ArgumentNullException.ThrowIfNull(drawing);
            if (drawing.Program == null || width <= 0 || height <= 0)
                return null;

            var palette = SkiaSchemePalette.For(ColorScheme.Default);
            var fill = SkiaSchemePalette.ToSk(drawing.Color);
            var pixelWidth = System.Math.Max(1, (int)System.Math.Round(width * scaling));
            var pixelHeight = System.Math.Max(1, (int)System.Math.Round(height * scaling));
            var key = new Key(drawing.Program, (uint)fill, (uint)palette.PartOutline(fill), (uint)palette.Etch,
                pixelWidth, pixelHeight);
            if (Cache.TryGetValue(drawing, out var entry) && entry.Key == key)
                return entry.Image;

            var image = Render(drawing.Program, pixelWidth, pixelHeight, scaling, fill, palette.PartOutline(fill), palette.Etch);
            Cache.AddOrUpdate(drawing, new Entry(key, image));
            return image;
        }

        /// <summary>
        /// <paramref name="drawing"/>'s picture filled in <paramref name="color"/> rather than its
        /// own, not cached: the Drawing Properties dialog's preview of a color not yet saved.
        /// </summary>
        public static Bitmap Preview(Drawing drawing, System.Drawing.Color color, int width, int height, double scaling = 1)
        {
            ArgumentNullException.ThrowIfNull(drawing);
            if (drawing.Program == null || width <= 0 || height <= 0)
                return null;
            var palette = SkiaSchemePalette.For(ColorScheme.Default);
            var fill = SkiaSchemePalette.ToSk(color);
            return Render(drawing.Program,
                System.Math.Max(1, (int)System.Math.Round(width * scaling)),
                System.Math.Max(1, (int)System.Math.Round(height * scaling)),
                scaling, fill, palette.PartOutline(fill), palette.Etch);
        }

        private static Bitmap Render(CNC.Program program, int width, int height, double scaling,
            SKColor fill, SKColor outline, SKColor etch)
        {
            var layers = ProgramGeometry.Layers(program);
            using var cutPath = SkiaFigures.ToPath(layers.Cut);
            using var etchPath = SkiaFigures.ToPath(layers.Etch);
            using var fillPath = SkiaFigures.ToPath(ProgramGeometry.Fill(program));
            var hasCuts = cutPath.PointCount > 0;
            var hasEtches = etchPath.PointCount > 0;
            if (!hasCuts && !hasEtches)
                return null;

            var bounds = hasCuts ? cutPath.Bounds : etchPath.Bounds;
            if (hasCuts && hasEtches)
                bounds = SKRect.Union(bounds, etchPath.Bounds);

            // As WinForms: fit 10 pixels inside the picture (5 each side), centered, y up.
            var margin = (float)(10 * scaling);
            var scale = System.Math.Min(
                (height - margin) / System.Math.Max(bounds.Height, 0.001f),
                (width - margin) / System.Math.Max(bounds.Width, 0.001f));
            var matrix = SKMatrix.CreateScale(scale, -scale);
            matrix = matrix.PostConcat(SKMatrix.CreateTranslation(
                (width - bounds.Width * scale) / 2 - bounds.Left * scale,
                (height - bounds.Height * scale) / 2 + bounds.Bottom * scale));
            cutPath.Transform(matrix);
            etchPath.Transform(matrix);
            fillPath.Transform(matrix);

            using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
            var canvas = surface.Canvas;
            canvas.Clear(SKColors.Transparent);
            using (var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = fill })
                canvas.DrawPath(fillPath, paint);
            using (var paint = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                Color = etch,
                StrokeWidth = (float)(1.5 * scaling),
            })
                canvas.DrawPath(etchPath, paint);
            // A coincident cut must remain visible over an etch.
            using (var paint = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                Color = outline,
                StrokeWidth = (float)scaling,
            })
                canvas.DrawPath(cutPath, paint);

            using var snapshot = surface.Snapshot();
            using var png = snapshot.Encode(SKEncodedImageFormat.Png, 100);
            using var stream = new MemoryStream();
            png.SaveTo(stream);
            stream.Position = 0;
            return new Bitmap(stream);
        }
    }
}
