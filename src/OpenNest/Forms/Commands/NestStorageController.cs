using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenNest.Data;
using OpenNest.Engine.BestFit;
using OpenNest.IO;

namespace OpenNest.Forms.Commands
{
    /// <summary>
    /// Nest-database open and save for the main window. Tracks the in-progress open and save
    /// so the owner can lock storage settings and saving; <see cref="StateChanged"/> fires
    /// whenever either changes.
    /// </summary>
    internal sealed class NestStorageController
    {
        private static readonly TimeSpan NameCheckTimeout = TimeSpan.FromSeconds(3);

        private readonly Form owner;
        private readonly Action<string> showStatus;
        private readonly LedgerCodeRecheck ledgerRecheck;

        public NestStorageController(Form owner, Action<string> showStatus)
        {
            this.owner = owner;
            this.showStatus = showStatus;
            ledgerRecheck = new LedgerCodeRecheck(text =>
            {
                if (!owner.IsDisposed)
                    showStatus(text);
            });
        }

        public event EventHandler StateChanged;

        /// <summary>True while a background save serializes a live nest.</summary>
        public bool IsSaving { get; private set; }

        public bool IsOpening { get; private set; }

        public bool IsBusy => IsSaving || IsOpening;

        /// <summary>
        /// Lets the user pick a saved nest, then opens it as
        /// <see cref="OpenAsync(Guid, Action{Nest, NestReader, NestCurrentSnapshot})"/> does.
        /// </summary>
        public async Task OpenAsync(Action<Nest, NestReader, NestCurrentSnapshot> load)
        {
            Guid id;
            try
            {
                var repository = NestStorage.CreateRepository();
                var serverUrl = NestStorage.Settings.ServerUrl;
                using var dlg = new SavedNestsForm(repository, serverUrl)
                {
                    ThicknessMachines = MachineSettings.LoadMachines(),
                };
                if (dlg.ShowDialog(owner) != DialogResult.OK)
                    return;
                id = dlg.SelectedId;
            }
            catch (Exception ex)
            {
                ShowError("open", ex);
                return;
            }
            await OpenAsync(id, load);
        }

        /// <summary>
        /// Reads the current revision of the saved nest <paramref name="id"/>;
        /// <paramref name="load"/> receives the nest with its current metadata applied, the
        /// reader for its warnings, and the snapshot that identifies the remote copy.
        /// </summary>
        public async Task OpenAsync(Guid id, Action<Nest, NestReader, NestCurrentSnapshot> load)
        {
            try
            {
                var repository = NestStorage.CreateRepository();
                var serverUrl = NestStorage.Settings.ServerUrl;
                SetOpening(true);
                var snapshot = await NestHistorySession.ReadCurrentAsync(repository, id, serverUrl);
                using var stream = new MemoryStream(snapshot.Archive);
                var reader = new NestReader(stream) { BestFitStore = BestFitCacheStore.Shared };
                var nest = reader.Read();
                // Metadata edits create revisions without rewriting the archive. Use their
                // current editable fields rather than silently reverting them on the next save.
                nest.Name = snapshot.Metadata.Name;
                nest.Customer = snapshot.Metadata.Customer;
                nest.JobNumber = snapshot.Metadata.JobNumber;
                nest.Notes = snapshot.Metadata.Comments;
                nest.Status = snapshot.Metadata.Status;
                nest.MadeBy = snapshot.Metadata.MadeBy;
                nest.DateLastModified = snapshot.Metadata.DateModified;
                load(nest, reader, snapshot);
            }
            catch (Exception ex)
            {
                ShowError("open", ex);
            }
            finally
            {
                SetOpening(false);
            }
        }

        public Task SaveAsync(EditNestForm form) => SaveAsync(form, saveCopy: false);

        public async Task SaveAsAsync(EditNestForm form)
        {
            // A pending upload is reconciled without writing, so only ask for a name
            // when this click will actually create the copy.
            string copyName = null;
            if (!form.Document.PendingCreateRequiresReconciliation)
            {
                using var dlg = new NestNameForm(form.Nest.Name);
                if (dlg.ShowDialog(owner) != DialogResult.OK)
                    return;
                copyName = dlg.NestName;
            }
            await SaveAsync(form, saveCopy: true, copyName);
        }

        private async Task SaveAsync(EditNestForm form, bool saveCopy, string copyName = null)
        {
            var originalName = form.Nest.Name;
            var renamed = false;
            SetSaving(true);
            try
            {
                var serverUrl = NestStorage.Settings.ServerUrl;
                var repository = NestStorage.CreateRepository();
                if (form.Document.PendingCreateRequiresReconciliation)
                {
                    var reconciled = await form.Document.ReconcilePendingCreateAsync(repository, serverUrl);
                    if (!owner.IsDisposed)
                        showStatus(reconciled is null
                            ? $"No pending nest was found. Review your work, then {(form.Document.PendingCreateWasCopy ? "Save As" : "Save")} again to retry the same ID."
                            : $"Found saved version {reconciled.Revision}. Review the current nest before saving again.");
                    return; // Never combine reconciliation with a write in the same click.
                }
                // Item codes another nest took since Auto Nest are asked about on every save.
                if (!await ledgerRecheck.ConfirmAsync(owner, form, saveCopy ? "Save As" : "Save", asCopy: saveCopy))
                    return;
                if (copyName != null)
                    form.Nest.Name = copyName;
                else if (!saveCopy && form.Document.IsFirstDatabaseSave(serverUrl)
                    && form.Nest.Name != form.Document.AcceptedDuplicateName)
                {
                    var chosen = await ChooseFirstSaveNameAsync(repository, form.Nest.Name);
                    if (chosen is null)
                    {
                        if (!owner.IsDisposed)
                            showStatus("Save canceled");
                        return;
                    }
                    renamed = chosen != originalName;
                    form.Nest.Name = chosen;
                }
                // The save marks the history's current state saved, so it must include every edit.
                form.RecordUnrecordedChange();
                var saved = await form.Document.SaveToDatabaseAsync(
                    repository, serverUrl, saveCopy);
                if (!form.IsDisposed)
                {
                    form.UpdateTitle();
                    _ = form.HoldStatus.RefreshAfterSaveAsync();
                }
                if (!owner.IsDisposed)
                    showStatus($"Saved {saved.Name} to nest database");
            }
            catch (Exception ex)
            {
                // Keep the new name only while its copy may still be pending on the server;
                // otherwise a later Save would rename the original nest.
                if (copyName != null && !form.Document.PendingCreateWasCopy)
                    form.Nest.Name = originalName;
                // Likewise a duplicate-name rename only sticks once its upload may exist.
                if (renamed && form.Document.PendingCreateId == Guid.Empty)
                    form.Nest.Name = originalName;
                if (!owner.IsDisposed)
                    ShowError("save", ex);
            }
            finally
            {
                SetSaving(false);
            }
        }

        /// <summary>
        /// The name for a nest's first upload: its own name unless another server nest
        /// already has it, in which case the user confirms or edits a newly allocated name.
        /// Null when the user cancels. A failed check keeps the current name.
        /// </summary>
        private async Task<string> ChooseFirstSaveNameAsync(INestRepository repository, string name)
        {
            var year = DateTime.Now.Year;
            NestNameAllocation replacement;
            using (var timeout = new CancellationTokenSource(NameCheckTimeout))
                replacement = await NestNameConflicts.FindReplacementAsync(repository, name, year, timeout.Token);
            if (replacement is null)
                return name;

            NewNestFactory.KeepCounterAbove(replacement);
            using var dlg = new NestNameForm(replacement.Name, "Save",
                $"A nest named \"{name}\" is already on the server. Save this nest as:");
            return dlg.ShowDialog(owner) == DialogResult.OK ? dlg.NestName : null;
        }

        public void ShowError(string action, Exception ex) =>
            MessageBox.Show(owner, $"Could not {action} nest: {ex.Message}",
                "Nest Storage", MessageBoxButtons.OK, MessageBoxIcon.Error);

        private void SetOpening(bool value)
        {
            IsOpening = value;
            OnStateChanged();
        }

        private void SetSaving(bool value)
        {
            IsSaving = value;
            OnStateChanged();
        }

        private void OnStateChanged()
        {
            if (!owner.IsDisposed)
                StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
