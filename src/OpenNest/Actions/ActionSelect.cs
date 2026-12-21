using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;
using OpenNest.Controls;
using OpenNest.Geometry;
using OpenNest.Undo;

namespace OpenNest.Actions
{
    [DisplayName("Select")]
    public class ActionSelect : Action
    {
        private readonly Pen borderPenContain;
        private readonly Pen borderPenIntersect;
        private readonly Brush fillBrushContain;
        private readonly Brush fillBrushIntersect;

        private Pen borderPen;
        private Brush fillBrush;

        public Vector Point1;
        public Vector Point2;

        private Status status;

        // Open from the press on a selected part to the release: a drag undoes as one move.
        private ChangeScope drag;

        // A press on a part moves it only once the cursor travels this far (control pixels),
        // so a click to select or find a part never nudges it by a stray pixel.
        public const int DragThreshold = 3;

        private Point dragStartControl;
        private Vector dragStartWorld;
        private bool dragMoved;

        public ActionSelect(PlateView plateView)
            : base(plateView)
        {
            borderPenIntersect = new Pen(Color.FromArgb(50, 255, 50));
            fillBrushIntersect = new SolidBrush(Color.FromArgb(50, 50, 255, 50));

            borderPenContain = new Pen(Color.FromArgb(99, 162, 228));
            fillBrushContain = new SolidBrush(Color.FromArgb(90, 150, 200, 255));

            UpdateBrushAndPen();

            status = Status.SetFirstPoint;

            plateView.MouseDown += plateView_MouseDown;
            plateView.MouseUp += plateView_MouseUp;
            plateView.MouseMove += plateView_MouseMove;
            plateView.Paint += plateView_Paint;
        }

        public override void DisconnectEvents()
        {
            EndDrag();
            plateView.MouseDown -= plateView_MouseDown;
            plateView.MouseUp -= plateView_MouseUp;
            plateView.MouseMove -= plateView_MouseMove;
            plateView.Paint -= plateView_Paint;
        }

        public override void CancelAction()
        {
            // Parts already dragged stay where they are, so the move is recorded.
            EndDrag();
            status = Status.SetFirstPoint;

            plateView.CutOffs.EndDrag();
            plateView.DeselectAll();
            plateView.Invalidate();
        }

        public override bool IsBusy()
        {
            return status != Status.SetFirstPoint || plateView.SelectedParts.Count > 0
                || plateView.Selection.SelectedCutOffs.Count > 0;
        }

        // A selection is not work in progress for undo; a part drag holds its own scope.
        public override bool BlocksUndo => plateView.CutOffs.IsDragging;

        private void EndDrag()
        {
            var scope = drag;
            drag = null;
            dragMoved = false;
            if (scope == null)
                return;
            scope.Complete();
            scope.Dispose();
        }

        private void plateView_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left)
                return;

            if (status == Status.SetSecondPoint)
            {
                Point2 = plateView.PointControlToWorld(e.Location);
                UpdateBrushAndPen();
            }
            else
            {
                // A read-only view selects parts but never drags them, and display-only parts
                // never move (docs/display-only-parts.md).
                var moving = plateView.Selection.MovableParts;
                if (moving.Count == 0 || plateView.IsReadOnly)
                    return;

                Vector offset;
                if (dragMoved || drag == null)
                {
                    offset = plateView.CurrentPoint - plateView.LastPoint;
                }
                else
                {
                    var dx = e.X - dragStartControl.X;
                    var dy = e.Y - dragStartControl.Y;
                    if (dx * dx + dy * dy < DragThreshold * DragThreshold)
                        return;

                    // Catch up to the cursor so the grab point stays under it.
                    dragMoved = true;
                    offset = plateView.CurrentPoint - dragStartWorld;
                }

                drag?.MarkChanged();
                foreach (var part in moving)
                    part.Offset(offset.X, offset.Y);
            }

            plateView.Invalidate();
        }

        private void plateView_MouseDown(object sender, MouseEventArgs e)
        {
            if (!plateView.AllowSelect)
                return;

            if (e.Button == MouseButtons.Left)
            {
                // Ctrl adds to the selection: a click off the parts starts a window without
                // clearing what is already selected.
                if (plateView.SelectedParts.Count > 0 && !IsControlHeld)
                {
                    var part = plateView.GetPartAtControlPoint(e.Location);

                    if (part == null)
                        CancelAction();
                }

                if (SelectPartAtCurrentPoint())
                {
                    EndDrag();
                    if (!plateView.IsReadOnly)
                        drag = plateView.BeginChange("Move");
                    dragStartControl = e.Location;
                    dragStartWorld = plateView.CurrentPoint;
                    dragMoved = false;
                    return;
                }

                if (status == Status.SetFirstPoint)
                {
                    Point1 = plateView.PointControlToWorld(e.Location);
                    Point2 = Point1;
                    status = Status.SetSecondPoint;
                }
            }
            else if (e.Button == MouseButtons.Right)
            {
                // On a part, keep the selection it belongs to (or select it and its group) so the
                // part menu acts on it; elsewhere a right-click clears the selection.
                var part = plateView.GetPartAtControlPoint(e.Location);
                if (part == null)
                {
                    CancelAction();
                }
                else if (!plateView.SelectedParts.Contains(part))
                {
                    plateView.DeselectAll();
                    plateView.Selection.Select(part);
                    plateView.NotifySelectionChanged();
                    plateView.Invalidate();
                }
            }
        }

        private void plateView_MouseUp(object sender, MouseEventArgs e)
        {
            if (!plateView.AllowSelect)
                return;

            if (e.Button != MouseButtons.Left)
                return;

            if (status == Status.SetSecondPoint)
            {
                Point2 = plateView.PointControlToWorld(e.Location);
                SelectPartsInWindow();

                plateView.Invalidate();
                status = Status.SetFirstPoint;
            }
            else if (dragMoved && plateView.SelectedParts.Count > 0 && !plateView.IsReadOnly)
            {
                // Part drag completed — regenerate cut-off programs
                if (plateView.Plate.CutOffs.Count > 0)
                    plateView.Plate.RegenerateCutOffs(plateView.CutOffSettings);
            }

            EndDrag();
        }

        private void plateView_Paint(object sender, PaintEventArgs e)
        {
            if (status != Status.SetSecondPoint)
                return;

            var rect = GetRectangle();

            e.Graphics.FillRectangle(fillBrush, rect);

            e.Graphics.DrawRectangle(borderPen, rect.X, rect.Y, rect.Width, rect.Height);
        }

        private bool SelectPartAtCurrentPoint()
        {
            var part = plateView.GetPartAtPoint(plateView.CurrentPoint);

            if (part == null)
            {
                if (!IsControlHeld)
                    plateView.DeselectAll();
                status = Status.SetFirstPoint;
                return false;
            }

            if (!IsControlHeld && plateView.SelectedParts.Contains(part) == false)
                plateView.DeselectAll();

            // A common-line member brings its whole group, so a drag moves the joined parts together.
            plateView.Selection.Select(part);

            plateView.NotifySelectionChanged();
            plateView.Invalidate();
            return true;
        }

        private void SelectPartsInWindow()
        {
            var rect = GetRectangle();
            var parts = plateView.GetPartsFromWindow(rect, SelectionType);

            foreach (var part in parts)
                plateView.Selection.Select(part);

            foreach (var cutOff in plateView.Selection.GetCutOffsFromWindow(rect, SelectionType))
            {
                if (!plateView.Selection.SelectedCutOffs.Contains(cutOff))
                    plateView.Selection.SelectedCutOffs.Add(cutOff);
            }

            plateView.NotifySelectionChanged();
        }

        private void UpdateBrushAndPen()
        {
            if (SelectionType == SelectionType.Intersect)
            {
                borderPen = borderPenIntersect;
                fillBrush = fillBrushIntersect;
            }
            else
            {
                borderPen = borderPenContain;
                fillBrush = fillBrushContain;
            }
        }

        private RectangleF GetRectangle() => GetRectangle(Point1, Point2);

        private static bool IsControlHeld => (Control.ModifierKeys & Keys.Control) == Keys.Control;

        public SelectionType SelectionType
        {
            get { return Point1.X < Point2.X ? SelectionType.Contains : SelectionType.Intersect; }
        }

        public enum Status
        {
            SetFirstPoint,
            SetSecondPoint,
        }
    }
}
