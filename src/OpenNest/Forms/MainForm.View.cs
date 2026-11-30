using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using OpenNest.Actions;
using OpenNest.Controls;
using OpenNest.Diagnostics;
using OpenNest.IO;

namespace OpenNest.Forms
{
    public partial class MainForm
    {
        #region Edit Menu Events

        // What Copy or Cut last took, for Paste into this or any other open nest.
        private CopiedParts copiedParts;

        private void EditCut_Click(object sender, EventArgs e)
        {
            if (activeForm == null)
                return;

            var selectedParts = activeForm.PlateView.SelectedParts;

            if (selectedParts.Count > 0)
            {
                var partsToClone = selectedParts.Select(p => p.BasePart).ToList();
                RememberCopiedParts(partsToClone);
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
                RememberCopiedParts(partsToClone);
                // A cut nest takes no copies; the parts still paste into other nests.
                if (!activeForm.IsReadOnly)
                    activeForm.PlateView.SetAction(typeof(ActionClone), partsToClone);
            }
        }

        // Read before Cut removes the parts: their common-line groups go with them.
        private void RememberCopiedParts(List<Part> parts)
        {
            var copy = CopiedParts.Capture(activeForm.Nest, activeForm.PlateView.Plate, parts);
            if (copy == null)
                return;
            copiedParts = copy;
            UpdatePasteMenu();
        }

        private static bool IsClipboardKey(Keys keyData) =>
            keyData is (Keys.Control | Keys.C) or (Keys.Control | Keys.X) or (Keys.Control | Keys.V)
                or (Keys.Control | Keys.Shift | Keys.V);

        private void UpdatePasteMenu()
        {
            // A cut nest takes no pasted parts.
            var canPaste = copiedParts != null && !ActiveIsReadOnly;
            mnuEditPaste.Enabled = canPaste;
            mnuEditPasteInPlace.Enabled = canPaste;
        }

        private void EditPaste_Click(object sender, EventArgs e) => PasteCopiedParts(inPlace: false);

        private void EditPasteInPlace_Click(object sender, EventArgs e) => PasteCopiedParts(inPlace: true);

        /// <summary>
        /// Pastes the copied parts into the active nest, which may be another nest than the one
        /// they came from: drawings it lacks are added as exact copies first. Paste places them
        /// with the cursor like Copy; Paste in Place puts them on the current plate where they
        /// were copied from and selects them. See docs/copy-paste-parts.md.
        /// </summary>
        internal bool PasteCopiedParts(bool inPlace)
        {
            var form = activeForm;
            var plate = form?.PlateView.Plate;
            if (copiedParts == null || plate == null)
                return false;

            var caption = inPlace ? "Paste in Place" : "Paste";
            if (form.RefuseIfReadOnly(caption))
                return false;
            if (IsNestFillBusy(form.Nest) || form.IsChangeInProgress)
            {
                MessageBox.Show(this, "Finish or cancel the current nesting or plate action first.",
                    caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }

            var paste = copiedParts.PlanPaste(form.Nest);
            if (paste.IsRefused)
            {
                MessageBox.Show(this, paste.Refusal, caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }

            if (inPlace)
            {
                form.PlateView.SetAction(typeof(ActionSelect));
                using (var change = form.BeginChange(caption))
                {
                    change.MarkChanged();
                    var placed = paste.PlaceInPlace(plate);
                    if (plate.CutOffs.Count > 0)
                        plate.RegenerateCutOffs(form.PlateView.CutOffSettings);
                    change.Complete();
                    SelectPlacedParts(form.PlateView, placed);
                }
            }
            else if (paste.AddedDrawings.Count > 0)
            {
                // The drawings come first, as their own step: each click then adds parts.
                using var change = form.BeginChange(caption);
                change.MarkChanged();
                paste.AddDrawings();
                change.Complete();
            }

            if (paste.AddedDrawings.Count > 0)
                form.UpdateDrawingList();
            if (!inPlace)
                form.PlateView.SetAction(typeof(ActionClone), paste.Parts.ToList(), paste.CommonLines.ToList());

            statusLabel1.Text = DescribePaste(paste);
            return true;
        }

        private static void SelectPlacedParts(PlateView view, IReadOnlyList<Part> placed)
        {
            var set = placed.ToHashSet();
            view.Selection.DeselectAll();
            foreach (var layout in view.LayoutParts.Where(l => set.Contains(l.BasePart)))
                view.Selection.Select(layout);
            view.Selection.NotifySelectionChanged();
            view.Invalidate();
        }

        private static string DescribePaste(PartsPaste paste)
        {
            var count = paste.Parts.Count;
            var text = $"Pasted {count} part{(count == 1 ? "" : "s")}";
            if (paste.AddedDrawings.Count > 0)
            {
                var added = paste.AddedDrawings.Count;
                text += $"; added {added} drawing{(added == 1 ? "" : "s")} with their required quantities";
            }
            return text;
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
