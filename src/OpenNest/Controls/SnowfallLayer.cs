using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using OpenNest.Desktop.Rendering;

namespace OpenNest.Controls
{
    /// <summary>
    /// Animates <see cref="Snowfall"/> on a plate view's background, never over the sheet. Each
    /// frame repaints only the spots its flakes leave and enter, and frames slow down when the
    /// view is slow to paint, so snow never holds up work on a large nest.
    /// </summary>
    internal sealed class SnowfallLayer : IDisposable
    {
        private const int FrameInterval = 50;
        private const int MaxFrameInterval = 1000;

        // Painting snow may take at most one part in this many of the UI thread's time.
        private const int PaintTimeShare = 8;

        private readonly PlateView view;
        private readonly Stopwatch clock = Stopwatch.StartNew();

        // Not a WinForms timer: Windows holds its ticks back while mouse moves are waiting, which
        // stops the snow. These ticks are posted to the view, and each frame starts the next one,
        // so they cannot pile up.
        private readonly System.Timers.Timer timer = new(FrameInterval) { AutoReset = false };
        private double frameSeconds;

        public SnowfallLayer(PlateView view)
        {
            this.view = view;
            timer.SynchronizingObject = view;
            timer.Elapsed += (_, _) => ShowNextFrame();
        }

        public bool IsRunning { get; private set; }

        /// <summary>The time the frame on screen shows, in seconds since the view opened.</summary>
        internal double FrameSeconds => frameSeconds;

        /// <summary>
        /// Draws the current frame and keeps the animation going; graphics must be in control pixels.
        /// </summary>
        public void Draw(Graphics g)
        {
            if (!IsRunning)
            {
                IsRunning = true;
                timer.Start();
            }

            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.ExcludeClip(SheetBounds());
            using var brush = new SolidBrush(Color.White);
            foreach (var flake in Snowfall.At(frameSeconds, view.ClientSize))
            {
                brush.Color = Color.FromArgb(flake.Alpha, Color.White);
                g.FillEllipse(brush, flake.Bounds);
            }
            g.Restore(state);
        }

        /// <summary>Stops the animation; the next <see cref="Draw"/> starts it again.</summary>
        public void Stop()
        {
            IsRunning = false;
            timer.Stop();
        }

        private void ShowNextFrame()
        {
            // A tick may arrive just after the snow stopped or the view closed.
            if (!IsRunning || !view.IsHandleCreated)
                return;

            var started = Stopwatch.GetTimestamp();
            Advance();
            view.Update(); // Painting waits behind mouse moves too.
            if (!IsRunning)
                return;

            var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            timer.Interval = System.Math.Clamp(elapsed * PaintTimeShare, FrameInterval, MaxFrameInterval);
            timer.Start();
        }

        /// <summary>Moves the snow to the present and repaints where it was and where it is now.</summary>
        internal void Advance()
        {
            // A hidden view stops here; the paint that shows it again restarts the snow.
            if (!view.Visible || !view.ShowsSnow)
            {
                Stop();
                return;
            }

            var sheet = SheetBounds();
            using var changed = new Region();
            changed.MakeEmpty();
            AddFlakes(changed, sheet);
            frameSeconds = clock.Elapsed.TotalSeconds;
            AddFlakes(changed, sheet);
            changed.Exclude(sheet);
            view.Invalidate(changed);
        }

        private void AddFlakes(Region region, Rectangle sheet)
        {
            foreach (var flake in Snowfall.At(frameSeconds, view.ClientSize))
            {
                var spot = Rectangle.Round(flake.Bounds);
                spot.Inflate(2, 2); // the anti-aliased rim
                if (!sheet.Contains(spot))
                    region.Union(spot);
            }
        }

        private Rectangle SheetBounds()
        {
            var sheet = view.DisplayPlate.BoundingBox(false);
            var topLeft = view.PointWorldToGraph(sheet.Left, sheet.Top);
            var origin = view.GetViewBounds().Location;
            return Rectangle.Round(new RectangleF(topLeft.X - origin.X, topLeft.Y - origin.Y,
                view.LengthWorldToGui(sheet.Length), view.LengthWorldToGui(sheet.Width)));
        }

        public void Dispose() => timer.Dispose();
    }
}
