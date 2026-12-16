using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenNest.Data;
using OpenNest.Desktop;

namespace OpenNest.Forms
{
    /// <summary>
    /// Nest &gt; Update Drawings: lists the nest's drawings with their library revision and the
    /// latest one, and plans updating the checked ones (<see cref="LibraryDrawingUpdate"/>). Nothing
    /// changes here: on OK the caller applies <see cref="PlannedUpdate"/> as one undo step.
    /// </summary>
    public partial class UpdateDrawingsForm : Form
    {
        private const string Caption = "Update Drawings";

        private readonly Nest nest;
        private readonly string serverUrl;
        private readonly IDrawingLibraryStore library;
        private readonly Drawing selected;
        private readonly CancellationTokenSource closing = new();
        private bool busy;

        /// <summary>Shows a message and returns the operator's answer; replaced by tests.</summary>
        internal Func<string, MessageBoxButtons, MessageBoxIcon, DialogResult> ShowMessage { get; set; }

        /// <summary>The planned update, set when the dialog closes with OK.</summary>
        public LibraryDrawingUpdate PlannedUpdate { get; private set; }

        /// <param name="selected">The drawing to check at first; null checks every one with a newer revision.</param>
        public UpdateDrawingsForm(IDrawingLibraryStore library, string serverUrl, Nest nest, Drawing selected = null)
        {
            this.library = library ?? throw new ArgumentNullException(nameof(library));
            this.nest = nest ?? throw new ArgumentNullException(nameof(nest));
            this.serverUrl = serverUrl ?? "";
            this.selected = selected;
            InitializeComponent();
            OpenNest.Controls.GridStyle.SizeColumnsOnceToContent(drawingGrid);
            Text = $"{Caption} — {this.serverUrl}";
            ShowMessage = (text, buttons, icon) => MessageBox.Show(this, text, Caption, buttons, icon);
            FormClosed += (_, _) => closing.Cancel();
        }

        private async void UpdateDrawingsForm_Shown(object sender, EventArgs e) => await LoadAsync();

        private async void UpdateButton_Click(object sender, EventArgs e) => await UpdateCheckedAsync();

        /// <summary>Compares the nest with the library and fills the list.</summary>
        internal Task LoadAsync() => RunAsync("Checking the drawing library...", "Could not read the drawing library", async () =>
        {
            var candidates = await LibraryDrawingUpdate.FindAsync(nest, serverUrl, library, closing.Token);
            if (IsDisposed)
                return;

            drawingGrid.Rows.Clear();
            foreach (var candidate in candidates.OrderBy(c => c.CanUpdate ? 0 : 1))
            {
                var check = candidate.CanUpdate && (selected == null || ReferenceEquals(selected, candidate.Drawing));
                var row = drawingGrid.Rows[drawingGrid.Rows.Add(check, candidate.Drawing.Name,
                    candidate.NestRevision?.ToString() ?? "", candidate.LatestRevision?.ToString() ?? "",
                    candidate.Drawing.Quantity.Nested, candidate.CanUpdate ? "Newer revision available" : candidate.Reason)];
                row.Tag = candidate;
                if (candidate.CanUpdate)
                    continue;
                row.Cells[checkColumn.Index].ReadOnly = true;
                row.DefaultCellStyle.ForeColor = System.Drawing.SystemColors.GrayText;
            }

            var available = candidates.Count(c => c.CanUpdate);
            statusLabel.Text = available switch
            {
                0 => "No drawing in this nest has a newer library revision.",
                1 => "1 drawing has a newer library revision.",
                _ => $"{available} drawings have a newer library revision.",
            };
        });

        /// <summary>
        /// Downloads the checked drawings' latest revisions, plans the update and shows its
        /// warnings; closes with OK once the operator accepts them.
        /// </summary>
        internal Task UpdateCheckedAsync()
        {
            var chosen = Checked().ToList();
            if (busy || chosen.Count == 0)
                return Task.CompletedTask;

            return RunAsync("Downloading...", "Could not update the drawings", async () =>
            {
                var update = await LibraryUpdateDownload.PlanAsync(nest, serverUrl, library, chosen, closing.Token);
                if (IsDisposed)
                    return;
                statusLabel.Text = "";

                var notes = update.Items
                    .Where(item => item.IsRefused || item.Warnings.Count > 0)
                    .Select(item => $"{item.Previous.Name}:{Environment.NewLine}"
                        + (item.IsRefused ? $"Not updated. {item.Refusal}" : string.Join(Environment.NewLine, item.Warnings)))
                    .ToList();
                var text = string.Join(Environment.NewLine + Environment.NewLine, notes);
                if (!update.Updates.Any())
                {
                    ShowMessage(text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                if (notes.Count > 0 && ShowMessage(text + Environment.NewLine + Environment.NewLine + "Update anyway?",
                        MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
                    return;

                PlannedUpdate = update;
                DialogResult = DialogResult.OK;
                Close();
            });
        }

        private async Task RunAsync(string status, string failure, Func<Task> work)
        {
            busy = true;
            UpdateCommands();
            statusLabel.Text = status;
            try
            {
                await work();
            }
            catch (OperationCanceledException) when (closing.IsCancellationRequested)
            {
                // The dialog closed while a request was running.
            }
            catch (Exception ex) when (ex is IOException || ex is HttpRequestException || ex is TaskCanceledException)
            {
                // ServerTooOldException and InvalidDataException (an unreadable package) are IOExceptions too.
                if (!IsDisposed)
                {
                    statusLabel.Text = "";
                    ShowMessage($"{failure}: {ex.Message}", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            finally
            {
                busy = false;
                if (!IsDisposed)
                    UpdateCommands();
            }
        }

        private IEnumerable<LibraryUpdateCandidate> Checked() =>
            drawingGrid.Rows.Cast<DataGridViewRow>()
                .Where(row => row.Cells[checkColumn.Index].Value is true)
                .Select(row => (LibraryUpdateCandidate)row.Tag);

        private IEnumerable<DataGridViewRow> UpdatableRows() =>
            drawingGrid.Rows.Cast<DataGridViewRow>().Where(row => row.Tag is LibraryUpdateCandidate { CanUpdate: true });

        private void UpdateCommands()
        {
            updateButton.Enabled = !busy && Checked().Any();
            checkAllButton.Enabled = !busy && UpdatableRows().Any(row => row.Cells[checkColumn.Index].Value is not true);
            drawingGrid.Enabled = !busy;
        }

        private void CheckAllButton_Click(object sender, EventArgs e)
        {
            foreach (var row in UpdatableRows())
                row.Cells[checkColumn.Index].Value = true;
            UpdateCommands();
        }

        // A check box cell commits only when it is left, which would leave Update a click behind.
        private void DrawingGrid_CurrentCellDirtyStateChanged(object sender, EventArgs e)
        {
            if (drawingGrid.IsCurrentCellDirty)
                drawingGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        }

        private void DrawingGrid_CellValueChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex >= 0 && e.ColumnIndex == checkColumn.Index)
                UpdateCommands();
        }
    }
}
