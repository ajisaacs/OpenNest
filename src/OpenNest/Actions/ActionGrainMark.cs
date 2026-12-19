using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;
using OpenNest.Controls;
using OpenNest.Desktop.Interaction;
using OpenNest.Forms;
using OpenNest.Labels;

namespace OpenNest.Actions
{
    /// <summary>
    /// Places grain marks by hand (docs/grain-marks.md, "Marks placed by hand"): the mark follows
    /// the mouse along the plate's grain and a click leaves it there; a click on a placed mark
    /// removes it. Each is one undo step.
    /// </summary>
    [DisplayName("Grain Mark")]
    public class ActionGrainMark : Action
    {
        // How near the cursor, in pixels, a placed mark counts as under it.
        private const float HitTolerance = 4f;

        // The placed mark under the cursor, which a click removes; -1 for none.
        private int hovered = -1;

        public ActionGrainMark(PlateView plateView)
            : base(plateView)
        {
            ConnectEvents();
        }

        public override void ConnectEvents()
        {
            plateView.MouseMove += OnMouseMove;
            plateView.MouseDown += OnMouseDown;
            plateView.KeyDown += OnKeyDown;
            plateView.Paint += OnPaint;
            plateView.Cursor = Cursors.Cross;
        }

        public override void DisconnectEvents()
        {
            plateView.MouseMove -= OnMouseMove;
            plateView.MouseDown -= OnMouseDown;
            plateView.KeyDown -= OnKeyDown;
            plateView.Paint -= OnPaint;
            plateView.Cursor = Cursors.Default;
            hovered = -1;
            plateView.Invalidate();
        }

        public override void CancelAction() { }

        // The nest window's plates, so a marked plate gets a fresh empty sheet after it.
        private PlateManager Plates => (plateView.FindForm() as EditNestForm)?.PlateManager;

        public override bool IsBusy() => false;

        // Placing marks on one plate after another keeps the tool.
        public override bool SurvivesPlateChange => true;

        public override void OnPlateChanged()
        {
            hovered = -1;
            plateView.RefreshActionStatus();
            plateView.Invalidate();
        }

        public override string Hint => hovered >= 0
            ? "click to remove this grain mark, Esc finishes"
            : fits
                ? "click to place a grain mark along the plate's grain, click a placed mark to remove it, Esc finishes"
                : "the mark would reach past the sheet's material: move in from the edge, Esc finishes";

        // Whether a mark at the cursor lies wholly on the sheet's material.
        private bool fits = true;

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

        private void OnMouseMove(object sender, MouseEventArgs e) => UpdateHover();

        private void OnMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || plateView.Plate == null)
                return;

            UpdateHover();
            if (hovered >= 0)
                GrainMarkEdits.Remove(plateView.Plate, hovered, label => plateView.BeginChange(label), Plates);
            else
                GrainMarkEdits.Add(plateView.Plate, plateView.CurrentPoint, label => plateView.BeginChange(label), Plates);
            UpdateHover();
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
                plateView.SetAction(typeof(ActionSelect));
        }

        // The mark a click would place, faint, or the placed mark a click would remove, in red.
        private void OnPaint(object sender, PaintEventArgs e)
        {
            var plate = plateView.Plate;
            if (plate == null || plateView.HasProposalDisplay)
                return;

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
