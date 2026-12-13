using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using OpenNest.Forms;

namespace OpenNest.Controls;

/// <summary>
/// A thin bar splitting a cut time by kind of motion, in <see cref="CutTimeReport.Kinds"/>' order
/// and colors. The breakdown table beside it carries the names and figures; pointing at a segment
/// shows its own.
/// </summary>
public sealed class TimeSplitBar : Control
{
    private const int Gap = 2;

    private readonly ToolTip toolTip = new();
    private readonly List<(Rectangle Bounds, int Kind)> segments = new();
    private CutTimeReport report;
    private int hovered = -1;

    public TimeSplitBar()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Height = 14;
        AccessibleRole = AccessibleRole.Graphic;
        AccessibleName = "Time by kind of motion";
    }

    /// <summary>The color <see cref="CutTimeReport.Kinds"/> gives <paramref name="kind"/>.</summary>
    internal static Color ColorOf(int kind) =>
        Color.FromArgb(unchecked((int)0xFF000000) | CutTimeReport.Kinds[kind].Color);

    public void SetReport(CutTimeReport value)
    {
        report = value;
        LayOut();
        Invalidate();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        LayOut();
    }

    // Each kind's share of the width, less the gap before the next, at least a pixel wide.
    private void LayOut()
    {
        segments.Clear();
        hovered = -1;
        toolTip.Hide(this);
        if (report == null || report.CutTime <= TimeSpan.Zero)
            return;
        var before = TimeSpan.Zero;
        for (var kind = 0; kind < report.KindTimes.Count; kind++)
        {
            var time = report.KindTimes[kind];
            if (time <= TimeSpan.Zero)
                continue;
            var left = (int)System.Math.Round(before / report.CutTime * (Width + Gap));
            before += time;
            var right = (int)System.Math.Round(before / report.CutTime * (Width + Gap)) - Gap;
            segments.Add((new Rectangle(left, 0, System.Math.Max(1, right - left), Height), kind));
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (segments.Count == 0)
        {
            e.Graphics.FillRectangle(SystemBrushes.ControlLight, ClientRectangle);
            return;
        }
        foreach (var (bounds, kind) in segments)
        {
            using var brush = new SolidBrush(ColorOf(kind));
            e.Graphics.FillRectangle(brush, bounds);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        // A gap belongs to the segment before it, so thin segments stay easy to hit.
        var index = segments.FindLastIndex(s => e.X >= s.Bounds.Left);
        if (index == hovered)
            return;
        hovered = index;
        if (index < 0)
            toolTip.Hide(this);
        else
            toolTip.Show(report.KindText(segments[index].Kind), this, e.X + 12, Height + 4);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        hovered = -1;
        toolTip.Hide(this);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            toolTip.Dispose();
        base.Dispose(disposing);
    }
}
