using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using OpenNest.Desktop.Rendering;

namespace OpenNest.Controls
{
    /// <summary>
    /// Animates <see cref="Snowfall"/> on a plate view's background, never over the sheet or
    /// anything else drawn. Each paint of the view is kept as a picture without snow, and a frame
    /// only copies the flakes' small spots from it, so its cost depends on neither the nest nor
    /// how much background shows.
    /// </summary>
    internal sealed class SnowfallLayer : IDisposable
    {
        private const int FrameInterval = 15;

        private readonly PlateView view;
        private readonly Stopwatch clock = Stopwatch.StartNew();

        // Not a WinForms timer: Windows holds its ticks back while mouse moves are waiting, which
        // stops the snow. These ticks are posted to the view, and each frame starts the next one,
        // so they cannot pile up.
        private readonly System.Timers.Timer timer = new(FrameInterval) { AutoReset = false };

        // The view as last painted, without snow and with it.
        private PixelBuffer scene;
        private PixelBuffer snowy;

        // Where the sheet and the flakes are in those pictures.
        private Rectangle sheet;
        private Rectangle[] spots = [];

        public SnowfallLayer(PlateView view)
        {
            this.view = view;
            timer.SynchronizingObject = view;
            timer.Elapsed += (_, _) => ShowNextFrame();
        }

        public bool IsRunning { get; private set; }

        /// <summary>The time the frame on screen shows, in seconds since the view opened.</summary>
        internal double FrameSeconds { get; private set; }

        /// <summary>
        /// Adds the current frame's snow to a finished paint of the view and keeps the animation going.
        /// </summary>
        public void AddTo(Graphics painted, Rectangle area)
        {
            area.Intersect(view.ClientRectangle);
            if (area.IsEmpty)
                return;

            if (scene?.Size != view.ClientSize)
            {
                ReleasePictures();
                scene = new PixelBuffer(view.ClientSize);
                snowy = new PixelBuffer(view.ClientSize);
            }
            scene.CopyFrom(painted, area);
            snowy.CopyFrom(scene, [area]);
            sheet = SheetBounds();
            DrawFlakes();
            snowy.CopyTo(painted, spots);

            if (!IsRunning)
            {
                IsRunning = true;
                timer.Start();
            }
        }

        /// <summary>Stops the animation; the next <see cref="AddTo"/> starts it again.</summary>
        public void Stop()
        {
            IsRunning = false;
            timer.Stop();
            ReleasePictures();
        }

        private void ShowNextFrame()
        {
            // A tick may arrive just after the snow stopped or the view closed.
            if (!IsRunning || !view.IsHandleCreated)
                return;

            // A hidden view stops here; the paint that shows it again restarts the snow.
            if (!view.Visible || !view.ShowsSnow)
            {
                Stop();
                view.Invalidate();
                return;
            }

            Advance();
            timer.Start();
        }

        /// <summary>
        /// Moves the snow to the present, straight on the screen: a paint would wait behind mouse
        /// moves and redraw the nest.
        /// </summary>
        internal void Advance()
        {
            // Resized since the last paint; the next one brings pictures that fit.
            if (scene?.Size != view.ClientSize)
                return;

            var left = spots;
            snowy.CopyFrom(scene, left);
            FrameSeconds = clock.Elapsed.TotalSeconds;
            DrawFlakes();

            using var screen = view.CreateGraphics();
            snowy.CopyTo(screen, Merge(left, spots));
        }

        // A flake moves a pixel or so per frame, so where it was and where it is are mostly one
        // spot; copying them together halves the work.
        private static Rectangle[] Merge(Rectangle[] left, Rectangle[] entered)
        {
            var merged = new List<Rectangle>(left.Length);
            for (var i = 0; i < left.Length; i++)
            {
                if (left[i].IntersectsWith(entered[i]))
                {
                    merged.Add(Rectangle.Union(left[i], entered[i]));
                    continue;
                }
                if (!left[i].IsEmpty)
                    merged.Add(left[i]);
                if (!entered[i].IsEmpty)
                    merged.Add(entered[i]);
            }
            return merged.ToArray();
        }

        private void DrawFlakes()
        {
            var background = view.ColorScheme.BackgroundColor.ToArgb() & 0xFFFFFF;
            var drawn = new List<Rectangle>(spots.Length);
            foreach (var flake in Snowfall.At(FrameSeconds, scene.Size))
            {
                var spot = Rectangle.Ceiling(flake.Bounds);
                spot.Inflate(1, 1); // the soft rim
                spot.Intersect(new Rectangle(Point.Empty, scene.Size));
                if (sheet.Contains(spot))
                    spot = Rectangle.Empty;

                DrawFlake(flake, spot, background);
                drawn.Add(spot); // even an empty one, so each flake keeps its place in the list
            }
            spots = drawn.ToArray();
        }

        // Only bare background takes snow, so it falls behind everything drawn in front of it.
        private void DrawFlake(Snowflake flake, Rectangle spot, int background)
        {
            for (var y = spot.Top; y < spot.Bottom; y++)
            {
                for (var x = spot.Left; x < spot.Right; x++)
                {
                    if (scene[x, y] != background || sheet.Contains(x, y))
                        continue;

                    var distance = MathF.Sqrt(Square(x + 0.5f - flake.X) + Square(y + 0.5f - flake.Y));
                    var coverage = System.Math.Clamp(flake.Radius + 0.5f - distance, 0, 1);
                    if (coverage > 0)
                        snowy[x, y] = Whiten(background, coverage * flake.Alpha / 255);
                }
            }
        }

        private static float Square(float value) => value * value;

        private static int Whiten(int color, float amount)
        {
            int Channel(int shift)
            {
                var value = (color >> shift) & 0xFF;
                return (int)(value + (255 - value) * amount) << shift;
            }

            return Channel(16) | Channel(8) | Channel(0);
        }

        private Rectangle SheetBounds()
        {
            var bounds = view.DisplayPlate.BoundingBox(false);
            var topLeft = view.PointWorldToGraph(bounds.Left, bounds.Top);
            var origin = view.GetViewBounds().Location;
            return Rectangle.Round(new RectangleF(topLeft.X - origin.X, topLeft.Y - origin.Y,
                view.LengthWorldToGui(bounds.Length), view.LengthWorldToGui(bounds.Width)));
        }

        private void ReleasePictures()
        {
            scene?.Dispose();
            snowy?.Dispose();
            scene = snowy = null;
            spots = [];
        }

        public void Dispose()
        {
            IsRunning = false;
            timer.Dispose();
            ReleasePictures();
        }
    }
}
