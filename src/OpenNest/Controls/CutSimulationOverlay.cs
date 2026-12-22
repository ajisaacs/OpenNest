using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;
using OpenNest.CNC;
using OpenNest.CNC.Thermal;
using OpenNest.Desktop;
using OpenNest.Desktop.Interaction;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Controls;

/// <summary>What the cut simulator's heat layer shows.</summary>
internal enum HeatView
{
    Off,

    /// <summary>The estimated temperature rise at the playhead.</summary>
    Now,

    /// <summary>The hottest each area has been up to the playhead.</summary>
    Peak,
}

/// <summary>
/// Plays a <see cref="CutSimulation"/> over the plate: the cut trail grows behind the torch,
/// travel is traced faintly and parts the torch has not reached yet are drawn muted.
/// Display only; it never changes the plate.
/// </summary>
internal sealed class CutSimulationOverlay : IDisposable
{
    private const double ArcStepRadians = System.Math.PI / 36;

    // Wheel zooms stretch the cached trail until the wheel has been still this long.
    private static readonly TimeSpan ZoomSettle = TimeSpan.FromMilliseconds(150);

    private readonly PlateView view;
    private readonly Timer timer;
    private readonly Timer settleTimer;
    private readonly Stopwatch sinceZoom = new();
    private readonly CutSimulationPlayback playback = new();

    // What decides the heat image's pixels; the image is recolored only when this changes.
    private readonly record struct HeatImageContent(PlateHeatSimulation Heat, TimeSpan Time, HeatView Mode, float Scale);

    private PlateHeatSimulation heat;
    private HeatView heatMode;
    private float heatScale = 1;

    /// <summary>The unit heat readings and the scale show in; the heat model works in °C.</summary>
    public TemperatureUnit TemperatureUnit { get; set; } = TemperatureUnit.Celsius;
    private Bitmap heatImage;
    private int[] heatPixels = [];
    private HeatImageContent? heatImageContent;

    // The finished trail, rendered once at the scale it was built for, so panning and playback
    // only blit it and draw the moves since. Null when the whole timeline would be too large an
    // image (zoomed in), where each paint draws only the moves on screen.
    private Bitmap trail;
    private RectangleF trailRect;
    private float trailScale;
    private PointF trailPhase;
    private int trailCount;
    private float seenScale;

    public CutSimulationOverlay(PlateView view)
    {
        this.view = view;
        timer = new Timer { Interval = 30 };
        timer.Tick += (_, _) => Tick();
        settleTimer = new Timer { Interval = (int)ZoomSettle.TotalMilliseconds + 10 };
        settleTimer.Tick += (_, _) =>
        {
            settleTimer.Stop();
            view.Invalidate();
        };
        // The timer runs while the playhead plays, which stops itself at the end.
        playback.Changed += (_, _) =>
        {
            if (timer.Enabled != playback.IsPlaying)
                timer.Enabled = playback.IsPlaying;
        };
    }

    /// <summary>Raised when the playhead, play state or timeline changes.</summary>
    public event EventHandler Changed
    {
        add => playback.Changed += value;
        remove => playback.Changed -= value;
    }

    /// <summary>The playhead the simulator steps; each change through this overlay also redraws.</summary>
    public CutSimulationPlayback Playback => playback;

    public CutSimulation Simulation => playback.Simulation;
    public bool IsActive => playback.IsActive;
    public bool IsPlaying => playback.IsPlaying;

    public double Speed
    {
        get => playback.Speed;
        set => playback.Speed = value;
    }

    public TimeSpan Time
    {
        get => playback.Time;
        set
        {
            if (playback.Simulation == null)
                return;
            playback.Time = value;
            view.Invalidate();
        }
    }

    /// <summary>
    /// Shows <paramref name="value"/>, keeping the torch where it was when the moves are the same
    /// (new rates or acceleration only retime them), else keeping the playhead's time.
    /// </summary>
    public void Load(CutSimulation value)
    {
        ResetTrail();
        SetHeat(null);
        playback.Load(value);
        view.Invalidate();
    }

    /// <summary>The heat model shown under the trail, run along with the playhead; null for none.</summary>
    public PlateHeatSimulation Heat => heat;

    /// <summary>How many times the heat image has been recolored, for tests.</summary>
    internal int HeatRecolorCount { get; private set; }

    private void SetHeat(PlateHeatSimulation value)
    {
        heat = value;
        heatImageContent = null;
    }

    /// <summary>Brings the heat model to <paramref name="time"/>. False when there is none.</summary>
    public bool AdvanceHeat(TimeSpan time)
    {
        if (heat == null)
            return false;
        heat.AdvanceTo(time);
        return true;
    }

    private string heatNotice;

    /// <summary>
    /// Why the heat layer is missing while one is asked for, such as a nest with no thickness;
    /// shown on the plate where the scale would be. Null for none.
    /// </summary>
    public string HeatNotice
    {
        get => heatNotice;
        set
        {
            if (heatNotice == value)
                return;
            heatNotice = value;
            view.Invalidate();
        }
    }

    /// <summary>True while <see cref="HeatNotice"/> is drawn in place of the heat layer.</summary>
    public bool ShowsHeatNotice =>
        !string.IsNullOrEmpty(heatNotice) && heat == null && heatMode != HeatView.Off && Simulation is { Steps.Count: > 0 };

    public HeatView HeatMode
    {
        get => heatMode;
        set
        {
            heatMode = value;
            view.Invalidate();
        }
    }

    /// <summary>
    /// Shows <paramref name="value"/> (built on the loaded timeline) on a
    /// <see cref="HeatColorScale"/> reaching <paramref name="scale"/> kelvin.
    /// </summary>
    public void LoadHeat(PlateHeatSimulation value, float scale)
    {
        SetHeat(value);
        heatScale = System.Math.Max(HeatColorScale.MinTop, scale);
        view.Invalidate();
    }

    public void Play()
    {
        playback.Play();
        view.Invalidate();
    }

    public void Pause() => playback.Pause();

    /// <summary>Runs <paramref name="action"/> on the playhead, then redraws.</summary>
    public void Step(Action<CutSimulationPlayback> action)
    {
        action(playback);
        view.Invalidate();
    }

    public void Clear()
    {
        playback.Clear();
        ResetTrail();
        SetHeat(null);
        heatNotice = null;
        view.Invalidate();
    }

    private void Tick()
    {
        playback.Advance();
        RequestFrame();
    }

    // When a whole-view repaint was last asked for. Paints do not count: a mouse move's
    // ruler-only paint advances the playhead without redrawing the plate.
    private long frameRequestedAt;

    private void RequestFrame()
    {
        frameRequestedAt = Environment.TickCount64;
        view.Invalidate();
    }

    /// <summary>
    /// Repaints a playing simulation that has gone a frame without one. WM_TIMER is only
    /// delivered when no input is pending, so a moving mouse starves the playback timer;
    /// the view calls this on input to keep frames coming, and paints advance the playhead.
    /// </summary>
    public void KeepPlaying()
    {
        if (IsPlaying && Environment.TickCount64 - frameRequestedAt >= timer.Interval)
            RequestFrame();
    }

    /// <summary>True for a part the torch has not started yet.</summary>
    public bool IsPartPending(int partIndex) => playback.IsPartPending(partIndex);

    public void Draw(Graphics graphics)
    {
        if (Simulation == null || Simulation.Steps.Count == 0)
            return;
        // Paints advance too: WM_TIMER is only delivered when no paint is pending, so a pan's
        // stream of repaints starves the timer.
        if (IsPlaying)
            playback.Advance();

        var state = graphics.Save();
        try
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var dpi = view.DeviceDpi / 96f;
            var time = playback.Time;
            var index = Simulation.IndexAt(time);
            var finished = System.Math.Clamp(index, 0, Simulation.Steps.Count);
            using var pens = new TrailPens(dpi);

            DrawHeat(graphics, time);
            DrawTrail(graphics, pens, finished);

            if (index >= Simulation.Steps.Count)
            {
                DrawHead(graphics, Simulation.Steps[^1].End, null, 0, dpi);
                return;
            }

            var step = Simulation.Steps[index];
            var fraction = Simulation.FractionAt(index, time);
            var partial = Points(step, fraction);
            if (partial.Length > 1)
            {
                switch (step.Kind)
                {
                    case CutSimulationStepKind.Rapid when !step.IsArc:
                        DrawRapid(graphics, pens.RapidOf(step), partial[0], partial[^1], graphics.VisibleClipBounds);
                        break;
                    case CutSimulationStepKind.Rapid:
                        graphics.DrawLines(pens.RapidOf(step), partial);
                        break;
                    case CutSimulationStepKind.Scribe:
                        graphics.DrawLines(pens.Scribe, partial);
                        break;
                    case CutSimulationStepKind.Cut:
                        graphics.DrawLines(pens.Glow, partial);
                        graphics.DrawLines(pens.Cut, partial);
                        break;
                }
            }

            DrawHead(graphics, step.PointAt(fraction), step.Kind, fraction, dpi);
        }
        finally
        {
            graphics.Restore(state);
        }
    }

    private void DrawTrail(Graphics graphics, TrailPens pens, int finished)
    {
        var scale = view.ViewScale;
        if (scale != seenScale)
        {
            seenScale = scale;
            sinceZoom.Restart();
            settleTimer.Stop();
            settleTimer.Start();
        }

        var visible = graphics.VisibleClipBounds;
        visible.Inflate(pens.Glow.Width, pens.Glow.Width);

        // Mid-zoom: stretch the old image rather than re-render on every wheel notch.
        if (trail != null && trailScale != scale && sinceZoom.Elapsed < ZoomSettle && finished >= trailCount)
        {
            var k = scale / trailScale;
            graphics.InterpolationMode = InterpolationMode.Bilinear;
            graphics.DrawImage(trail, new RectangleF(trailRect.X * k, trailRect.Y * k, trailRect.Width * k, trailRect.Height * k));
            DrawSteps(graphics, pens, trailCount, finished, visible);
            return;
        }

        // Keep image pixels on device pixels so the blit is exact.
        PointF phase;
        using (var transform = graphics.Transform)
            phase = new PointF(Fraction(transform.OffsetX), Fraction(transform.OffsetY));

        if (trail == null || trailScale != scale || phase != trailPhase || finished < trailCount)
            RebuildTrail(scale, phase);

        if (trail == null)
        {
            DrawSteps(graphics, pens, 0, finished, visible);
            return;
        }

        if (finished > trailCount)
        {
            using var image = Graphics.FromImage(trail);
            image.SmoothingMode = SmoothingMode.AntiAlias;
            image.TranslateTransform(-trailRect.X, -trailRect.Y);
            DrawSteps(image, pens, trailCount, finished, null);
            trailCount = finished;
        }

        graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
        graphics.PixelOffsetMode = PixelOffsetMode.Half;
        graphics.DrawImage(trail, trailRect, new RectangleF(0, 0, trail.Width, trail.Height), GraphicsUnit.Pixel);
    }

    private static float Fraction(float value) => value - (float)System.Math.Floor(value);

    // One image pixel per model cell, stretched over the plate with smoothing.
    private void DrawHeat(Graphics graphics, TimeSpan time)
    {
        if (heat == null || heatMode == HeatView.Off || !AdvanceHeat(time))
            return;

        UpdateHeatImage();

        var columns = heat.Columns;
        var rows = heat.Rows;
        var topLeft = view.PointWorldToGraph(new Vector(heat.OriginX, heat.OriginY + rows * heat.CellSize));
        var bottomRight = view.PointWorldToGraph(new Vector(heat.OriginX + columns * heat.CellSize, heat.OriginY));
        var destination = RectangleF.FromLTRB(
            System.Math.Min(topLeft.X, bottomRight.X), System.Math.Min(topLeft.Y, bottomRight.Y),
            System.Math.Max(topLeft.X, bottomRight.X), System.Math.Max(topLeft.Y, bottomRight.Y));

        var state = graphics.Save();
        try
        {
            graphics.InterpolationMode = InterpolationMode.Bilinear;
            graphics.PixelOffsetMode = PixelOffsetMode.Half;
            using var attributes = new ImageAttributes();
            attributes.SetWrapMode(WrapMode.TileFlipXY);
            graphics.DrawImage(heatImage,
                new[] { destination.Location, new PointF(destination.Right, destination.Top), new PointF(destination.Left, destination.Bottom) },
                new RectangleF(0, 0, columns, rows), GraphicsUnit.Pixel, attributes);
        }
        finally
        {
            graphics.Restore(state);
        }
    }

    // Brings the image up to date with the heat model; a repaint with nothing new keeps it.
    private void UpdateHeatImage()
    {
        // Premultiplied pixels draw several times faster, which a fine grid needs.
        if (heatImage == null || heatImage.Width != heat.Columns || heatImage.Height != heat.Rows)
        {
            heatImage?.Dispose();
            heatImage = new Bitmap(heat.Columns, heat.Rows, PixelFormat.Format32bppPArgb);
            heatPixels = new int[heat.Columns * heat.Rows];
            heatImageContent = null;
        }

        var content = new HeatImageContent(heat, heat.Time, heatMode, heatScale);
        if (heatImageContent == content)
            return;

        RecolorHeatImage();
        heatImageContent = content;
    }

    private void RecolorHeatImage()
    {
        HeatRecolorCount++;
        var values = heatMode == HeatView.Peak ? heat.Peaks : heat.Temperatures;
        var columns = heat.Columns;
        var rows = heat.Rows;
        for (var row = 0; row < rows; row++)
        {
            // Image rows run down the screen; model rows run up the plate.
            var line = (rows - 1 - row) * columns;
            for (var column = 0; column < columns; column++)
            {
                var cell = row * columns + column;
                heatPixels[line + column] = heat.IsRemoved(cell) ? 0 : PremultipliedHeatColor(HeatColorScale.Fraction(values[cell], heatScale));
            }
        }

        var data = heatImage.LockBits(new Rectangle(0, 0, columns, rows), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try
        {
            System.Runtime.InteropServices.Marshal.Copy(heatPixels, 0, data.Scan0, heatPixels.Length);
        }
        finally
        {
            heatImage.UnlockBits(data);
        }
    }

    /// <summary>True while the heat layer is drawn, so the cursor reading applies.</summary>
    public bool ShowsHeat => heat != null && heatMode != HeatView.Off && Simulation is { Steps.Count: > 0 };

    /// <summary>
    /// The one gray every part is filled with while the heat layer shows. The layer is translucent
    /// where it is cool, so drawing colors under it would shift its hues (a green part under cool
    /// cyan reads as the scale's warm middle). The gray stands apart from the sheet in
    /// <paramref name="layoutFill"/>, so holes and dropped slugs still show.
    /// </summary>
    internal static Color HeatPartFill(Color layoutFill)
    {
        var luma = (int)(0.299f * layoutFill.R + 0.587f * layoutFill.G + 0.114f * layoutFill.B);
        var gray = luma >= 128 ? luma - 60 : luma + 60;
        return Color.FromArgb(gray, gray, gray);
    }

    // While playing, the reading would change every frame, too fast to read; it refreshes at
    // most this often unless the cursor moves to another cell.
    private const long ReadingIntervalMs = 1000;
    private int readingCell = -1;
    private long readingAt;
    private string readingText;

    /// <summary>
    /// Draws the heat layer's value under <paramref name="cursor"/> (control pixels) just below
    /// it; nothing off the plate or where material fell away. Call after <see cref="Draw"/>.
    /// </summary>
    public void DrawHeatReading(Graphics graphics, Point cursor, Font font)
    {
        if (!ShowsHeat)
            return;
        var cell = heat.CellAt(view.PointControlToWorld(cursor));
        if (cell < 0 || heat.IsRemoved(cell))
        {
            readingCell = -1;
            return;
        }

        var now = Environment.TickCount64;
        if (cell != readingCell || !IsPlaying || now - readingAt >= ReadingIntervalMs)
        {
            var values = heatMode == HeatView.Peak ? heat.Peaks : heat.Temperatures;
            var reading = TemperatureRise.Format(values[cell], TemperatureUnit);
            readingText = heatMode == HeatView.Peak ? $"Peak +{reading}" : $"+{reading}";
            readingCell = cell;
            readingAt = now;
        }

        var state = graphics.Save();
        try
        {
            graphics.ResetTransform();
            graphics.SmoothingMode = SmoothingMode.HighSpeed;
            var size = graphics.MeasureString(readingText, font);
            var width = size.Width + 6;
            var height = size.Height + 4;
            var client = view.ClientSize;
            var x = System.Math.Clamp(cursor.X - width / 2, 0, System.Math.Max(0, client.Width - width - 1));
            var y = cursor.Y + 22f * view.DeviceDpi / 96f;
            if (y + height > client.Height)
                y = cursor.Y - height - 6;

            var rect = new RectangleF(x, y, width, height);
            using (var background = new SolidBrush(Color.FromArgb(230, Color.White)))
                graphics.FillRectangle(background, rect);
            graphics.DrawRectangle(Pens.DimGray, rect.X, rect.Y, rect.Width, rect.Height);
            graphics.DrawString(readingText, font, Brushes.Black, x + 3, y + 2);
        }
        finally
        {
            graphics.Restore(state);
        }
    }

    /// <summary>
    /// Draws the color scale down the view's right edge, labeled in degrees above ambient;
    /// nothing in a view too small to hold it. Call after <see cref="Draw"/>.
    /// </summary>
    public void DrawHeatScale(Graphics graphics, Font font)
    {
        if (!ShowsHeat)
        {
            DrawHeatNotice(graphics, font);
            return;
        }

        var dpi = view.DeviceDpi / 96f;
        var margin = 8 * dpi;
        var pad = 6 * dpi;
        var barWidth = 14 * dpi;
        var tick = 4 * dpi;
        var line = font.GetHeight(graphics);
        var title = heatMode == HeatView.Peak ? "Peak rise" : "Rise";
        var ticks = HeatColorScale.Ticks(heatScale);
        var symbol = TemperatureRise.Symbol(TemperatureUnit);
        string Label(float rise)
        {
            var shown = TemperatureRise.FromCelsius(rise, TemperatureUnit);
            return rise >= heatScale ? $"{shown:0}+ {symbol}" : $"{shown:0} {symbol}";
        }

        var state = graphics.Save();
        try
        {
            graphics.ResetTransform();
            graphics.SmoothingMode = SmoothingMode.HighSpeed;

            var labelWidth = 0f;
            foreach (var rise in ticks)
                labelWidth = System.Math.Max(labelWidth, graphics.MeasureString(Label(rise), font).Width);
            var width = System.Math.Max(graphics.MeasureString(title, font).Width, barWidth + tick + labelWidth) + 2 * pad;
            var client = view.ClientSize;
            // Half a line above and below the bar holds the end labels.
            var barHeight = System.Math.Min(260 * dpi, client.Height - 2 * (margin + pad) - 2 * line);
            if (barHeight < 80 * dpi || width + 2 * margin > client.Width)
                return;

            var panel = new RectangleF(client.Width - margin - width, margin, width, barHeight + 2 * line + 2 * pad);
            using (var background = new SolidBrush(Color.FromArgb(230, Color.White)))
                graphics.FillRectangle(background, panel);
            graphics.DrawRectangle(Pens.DimGray, panel.X, panel.Y, panel.Width, panel.Height);
            graphics.DrawString(title, font, Brushes.Black, panel.X + pad, panel.Y + pad);

            var left = panel.X + pad;
            var top = panel.Y + pad + 1.5f * line;
            var rows = (int)barHeight;
            using (var brush = new SolidBrush(Color.Black))
            {
                for (var row = 0; row < rows; row++)
                {
                    // The same translucent colors as the map, over the panel's white.
                    brush.Color = Color.FromArgb(HeatColor(1 - (float)row / (rows - 1)));
                    graphics.FillRectangle(brush, left, top + row, barWidth, 1);
                }
            }
            graphics.DrawRectangle(Pens.DimGray, left, top, barWidth, rows);

            foreach (var rise in ticks)
            {
                var y = top + rows * (1 - HeatColorScale.Fraction(rise, heatScale));
                graphics.DrawLine(Pens.DimGray, left + barWidth, y, left + barWidth + tick, y);
                graphics.DrawString(Label(rise), font, Brushes.Black, left + barWidth + tick, y - line / 2);
            }
        }
        finally
        {
            graphics.Restore(state);
        }
    }

    // An amber warning box where the scale would be, so a missing layer is not mistaken for a cool sheet.
    private void DrawHeatNotice(Graphics graphics, Font font)
    {
        if (!ShowsHeatNotice)
            return;

        var dpi = view.DeviceDpi / 96f;
        var margin = 8 * dpi;
        var pad = 8 * dpi;
        var client = view.ClientSize;
        var maxWidth = System.Math.Min(260 * dpi, client.Width - 2 * margin - 2 * pad);
        if (maxWidth < 60 * dpi)
            return;

        var state = graphics.Save();
        try
        {
            graphics.ResetTransform();
            graphics.SmoothingMode = SmoothingMode.HighSpeed;
            using var bold = new Font(font, FontStyle.Bold);
            const string title = "No heat map";
            var titleSize = graphics.MeasureString(title, bold);
            var textSize = graphics.MeasureString(heatNotice, font, (int)maxWidth);
            var width = System.Math.Max(titleSize.Width, textSize.Width) + 2 * pad;
            var panel = new RectangleF(client.Width - margin - width, margin, width,
                titleSize.Height + textSize.Height + 2 * pad);
            using (var background = new SolidBrush(HeatNoticeBack))
                graphics.FillRectangle(background, panel);
            using (var border = new Pen(HeatNoticeBorder, System.Math.Max(1, 2 * dpi)))
                graphics.DrawRectangle(border, panel.X, panel.Y, panel.Width, panel.Height);
            graphics.DrawString(title, bold, Brushes.Black, panel.X + pad, panel.Y + pad);
            graphics.DrawString(heatNotice, font, Brushes.Black,
                new RectangleF(panel.X + pad, panel.Y + pad + titleSize.Height, textSize.Width + 1, textSize.Height));
        }
        finally
        {
            graphics.Restore(state);
        }
    }

    internal static readonly Color HeatNoticeBack = Color.FromArgb(245, 255, 236, 179);
    internal static readonly Color HeatNoticeBorder = Color.FromArgb(230, 140, 0);

    private static readonly (float At, Color Color)[] HeatStops =
    {
        (0f, Color.FromArgb(40, 60, 200)),
        (0.3f, Color.FromArgb(0, 190, 200)),
        (0.55f, Color.FromArgb(240, 220, 0)),
        (0.8f, Color.FromArgb(255, 110, 0)),
        (1f, Color.FromArgb(220, 0, 0)),
    };

    // HeatColor premultiplied, in steps too fine to see: working it out per cell is too slow
    // for a fine grid redrawn every frame.
    private const int HeatShades = 1024;

    private static readonly int[] Shades = BuildShades();

    private static int PremultipliedHeatColor(float fraction) =>
        fraction > 0 ? Shades[(int)(System.Math.Min(1f, fraction) * (HeatShades - 1))] : 0;

    private static int[] BuildShades()
    {
        var shades = new int[HeatShades];
        for (var i = 0; i < HeatShades; i++)
        {
            var color = Color.FromArgb(HeatColor((float)i / (HeatShades - 1)));
            shades[i] = Color.FromArgb(color.A, color.R * color.A / 255, color.G * color.A / 255,
                color.B * color.A / 255).ToArgb();
        }
        return shades;
    }

    // Cool cells fade out so the plate shows through; hotter ones turn opaque and red.
    internal static int HeatColor(float fraction)
    {
        if (!(fraction > 0.03f))
            return 0;
        var t = System.Math.Min(1f, fraction);
        var i = 1;
        while (i < HeatStops.Length - 1 && t > HeatStops[i].At)
            i++;
        var (fromAt, from) = HeatStops[i - 1];
        var (toAt, to) = HeatStops[i];
        var k = (t - fromAt) / (toAt - fromAt);
        var alpha = (int)(255 * System.Math.Min(0.8f, 0.2f + t));
        return Color.FromArgb(alpha,
            (int)(from.R + (to.R - from.R) * k),
            (int)(from.G + (to.G - from.G) * k),
            (int)(from.B + (to.B - from.B) * k)).ToArgb();
    }

    private void RebuildTrail(float scale, PointF phase)
    {
        ResetTrail();
        trailScale = scale;
        trailPhase = phase;

        var bounds = RectangleF.Empty;
        foreach (var step in Simulation.Steps)
        {
            if (step.Kind != CutSimulationStepKind.Pierce)
                bounds = bounds.IsEmpty ? StepBounds(step) : RectangleF.Union(bounds, StepBounds(step));
        }
        if (bounds.IsEmpty)
            return;

        // The view's pens are a few pixels wide; pad so the glow is not cut off at the edge.
        var pad = 12 * view.DeviceDpi / 96f;
        var x = (float)System.Math.Floor(bounds.Left - pad) - phase.X;
        var y = (float)System.Math.Floor(bounds.Top - pad) - phase.Y;
        var width = (int)System.Math.Ceiling(bounds.Right + pad - x);
        var height = (int)System.Math.Ceiling(bounds.Bottom + pad - y);
        var budget = System.Math.Max(2L * view.Width * view.Height, 2_000_000L);
        if (width <= 0 || height <= 0 || (long)width * height > budget)
            return;

        trail = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        trailRect = new RectangleF(x, y, width, height);
    }

    // Draws finished steps [from, to). With a clip, steps off it are skipped and straight
    // rapids are trimmed to it: a dashed pen's cost grows with the length it strokes.
    private void DrawSteps(Graphics graphics, TrailPens pens, int from, int to, RectangleF? clip)
    {
        using var cuts = new GraphicsPath();
        using var scribes = new GraphicsPath();
        using var travel = new GraphicsPath();
        using var raisedTravel = new GraphicsPath();
        int lastCut = -2, lastScribe = -2, lastTravel = -2, lastRaised = -2;
        var smoothing = graphics.SmoothingMode;
        graphics.SmoothingMode = SmoothingMode.HighSpeed;

        for (var i = from; i < to; i++)
        {
            var step = Simulation.Steps[i];
            if (step.Kind == CutSimulationStepKind.Pierce)
                continue;

            if (step.Kind == CutSimulationStepKind.Rapid && !step.IsArc)
            {
                DrawRapid(graphics, pens.RapidOf(step), view.PointWorldToGraph(step.Start), view.PointWorldToGraph(step.End), clip);
                continue;
            }

            if (clip is { } visible && !StepBounds(step).IntersectsWith(visible))
                continue;

            switch (step.Kind)
            {
                case CutSimulationStepKind.Cut:
                    AddStep(cuts, step, i, ref lastCut);
                    break;
                case CutSimulationStepKind.Scribe:
                    AddStep(scribes, step, i, ref lastScribe);
                    break;
                case CutSimulationStepKind.Rapid when step.HeadRaised:
                    AddStep(raisedTravel, step, i, ref lastRaised);
                    break;
                default:
                    AddStep(travel, step, i, ref lastTravel);
                    break;
            }
        }

        graphics.SmoothingMode = smoothing;
        Stroke(graphics, pens.Rapid, travel);
        Stroke(graphics, pens.RaisedRapid, raisedTravel);
        Stroke(graphics, pens.Glow, cuts);
        Stroke(graphics, pens.Cut, cuts);
        Stroke(graphics, pens.Scribe, scribes);
    }

    // GDI+ reports a figure it cannot stroke as "Out of memory". AddStep keeps out the one kind
    // known to do that; anything else it rejects is left undrawn rather than failing the paint.
    private static void Stroke(Graphics graphics, Pen pen, GraphicsPath path)
    {
        if (path.PointCount == 0)
            return;
        try
        {
            graphics.DrawPath(pen, path);
        }
        catch (Exception e) when (e is OutOfMemoryException or ArgumentException or OverflowException)
        {
            Debug.WriteLine($"Cut simulation trail not drawn: {e.Message}");
        }
    }

    // A dashed pen's cost grows with the length it strokes, so a rapid is trimmed to the clip:
    // zoomed in, a whole one can be millions of pixels long and stall the paint.
    private static void DrawRapid(Graphics graphics, Pen pen, PointF a, PointF b, RectangleF? clip)
    {
        var skipped = 0f;
        if (clip is { } rect && !ClipLine(ref a, ref b, rect, out skipped))
            return;
        // Keep the dash pattern fixed to the line while it pans; DashStyle.Dash repeats every 4
        // widths, DashDot every 6.
        pen.DashOffset = skipped / pen.Width % (pen.DashStyle == DashStyle.DashDot ? 6 : 4);
        graphics.DrawLine(pen, a, b);
        pen.DashOffset = 0;
    }

    // An arc bulging less than this many pixels from its chord is drawn as the chord. It looks the
    // same, and GDI+ fails ("Out of memory") stroking a figure that is only an arc a few
    // hundredths of a pixel long: small text zoomed out, drawn a step at a time during playback.
    internal const float MinArcSag = 0.1f;

    // How far the arc bulges from its chord; always less than its length.
    private static double ArcSag(float radius, double sweep) =>
        radius * (1 - System.Math.Cos(System.Math.Min(System.Math.Abs(sweep), System.Math.Tau) / 2));

    // Consecutive moves join into one figure; arcs go in as GDI+ arcs, which flatten to the size
    // they are drawn at.
    private void AddStep(GraphicsPath path, CutSimulationStep step, int index, ref int last)
    {
        if (last != index - 1)
            path.StartFigure();
        last = index;

        if (step.IsArc)
        {
            var center = view.PointWorldToGraph(step.Center);
            var radius = view.LengthWorldToGui(step.Radius);
            if (ArcSag(radius, step.Sweep) >= MinArcSag)
            {
                // Graph y points down, so world angles flip sign.
                path.AddArc(center.X - radius, center.Y - radius, radius * 2, radius * 2,
                    (float)-Angle.ToDegrees(step.StartAngle), (float)-Angle.ToDegrees(step.Sweep));
                return;
            }
        }
        path.AddLine(view.PointWorldToGraph(step.Start), view.PointWorldToGraph(step.End));
    }

    // Graph-space bounds; an arc's whole circle stands in for the arc.
    private RectangleF StepBounds(CutSimulationStep step)
    {
        if (step.IsArc)
        {
            var center = view.PointWorldToGraph(step.Center);
            var radius = view.LengthWorldToGui(step.Radius);
            return new RectangleF(center.X - radius, center.Y - radius, radius * 2, radius * 2);
        }
        var a = view.PointWorldToGraph(step.Start);
        var b = view.PointWorldToGraph(step.End);
        return RectangleF.FromLTRB(System.Math.Min(a.X, b.X), System.Math.Min(a.Y, b.Y), System.Math.Max(a.X, b.X), System.Math.Max(a.Y, b.Y));
    }

    // Liang-Barsky: trims a..b to the rectangle; skipped is the distance trimmed from a.
    private static bool ClipLine(ref PointF a, ref PointF b, RectangleF rect, out float skipped)
    {
        skipped = 0;
        float dx = b.X - a.X, dy = b.Y - a.Y;
        float t0 = 0, t1 = 1;
        if (!Clip(-dx, a.X - rect.Left, ref t0, ref t1) || !Clip(dx, rect.Right - a.X, ref t0, ref t1)
            || !Clip(-dy, a.Y - rect.Top, ref t0, ref t1) || !Clip(dy, rect.Bottom - a.Y, ref t0, ref t1))
            return false;

        var start = a;
        a = new PointF(start.X + t0 * dx, start.Y + t0 * dy);
        b = new PointF(start.X + t1 * dx, start.Y + t1 * dy);
        skipped = t0 * (float)System.Math.Sqrt(dx * dx + dy * dy);
        return true;

        static bool Clip(float p, float q, ref float t0, ref float t1)
        {
            if (p == 0)
                return q >= 0;
            var t = q / p;
            if (p < 0)
            {
                if (t > t1)
                    return false;
                if (t > t0)
                    t0 = t;
            }
            else
            {
                if (t < t0)
                    return false;
                if (t < t1)
                    t1 = t;
            }
            return true;
        }
    }

    private void DrawHead(Graphics graphics, Vector location, CutSimulationStepKind? kind, double fraction, float dpi)
    {
        var center = view.PointWorldToGraph(location);
        var color = kind switch
        {
            CutSimulationStepKind.Cut or CutSimulationStepKind.Pierce => Color.OrangeRed,
            CutSimulationStepKind.Scribe => Color.MediumOrchid,
            _ => Color.DodgerBlue,
        };

        if (kind == CutSimulationStepKind.Pierce)
        {
            var ring = (4 + 14 * (float)fraction) * dpi;
            using var piercePen = new Pen(Color.FromArgb((int)(255 * (1 - fraction)), Color.Gold), 2 * dpi);
            graphics.DrawEllipse(piercePen, center.X - ring, center.Y - ring, ring * 2, ring * 2);
        }

        if (kind is CutSimulationStepKind.Cut or CutSimulationStepKind.Pierce)
        {
            var glow = 9 * dpi;
            using var glowBrush = new SolidBrush(Color.FromArgb(90, Color.Orange));
            graphics.FillEllipse(glowBrush, center.X - glow, center.Y - glow, glow * 2, glow * 2);
        }

        var radius = 5 * dpi;
        using var halo = new Pen(Color.White, 3 * dpi);
        using var pen = new Pen(color, 1.5f * dpi);
        graphics.DrawEllipse(halo, center.X - radius, center.Y - radius, radius * 2, radius * 2);
        graphics.DrawEllipse(pen, center.X - radius, center.Y - radius, radius * 2, radius * 2);
        graphics.DrawLine(pen, center.X - radius * 1.8f, center.Y, center.X + radius * 1.8f, center.Y);
        graphics.DrawLine(pen, center.X, center.Y - radius * 1.8f, center.X, center.Y + radius * 1.8f);
    }

    private PointF[] Points(CutSimulationStep step, double fraction)
    {
        if (!step.IsArc)
            return new[] { view.PointWorldToGraph(step.Start), view.PointWorldToGraph(step.PointAt(fraction)) };

        var segments = System.Math.Max(1, (int)System.Math.Ceiling(System.Math.Abs(step.Sweep * fraction) / ArcStepRadians));
        var points = new List<PointF>(segments + 1);
        for (var i = 0; i <= segments; i++)
            points.Add(view.PointWorldToGraph(step.PointAt(fraction * i / segments)));
        return points.ToArray();
    }

    private void ResetTrail()
    {
        trail?.Dispose();
        trail = null;
        trailCount = 0;
    }

    public void Dispose()
    {
        timer.Dispose();
        settleTimer.Dispose();
        ResetTrail();
        heatImage?.Dispose();
    }

    private sealed class TrailPens(float dpi) : IDisposable
    {
        public Pen Rapid { get; } = new(Color.FromArgb(150, 70, 150, 255), 1 * dpi) { DashStyle = DashStyle.Dash };

        // Travel made with the head raised (CutSimulationStep.HeadRaised): bolder, green and
        // dash-dotted so it stands out from head-down travel.
        public Pen RaisedRapid { get; } = new(Color.FromArgb(220, 0, 170, 110), 2 * dpi) { DashStyle = DashStyle.DashDot };

        public Pen RapidOf(CutSimulationStep step) => step.HeadRaised ? RaisedRapid : Rapid;
        public Pen Glow { get; } = new(Color.FromArgb(70, 255, 140, 0), 6 * dpi) { LineJoin = LineJoin.Round };
        public Pen Cut { get; } = new(Color.OrangeRed, 2 * dpi) { LineJoin = LineJoin.Round };
        public Pen Scribe { get; } = new(Color.MediumOrchid, 1.5f * dpi);

        public void Dispose()
        {
            Rapid.Dispose();
            RaisedRapid.Dispose();
            Glow.Dispose();
            Cut.Dispose();
            Scribe.Dispose();
        }
    }
}
