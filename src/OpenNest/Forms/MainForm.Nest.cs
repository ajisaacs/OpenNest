using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenNest.Collections;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Engine.Fill;
using OpenNest.Forms.Commands;

namespace OpenNest.Forms
{
    public partial class MainForm
    {
        #region Nest Menu Events

        private void Import_Click(object sender, EventArgs e) => WithActive(f => f.Import());

        private void ShapeLibrary_Click(object sender, EventArgs e)
        {
            if (activeForm == null)
                return;

            using var form = new ShapeLibraryForm(activeForm.Nest.Drawings.Select(d => d.Name), ShapeLibraryInputs.Load());
            form.ShowDialog(this);
            form.LastInputs.Save();

            activeForm.AddDrawings("Shape Library", form.GetDrawings());
        }

        private void DrawingLibrary_Click(object sender, EventArgs e)
        {
            activeForm?.AddFromDrawingLibrary();
        }

        private async void UpdateDrawings_Click(object sender, EventArgs e)
        {
            if (activeForm != null)
                await activeForm.UpdateLibraryDrawingsAsync();
        }

        private void NestMenu_Opening(object sender, EventArgs e)
        {
            // The drawing library lives on the nest server; File mode has nothing to browse.
            var databaseMode = NestStorage.Settings.IsDatabaseMode;
            mnuNest.DropDown.ShowItemToolTips = true;
            mnuNestDrawingLibrary.Enabled = activeForm != null && databaseMode && !ActiveIsReadOnly;
            mnuNestDrawingLibrary.ToolTipText = databaseMode ? "" : NestStorage.DatabaseModeOnly;
            mnuNestUpdateDrawings.Enabled = mnuNestDrawingLibrary.Enabled;
            mnuNestUpdateDrawings.ToolTipText = mnuNestDrawingLibrary.ToolTipText;
            // Parts can be added without a plate change, so refresh these on open.
            mnuNestClear.Enabled = CanClearActive;
            mnuNestFillRemainingSpace.Enabled = CanFillActive;
            BuildMachineMenu();
        }

        // Nest > Machine is rebuilt each time the Nest menu opens.
        private void BuildMachineMenu()
        {
            mnuNestMachine.Enabled = activeForm != null;
            FillMachineItems(mnuNestMachine.DropDownItems);
        }

        // Lists the machines on file, checking the active nest's; one assigned but no longer on
        // file is shown checked and disabled so the nest still says what it was made for. Shared
        // by Nest > Machine and the status bar's machine label.
        private void FillMachineItems(ToolStripItemCollection items)
        {
            items.Clear();
            var nest = activeForm?.Nest;
            foreach (var entry in MachineMenu.Items(nest, nest == null ? null : MachineSettings.LoadMachines()))
            {
                // A cut nest shows its machine but keeps it.
                var item = new ToolStripMenuItem(entry.Text)
                {
                    Checked = entry.Checked,
                    Enabled = entry.Enabled && activeForm?.IsReadOnly != true,
                };
                if (entry.Machine is { } machine)
                    item.Click += (_, _) => AssignMachine(machine);
                items.Add(item);
            }
        }

        // Assigning a machine also puts every sheet on that machine's support grid, gives the
        // views its cut-off settings and the nest its spacing; plates' own cutting parameters are
        // kept, and of the sheets only an untouched trailing one takes the spacing.
        private void AssignMachine(MachineConfig machine)
        {
            var editForm = activeForm;
            if (editForm == null || MachineMenu.IsAssigned(editForm.Nest, machine) || editForm.RefuseIfReadOnly("Machine"))
                return;

            var nest = editForm.Nest;
            var views = ViewsOf(nest);
            if (WarnIfPlateWorkBusy(views, "Machine"))
                return;

            editForm.RecordChange("Machine", () =>
            {
                MachineSettings.Source.ApplyMachine(nest, machine, editForm.PlateManager,
                    views.Select(view => view.CutOffSettings));
            });
            foreach (var view in views)
                view.Invalidate();
            statusBar.UpdatePlate();
        }

        private async void EditNest_Click(object sender, EventArgs e)
        {
            if (activeForm == null)
                return;
            await activeForm.ShowNestInfoEditorAsync();
            statusBar.UpdatePlate(); // Material and thickness may have changed.
        }

        private void Clamps_Click(object sender, EventArgs e) =>
            EditNestSetup("Clamps",
                (nest, machine) => new ClampsForm(nest.PlateDefaults.ClampRail, nest.Units,
                    MachineSettings.LoadClampSettings(machine), machine?.Name ?? nest.Machine?.Name,
                    machine == null ? null : settings => MachineSettings.SaveClampSettings(machine.Id, settings)),
                (nest, form) => form.Editor.ApplyTo(nest));

        private void SupportGrid_Click(object sender, EventArgs e) =>
            EditNestSetup("Support Bed",
                (nest, machine) => new SupportGridForm(nest.SupportBed, nest.Units,
                    MachineSettings.LoadSupportGridSettings(machine), machine?.Name ?? nest.Machine?.Name,
                    machine == null ? null : settings => MachineSettings.SaveSupportGridSettings(machine.Id, settings)),
                (nest, form) => nest.SetSupportBed(form.Bed));

        /// <summary>
        /// Shows a nest setup dialog for the active nest, made with the nest's machine (null when
        /// it has none) so the dialog can save that machine's defaults, and records applying it as
        /// one nest edit named <paramref name="label"/>.
        /// </summary>
        private void EditNestSetup<TForm>(string label, Func<Nest, MachineConfig, TForm> createForm, Action<Nest, TForm> apply)
            where TForm : Form
        {
            var editForm = activeForm;
            if (editForm == null)
                return;

            var nest = editForm.Nest;
            var views = ViewsOf(nest);
            if (WarnIfPlateWorkBusy(views, label))
                return;

            using var form = createForm(nest, MachineSettings.FindMachine(nest.Machine));
            if (form.ShowDialog(this) != DialogResult.OK)
                return;

            // Saving as machine defaults inside the dialog is not a nest edit; applying is.
            editForm.RecordChange(label, () => apply(nest, form));
            foreach (var view in views)
                view.Invalidate();
        }

        private void RemoveEmptyPlates_Click(object sender, EventArgs e) => WithActive(f => f.RemoveEmptyPlates());

        private void ClearNest_Click(object sender, EventArgs e)
        {
            var editForm = activeForm;
            if (editForm == null)
                return;

            const string busy = "Finish or cancel the current nesting, save or plate action first.";
            if (storage.IsSaving)
            {
                MessageBox.Show(this, busy, "Clear Nest", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (!TryBeginPlateCommand(editForm.Nest, busy, "Clear Nest"))
                return;

            var result = MessageBox.Show(
                this,
                "Remove all plates and parts from this nest?\nOne empty plate will remain.",
                "Clear Nest",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2
            );

            if (result != DialogResult.Yes)
                return;

            editForm.ClearNest();
        }

        private void LoadFirstPlate_Click(object sender, EventArgs e) => WithActive(f => f.PlateManager.LoadFirst());

        private void LoadLastPlate_Click(object sender, EventArgs e) => WithActive(f => f.PlateManager.LoadLast());

        private void LoadPreviousPlate_Click(object sender, EventArgs e) => WithActive(f => f.PlateManager.LoadPrevious());

        private void LoadNextPlate_Click(object sender, EventArgs e) => WithActive(f => f.PlateManager.LoadNext());

        private RemnantViewerForm remnantViewer;

        private void ShowRemnants_Click(object sender, EventArgs e)
        {
            if (activeForm?.PlateView?.Plate == null)
                return;

            var plate = activeForm.PlateView.Plate;

            // Minimum remnant dimension = smallest part bbox dimension on the plate.
            var minDim = 0.0;
            var nest = activeForm.Nest;
            if (nest != null)
            {
                foreach (var drawing in nest.Drawings)
                {
                    var bbox = drawing.Program.BoundingBox();
                    var dim = System.Math.Min(bbox.Width, bbox.Length);
                    if (minDim == 0 || dim < minDim)
                        minDim = dim;
                }
            }

            var finder = RemnantFinder.FromPlate(plate);

            if (remnantViewer == null || remnantViewer.IsDisposed)
            {
                remnantViewer = new RemnantViewerForm();
                remnantViewer.Owner = this;

                // Position next to the main form's right edge.
                var screen = Screen.FromControl(this);
                remnantViewer.Location = new Point(
                    System.Math.Min(Right, screen.WorkingArea.Right - remnantViewer.Width),
                    Top
                );
            }

            remnantViewer.LoadRemnants(finder, minDim, activeForm.PlateView);
            remnantViewer.Show();
            remnantViewer.BringToFront();
        }

        private async void RunAutoNest_Click(object sender, EventArgs e)
        {
            var target = activeForm;
            if (target == null || target.IsDisposed || target.PlateView.Plate == null)
                return;
            if (!TryBeginPlateCommand(target.Nest,
                    "Finish or cancel the current plate operation before Auto Nest.", "Auto Nest"))
                return;

            var command = AutoNestCommand.Prompt(this, target);
            if (command == null)
                return;
            EngineSelection.EngineName = command.EngineName;
            engineComboBox.SelectedItem = command.EngineName;
            using var cts = new CancellationTokenSource();
            nestingCts = cts;
            SetNestingLockout(true);
            try
            {
                await command.RunAsync(cts);
            }
            finally
            {
                SetNestingLockout(false);
                nestingCts = null;
            }
        }

        /// <summary>Shows what Fill Remaining Space has to say; null shows message boxes.</summary>
        internal Action<string> FillRemainingSpaceNotice { get; set; }

        private async void FillRemainingSpace_Click(object sender, EventArgs e)
        {
            var target = activeForm;
            if (target == null || target.IsDisposed || !CanFillActive)
                return;
            if (!TryBeginPlateCommand(target.Nest,
                    "Finish or cancel the current plate operation before Fill Remaining Space.",
                    FillRemainingSpace.Title))
                return;

            var command = FillRemainingSpaceCommand.Prompt(this, target, FillRemainingSpaceNotice);
            if (command == null)
                return;
            using var cts = new CancellationTokenSource();
            nestingCts = cts;
            SetNestingLockout(true);
            try
            {
                await command.RunAsync(cts);
            }
            finally
            {
                SetNestingLockout(false);
                nestingCts = null;
            }
        }

        private void ValidateNest_Click(object sender, EventArgs e)
        {
            var editForm = activeForm;
            if (editForm == null)
                return;

            if (!TryBeginPlateCommand(editForm.Nest,
                    "Finish or cancel the current nesting or plate action before validating.", "Validate Nest"))
                return;

            editForm.OpenValidationInspection();
        }

        private bool checkingPostLedgerCodes;

        // The Post button posts with the post of the nest's machine; without one it says why and
        // opens the list to pick from.
        private async void PostButton_Click(object sender, EventArgs e)
        {
            var editForm = activeForm;
            if (editForm == null)
                return;

            var machinePost = FindMachinePost(editForm.Nest);
            if (machinePost.Post == null)
            {
                statusLabel1.Text = machinePost.Problem;
                postButton.ShowDropDown();
                return;
            }
            await PostNestAsync(editForm, machinePost.Post);
        }

        private async void PostProcessor_Click(object sender, EventArgs e)
        {
            var editForm = activeForm;
            if (editForm == null || ((ToolStripMenuItem)sender).Tag is not IPostProcessor postProcessor)
                return;

            var question = FindMachinePost(editForm.Nest).MismatchQuestion(postProcessor);
            if (question == null || ConfirmOtherPost(question))
                await PostNestAsync(editForm, postProcessor);
        }

        internal virtual MachinePost FindMachinePost(Nest nest) => MachineSettings.Source.PostFor(nest, loadedPosts);

        internal virtual bool ConfirmOtherPost(string question) =>
            MessageBox.Show(this, question, "Post", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes;

        internal virtual async Task PostNestAsync(EditNestForm editForm, IPostProcessor postProcessor)
        {
            if (checkingPostLedgerCodes)
                return;

            // Item codes another nest took since Auto Nest are asked about on every post.
            checkingPostLedgerCodes = true;
            try
            {
                var recheck = new LedgerCodeRecheck(text =>
                {
                    if (!IsDisposed)
                        statusLabel1.Text = text;
                });
                if (!await recheck.ConfirmAsync(this, editForm, "Post") || IsDisposed || editForm.IsDisposed)
                    return;
            }
            finally
            {
                checkingPostLedgerCodes = false;
            }

            // Closed progress windows can still have a fill awaiting its final commit.
            // Keep the nest stable throughout verification and all owned modal dialogs.
            if (MdiChildren.OfType<EditNestForm>().Any(form => form.CuttingInspection != null))
            {
                MessageBox.Show(this, "Close cutting inspection before posting. Posting will run fresh checks.",
                    "Verify Nest Before Posting", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (!TryBeginPlateCommand(editForm.Nest,
                    "Finish or cancel the current nesting or plate action before posting.",
                    "Verify Nest Before Posting"))
                return;

            var isMachinesPost = FindMachinePost(editForm.Nest).Mismatch(postProcessor) == null;
            var command = new PostCommand(this, editForm.Nest, postProcessor, editForm.PostSource, isMachinesPost);
            if (command.Run())
                editForm.NotePosted();
            else
                editForm.RefreshProgress();
            if (command.Posted.Count > 0)
                statusLabel1.Text = $"Posted {PostedText(command.Posted)}";
        }

        private static string PostedText(IReadOnlyList<string> files) =>
            files.Count == 1 ? files[0] : $"{files.Count} programs to {Path.GetDirectoryName(files[0])}";

        private void CalculateNestCutTime_Click(object sender, EventArgs e) => WithActive(f => f.CalculateNestCutTime());

        private void CostEstimate_Click(object sender, EventArgs e) => WithActive(f => f.ShowCostEstimate());

        private void NestRemoveLeadIns_Click(object sender, EventArgs e) => WithActive(f => f.RemoveLeadInsAllPlates());

        // Finds the lead-ins first and changes nothing until the user has seen the list.
        private void NestRemoveImportedLeadIns_Click(object sender, EventArgs e)
        {
            const string title = NestCommands.RemoveImportedLeadInsTitle;
            var editForm = activeForm;
            if (editForm == null || editForm.RefuseIfReadOnly(title))
                return;

            if (storage.IsSaving)
            {
                MessageBox.Show(this, NestCommands.ClearNestBusyMessage, title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            // The inspection panel holds a proposal made from the programs this would change.
            if (MdiChildren.OfType<EditNestForm>().Any(form => form.CuttingInspection != null))
            {
                MessageBox.Show(this, "Close cutting inspection first.", title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (!TryBeginPlateCommand(editForm.Nest, NestCommands.ClearNestBusyMessage, title))
                return;

            var found = ImportedLeadIns.Find(editForm.Nest);
            if (!found.Any)
            {
                MessageBox.Show(this, NestCommands.NoImportedLeadInsMessage, title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var result = MessageBox.Show(
                this,
                NestCommands.RemoveImportedLeadInsQuestion(found),
                title,
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2
            );

            if (result == DialogResult.Yes)
                editForm.RemoveImportedLeadIns();
        }

        #endregion Nest Menu Events
    }
}
