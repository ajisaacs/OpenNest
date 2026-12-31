using SkiaSharp;

namespace OpenNest.Avalonia.Controls
{
    // The way up a tread plate sheet lies ("TREAD UP"), in a white box above the plate's upper-left
    // corner, as WinForms' TreadSideTag draws it. See docs/tread-plate.md.
    public sealed partial class PlateCanvas
    {
        private sealed partial class Scene
        {
            /// <summary>The tag's text, or null for none.</summary>
            public string Tread;
        }

        private sealed partial class PlatePainter
        {
            private const float TreadGap = 6;
            private const float TreadPadding = 4;

            private void DrawTreadSide()
            {
                if (scene.Tread == null)
                    return;
                using var text = new SKPaint
                {
                    Color = SKColors.Black,
                    IsAntialias = true,
                    TextSize = 14.7f,
                    FakeBoldText = true,
                };
                var metrics = text.FontMetrics;
                var width = text.MeasureText(scene.Tread) + 2 * TreadPadding;
                var height = metrics.Descent - metrics.Ascent + 2 * TreadPadding;
                var sheet = Screen(scene.Sheet);
                var box = SKRect.Create(
                    System.Math.Max(sheet.Left, TreadGap),
                    System.Math.Max(sheet.Top - TreadGap - height, TreadGap),
                    width, height);
                using var back = Fill(SKColors.White);
                canvas.DrawRect(box, back);
                using var border = Stroke(SKColors.Black);
                canvas.DrawRect(box, border);
                canvas.DrawText(scene.Tread, box.Left + TreadPadding, box.Top + TreadPadding - metrics.Ascent, text);
            }
        }
    }
}
