using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace OpenNest.Controls
{
    /// <summary>
    /// Rulers along a view's left and bottom edges, in drawing units, with a mark following the
    /// cursor. The owning view reserves <see cref="Size"/> pixels on those edges through
    /// <see cref="DrawControl.ViewMargins"/> so Zoom to Fit leaves them clear.
    /// </summary>
    internal sealed class ViewRulers : IDisposable
    {
        internal const int Size = 22;
        private const float MinMajorTickSpacing = 70f;

        private readonly DrawControl view;
        private readonly Font font = new Font("Verdana", 6.5f);
        private readonly SolidBrush backBrush = new SolidBrush(Color.FromArgb(44, 52, 61));
        private readonly SolidBrush textBrush = new SolidBrush(Color.FromArgb(190, 200, 210));
        private readonly Pen tickPen = new Pen(Color.FromArgb(140, 150, 160));
        private Color? matchedBackground;
        private readonly Pen cursorPen = new Pen(Color.FromArgb(255, 140, 40));
        private Point? cursor;

        public ViewRulers(DrawControl view)
        {
            this.view = view;
        }

        /// <summary>
        /// The labeled tick step: the smallest 1, 2 or 5 times a power of ten that keeps labeled
        /// ticks at least <see cref="MinMajorTickSpacing"/> pixels apart, with the number of
        /// unlabeled divisions between them.
        /// </summary>
        internal static double Step(float viewScale, out int divisions)
        {
            var raw = MinMajorTickSpacing / viewScale;
            var magnitude = System.Math.Pow(10, System.Math.Floor(System.Math.Log10(raw)));
            var mantissa = raw <= magnitude ? 1 : raw <= magnitude * 2 ? 2 : raw <= magnitude * 5 ? 5 : 10;
            divisions = mantissa == 2 ? 4 : mantissa == 5 ? 5 : 10;
            return magnitude * mantissa;
        }

        /// <summary>
        /// Tints the rulers to sit with a view's background: a shade darker on a light
        /// background, lighter on a dark one, with ticks and labels contrasting with it.
        /// </summary>
        public void MatchBackground(Color background)
        {
            if (matchedBackground == background)
                return;

            matchedBackground = background;
            var toward = background.GetBrightness() > 0.5f ? Color.Black : Color.White;
            backBrush.Color = Blend(background, toward, toward == Color.Black ? 0.12f : 0.08f);
            tickPen.Color = Blend(background, toward, 0.5f);
            textBrush.Color = Blend(background, toward, 0.75f);
        }

        internal Color BackColor => backBrush.Color;

        internal Color TextColor => textBrush.Color;

        private static Color Blend(Color from, Color to, float amount) => Color.FromArgb(
            (int)System.Math.Round(from.R + (to.R - from.R) * amount),
            (int)System.Math.Round(from.G + (to.G - from.G) * amount),
            (int)System.Math.Round(from.B + (to.B - from.B) * amount));

        /// <summary>Moves the cursor mark, or hides it for null, repainting only the rulers.</summary>
        public void UpdateCursor(Point? location)
        {
            if (cursor == location)
                return;

            cursor = location;
            view.Invalidate(new Rectangle(0, 0, Size, view.Height));
            view.Invalidate(new Rectangle(0, view.Height - Size, view.Width, Size));
        }

        /// <summary>
        /// True when a paint's clip lies wholly on the rulers, as after a cursor move, so the
        /// opaque rulers cover everything else it would draw. The graphics must be untransformed.
        /// </summary>
        public bool CoverClip(Graphics g)
        {
            if (view.Width <= Size || view.Height <= Size)
                return false;

            using var rest = g.Clip;
            rest.Exclude(new Rectangle(0, 0, Size, view.Height));
            rest.Exclude(new Rectangle(0, view.Height - Size, view.Width, Size));
            return rest.IsEmpty(g);
        }

        /// <summary>Draws both rulers; the graphics must be in control pixels.</summary>
        public void Draw(Graphics g, PointF origin)
        {
            var scale = view.ViewScale;
            if (view.Width <= Size || view.Height <= Size || scale <= 0)
                return;

            var step = Step(scale, out var divisions);
            var decimals = System.Math.Max(0, -(int)System.Math.Floor(System.Math.Log10(step) + 1e-9));

            DrawBottom(g, origin, scale, step, divisions, decimals);
            DrawLeft(g, origin, scale, step, divisions, decimals);
            g.FillRectangle(backBrush, 0, view.Height - Size, Size, Size);
        }

        private static float TickLength(long index, int divisions)
        {
            if (index % divisions == 0)
                return Size;
            return divisions % 2 == 0 && index % (divisions / 2) == 0 ? 8f : 4f;
        }

        private static string Label(long index, double minor, int decimals)
        {
            var value = System.Math.Round(index * minor, decimals);
            if (value == 0)
                value = 0; // no "-0"
            return value.ToString("F" + decimals, CultureInfo.CurrentCulture);
        }

        private void DrawBottom(Graphics g, PointF origin, float scale, double step, int divisions, int decimals)
        {
            var width = view.Width;
            var top = view.Height - Size;
            var rect = new Rectangle(Size, top, width - Size, Size);
            g.FillRectangle(backBrush, rect);

            var state = g.Save();
            g.SetClip(rect);

            var minor = step / divisions;
            var first = (long)System.Math.Floor((Size - origin.X) / scale / minor);
            var last = (long)System.Math.Ceiling((width - origin.X) / scale / minor);
            for (var i = first; i <= last; i++)
            {
                var x = origin.X + (float)(i * minor * scale);
                g.DrawLine(tickPen, x, top, x, top + TickLength(i, divisions));
                if (i % divisions == 0)
                    g.DrawString(Label(i, minor, decimals), font, textBrush, x + 1, top + 8);
            }

            if (cursor is Point mark)
                g.DrawLine(cursorPen, mark.X, top, mark.X, view.Height);

            g.DrawLine(tickPen, rect.Left, top, rect.Right, top);
            g.Restore(state);
        }

        private void DrawLeft(Graphics g, PointF origin, float scale, double step, int divisions, int decimals)
        {
            var bottom = view.Height - Size;
            var rect = new Rectangle(0, 0, Size, bottom);
            g.FillRectangle(backBrush, rect);

            var state = g.Save();
            g.SetClip(rect);

            var minor = step / divisions;
            var first = (long)System.Math.Floor((origin.Y - bottom) / scale / minor);
            var last = (long)System.Math.Ceiling(origin.Y / scale / minor);
            var right = Size - 1;
            for (var i = first; i <= last; i++)
            {
                var y = origin.Y - (float)(i * minor * scale);
                g.DrawLine(tickPen, right - TickLength(i, divisions), y, right, y);
                if (i % divisions == 0)
                {
                    // Reads bottom to top, beside the tick.
                    var labelState = g.Save();
                    g.TranslateTransform(1, y - 1);
                    g.RotateTransform(-90);
                    g.DrawString(Label(i, minor, decimals), font, textBrush, 0, 0);
                    g.Restore(labelState);
                }
            }

            if (cursor is Point mark)
                g.DrawLine(cursorPen, 0, mark.Y, Size, mark.Y);

            g.DrawLine(tickPen, right, 0, right, bottom);
            g.Restore(state);
        }

        public void Dispose()
        {
            font.Dispose();
            backBrush.Dispose();
            textBrush.Dispose();
            tickPen.Dispose();
            cursorPen.Dispose();
        }
    }
}
