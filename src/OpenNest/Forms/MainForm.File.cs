using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Engine.BestFit;
using OpenNest.Forms.Commands;
using OpenNest.IO;
using OpenNest.Reporting;

namespace OpenNest.Forms
{
    public partial class MainForm
    {
        // The Drawing Sets window while it is open, and the release it was building when it last closed.
        private DrawingSetsForm drawingSetsForm;
        private Controls.ReleaseDraft releaseDraft;
        // Past Packages while it is open.
        private PastPackagesForm pastPackagesForm;

        private EditNestForm LoadNest(Nest nest, FormWindowState windowState = FormWindowState.Maximized,
            Guid remoteId = default, string serverUrl = null, int remoteRevision = 0)
        {
            // The view follows the application's scheme, not the one the file was saved under.
            ColorSchemeRegistry.RecolorDrawings(nest);
            var editForm = new EditNestForm(nest);
            if (remoteId != Guid.Empty)
                editForm.Document.BindRemote(remoteId, serverUrl, remoteRevision);
            editForm.MdiParent = this;
            editForm.PlateView.FilesDropped += (sender, paths) => OpenDroppedNestFiles(paths);
            editForm.PlateChanged += (sender, e) =>
            {
                NavigationEnableCheck();
                statusBar.UpdatePlate();
                mnuNestClear.Enabled = CanClearActive;
            };
            editForm.WindowState = windowState;
            editForm.Show();
            editForm.PlateView.ZoomToFit();
            if (remoteId != Guid.Empty)
            {
                _ = editForm.HoldStatus.RefreshAfterSaveAsync();
                RememberServerNest(editForm, serverUrl);
            }
            return editForm;
        }

        /// <summary>Opens a .nest file in its own tab, whatever the storage mode.</summary>
        private void OpenNestFile(string path)
        {
            var reader = new NestReader(path) { BestFitStore = BestFitCacheStore.Shared };
            RememberFile(LoadNest(reader.Read()), path);
            ShowNestWarnings(reader);
        }

        /// <summary>Opens a nest read from the nest server in its own tab, bound to its record.</summary>
        private void LoadServerNest(Nest nest, NestReader reader, NestCurrentSnapshot snapshot)
        {
            LoadNest(nest, remoteId: snapshot.Metadata.Id, serverUrl: snapshot.ServerUrl,
                remoteRevision: snapshot.Metadata.Revision);
            ShowNestWarnings(reader);
        }

        /// <summary>Rereads every open nest's holds, e.g. after the storage mode or ledger changed.</summary>
        internal void RefreshLedgerHolds()
        {
            foreach (var form in MdiChildren.OfType<EditNestForm>())
                _ = form.HoldStatus.RefreshAfterSaveAsync();
        }

        /// <summary>
        /// Opens a nest that is already on the nest server (a drawing set release made it) in
        /// its own tab, bound to that record so the next Save updates it.
        /// </summary>
        internal void OpenServerNest(Nest nest, NestRecord record)
        {
            ArgumentNullException.ThrowIfNull(nest);
            ArgumentNullException.ThrowIfNull(record);
            // Make Nests nested it in a tab already: that tab becomes the saved nest.
            if (MdiChildren.OfType<EditNestForm>().FirstOrDefault(f => ReferenceEquals(f.Nest, nest)) is { } shown)
            {
                shown.Document.BindRemote(record.Id, NestStorage.Settings.ServerUrl, record.Revision);
                // The release saved the tab's nest as it stands, so closing it later must not
                // save it again: that would move the draft past the revision a release chose.
                shown.MarkSaved();
                releaseTabs.Remove(shown);
                _ = shown.HoldStatus.RefreshAfterSaveAsync();
                RememberServerNest(shown, NestStorage.Settings.ServerUrl);
                return;
            }
            var windowState = ActiveMdiChild?.WindowState ?? FormWindowState.Maximized;
            LoadNest(nest, windowState, record.Id, NestStorage.Settings.ServerUrl, record.Revision);
        }

        /// <summary>True when a tab holds the server nest <paramref name="id"/>.</summary>
        internal bool IsServerNestOpen(Guid id) =>
            id != Guid.Empty && MdiChildren.OfType<EditNestForm>().Any(form => form.Document.RemoteId == id);

        #region File Menu Events

        private async void New_Click(object sender, EventArgs e)
        {
            var windowState =
                ActiveMdiChild != null ? ActiveMdiChild.WindowState : FormWindowState.Maximized;

            LoadNest(await NewNestFactory.CreateAsync(this), windowState);
        }

        private async void Open_Click(object sender, EventArgs e)
        {
            if (NestStorage.Settings.Mode == NestStorageMode.File)
            {
                using var dlg = new OpenFileDialog { Filter = NestFormat.FileFilter, Multiselect = true };
                if (dlg.ShowDialog(this) == DialogResult.OK)
                    OpenNestFile(dlg.FileName);
                return;
            }

            await storage.OpenAsync(LoadServerNest);
        }

        private void ShowNestWarnings(NestReader reader)
        {
            if (reader.Warnings.Count > 0)
                MessageBox.Show(this, string.Join(Environment.NewLine, reader.Warnings),
                    "Nest Load Warnings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        /// <summary>
        /// File mode: the BOM import dialog, which makes nests directly and, with Nest after
        /// creating ticked, has Auto Nest run on each. Database mode: a BOM becomes a drawing set
        /// instead (Drawing Sets &gt; More &gt; Import BOM), whose Make Nests makes the nests.
        /// </summary>
        private async void ImportBom_Click(object sender, EventArgs e)
        {
            if (NestStorage.Settings.IsDatabaseMode)
            {
                ShowDrawingSets(importBom: true);
                return;
            }

            using var form = new BomImportForm();
            await RunImportBomAsync(form, dialog => dialog.ShowDialog(this));
        }

        private void FileMenu_Opening(object sender, EventArgs e)
        {
            // The drawing library and sets live on the nest server; File mode has nothing to browse.
            var databaseMode = NestStorage.Settings.IsDatabaseMode;
            mnuFile.DropDown.ShowItemToolTips = true;
            mnuFileDrawingLibrary.Enabled = databaseMode;
            mnuFileDrawingLibrary.ToolTipText = databaseMode ? "" : NestStorage.DatabaseModeOnly;
            mnuFileDrawingSets.Enabled = databaseMode;
            mnuFileDrawingSets.ToolTipText = databaseMode ? "" : NestStorage.DatabaseModeOnly;
            mnuFileImportBom.ToolTipText = databaseMode
                ? "Imports the BOM into a new drawing set; Make Nests then makes its nests."
                : "";
        }

        /// <summary>
        /// Opens the Drawing Sets window on its Library tab, which edits the drawings' details and
        /// settings; needs no open nest. Drawings are added to sets or released from it, never to a nest.
        /// </summary>
        private void FileDrawingLibrary_Click(object sender, EventArgs e) => ShowDrawingSets(libraryTab: true);

        /// <summary>
        /// Browses, edits and releases drawing sets; needs no open nest, since a release
        /// creates or merges into nests and opens each in its own tab.
        /// </summary>
        private void DrawingSets_Click(object sender, EventArgs e) => ShowDrawingSets();

        private void ShowDrawingSets(bool importBom = false, bool libraryTab = false)
        {
            if (!NestStorage.Settings.IsDatabaseMode)
                return;

            // One Drawing Sets window at a time: a second menu click brings it forward on the tab asked for.
            if (drawingSetsForm is { IsDisposed: false } open)
            {
                if (open.WindowState == FormWindowState.Minimized)
                    open.WindowState = FormWindowState.Normal;
                open.Activate();
                if (libraryTab)
                    open.ShowLibrary();
                else if (importBom)
                    _ = open.ImportBomAsync();
                else
                    open.ShowSets();
                return;
            }

            IDrawingLibraryStore library;
            IDrawingSetStore sets;
            INestRepository nests;
            try
            {
                library = NestStorage.CreateDrawingLibrary();
                sets = NestStorage.CreateDrawingSetStore();
                nests = NestStorage.CreateRepository();
            }
            catch (ArgumentException ex)
            {
                MessageBox.Show(this, ex.Message, "Drawing Sets", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            // A window of its own, beside the main window rather than in it: the main window's
            // menus and toolbar edit nests. It is modeless but owned by the main window, so it
            // stays in front of it; it keeps its taskbar button to minimize while nesting runs.
            var form = new DrawingSetsForm(sets, library, NestStorage.Settings.ServerUrl)
            {
                Icon = Icon,
                ShowIcon = true,
                ShowInTaskbar = true,
                MinimizeBox = true,
            };
            form.EnableRelease(nests, OpenServerNest, IsServerNestOpen, this);
            form.RestoreRelease(releaseDraft);
            releaseDraft = null;
            // The nests a release made open here, so this window comes forward to show them.
            form.NestsOpened += (_, _) => Activate();
            if (libraryTab)
                form.ShowLibrary();
            form.ImportBomWhenShown = importBom;
            MainWindowSettings.LoadDrawingSets(form);
            form.FormClosed += (_, _) =>
            {
                // A release not yet made is kept for the next time the window opens in this run.
                releaseDraft = form.TakeRelease();
                MainWindowSettings.SaveDrawingSets(form);
                if (drawingSetsForm == form)
                    drawingSetsForm = null;
            };
            drawingSetsForm = form;
            form.Show(this);
        }

        private async void Save_Click(object sender, EventArgs e)
        {
            if (activeForm != null)
                await SaveNestAsync(activeForm);
        }

        /// <summary>Saves <paramref name="form"/>'s nest to the nest storage in use.</summary>
        internal async Task SaveNestAsync(EditNestForm form)
        {
            if (storage.IsSaving || RefuseSaveDuringRelease(form))
                return;
            var savedBefore = form.Document.LastSaveDate;
            if (NestStorage.Settings.Mode == NestStorageMode.File)
            {
                form.Save();
                RememberSavedFile(form, savedBefore);
            }
            else
            {
                await storage.SaveAsync(form);
                RememberSavedToServer(form, savedBefore);
            }
        }

        // A save that was canceled or failed leaves the last save's date as it was.
        private void RememberSavedFile(EditNestForm form, DateTime savedBefore)
        {
            if (form.Document.LastSaveDate != savedBefore)
                RememberFile(form, form.Document.LastSavePath);
        }

        // The storage settings are locked while a save runs, so the server is still the one saved to.
        private void RememberSavedToServer(EditNestForm form, DateTime savedBefore)
        {
            if (!form.IsDisposed && form.Document.LastSaveDate != savedBefore)
                RememberServerNest(form, NestStorage.Settings.ServerUrl);
        }

        private async void SaveAs_Click(object sender, EventArgs e)
        {
            var form = activeForm;
            if (form == null || storage.IsSaving || RefuseSaveDuringRelease(form))
                return;
            var savedBefore = form.Document.LastSaveDate;
            if (NestStorage.Settings.Mode == NestStorageMode.File)
            {
                form.SaveAs();
                RememberSavedFile(form, savedBefore);
            }
            else
            {
                await storage.SaveAsAsync(form);
                RememberSavedToServer(form, savedBefore);
            }
        }

        private void Storage_StateChanged(object sender, EventArgs e)
        {
            storageModeMenu.Enabled = !storage.IsBusy;
            mnuToolsOptions.Enabled = !storage.IsBusy;
            EnableCheck();
            UpdateUndoMenu();
        }

        private void StorageMode_Click(object sender, EventArgs e)
        {
            using var dlg = new StorageModeForm();
            if (dlg.ShowDialog(this) != DialogResult.OK)
                return;
            try
            {
                // A File-mode save leaves the server's saved name alone: its boxes were disabled.
                NestStorage.Save(dlg.SelectedMode, dlg.ServerUrl,
                    dlg.SelectedMode == NestStorageMode.Database ? dlg.ServerName : null);
                statusLabel1.Text = $"Nest storage: {dlg.SelectedMode}";
                foreach (var form in MdiChildren.OfType<EditNestForm>())
                    form.UpdateDrawingLibraryCommand();
                RefreshLedgerHolds();
                EnableCheck();
                _ = serverJobsStatus?.RefreshAsync();
                if (!NestStorage.Settings.IsDatabaseMode)
                    serverJobsForm?.Close();
            }
            catch (Exception ex)
            {
                storage.ShowError("change storage mode", ex);
            }
        }

        private void ExportNest_Click(object sender, EventArgs e)
        {
            var form = activeForm;
            if (form == null)
                return;
            using var dlg = new SaveFileDialog { Filter = NestFormat.FileFilter, FileName = form.Nest.Name };
            if (dlg.ShowDialog(this) != DialogResult.OK)
                return;
            try
            {
                // Export never changes the document's save path, remote id, or nest name.
                new NestWriter(form.Nest) { BestFitStore = BestFitCacheStore.Shared }.Write(dlg.FileName);
                statusLabel1.Text = $"Saved a copy to {dlg.FileName}";
            }
            catch (Exception ex)
            {
                storage.ShowError("export", ex);
            }
        }

        private void Export_Click(object sender, EventArgs e) => WithActive(f => f.Export());

        private void ExportAll_Click(object sender, EventArgs e) => WithActive(form =>
        {
            if (IsNestJobBusy() || form.IsFillRunning)
            {
                MessageBox.Show(this, "Finish or cancel the current nesting first.", "Export All Plates",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (form.ExportAll() is { } summary)
                statusLabel1.Text = summary;
        });

        /// <summary>
        /// Renders the report to a private temporary file and opens it in a viewer to save or
        /// print. The viewer's Save As is the only way to keep the PDF, with or without WebView2.
        /// </summary>
        private void ViewNestReport_Click(object sender, EventArgs e)
        {
            var form = activeForm;
            if (form == null || !TryCaptureReportTargets(form, out var targets))
                return;

            string path;
            try
            {
                path = NestReportExport.CreateViewPath(targets.SuggestedFileName);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ReportFailure(targets, ex);
                return;
            }

            if (!TryWriteNestReport(form, targets, path))
            {
                NestReportViewerForm.DeleteReportFolder(path);
                return;
            }
            ShowReportViewer(path, targets);
        }

        /// <summary>Every part drawing of the active nest, one printout page each.</summary>
        private void ViewPartPrintouts_Click(object sender, EventArgs e)
        {
            var form = activeForm;
            if (form == null)
                return;
            ViewPartPrintouts(form, form.Nest.Drawings.Where(drawing => !drawing.IsCutOff).ToList());
        }

        /// <summary>
        /// Renders printouts to a private temporary file and opens them in the report viewer to
        /// save or print. Printouts read drawings only, so a running fill does not block them.
        /// </summary>
        internal void ViewPartPrintouts(EditNestForm form, IReadOnlyList<Drawing> drawings)
        {
            if (drawings.Count == 0)
            {
                PrintoutFailure(new InvalidOperationException("The nest has no part drawings to print."));
                return;
            }

            var name = drawings.Count == 1 ? drawings[0].Name : form.Nest.Name;
            var suggested = $"{SafeFileName(name, "parts")}.printout.pdf";
            var path = Path.Combine(Path.GetTempPath(), "OpenNest", "Reports", Guid.NewGuid().ToString("N"), suggested);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                form.WritePartPrintouts(drawings, path);
            }
            catch (Exception ex)
                when (ex is InvalidOperationException
                    or NotSupportedException
                    or IOException
                    or UnauthorizedAccessException
                    or ArgumentException)
            {
                NestReportViewerForm.DeleteReportFolder(path);
                PrintoutFailure(ex);
                return;
            }
            ShowPrintoutViewer(path, form.Nest.Name, suggested);
        }

        /// <summary>
        /// File &gt; Part Labels: asks what to print, then writes stick-on labels for the active
        /// nest's parts to a private temporary file and opens it in the report viewer to print.
        /// See docs/part-labels.md.
        /// </summary>
        private void ViewPartLabels_Click(object sender, EventArgs e)
        {
            var form = activeForm;
            if (form == null)
                return;
            if (IsNestJobBusy() || form.IsFillRunning)
            {
                LabelFailure(new InvalidOperationException("Finish or cancel the current nesting first."));
                return;
            }
            string fileName;
            try
            {
                fileName = PartLabelExport.LabelFileName(form.Nest);
            }
            catch (InvalidOperationException ex)
            {
                LabelFailure(ex);
                return;
            }

            var settingsPath = Properties.AppDataSettingsProvider.DefaultPath;
            var density = PartLabelExport.CatalogDensity(form.Nest, MachineSettings.FindMachine(form.Nest.Machine),
                MachineSettings.LoadMaterials());
            using var dialog = new PartLabelsForm(form.Nest, PartLabelSettings.Read(UserSettingsFile.Read(settingsPath)), density)
            {
                ShowAlignmentPage = ViewLabelAlignmentPage,
            };
            if (ShowPartLabelsDialog(dialog) != DialogResult.OK)
                return;
            UserSettingsFile.Update(settingsPath, dialog.Settings.WriteTo);
            _ = ViewPartLabelsAsync(form, dialog.Options, fileName);
        }

        /// <summary>
        /// Captures the labels on the UI thread, so the nest is read as it stands, writes the PDF
        /// off it and opens it in the report viewer. A barcode that could not be printed is reported.
        /// </summary>
        internal async Task ViewPartLabelsAsync(EditNestForm form, PartLabelOptions options, string fileName)
        {
            string path = null;
            PartLabelSnapshot snapshot;
            try
            {
                snapshot = PartLabelExport.Capture(form.Nest, DateTimeOffset.Now,
                    MachineSettings.FindMachine(form.Nest.Machine), options);
                path = NestReportExport.CreateViewPath(fileName);
                await Task.Run(() => PartLabelExport.Write(snapshot, path));
            }
            catch (Exception ex) when (IsLabelFailure(ex))
            {
                if (path != null)
                    NestReportViewerForm.DeleteReportFolder(path);
                LabelFailure(ex);
                return;
            }
            if (!snapshot.BarcodeProblems.IsDefaultOrEmpty)
                LabelNotice("These labels have no barcode:" + Environment.NewLine
                    + string.Join(Environment.NewLine, snapshot.BarcodeProblems));
            ShowLabelViewer(path, form.Nest.Name, fileName);
        }

        private void ViewLabelAlignmentPage(LabelSheetLayout layout, double offsetX, double offsetY)
        {
            var fileName = PartLabelExport.AlignmentFileName(layout);
            string path = null;
            try
            {
                path = NestReportExport.CreateViewPath(fileName);
                PartLabelExport.WriteAlignmentPage(layout, path, offsetX, offsetY);
            }
            catch (Exception ex) when (IsLabelFailure(ex))
            {
                if (path != null)
                    NestReportViewerForm.DeleteReportFolder(path);
                LabelFailure(ex);
                return;
            }
            ShowLabelViewer(path, "Label alignment", fileName);
        }

        private static bool IsLabelFailure(Exception ex) =>
            ex is InvalidOperationException
                or NotSupportedException
                or IOException
                or UnauthorizedAccessException
                or ArgumentException;

        /// <summary>Shows the Part Labels dialog; replaceable for tests.</summary>
        internal virtual DialogResult ShowPartLabelsDialog(PartLabelsForm dialog) => dialog.ShowDialog(this);

        /// <summary>Opens rendered labels; internal so tests observe it without a WebView2 window.</summary>
        internal virtual void ShowLabelViewer(string pdfPath, string nestName, string suggestedFileName)
        {
            var viewer = new NestReportViewerForm(pdfPath, nestName, suggestedFileName, "Part Labels");
            viewer.Show(this);
        }

        /// <summary>Failure notice; internal so tests observe it without dialogs.</summary>
        internal virtual void LabelFailure(Exception error) =>
            MessageBox.Show(this, $"Could not create the part labels: {error.Message}",
                "Part Labels", MessageBoxButtons.OK, MessageBoxIcon.Warning);

        /// <summary>A note about labels that were written; internal so tests observe it without dialogs.</summary>
        internal virtual void LabelNotice(string text) =>
            MessageBox.Show(this, text, "Part Labels", MessageBoxButtons.OK, MessageBoxIcon.Information);

        /// <summary>
        /// Exports the active nest as one zip to email or store: part files, a part list and the
        /// nest report, with the customer and part numbers replaced when asked.
        /// </summary>
        private async void ExportPackage_Click(object sender, EventArgs e)
        {
            var form = activeForm;
            if (form == null)
                return;
            if (IsNestJobBusy() || form.IsFillRunning)
            {
                PackageFailure("Finish or cancel the current nesting first.");
                return;
            }

            var folder = Properties.Settings.Default.PackageFolder;
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
                folder = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            using var dialog = new ExportPackageForm(form.Nest, MachineSettings.LoadMachines(), folder)
            {
                LoadUsedNames = () => NestStorage.ExportedPackages.NamesAsync(),
            };
            if (ShowPackageDialog(dialog) != DialogResult.OK)
                return;
            statusLabel1.Text = $"Saved the package to {dialog.Result.ZipPath}";
            ShowPackage(dialog.Result.ZipPath);
            if (dialog.Result.Record is not { } record)
                return;
            var problem = await NestStorage.ExportedPackages.RecordAsync(record);
            if (IsDisposed)
                return;
            pastPackagesForm?.RefreshPackages();
            if (problem != null)
                PackageFailure(problem);
        }

        private void PastPackages_Click(object sender, EventArgs e)
        {
            if (pastPackagesForm is { IsDisposed: false })
            {
                pastPackagesForm.Activate();
                return;
            }
            pastPackagesForm = new PastPackagesForm(NestStorage.ExportedPackages);
            pastPackagesForm.FormClosed += (_, _) => pastPackagesForm = null;
            pastPackagesForm.Show(this);
        }

        /// <summary>Shows the options dialog; internal so tests drive it without a modal loop.</summary>
        internal virtual DialogResult ShowPackageDialog(ExportPackageForm dialog) => dialog.ShowDialog(this);

        /// <summary>Shows the new package selected in its folder, ready to attach; internal so tests observe it.</summary>
        internal virtual void ShowPackage(string zipPath)
        {
            try
            {
                // Started in the folder it shows, not in ours, which an update must be able to replace.
                using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                    "explorer.exe", $"/select,\"{zipPath}\"")
                { WorkingDirectory = Path.GetDirectoryName(zipPath) });
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // The status bar already says where it is.
            }
        }

        /// <summary>Failure notice; internal so tests observe it without dialogs.</summary>
        internal virtual void PackageFailure(string message) =>
            MessageBox.Show(this, message, "Export Package", MessageBoxButtons.OK, MessageBoxIcon.Warning);

        private static string SafeFileName(string name, string fallback)
        {
            if (string.IsNullOrWhiteSpace(name))
                return fallback;
            var invalid = Path.GetInvalidFileNameChars();
            return new string(name.Trim().Select(c => Array.IndexOf(invalid, c) >= 0 ? '_' : c).ToArray());
        }

        /// <summary>Opens rendered printouts; internal so tests observe it without a WebView2 window.</summary>
        internal virtual void ShowPrintoutViewer(string pdfPath, string nestName, string suggestedFileName)
        {
            var viewer = new NestReportViewerForm(pdfPath, nestName, suggestedFileName, "Part Printouts");
            viewer.Show(this);
        }

        /// <summary>Failure notice; internal so tests observe it without dialogs.</summary>
        internal virtual void PrintoutFailure(Exception error) =>
            MessageBox.Show(this, $"Could not create the part printout: {error.Message}",
                "Part Printouts", MessageBoxButtons.OK, MessageBoxIcon.Warning);

        // The report never depends on a selected post or NC output; it only needs a
        // quiescent nest so the snapshot is coherent.
        private bool TryCaptureReportTargets(EditNestForm form, out EditNestForm.NestReportTargets targets)
        {
            try
            {
                targets = form.CaptureReportTargets(IsNestJobBusy);
                return true;
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                ReportFailure(null, ex);
                targets = null;
                return false;
            }
        }

        private bool TryWriteNestReport(EditNestForm form, EditNestForm.NestReportTargets targets, string destination)
        {
            try
            {
                form.WriteNestReport(targets, destination, IsNestJobBusy);
                return true;
            }
            catch (Exception ex)
                when (ex is InvalidOperationException
                    or NotSupportedException
                    or InvalidDataException
                    or IOException
                    or UnauthorizedAccessException
                    or ArgumentException)
            {
                // Failures describe the captured target; an active-document switch is irrelevant.
                ReportFailure(targets, ex);
                return false;
            }
        }

        /// <summary>Opens the rendered report; internal so tests observe it without a WebView2 window.</summary>
        internal virtual void ShowReportViewer(string pdfPath, EditNestForm.NestReportTargets targets)
        {
            var viewer = new NestReportViewerForm(pdfPath, targets.Nest.Name, targets.SuggestedFileName);
            viewer.Show(this);
        }

        /// <summary>Failure notice naming the fixed target; internal so tests observe it without dialogs.</summary>
        internal virtual void ReportFailure(
            EditNestForm.NestReportTargets targets,
            Exception error) =>
            MessageBox.Show(this,
                $"Could not create the nest report{(targets == null ? "" : $" for '{targets.Nest.Name}'")}: {error.Message}",
                "Nest Report", MessageBoxButtons.OK, MessageBoxIcon.Warning);

        private void Exit_Click(object sender, EventArgs e)
        {
            Close();
        }

        #endregion File Menu Events
    }
}
