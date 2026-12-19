using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;
using OpenNest.Controls;
using OpenNest.Desktop.Interaction;
using OpenNest.Forms;
using OpenNest.Geometry;
using OpenNest.Labels;

namespace OpenNest.Actions
{
    /// <summary>
    /// Places grain marks by hand (docs/grain-marks.md, "Marks placed by hand"): the mark follows
    /// the mouse along the plate's grain and a click leaves it there; a placed mark dragged moves,
    /// and one clicked without a drag, or under the cursor when Delete is pressed, is removed.
    /// Each is one undo step.
    /// </summary>
    [DisplayName("Grain Mark")]
    public class ActionGrainMark : Action
    {
        // How near the cursor, in pixels, a placed mark counts as under it.
        private const float HitTolerance = 4f;

        // The placed mark under the cursor, which a click removes; -1 for none.
        private int hovered = -1;

        // The placed mark pressed on, until the button is released: -1 for none. A release with
        // no drag removes it; a drag moves it.
        private int pressed = -1;
        private Point pressControl;
        // The pressed mark's center less the press point, so the mark keeps its grip on the cursor.
        private Vector grip;
        private bool dragging;
        // Where a release would put the dragged mark, and whether it lies wholly on the material.
        private Vector dropAt;
        private bool dropFits;

        public ActionGrainMark(PlateView plateView)
            : base(plateView)
        {
            ConnectEvents();
        }

        public override void ConnectEvents()
        {
            plateView.MouseMove += OnMouseMove;
            plateView.MouseDown += OnMouseDown;
            plateView.MouseUp += OnMouseUp;
            plateView.MouseLeave += OnMouseLeave;
            plateView.KeyDown += OnKeyDown;
            plateView.Paint += OnPaint;
            plateView.Cursor = Cursors.Cross;
        }

        public override void DisconnectEvents()
        {
            plateView.MouseMove -= OnMouseMove;
            plateView.MouseDown -= OnMouseDown;
            plateView.MouseUp -= OnMouseUp;
            plateView.MouseLeave -= OnMouseLeave;
            plateView.KeyDown -= OnKeyDown;
            plateView.Paint -= OnPaint;
            plateView.Cursor = Cursors.Default;
            hovered = -1;
            EndPress();
            plateView.Invalidate();
        }

        // Escape during a press drops the drag: the mark stays where it was.
        public override void CancelAction()
        {
            EndPress();
            UpdateHover();
        }

        public override bool IsBusy() => pressed >= 0;

        // The nest window's plates, so a marked plate gets a fresh empty sheet after it.
        private PlateManager Plates => (plateView.FindForm() as EditNestForm)?.PlateManager;

        // Placing marks on one plate after another keeps the tool.
        public override bool SurvivesPlateChange => true;

        public override void OnPlateChanged()
        {
            hovered = -1;
            EndPress();
            plateView.RefreshActionStatus();
            plateView.Invalidate();
        }

        public override string Hint => dragging
            ? dropFits
                ? "release to move the grain mark here, Esc leaves it where it was"
                : "the mark would reach past the sheet's material: release leaves it where it was"
            : hovered >= 0
                ? "click or press Delete to remove this grain mark, drag to move it, Esc finishes"
                : fits
                    ? "click to place a grain mark along the plate's grain, drag a placed mark to move it, click it to remove it, Esc finishes"
                    : "the mark would reach past the sheet's material: move in from the edge, Esc finishes";

        // Whether a mark at the cursor lies wholly on the sheet's material.
        private bool fits = true;

        private void EndPress()
        {
            pressed = -1;
            dragging = false;
        }

        private void UpdateHover()
        {
            var plate = plateView.Plate;
            var under = plate == null ? -1 : GrainMarks.PlacedMarkAt(plate, plateView.CurrentPoint, HitTolerance / plateView.ViewScale);
            var nowFits = plate != null && GrainMarkEdits.OnSheet(plate, plateView.CurrentPoint);
            if (under != hovered || nowFits != fits)
            {
                hovered = under;
                fits = nowFits;
                plateView.RefreshActionStatus();
            }
            plateView.Invalidate();
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            var plate = plateView.Plate;
            // A press whose release never came (focus or capture taken mid-press) ends here, so
            // the next click is a fresh one rather than the drop of a stale drag.
            if (pressed >= 0 && (e.Button & MouseButtons.Left) == 0)
                EndPress();
            // A middle-button pan slides the plate under a cursor whose plate point is not
            // refreshed, so no mark counts as under it until the next plain move.
            if (pressed < 0 && (e.Button & MouseButtons.Middle) != 0)
            {
                if (hovered >= 0)
                {
                    hovered = -1;
                    plateView.RefreshActionStatus();
                }
                plateView.Invalidate();
                return;
            }
            if (pressed < 0 || plate == null || pressed >= plate.GrainMarkSpots.Count)
            {
                UpdateHover();
                return;
            }

            // A press moves the mark only once the cursor travels as far as a part drag needs, so
            // a click to remove it never nudges it instead.
            if (!dragging)
            {
                var dx = e.X - pressControl.X;
                var dy = e.Y - pressControl.Y;
                if (dx * dx + dy * dy < ActionSelect.DragThreshold * ActionSelect.DragThreshold)
                    return;
                dragging = true;
            }

            dropAt = plateView.CurrentPoint + grip;
            dropFits = GrainMarkEdits.OnSheet(plate, dropAt);
            plateView.RefreshActionStatus();
            plateView.Invalidate();
        }

        private void OnMouseDown(object sender, MouseEventArgs e)
        {
            var plate = plateView.Plate;
            if (e.Button != MouseButtons.Left || plate == null)
                return;

            EndPress();
            UpdateHover();
            if (hovered >= 0)
            {
                // Whether this is a click (remove) or a drag (move) is known on release.
                pressed = hovered;
                pressControl = e.Location;
                grip = plate.GrainMarkSpots[hovered] - plateView.CurrentPoint;
                dragging = false;
                return;
            }

            GrainMarkEdits.Add(plate, plateView.CurrentPoint, label => plateView.BeginChange(label), Plates);
            UpdateHover();
        }

        private void OnMouseUp(object sender, MouseEventArgs e)
        {
            var plate = plateView.Plate;
            if (e.Button != MouseButtons.Left || pressed < 0)
                return;

            var index = pressed;
            var moved = dragging;
            var to = dropAt;
            EndPress();
            if (plate != null && index < plate.GrainMarkSpots.Count)
            {
                if (!moved)
                    GrainMarkEdits.Remove(plate, index, label => plateView.BeginChange(label), Plates);
                else
                    GrainMarkEdits.Move(plate, index, to, label => plateView.BeginChange(label), Plates);
            }
            UpdateHover();
        }

        // Off the view no mark is under the cursor, so Delete removes nothing. A press keeps its
        // mark: the drag goes on under capture.
        private void OnMouseLeave(object sender, System.EventArgs e)
        {
            if (pressed >= 0 || hovered < 0)
                return;
            hovered = -1;
            plateView.RefreshActionStatus();
            plateView.Invalidate();
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
                plateView.SetAction(typeof(ActionSelect));
            else if (e.KeyCode == Keys.Delete && pressed < 0 && hovered >= 0 && plateView.Plate is { } plate
                && hovered < plate.GrainMarkSpots.Count)
            {
                GrainMarkEdits.Remove(plate, hovered, label => plateView.BeginChange(label), Plates);
                UpdateHover();
            }
        }

        // The mark a click would place, faint, or the placed mark a click would remove, in red;
        // while a mark is dragged, where a release would put it, in red where it would not fit.
        private void OnPaint(object sender, PaintEventArgs e)
        {
            var plate = plateView.Plate;
            if (plate == null || plateView.HasProposalDisplay)
                return;

            if (dragging)
            {
                using var drop = new Pen(dropFits ? plateView.ColorScheme.EtchColor : Color.FromArgb(160, Color.Red), 2f);
                foreach (var stroke in GrainMarks.PlacedMark(plate, dropAt))
                    plateView.Renderer.DrawStroke(e.Graphics, drop, stroke);
                return;
            }

            if (hovered >= 0 && hovered < plate.GrainMarkSpots.Count)
            {
                using var remove = new Pen(Color.Red, 2.5f);
                foreach (var stroke in GrainMarks.PlacedMark(plate, plate.GrainMarkSpots[hovered]))
                    plateView.Renderer.DrawStroke(e.Graphics, remove, stroke);
                return;
            }

            // A mark that would reach past the material shows in red and is not placed.
            using var pen = new Pen(fits ? Color.FromArgb(128, plateView.ColorScheme.EtchColor) : Color.FromArgb(160, Color.Red), 1.5f);
            foreach (var stroke in GrainMarks.PlacedMark(plate, plateView.CurrentPoint))
                plateView.Renderer.DrawStroke(e.Graphics, pen, stroke);
        }
    }
}
