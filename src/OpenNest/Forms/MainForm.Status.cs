using System;
using System.Windows.Forms;
using OpenNest.Collections;
using OpenNest.Desktop;

namespace OpenNest.Forms
{
    public partial class MainForm
    {
        private void EnableCheck()
        {
            NavigationEnableCheck();
            ToolbarEnableCheck();

            var hasValue = activeForm != null;

            mnuFileSave.Enabled = hasValue && !storage.IsSaving;
            btnSave.Enabled = hasValue && !storage.IsSaving;
            btnSaveAs.Enabled = hasValue && !storage.IsSaving;
            mnuFileSaveAs.Enabled = hasValue && !storage.IsSaving;
            mnuNestClear.Enabled = CanClearActive;
            ReadOnlyEnableCheck();
            UpdatePasteMenu();
            mnuNestServerJobs.Visible = NestStorage.Settings.IsDatabaseMode;
            exportNestMenu.Enabled = hasValue;
            mnuFileExport.Enabled = hasValue;
            mnuFileExportAll.Enabled = hasValue;
            mnuFileViewNestReport.Enabled = hasValue && !storage.IsSaving;
            mnuFileViewPartPrintouts.Enabled = hasValue;
            mnuFileViewPartLabels.Enabled = hasValue;
            mnuFileExportPackage.Enabled = hasValue;
            mnuEdit.Visible = hasValue;
            mnuView.Visible = hasValue;
            mnuNest.Visible = hasValue;
            mnuPlate.Visible = hasValue;
            mnuWindow.Visible = hasValue;
            mnuToolsMeasureArea.Visible = hasValue;
            mnuToolsDimension.Visible = hasValue;
            mnuToolsSaveCurrentAsDefaults.Visible = hasValue;

            toolStripMenuItem14.Visible = hasValue;
            mnuSetOffsetIncrement.Visible = hasValue;
            mnuSetRotationIncrement.Visible = hasValue;
            toolStripMenuItem15.Visible = hasValue;
        }

        private void NavigationEnableCheck(bool locked = false)
        {
            var plates = locked ? null : activeForm?.PlateManager;
            var hasPlates = plates != null && plates.Count > 0;

            mnuNestPreviousPlate.Enabled = plates != null && !plates.IsFirst;
            mnuNestNextPlate.Enabled = plates != null && !plates.IsLast;
            mnuNestFirstPlate.Enabled = hasPlates && !plates.IsFirst;
            mnuNestLastPlate.Enabled = hasPlates && !plates.IsLast;
        }

        // The plate commands need a plate to act on and, like the Nest and Plate menus, no
        // running job. Trim/Extend works on existing cut-offs; Sequence by Path needs two parts.
        // A cut nest keeps only the commands that do not change it.
        private void ToolbarEnableCheck()
        {
            var plate = nestingInProgress ? null : activeForm?.PlateView?.Plate;
            var hasPlate = plate != null;
            var hasCutOffs = plate?.CutOffs.Count > 0;
            var editable = !ActiveIsReadOnly;

            btnAutoNest.Enabled = hasPlate && editable;
            btnShowRemnants.Enabled = hasPlate;
            btnCutOff.Enabled = hasPlate && editable;
            btnTrimExtendCutOff.Enabled = hasCutOffs && editable;
            btnDimension.Enabled = hasPlate;
            mnuPlateTrimExtendCutOff.Enabled = hasCutOffs && editable;
            btnCutPlanner.Enabled = hasPlate && editable;
            btnSimulateCutting.Enabled = hasPlate;
            btnSequenceByPath.Enabled = plate?.Parts.Count >= 2 && editable;
            postButton.Enabled = hasPlate;
        }

        private void EditForm_PlateChanged(object sender, EventArgs e) => ToolbarEnableCheck();

        private void PlateView_PartAdded(object sender, ItemAddedEventArgs<Part> e) => ToolbarEnableCheck();

        private void PlateView_PartRemoved(object sender, ItemRemovedEventArgs<Part> e) => ToolbarEnableCheck();

        private void SetNestingLockout(bool locked)
        {
            nestingInProgress = locked;

            // Disable nesting-related menus and plate navigation while running
            mnuNest.Enabled = !locked;
            mnuPlate.Enabled = !locked;
            NavigationEnableCheck(locked);
            ToolbarEnableCheck();
        }

        private void EngineComboBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (engineComboBox.SelectedItem is string name)
            {
                EngineSelection.EngineName = name;
                engineComboBox.ToolTipText = EngineSelection.ToolTip(name);
            }
        }

        #region Statusbar Events

        private void LocationStatusLabel_Click(object sender, EventArgs e) =>
            statusBar.ToggleLocationMode();

        // A click edits the nest info; a right-click also offers the machine's settings for the
        // nest's material and thickness.
        private void MaterialStatusLabel_MouseUp(object sender, MouseEventArgs e)
        {
            if (activeForm == null)
                return;
            if (e.Button == MouseButtons.Left)
            {
                EditNest_Click(sender, e);
                return;
            }
            if (e.Button != MouseButtons.Right)
                return;

            var nest = activeForm.Nest;
            var menu = new ContextMenuStrip();
            menu.Items.Add("Edit Nest...", null, EditNest_Click);
            var showConfig = menu.Items.Add("Show in Machine Configuration...", null,
                (_, _) => ShowMachineConfig(nest));
            showConfig.Enabled = nest.Machine != null;
            ShowAboveStatusLabel(menu, materialStatusLabel);
        }

        // Either button lists the processes (amperages) of the nest's post above the label.
        private void ProcessStatusLabel_MouseUp(object sender, MouseEventArgs e)
        {
            if (activeForm == null || nestingInProgress || e.Button is not (MouseButtons.Left or MouseButtons.Right))
                return;

            var items = MachineSettings.Source.ProcessStatusFor(activeForm.Nest).Items;
            if (items.Count == 0)
                return;
            var menu = new ContextMenuStrip();
            foreach (var item in items)
                menu.Items.Add(new ToolStripMenuItem(item.Text, null, (_, _) => ChangeProcess(item.Key)) { Checked = item.Checked });
            ShowAboveStatusLabel(menu, processStatusLabel);
        }

        // The parts, lead-ins and plan stay: the control applies the process's kerf. What no
        // longer fits it is said here and again by the post.
        private void ChangeProcess(string key)
        {
            var editForm = activeForm;
            if (editForm == null || editForm.RefuseIfReadOnly(CutProcessSwitch.ChangeName)
                || WarnIfPlateWorkBusy(ViewsOf(editForm.Nest), CutProcessSwitch.ChangeName))
                return;
            if (!CutProcessSwitch.Apply(editForm.Nest, key, label => editForm.BeginChange(label)))
                return;
            statusBar.UpdatePlate();
            if (MachineSettings.Source.ProcessProblem(editForm.Nest) is { } problem)
                MessageBox.Show(this, problem, "Process", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        // Holds are read only on open, save and here; the status bar never polls.
        private void LedgerStatusLabel_Click(object sender, EventArgs e)
        {
            if (activeForm != null)
                _ = activeForm.HoldStatus.RefreshAsync();
        }

        // Either button lists the machines above the label, as Nest > Machine does.
        private void MachineStatusLabel_MouseUp(object sender, MouseEventArgs e)
        {
            if (activeForm == null || nestingInProgress || e.Button is not (MouseButtons.Left or MouseButtons.Right))
                return;

            var menu = new ContextMenuStrip();
            FillMachineItems(menu.Items);
            ShowAboveStatusLabel(menu, machineStatusLabel);
        }

        // Opens a one-off menu above a status label; it is disposed once closed.
        private void ShowAboveStatusLabel(ContextMenuStrip menu, ToolStripItem label)
        {
            menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
            var bounds = label.Bounds;
            menu.Show(statusStrip1, new System.Drawing.Point(bounds.Left, bounds.Top),
                ToolStripDropDownDirection.AboveRight);
        }

        #endregion Statusbar Events
    }
}
