using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;
using OpenNest.Controls;
using OpenNest.CutOffs;
using OpenNest.Desktop.Interaction;
using OpenNest.Desktop.Rendering;
using OpenNest.Geometry;
using OpenNest.Math;
using OpenNest.Undo;

namespace OpenNest.Actions
{
    /// <summary>
    /// Tools &gt; Dimension: temporary measurements of the plate's lines, arcs and circles (see
    /// <see cref="DimensionTool"/>). The action only forwards the pointer to the shared tool and
    /// draws what it shows; it never edits the plate, and its dimensions end with it.
    /// </summary>
    [DisplayName("Dimension")]
    public class ActionDimension : Action
    {
        private static readonly Color PreviewColor = PlateDimensionColors.Preview;
        private static readonly Color PlacedColor = PlateDimensionColors.Placed;
        private const float SnapMarkPixels = 4;

        private readonly DimensionTool tool;
        private DimensionPainter painter;
        private string shownHint;
        private bool movesDimension;

        public ActionDimension(PlateView plateView)
            : base(plateView)
        {
            tool = new DimensionTool(new Host(plateView)) { MeasureLabel = MeasureLabel };
            ConnectEvents();
        }

        /// <summary>The shared tool this action drives.</summary>
        internal DimensionTool Tool => tool;

        public override string Hint => tool.Hint;

        // Dimensioning only measures, so the selection waits for the Select it returns to.
        public override bool KeepsSelection => true;

        public override void ConnectEvents()
        {
            plateView.MouseMove += OnMouseMove;
            plateView.MouseDown += OnMouseDown;
            plateView.MouseUp += OnMouseUp;
            plateView.MouseCaptureChanged += OnMouseCaptureChanged;
            plateView.KeyDown += OnKeyDown;
            plateView.Paint += OnPaint;
            tool.HintChanged += OnHintChanged;
            tool.Activate();
            shownHint = tool.Hint;
        }

        public override void DisconnectEvents()
        {
            plateView.MouseMove -= OnMouseMove;
            plateView.MouseDown -= OnMouseDown;
            plateView.MouseUp -= OnMouseUp;
            plateView.MouseCaptureChanged -= OnMouseCaptureChanged;
            plateView.KeyDown -= OnKeyDown;
            plateView.Paint -= OnPaint;
            tool.HintChanged -= OnHintChanged;
            tool.Deactivate();
            painter?.Dispose();
            painter = null;
            ShowMoveCursor(false);
            plateView.Invalidate();
        }

        public override void CancelAction() => tool.Cancel();

        public override bool IsBusy() => tool.IsBusy;

        /// <summary>Ctrl+Z removes the last placed dimension before the nest's Undo.</summary>
        public override bool TryUndoStep() => tool.TryUndoStep();

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            tool.PointerMoved(Pointer(e));
            ShowMoveCursor(tool.IsDragging || tool.HoverPlaced != null);
        }

        private void OnMouseDown(object sender, MouseEventArgs e) =>
            tool.PointerPressed(Pointer(e));

        private void OnMouseUp(object sender, MouseEventArgs e) =>
            tool.PointerReleased(Pointer(e));

        // Also raised after an ordinary release, when no drag is left to end.
        private void OnMouseCaptureChanged(object sender, System.EventArgs e)
        {
            if (!plateView.Capture && tool.IsDragging)
                tool.PointerCaptureLost();
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Delete)
                e.Handled = tool.DeleteSelected();
        }

        // Set only when it changes: the view shows its own cursor over the grain indicator.
        private void ShowMoveCursor(bool show)
        {
            if (show == movesDimension)
                return;
            movesDimension = show;
            plateView.Cursor = show ? Cursors.SizeAll : Cursors.Cross;
        }

        private (double Width, double Height) MeasureLabel(string value)
        {
            using var g = plateView.CreateGraphics();
            var size = g.MeasureString(value, Painter.Font);
            return (size.Width, size.Height);
        }

        private ToolPointer Pointer(MouseEventArgs e) => new(
            plateView.CurrentPoint, new ScreenPoint(e.X, e.Y), ButtonOf(e.Button),
            ModifiersOf(Control.ModifierKeys));

        private static ToolButton ButtonOf(MouseButtons button) => button switch
        {
            MouseButtons.Left => ToolButton.Left,
            MouseButtons.Middle => ToolButton.Middle,
            MouseButtons.Right => ToolButton.Right,
            _ => ToolButton.None,
        };

        private static ToolModifiers ModifiersOf(Keys keys)
        {
            var modifiers = ToolModifiers.None;
            if ((keys & Keys.Shift) == Keys.Shift)
                modifiers |= ToolModifiers.Shift;
            if ((keys & Keys.Control) == Keys.Control)
                modifiers |= ToolModifiers.Control;
            if ((keys & Keys.Alt) == Keys.Alt)
                modifiers |= ToolModifiers.Alt;
            return modifiers;
        }

        // The tool reports every pointer move; the status bar follows only real changes.
        private void OnHintChanged(object sender, System.EventArgs e)
        {
            var hint = tool.Hint;
            if (hint == shownHint)
                return;
            shownHint = hint;
            plateView.RefreshActionStatus();
        }

        // Rebuilt when Options changes the dimension text size.
        private DimensionPainter Painter
        {
            get
            {
                var points = (float)PlateDimensionText.Points;
                if (painter != null && painter.Font.SizeInPoints == points)
                    return painter;
                painter?.Dispose();
                painter = new DimensionPainter(plateView.PointWorldToGraph,
                    pixels => plateView.LengthGuiToWorld(pixels), points);
                return painter;
            }
        }

        // Placed dimensions in blue; the selected or hovered one and the hover, first line, snap
        // point and preview in orange;
        // each value on a white box outlined in its color (PlateDimensionColors).
        private void OnPaint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            using var placedPen = new Pen(PlacedColor);
            using var placedBrush = new SolidBrush(PlacedColor);
            using var previewPen = new Pen(PreviewColor);
            using var previewBrush = new SolidBrush(PreviewColor);
            using var highlight = new Pen(PreviewColor, 2f);
            using var labelBack = new SolidBrush(PlateDimensionColors.LabelBack);

            var placed = tool.Placed;
            for (var i = 0; i < placed.Count; i++)
            {
                var highlighted = tool.IsHighlighted(i);
                Painter.Draw(g, placed[i], highlighted ? previewPen : placedPen,
                    highlighted ? previewBrush : placedBrush, labelBack, outlineLabel: true);
            }

            if (tool.First != null)
                DrawEntity(g, tool.First, highlight);
            if (tool.HoverEntity != null)
                DrawEntity(g, tool.HoverEntity, highlight);
            if (tool.HoverSnap is { } snap)
                DrawSnap(g, snap.Point, highlight);
            if (tool.Preview is { IsValid: true } preview)
                Painter.Draw(g, preview, previewPen, previewBrush, labelBack, outlineLabel: true);
        }

        private void DrawEntity(Graphics g, Entity entity, Pen pen)
        {
            switch (entity)
            {
                case Line line:
                    g.DrawLine(pen, plateView.PointWorldToGraph(line.StartPoint),
                        plateView.PointWorldToGraph(line.EndPoint));
                    break;
                case Circle circle:
                    g.DrawEllipse(pen, Square(circle.Center, circle.Radius));
                    break;
                case Arc arc:
                    DrawArc(g, arc, pen);
                    break;
            }
        }

        // As the CAD Converter draws an arc: graph angles run clockwise.
        private void DrawArc(Graphics g, Arc arc, Pen pen)
        {
            var start = arc.IsReversed ? arc.EndAngle : arc.StartAngle;
            g.DrawArc(pen, Square(arc.Center, arc.Radius),
                -(float)Angle.ToDegrees(start), -(float)Angle.ToDegrees(arc.SweepAngle()));
        }

        private RectangleF Square(Vector center, double radius)
        {
            var c = plateView.PointWorldToGraph(center);
            var r = plateView.LengthWorldToGui(radius);
            return new RectangleF(c.X - r, c.Y - r, r * 2, r * 2);
        }

        private void DrawSnap(Graphics g, Vector point, Pen pen)
        {
            var p = plateView.PointWorldToGraph(point);
            const float mark = SnapMarkPixels;
            g.DrawRectangle(pen, p.X - mark, p.Y - mark, mark * 2, mark * 2);
        }

        /// <summary>
        /// The plate view as the shared tool sees it. The tool only reads the plate and the
        /// view's scale, so the host offers no edits: it records nothing and reports edits as
        /// locked.
        /// </summary>
        private sealed class Host : IPlateToolHost
        {
            private readonly PlateView view;
            private readonly PlateSelection selection = new();
            private readonly ViewTransform transform =
                new() { MinScale = double.Epsilon, MaxScale = double.MaxValue };

            public Host(PlateView view)
            {
                this.view = view;
            }

            public Plate Plate => view.Plate;

            public PlateSelection Selection
            {
                get
                {
                    selection.Plate = view.Plate;
                    return selection;
                }
            }

            public PlateHitTester HitTester { get; } = new();

            public ViewTransform View
            {
                get
                {
                    var origin = view.PointWorldToControl(Vector.Zero);
                    transform.Restore((view.ViewScale, origin.X, origin.Y));
                    return transform;
                }
            }

            public void Invalidate() => view.Invalidate();

            public ChangeScope BeginChange(string label, object coalesceKey = null) =>
                ChangeScope.Detached();

            public CutOffSettings CutOffSettings => view.CutOffSettings;

            public bool EditsLocked => true;
        }
    }
}
