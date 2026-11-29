using System;
using System.Drawing;
using System.Linq;
using OpenNest.Actions;
using OpenNest.Diagnostics;

namespace OpenNest.Forms
{
    public partial class MainForm
    {
        #region Edit Menu Events

        private void EditCut_Click(object sender, EventArgs e)
        {
            if (activeForm == null)
                return;

            var selectedParts = activeForm.PlateView.SelectedParts;

            if (selectedParts.Count > 0)
            {
                var partsToClone = selectedParts.Select(p => p.BasePart).ToList();
                activeForm.PlateView.SetAction(typeof(ActionClone), partsToClone);

                using var change = activeForm.BeginChange("Cut");
                change.MarkChanged();
                foreach (var part in partsToClone)
                    activeForm.PlateView.Plate.Parts.Remove(part);
                change.Complete();
            }
        }

        private void EditCopy_Click(object sender, EventArgs e)
        {
            if (activeForm == null)
                return;

            var selectedParts = activeForm.PlateView.SelectedParts;

            if (selectedParts.Count > 0)
            {
                var partsToClone = selectedParts.Select(p => p.BasePart).ToList();
                activeForm.PlateView.SetAction(typeof(ActionClone), partsToClone);
            }
        }

        private void EditSelectAll_Click(object sender, EventArgs e) => WithActive(f => f.SelectAllParts());

        #endregion Edit Menu Events

        #region View Menu Events

        private void OverlapStateChanged(object sender, EventArgs e) => UpdateOverlapMenu();
        private void OverlapMenu_Opening(object sender, EventArgs e) => UpdateOverlapMenu();

        private void UpdateOverlapMenu()
        {
            var hasPlate = activeForm != null && !activeForm.IsDisposed && activeForm.PlateView.Plate != null;
            mnuViewOverlapCheck.Enabled = hasPlate;
            mnuOverlapOff.Enabled = hasPlate;
            mnuOverlapAreas.Enabled = hasPlate;
            mnuOverlapCentroids.Enabled = hasPlate;
            mnuOverlapBoth.Enabled = hasPlate;
            mnuOverlapOff.Checked = hasPlate && activeForm.OverlapDisplay == OverlapDisplayMode.Off;
            mnuOverlapAreas.Checked = hasPlate && activeForm.OverlapDisplay == OverlapDisplayMode.Areas;
            mnuOverlapCentroids.Checked = hasPlate && activeForm.OverlapDisplay == OverlapDisplayMode.Centroids;
            mnuOverlapBoth.Checked = hasPlate && activeForm.OverlapDisplay == OverlapDisplayMode.Both;
        }

        private void OverlapOff_Click(object sender, EventArgs e)
        {
            if (activeForm != null)
                activeForm.OverlapDisplay = OverlapDisplayMode.Off;
        }

        private void OverlapAreas_Click(object sender, EventArgs e)
        {
            if (activeForm != null)
                activeForm.OverlapDisplay = OverlapDisplayMode.Areas;
        }

        private void OverlapCentroids_Click(object sender, EventArgs e)
        {
            if (activeForm != null)
                activeForm.OverlapDisplay = OverlapDisplayMode.Centroids;
        }

        private void OverlapBoth_Click(object sender, EventArgs e)
        {
            if (activeForm != null)
                activeForm.OverlapDisplay = OverlapDisplayMode.Both;
        }

        private void ToggleDrawRapids_Click(object sender, EventArgs e) =>
            ToggleView(mnuViewDrawRapids, f => f.ToggleRapid(), v => v.DrawRapid);

        private void ToggleDrawPiercePoints_Click(object sender, EventArgs e) =>
            ToggleView(mnuViewDrawPiercePoints, f => f.TogglePiercePoints(), v => v.DrawPiercePoints);

        private void ToggleDrawBounds_Click(object sender, EventArgs e) =>
            ToggleView(mnuViewDrawBounds, f => f.ToggleDrawBounds(), v => v.DrawBounds);

        private void ToggleDrawOffset_Click(object sender, EventArgs e) =>
            ToggleView(mnuViewDrawOffset, f => f.ToggleDrawOffset(), v => v.DrawOffset);

        private void ToggleDrawCutDirection_Click(object sender, EventArgs e) =>
            ToggleView(mnuViewDrawCutDirection, f => f.ToggleCutDirection(), v => v.DrawCutDirection);

        private void ToggleDrawSupport_Click(object sender, EventArgs e) =>
            ToggleView(mnuViewDrawSupport, f => f.ToggleSupport(), v => v.DrawSupport);

        private void ToggleShowBendLines_Click(object sender, EventArgs e) =>
            ToggleView(mnuViewShowBendLines, f => f.ToggleBendLines(), v => v.ShowBendLines);

        /// <summary>
        /// Flips a plate-view display option on the active nest and checks its menu item to match.
        /// </summary>
        private void ToggleView(
            System.Windows.Forms.ToolStripMenuItem item,
            Action<EditNestForm> toggle,
            Func<Controls.PlateView, bool> isOn
        )
        {
            if (activeForm == null)
                return;
            toggle(activeForm);
            item.Checked = isOn(activeForm.PlateView);
        }

        private void ZoomToArea_Click(object sender, EventArgs e) => WithActive(f => f.PlateView.SetAction(typeof(ActionZoomWindow)));

        private void ZoomToFit_Click(object sender, EventArgs e) => WithActive(f => f.PlateView.ZoomToFit());

        private void ZoomToPlate_Click(object sender, EventArgs e) => WithActive(f => f.PlateView.ZoomToPlate());

        private void ZoomToSelected_Click(object sender, EventArgs e) => WithActive(f => f.PlateView.ZoomToSelected());

        private void ZoomIn_Click(object sender, EventArgs e)
        {
            if (activeForm == null)
                return;

            var pt = new Point(activeForm.PlateView.Width / 2, activeForm.PlateView.Height / 2);

            activeForm.PlateView.ZoomToControlPoint(pt, ZoomInFactor);
        }

        private void ZoomOut_Click(object sender, EventArgs e)
        {
            if (activeForm == null)
                return;

            var pt = new Point(activeForm.PlateView.Width / 2, activeForm.PlateView.Height / 2);

            activeForm.PlateView.ZoomToControlPoint(pt, ZoomOutFactor);
        }

        #endregion View Menu Events
    }
}
