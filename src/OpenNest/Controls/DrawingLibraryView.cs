using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Forms;
using OpenNest.IO;
using OpenNest.Reporting;

namespace OpenNest.Controls
{
    /// <summary>
    /// Nest &gt; Add from Drawing Library and File &gt; Drawing Library (Database mode). Browses
    /// the server drawing library one bounded page at a time through
    /// <see cref="DrawingLibraryBrowseSession"/>, filtered to the nest's material and thickness
    /// unless Show all is ticked. Add downloads the listed revision's exact package, plans it
    /// with <see cref="LibraryDrawingInsert"/>, shows any warning or refusal first and only then
    /// changes the nest; a green banner confirms each add and <see cref="NestChanged"/> lets the
    /// host list it behind the dialog at once. Opened without a nest, it lists every active
    /// drawing and has no In This Nest tab; as the Library tab of <see cref="DrawingSetsForm"/> a double-click, Enter or Add
    /// to Release adds the drawing on its own, at the entered quantity, to the window's
    /// <see cref="ReleasePanel"/>, and elsewhere a double-click edits it. Edit Drawing changes the
    /// selected drawing's details, notes and nesting settings (Cut first, priority, rotation,
    /// color) on the server as a new revision with the same package. With a set
    /// store, the drawing grid's menu lists the sets a drawing is in, adds it to a set, lists
    /// the releases that had it on its own (the Releases tab of <see cref="DrawingSetsForm"/>,
    /// filtered to it) and, once release is enabled, adds it to the release (with a nest, Make
    /// Nests opens the release dialog on it); sets themselves are browsed and released in
    /// <see cref="DrawingSetsForm"/>.
    /// The details pane previews the selected revision's geometry, downloaded shortly after
    /// the selection settles and cached per revision for the dialog's lifetime. The In This
    /// Nest tab lists the nest's drawings and edits their required quantities in place.
    /// </summary>
    public partial class DrawingLibraryView : UserControl
    {
        private const int DetailsWidth = 380;
        private const int PreviewCacheLimit = 64;
        private const int MaxQuantity = 99999;

        private IDrawingLibraryStore library;
        private string serverUrl;
        private Nest nest;
        private IDrawingSetStore sets;
        private DrawingLibraryBrowseSession session;
        private BrowsePager<DrawingLibraryPage, DrawingSortField> pager;
        private readonly Dictionary<(Guid Id, int Revision), Drawing> previews = new();
        private CancellationTokenSource previewCancel;
        private (Guid Id, int Revision) previewKey;
        private Task<Drawing> previewLoad;
        private bool populatingNest;
        private bool adding;
        private Action<DrawingSetsForm> enableSetsRelease = _ => { };

        /// <summary>
        /// Reads the drawing a record's package holds for the preview, or null when the
        /// revision is gone; replaced by tests.
        /// </summary>
        internal Func<DrawingLibraryRecord, CancellationToken, Task<Drawing>> LoadPreview { get; set; }

        /// <summary>Shows a message and returns the operator's answer; replaced by tests.</summary>
        internal Func<string, MessageBoxButtons, MessageBoxIcon, DialogResult> ShowMessage { get; set; }

        /// <summary>Shows Edit Drawing and returns the saved record, or null; replaced by tests.</summary>
        internal Func<DrawingLibraryEditSession, DrawingLibraryRecord> EditDrawing { get; set; }

        /// <summary>
        /// Chooses the set for Add to Set: Ok false when canceled, otherwise the listed set or
        /// null for a new one; replaced by tests.
        /// </summary>
        internal Func<(bool Ok, DrawingSetRecord Listed)> ChooseSet { get; set; }

        /// <summary>
        /// Shows the Filter dialog for the current filter and the customers to offer; returns the
        /// chosen filter, or null when canceled. Replaced by tests.
        /// </summary>
        internal Func<DrawingLibraryFilter, IReadOnlyList<string>, DrawingLibraryFilter> ChooseFilter { get; set; }

        /// <summary>Shows the set editor and returns the saved record, or null; replaced by tests.</summary>
        internal Func<DrawingSetEditSession, DrawingSetRecord> EditSet { get; set; }

        /// <summary>
        /// Asks where to save one drawing: the chosen file and file type, or null when canceled;
        /// replaced by tests.
        /// </summary>
        internal Func<DrawingLibraryRecord, (string Path, LibraryExportChoice Choice)?> ChooseExportFile { get; set; }

        /// <summary>
        /// Shows the Part Labels dialog for library drawings: whether View Labels was clicked, the
        /// items with the quantities entered (kept even when canceled) and the options chosen.
        /// Replaced by tests.
        /// </summary>
        internal Func<IReadOnlyList<LibraryLabelItem>, (bool Ok, IReadOnlyList<LibraryLabelItem> Items, PartLabelOptions Options)> ChooseLabels { get; set; }

        /// <summary>The label queue this view adds to and prints; the app's shared one unless a test replaces it.</summary>
        internal LibraryLabelQueue LabelQueue
        {
            get => labelQueue;
            set
            {
                labelQueue.Changed -= LabelQueue_Changed;
                labelQueue = value ?? throw new ArgumentNullException(nameof(value));
                labelQueue.Changed += LabelQueue_Changed;
                UpdateLabelQueueButton();
            }
        }

        private LibraryLabelQueue labelQueue = LibraryLabelQueue.Shared;

        /// <summary>Opens a written label PDF (path, suggested file name); replaced by tests.</summary>
        internal Action<string, string> ShowLabels { get; set; }

        /// <summary>The machines whose catalogs name thicknesses and give densities for labels; replaced by tests.</summary>
        internal Func<IReadOnlyList<MachineConfig>> LoadMachines { get; set; } = () => MachineSettings.LoadMachines();

        /// <summary>Imports files straight into the library and returns the revisions saved; replaced by tests.</summary>
        internal Func<IReadOnlyList<DrawingLibraryRecord>> ImportFiles { get; set; }

        /// <summary>Asks for the folder Export Listed Drawings writes to, or null when canceled; replaced by tests.</summary>
        internal Func<string> ChooseExportFolder { get; set; }

        /// <summary>
        /// Adds a drawing read from the library, at a quantity, to the release: the host's
        /// release panel, or with a nest the release dialog; set by <see cref="EnableRelease(Action{DrawingLibraryRecord, int})"/>
        /// or <see cref="EnableRelease(INestRepository, Action{Nest, NestRecord}, Func{Guid, bool})"/>.
        /// </summary>
        internal Action<DrawingLibraryRecord, int> AddToRelease { get; private set; }

        /// <summary>
        /// Shows the releases that had a drawing on its own: opens a Drawing Sets window on its
        /// Releases tab, or the host switches its own tab; replaced by tests.
        /// </summary>
        internal Action<DrawingLibraryRecord> ShowReleases { get; set; }

        /// <summary>
        /// The library drawings this dialog added or raised the quantity of, in order. The
        /// dialog stays open after each add, so callers check this rather than the dialog result.
        /// </summary>
        public List<Drawing> AddedDrawings { get; } = new();

        /// <summary>
        /// True once the In This Nest tab changed a drawing's required quantity; like an add,
        /// the change is already applied to the nest when the dialog closes.
        /// </summary>
        public bool QuantitiesChanged { get; private set; }

        /// <summary>
        /// Raised each time an add or an In This Nest quantity edit changes the nest, while the
        /// dialog is still open, so the host can show the change behind it at once.
        /// </summary>
        public event EventHandler<Drawing> NestChanged;

        /// <summary>
        /// The window that owns this view's dialogs. A dialog owned by a child control is not kept
        /// above its top-level window, so it can fall behind it.
        /// </summary>
        private IWin32Window DialogOwner => (IWin32Window)TopLevelControl ?? this;

        public DrawingLibraryView()
        {
            InitializeComponent();
            Load += (_, _) => FitDetailsPane();
        }

        /// <param name="nest">The nest to add drawings to, or null to browse and edit the library alone.</param>
        /// <param name="sets">Enables Used in Sets and Add to Set; null hides them.</param>
        public void Initialize(IDrawingLibraryStore library, string serverUrl, Nest nest, IDrawingSetStore sets = null)
        {
            this.library = library ?? throw new ArgumentNullException(nameof(library));
            this.serverUrl = serverUrl ?? "";
            this.nest = nest;
            this.sets = sets;
            session = new DrawingLibraryBrowseSession(library, nest);
            Disposed += (_, _) => session.Dispose();
            pager = new BrowsePager<DrawingLibraryPage, DrawingSortField>(
                session, drawingGrid, summaryLabel, previousButton, nextButton, "the drawing library")
            {
                Populate = Populate,
                Settled = UpdateCommands,
            };
            ShowMessage = (text, buttons, icon) => MessageBox.Show(this, text, "Drawing Library", buttons, icon);
            EditDrawing = edit =>
            {
                using var form = new EditLibraryDrawingForm(edit);
                return form.ShowDialog(DialogOwner) == DialogResult.OK ? form.Saved : null;
            };
            ChooseSet = () =>
            {
                using var form = new ChooseDrawingSetForm(sets, library, this.serverUrl);
                return form.ShowDialog(DialogOwner) == DialogResult.OK ? (true, form.PickedSet) : (false, null);
            };
            EditSet = edit =>
            {
                using var form = new EditDrawingSetForm(edit, library, this.serverUrl);
                return form.ShowDialog(DialogOwner) == DialogResult.OK ? form.Saved : null;
            };
            ShowReleases = record =>
            {
                using var form = new DrawingSetsForm(sets, library, this.serverUrl);
                enableSetsRelease(form);
                _ = form.ShowReleasesAsync(drawing: record);
                form.ShowDialog(DialogOwner);
            };
            ChooseFilter = (filter, customers) =>
            {
                using var form = new DrawingLibraryFilterForm(filter, customers);
                return form.ShowDialog(DialogOwner) == DialogResult.OK ? form.Filter : null;
            };
            ChooseExportFile = record =>
            {
                using var dialog = new SaveFileDialog
                {
                    Title = $"Export '{record.Name}'",
                    Filter = LibraryDrawingExport.DialogFilter,
                };
                SaveFileTypes.Restore(dialog, Properties.Settings.Default.LibraryExportFileType, LibraryDrawingExport.DefaultFilterIndex);
                var start = LibraryDrawingExport.FromFilterIndex(dialog.FilterIndex);
                dialog.FileName = LibraryDrawingExport.SuggestedFileName(record, start.Format);
                if (dialog.ShowDialog(DialogOwner) != DialogResult.OK)
                    return null;

                Properties.Settings.Default.LibraryExportFileType = SaveFileTypes.Chosen(dialog);
                Properties.Settings.Default.Save();
                var choice = LibraryDrawingExport.FromFilterIndex(dialog.FilterIndex);
                return (Path.ChangeExtension(dialog.FileName, LibraryDrawingExport.Extension(choice.Format)), choice);
            };
            ChooseExportFolder = () =>
            {
                using var dialog = new FolderBrowserDialog
                {
                    Description = "Export the listed drawings to",
                    UseDescriptionForTitle = true,
                };
                return dialog.ShowDialog(DialogOwner) == DialogResult.OK ? dialog.SelectedPath : null;
            };
            LoadPreview = async (record, token) =>
            {
                var bytes = await library.GetRevisionPackageAsync(record.Id, record.Revision, token);
                return bytes == null ? null : await Task.Run(() => DrawingPackage.Read(bytes).Drawing, token);
            };
            ImportFiles = () => ImportFilesToLibraryForm.ShowImport(DialogOwner, library, this.serverUrl);
            ChooseLabels = items =>
            {
                var settingsPath = Properties.AppDataSettingsProvider.DefaultPath;
                using var form = new PartLabelsForm(items, PartLabelSettings.Read(UserSettingsFile.Read(settingsPath)))
                {
                    ShowAlignmentPage = ShowLabelAlignmentPage,
                };
                var ok = form.ShowDialog(DialogOwner) == DialogResult.OK;
                if (ok)
                    UserSettingsFile.Update(settingsPath, form.Settings.WriteTo);
                return (ok, form.Items, form.Options);
            };
            ShowLabels = (path, fileName) =>
                new NestReportViewerForm(path, "Drawing Library", fileName, "Part Labels").Show(DialogOwner);

            GridStyle.Apply(drawingGrid);
            GridStyle.Apply(nestGrid);
            nameColumn.Tag = DrawingSortField.Name;
            customerColumn.Tag = DrawingSortField.Customer;
            materialColumn.Tag = DrawingSortField.MaterialName;
            gradeColumn.Tag = DrawingSortField.MaterialGrade;
            thicknessColumn.Tag = DrawingSortField.Thickness;
            sizeColumn.Tag = DrawingSortField.Length;
            holesColumn.Tag = DrawingSortField.Holes;
            cutTypeColumn.Tag = DrawingSortField.CutType;
            revisionColumn.Tag = DrawingSortField.Revision;
            savedColumn.Tag = DrawingSortField.SavedAt;

            if (nest == null)
            {
                // Without a nest the Drawings tab is the whole view, so drop the tab strip.
                tabControl.TabPages.Remove(nestTab);
                drawingsTab.Controls.Remove(layoutTable);
                rootTable.Controls.Remove(tabControl);
                layoutTable.Dock = DockStyle.Fill;
                layoutTable.Margin = new Padding(0);
                rootTable.Controls.Add(layoutTable, 0, 0);
                addButton.Visible = false;
                showAllCheckBox.Visible = false;
                importButton.Visible = true;
                // The quantity is only for adding to a set or releasing.
                quantityLabel.Visible = quantityBox.Visible = sets != null;
            }

            drawingGrid.ContextMenuStrip = drawingMenu;
            labelQueue.Changed += LabelQueue_Changed;
            Disposed += (_, _) => labelQueue.Changed -= LabelQueue_Changed;
            UpdateLabelQueueButton();
            editSeparator.Visible = sets != null;
            usedInSetsMenuItem.Visible = addToSetMenuItem.Visible = releasesMenuItem.Visible = sets != null;
            showAllCheckBox.Enabled = session.IsFilteredToNest;
            UpdateFilterLabel();
            pager.UpdateNavigation();
            ShowDetails();
            RefreshNestTab();
        }

        /// <summary>True once the first page has been requested.</summary>
        internal bool HasLoaded { get; private set; }

        /// <summary>Reads the current page; called when the window or tab first shows.</summary>
        public Task RefreshAsync()
        {
            HasLoaded = true;
            return RunAsync(session.RefreshAsync);
        }

        private void SearchBox_TextChanged(object sender, EventArgs e)
        {
            searchTimer.Stop();
            searchTimer.Start();
        }

        private async void SearchTimer_Tick(object sender, EventArgs e)
        {
            searchTimer.Stop();
            await RunAsync(() => session.SetSearchAsync(searchBox.Text));
        }

        private async void ShowAllCheckBox_CheckedChanged(object sender, EventArgs e)
        {
            var showAll = showAllCheckBox.Checked;
            UpdateFilterLabel(showAll);
            await RunAsync(() => session.SetShowAllAsync(showAll));
        }

        private async void FilterButton_Click(object sender, EventArgs e) => await ChangeFilterAsync();

        /// <summary>Shows the Filter dialog and, unless canceled, lists the first page that matches.</summary>
        internal async Task ChangeFilterAsync()
        {
            var customers = (session.Page?.Items ?? Array.Empty<DrawingLibraryRecord>())
                .Select(record => record.Customer.Trim())
                .Append(session.Filter.Customer.Trim())
                .Where(customer => customer.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(customer => customer, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            var chosen = ChooseFilter(session.Filter, customers);
            if (chosen == null || chosen == session.Filter)
                return;
            var request = session.SetFilterAsync(chosen);
            UpdateFilterLabel(showAllCheckBox.Checked);
            await RunAsync(() => request);
        }

        private async void DrawingGrid_ColumnHeaderMouseClick(
            object sender, DataGridViewCellMouseEventArgs e) =>
            await pager.SortByHeaderAsync(e);

        private async void PreviousButton_Click(object sender, EventArgs e) =>
            await RunAsync(session.PreviousPageAsync);

        private async void NextButton_Click(object sender, EventArgs e) =>
            await RunAsync(session.NextPageAsync);

        private void DrawingGrid_SelectionChanged(object sender, EventArgs e)
        {
            ShowDetails();
            UpdateCommands();
        }

        // The grid takes the spare width; the details pane keeps its width as the dialog resizes.
        internal void FitDetailsPane()
        {
            splitContainer.Panel1MinSize = 320;
            splitContainer.Panel2MinSize = 300;
            var available = splitContainer.Width - splitContainer.SplitterWidth;
            if (available >= splitContainer.Panel1MinSize + splitContainer.Panel2MinSize)
            {
                splitContainer.SplitterDistance = System.Math.Clamp(available - DetailsWidth,
                    splitContainer.Panel1MinSize, available - splitContainer.Panel2MinSize);
            }
        }

        /// <summary>Fills the details pane for the selected record and schedules its preview.</summary>
        private void ShowDetails()
        {
            var record = SelectedRecord();
            previewTimer.Stop();
            previewCancel?.Cancel();

            detailNameLabel.Text = record?.Name ?? "No drawing selected";
            customerValue.Text = record == null ? "" : OrDash(record.Customer);
            materialValue.Text = record == null ? "" : OrDash($"{record.MaterialName} {record.MaterialGrade}".Trim());
            thicknessValue.Text = record == null ? "" : $"{FormatThickness(record.Thickness)} {UnitSuffix(record.Units)}";
            cuttingValue.Text = record == null ? "" : record.Settings?.CutFirst == true ? $"{record.CutType}, cut first" : record.CutType.ToString();
            revisionValue.Text = record == null ? "" : FormatRevision(record);
            notesBox.Text = record?.Notes ?? "";

            if (record == null)
            {
                previewBox.ShowDrawing(null);
                previewBox.SetInfo("Select a drawing to preview it.");
            }
            else if (previews.TryGetValue((record.Id, record.Revision), out var cached))
            {
                ShowPreview(cached);
            }
            else
            {
                previewBox.ShowDrawing(null);
                previewBox.SetInfo("Loading preview...");
                // Arrowing through the list should not download every row it passes.
                previewTimer.Start();
            }
        }

        private async void PreviewTimer_Tick(object sender, EventArgs e) =>
            await LoadSelectedPreviewAsync();

        /// <summary>
        /// Downloads and shows the selected revision's geometry unless it is cached. A newer
        /// selection cancels the request, and a result for a row no longer selected is only cached.
        /// </summary>
        internal async Task LoadSelectedPreviewAsync()
        {
            previewTimer.Stop();
            var record = SelectedRecord();
            if (record == null)
                return;

            var key = (record.Id, record.Revision);
            if (previews.TryGetValue(key, out var cached))
            {
                ShowPreview(cached);
                return;
            }

            // A request already loading this revision is shared rather than restarted.
            if (previewLoad == null || previewKey != key || previewCancel.IsCancellationRequested)
            {
                previewCancel?.Cancel();
                previewCancel = new CancellationTokenSource();
                previewKey = key;
                previewLoad = LoadPreview(record, previewCancel.Token);
            }

            var cancel = previewCancel;
            Drawing drawing = null;
            Exception failure = null;
            try
            {
                drawing = await previewLoad;
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // The preview is best-effort: whatever fails here, the dialog keeps working.
                failure = ex;
            }

            if (IsDisposed)
                return;
            // The await resumes on the dialog's thread only when that thread has a WinForms context.
            if (!InvokeRequired)
            {
                ApplyPreview(record, cancel, drawing, failure);
                return;
            }

            try
            {
                BeginInvoke(new Action(() => ApplyPreview(record, cancel, drawing, failure)));
            }
            catch (InvalidOperationException)
            {
                // The dialog closed meanwhile.
            }
        }

        private void ApplyPreview(DrawingLibraryRecord record, CancellationTokenSource cancel, Drawing drawing, Exception failure)
        {
            if (cancel.IsCancellationRequested || IsDisposed)
                return;
            if (failure != null)
            {
                previewBox.ShowDrawing(null);
                previewBox.SetInfo("Preview unavailable.", failure.Message);
                return;
            }

            var key = (record.Id, record.Revision);
            if (drawing != null)
            {
                // The package leaves color to the record; GetNextColor would advance the nest's palette.
                var color = System.Drawing.Color.FromArgb(record.Settings?.ColorArgb ?? 0);
                drawing.Color = color.A != 0 ? color : System.Drawing.Color.SteelBlue;
                if (previews.Count >= PreviewCacheLimit)
                    previews.Clear();
                previews[key] = drawing;
            }

            if (SelectedRecord() is { } current && (current.Id, current.Revision) == key)
                ShowPreview(drawing);
        }

        private void ShowPreview(Drawing drawing)
        {
            previewBox.ShowDrawing(drawing);
            if (drawing?.Program == null)
            {
                previewBox.SetInfo("This revision is no longer on the server.");
                return;
            }

            var size = drawing.Program.BoundingBox().Size;
            var units = UnitSuffix(SelectedRecord()?.Units ?? Units.Inches);
            previewBox.SetInfo($"{size.Length:0.###} x {size.Width:0.###} {units}");
        }

        private async void DrawingGrid_CellDoubleClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0)
                return;
            await ActivateSelectedAsync();
        }

        // Without a nest a drawing is added to the release where there is one, else edited.
        private Task ActivateSelectedAsync() =>
            nest != null ? AddSelectedAsync()
                : AddToRelease != null ? AddSelectedToReleaseAsync()
                : EditSelectedAsync();

        private async void AddButton_Click(object sender, EventArgs e) =>
            await (nest == null ? AddSelectedToReleaseAsync() : AddSelectedAsync());

        /// <summary>
        /// Without a nest: a double-click, Enter, Add to Release or the drawing menu adds the
        /// drawing on its own, at the entered quantity, through <paramref name="addToRelease"/>
        /// (the Drawing Sets window's release panel).
        /// </summary>
        public void EnableRelease(Action<DrawingLibraryRecord, int> addToRelease)
        {
            if (sets == null || nest != null)
                return;
            AddToRelease = addToRelease ?? throw new ArgumentNullException(nameof(addToRelease));
            addButton.Text = "Add to Release";
            addButton.Visible = true;
            releaseMenuItem.Text = "Add to Release";
            releaseMenuItem.ToolTipText = "Add this drawing on its own, at the entered quantity, to the release";
            releaseSeparator.Visible = true;
            releaseMenuItem.Visible = true;
            UpdateFilterLabel();
            UpdateCommands();
        }

        /// <summary>
        /// With a nest: lets the drawing menu release a drawing on its own in the release dialog:
        /// nests are saved through <paramref name="nests"/> and each is opened with
        /// <paramref name="openNest"/>; a nest <paramref name="isNestOpen"/> reports as open in a
        /// tab is never merged into.
        /// </summary>
        public void EnableRelease(INestRepository nests, Action<Nest, NestRecord> openNest, Func<Guid, bool> isNestOpen = null)
        {
            if (sets == null)
                return;
            ArgumentNullException.ThrowIfNull(nests);
            ArgumentNullException.ThrowIfNull(openNest);
            AddToRelease = (record, quantity) =>
            {
                using var form = new ReleaseSetForm(sets, library, nests, serverUrl, Array.Empty<DrawingSetRecord>(),
                    new[] { new SetReleaseDrawingLine(record, quantity) }, openNest)
                { IsNestOpen = isNestOpen ?? (_ => false) };
                form.ShowDialog(DialogOwner);
            };
            enableSetsRelease = form => form.EnableRelease(nests, openNest, isNestOpen);
            releaseSeparator.Visible = true;
            releaseMenuItem.Visible = true;
        }

        // A right-click selects the row under the pointer, so the menu acts on what was clicked.
        private void DrawingGrid_CellMouseDown(object sender, DataGridViewCellMouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right && e.RowIndex >= 0 && !drawingGrid.Rows[e.RowIndex].Selected)
                drawingGrid.CurrentCell = drawingGrid.Rows[e.RowIndex].Cells[e.ColumnIndex >= 0 ? e.ColumnIndex : 0];
        }

        private void DrawingMenu_Opening(object sender, System.ComponentModel.CancelEventArgs e)
        {
            var record = SelectedRecord();
            editMenuItem.Enabled = record is { Archived: false } && !adding;
            usedInSetsMenuItem.Enabled = record != null && !adding;
            addToSetMenuItem.Enabled = record != null && !adding;
            releaseMenuItem.Enabled = record is { Archived: false } && !adding && AddToRelease != null;
            releasesMenuItem.Enabled = record != null && !adding;
            exportMenuItem.Enabled = record != null && !adding;
            exportListedMenuItem.Enabled = session.Page?.Items.Count > 0 && !adding;
            addToLabelQueueMenuItem.Enabled = SelectedRecords().Count > 0 && !adding;
            clearLabelQueueMenuItem.Enabled = LabelQueue.Count > 0 && !adding;
        }

        private void AddToLabelQueueMenuItem_Click(object sender, EventArgs e) => AddSelectedToLabelQueue();

        private async void LabelQueueButton_Click(object sender, EventArgs e) => await PrintLabelQueueAsync();

        private void ClearLabelQueueMenuItem_Click(object sender, EventArgs e)
        {
            LabelQueue.Clear();
            statusLabel.Text = "Cleared the label queue.";
        }

        /// <summary>Adds the selected drawings to the label queue, one part each until the queue's dialog sets how many.</summary>
        internal void AddSelectedToLabelQueue()
        {
            var records = SelectedRecords();
            if (records.Count == 0 || adding)
                return;
            var fresh = records.Count(record => LabelQueue.Entries.All(entry => entry.Record.Id != record.Id));
            if (LabelQueue.Count + fresh > LibraryLabelExport.MaximumDrawings)
            {
                ShowMessage($"The label queue holds at most {LibraryLabelExport.MaximumDrawings:N0} drawings. Print the queue first.",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var added = LabelQueue.Add(records);
            var queued = LabelQueue.Count;
            statusLabel.Text = (added == records.Count
                    ? $"Added {Plural(added, "drawing")} to the label queue"
                    : $"Added {Plural(added, "drawing")} to the label queue ({records.Count - added:N0} already in it)")
                + $": {queued:N0} queued. Click {LabelQueueText} to print them.";
        }

        private string LabelQueueText => $"Label Queue ({LabelQueue.Count:N0})...";

        private void UpdateLabelQueueButton()
        {
            if (IsDisposed)
                return;
            labelQueueButton.Text = LabelQueueText;
            labelQueueButton.Enabled = LabelQueue.Count > 0 && !adding;
        }

        private void LabelQueue_Changed(object sender, EventArgs e)
        {
            if (IsDisposed)
                return;
            if (InvokeRequired)
                BeginInvoke(UpdateLabelQueueButton);
            else
                UpdateLabelQueueButton();
        }

        private static string Plural(int count, string noun) => $"{count:N0} {noun}{(count == 1 ? "" : "s")}";

        /// <summary>
        /// Label Queue: downloads every queued drawing's revision, asks how many of each to label and
        /// how (the Part Labels dialog, whose quantities are kept in the queue even when canceled),
        /// then writes all the labels as one run of sheets, opens them to print and empties the
        /// queue. Drawings that could not be read are listed and left out. See docs/part-labels.md.
        /// </summary>
        internal async Task PrintLabelQueueAsync()
        {
            var entries = LabelQueue.Entries;
            if (entries.Count == 0 || adding)
                return;
            var records = entries.Select(entry => entry.Record).ToList();

            IReadOnlyList<LibraryLabelSource> sources;
            adding = true;
            UpdateCommands();
            statusLabel.Text = $"Reading 0 of {records.Count:N0} drawings...";
            var progress = new Progress<int>(done =>
            {
                if (!IsDisposed)
                    statusLabel.Text = $"Reading {done:N0} of {records.Count:N0} drawings...";
            });
            try
            {
                sources = await LibraryLabelExport.LoadAsync(library, records, LoadMachines(), progress);
            }
            catch (Exception ex) when (ex is IOException || ex is HttpRequestException || ex is TaskCanceledException)
            {
                Fail($"Could not read the drawings: {ex.Message}");
                return;
            }
            finally
            {
                adding = false;
                if (!IsDisposed)
                    UpdateCommands();
            }
            if (IsDisposed)
                return;
            statusLabel.Text = "";

            var missing = sources.Where(source => source.Item == null).ToList();
            var read = sources.Select((source, index) => (source, entries[index].Quantity))
                .Where(pair => pair.source.Item != null)
                .ToList();
            if (missing.Count > 0)
            {
                var lines = string.Join(Environment.NewLine, missing.Take(15).Select(source => $"- {source.Record.Name}: {source.Problem}"));
                var more = missing.Count > 15 ? $"{Environment.NewLine}...and {missing.Count - 15:N0} more." : "";
                if (read.Count == 0)
                {
                    ShowMessage("None of the queued drawings could be read:" + Environment.NewLine + lines + more,
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                if (ShowMessage("These queued drawings could not be read and get no labels:" + Environment.NewLine + lines + more
                        + Environment.NewLine + Environment.NewLine + "Label the others?",
                        MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
                    return;
            }

            var ids = read.Select(pair => pair.source.Record.Id).ToList();
            var chosen = ChooseLabels(read.Select(pair => pair.source.Item with { Quantity = pair.Quantity }).ToList());
            // The quantities entered stay queued, so a canceled dialog loses nothing.
            if (chosen.Items != null && chosen.Items.Count == ids.Count)
                LabelQueue.SetQuantities(ids.Select((id, index) => (id, chosen.Items[index].Quantity)));
            if (!chosen.Ok || IsDisposed)
                return;

            string path = null;
            PartLabelSnapshot snapshot;
            try
            {
                snapshot = LibraryLabelBuilder.Capture(chosen.Items, DateTimeOffset.Now, chosen.Options);
                path = NestReportExport.CreateViewPath(LibraryLabelExport.FileName);
                await Task.Run(() => PartLabelExport.Write(snapshot, path));
            }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or IOException
                or UnauthorizedAccessException or ArgumentException)
            {
                if (path != null)
                    NestReportViewerForm.DeleteReportFolder(path);
                Fail($"Could not create the labels: {ex.Message}");
                return;
            }
            if (IsDisposed)
                return;
            // Printed drawings leave the queue; ones that could not be read stay for another try.
            LabelQueue.Remove(ids);
            statusLabel.Text = $"Wrote {Plural(snapshot.Labels.Length, "label")} on {Plural(snapshot.SheetCount, "sheet")}"
                + (LabelQueue.Count > 0 ? $"; {LabelQueue.Count:N0} unread drawings stay queued." : "; the label queue is empty.");
            if (!snapshot.BarcodeProblems.IsDefaultOrEmpty)
                ShowMessage("These labels have no barcode:" + Environment.NewLine + string.Join(Environment.NewLine, snapshot.BarcodeProblems),
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            ShowLabels(path, LibraryLabelExport.FileName);
        }

        private void ShowLabelAlignmentPage(LabelSheetLayout layout, double offsetX, double offsetY)
        {
            var fileName = PartLabelExport.AlignmentFileName(layout);
            string path = null;
            try
            {
                path = NestReportExport.CreateViewPath(fileName);
                PartLabelExport.WriteAlignmentPage(layout, path, offsetX, offsetY);
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException
                or ArgumentException)
            {
                if (path != null)
                    NestReportViewerForm.DeleteReportFolder(path);
                Fail($"Could not create the alignment page: {ex.Message}");
                return;
            }
            ShowLabels(path, fileName);
        }

        /// <summary>The selected rows' records, top to bottom.</summary>
        internal IReadOnlyList<DrawingLibraryRecord> SelectedRecords() =>
            drawingGrid.SelectedRows.Cast<DataGridViewRow>()
                .OrderBy(row => row.Index)
                .Select(row => row.Tag as DrawingLibraryRecord)
                .Where(record => record != null)
                .ToList();

        private async void ExportButton_Click(object sender, EventArgs e) => await ExportSelectedAsync();

        private async void ExportListedDxfMenuItem_Click(object sender, EventArgs e) =>
            await ExportListedAsync(LibraryExportFormat.Dxf);

        private async void ExportListedSvgMenuItem_Click(object sender, EventArgs e) =>
            await ExportListedAsync(LibraryExportFormat.Svg);

        private async void ExportListedNestMenuItem_Click(object sender, EventArgs e) =>
            await ExportListedAsync(LibraryExportFormat.Nest);

        /// <summary>
        /// Saves the selected drawing's listed revision as DXF, SVG or its .nest package; the
        /// save dialog asks before replacing a file.
        /// </summary>
        internal async Task ExportSelectedAsync()
        {
            var record = SelectedRecord();
            if (record == null || adding)
                return;

            var choice = ChooseExportFile(record);
            if (choice is not { } chosen || IsDisposed)
                return;

            var result = await RunExportAsync(
                new[] { new LibraryExportTarget(record, chosen.Path) }, chosen.Choice.Format, chosen.Choice.DxfVersion);
            if (result == null || IsDisposed)
                return;
            if (result.Written.Count == 1)
            {
                statusLabel.Text = $"Exported '{record.Name}' revision {record.Revision} to {chosen.Path}.";
                return;
            }

            statusLabel.Text = "";
            if (result.Missing.Count > 0)
            {
                ShowMessage($"Revision {record.Revision} of '{record.Name}' is no longer on the server.",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                await RunAsync(session.RefreshAsync);
            }
            else
            {
                ShowMessage($"Could not export '{record.Name}': {result.Failed[0].Reason}",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>
        /// Saves every drawing on the current page to a chosen folder in <paramref name="format"/>,
        /// one file per drawing named after it. Asks once before replacing files already there.
        /// </summary>
        internal async Task ExportListedAsync(LibraryExportFormat format)
        {
            var records = session.Page?.Items ?? Array.Empty<DrawingLibraryRecord>();
            if (records.Count == 0 || adding)
                return;

            var folder = ChooseExportFolder();
            if (string.IsNullOrWhiteSpace(folder) || IsDisposed)
                return;

            var targets = LibraryDrawingExport.PlanFolder(records, folder, format);
            var existing = targets.Count(target => File.Exists(target.Path));
            if (existing > 0 && ShowMessage(
                    $"{existing:N0} of the {targets.Count:N0} files already exist in {folder}. Replace them?",
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
                return;

            var result = await RunExportAsync(targets, format);
            if (result == null || IsDisposed)
                return;

            statusLabel.Text = $"Exported {result.Written.Count:N0} of {targets.Count:N0} drawings to {folder}.";
            var problems = result.Missing.Select(record => $"- {record.Name}: revision {record.Revision} is no longer on the server")
                .Concat(result.Failed.Select(failure => $"- {failure.Record.Name}: {failure.Reason}"))
                .ToList();
            if (problems.Count > 0)
            {
                const int shown = 15;
                var more = problems.Count > shown ? $"{Environment.NewLine}...and {problems.Count - shown:N0} more." : "";
                ShowMessage($"{problems.Count:N0} drawing{(problems.Count == 1 ? "" : "s")} could not be exported:"
                    + Environment.NewLine + string.Join(Environment.NewLine, problems.Take(shown)) + more,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        // Runs an export with the commands disabled and progress in the status line; null if the view closed.
        private async Task<LibraryExportResult> RunExportAsync(
            IReadOnlyList<LibraryExportTarget> targets,
            LibraryExportFormat format,
            ACadSharp.ACadVersion dxfVersion = Dxf.DefaultExportVersion)
        {
            adding = true;
            UpdateCommands();
            statusLabel.Text = targets.Count == 1 ? $"Exporting '{targets[0].Record.Name}'..." : $"Exporting 0 of {targets.Count:N0} drawings...";
            var progress = new Progress<int>(done =>
            {
                if (!IsDisposed && targets.Count > 1)
                    statusLabel.Text = $"Exporting {done:N0} of {targets.Count:N0} drawings...";
            });
            try
            {
                var result = await LibraryDrawingExport.ExportAsync(library, targets, format, progress, dxfVersion: dxfVersion);
                return IsDisposed ? null : result;
            }
            finally
            {
                adding = false;
                if (!IsDisposed)
                    UpdateCommands();
            }
        }

        private async void ReleaseMenuItem_Click(object sender, EventArgs e) => await AddSelectedToReleaseAsync();

        private void ReleasesMenuItem_Click(object sender, EventArgs e)
        {
            if (SelectedRecord() is { } record && sets != null)
                ShowReleases(record);
        }

        /// <summary>
        /// Reads the selected drawing's current record and adds it to the release at the entered
        /// quantity.
        /// </summary>
        internal async Task AddSelectedToReleaseAsync()
        {
            var listed = SelectedRecord();
            if (listed == null || AddToRelease == null || adding)
                return;

            DrawingLibraryRecord current;
            adding = true;
            UpdateCommands();
            statusLabel.Text = $"Reading '{listed.Name}'...";
            try
            {
                current = await library.GetAsync(listed.Id);
            }
            catch (Exception ex) when (ex is IOException || ex is HttpRequestException || ex is TaskCanceledException)
            {
                Fail($"Could not read '{listed.Name}': {ex.Message}");
                return;
            }
            finally
            {
                adding = false;
                if (!IsDisposed)
                    UpdateCommands();
            }

            if (IsDisposed)
                return;
            statusLabel.Text = "";
            if (current == null || current.Archived)
            {
                ShowMessage(current == null
                    ? $"'{listed.Name}' is no longer in the library."
                    : $"'{listed.Name}' was archived, so it can't be released.", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            AddToRelease(current, (int)quantityBox.Value);
        }

        private async void UsedInSetsMenuItem_Click(object sender, EventArgs e) => await ShowUsedInSetsAsync();

        private async void AddToSetMenuItem_Click(object sender, EventArgs e) => await AddSelectedToSetAsync();

        /// <summary>Lists the drawing sets whose current revision contains the selected drawing.</summary>
        internal async Task ShowUsedInSetsAsync()
        {
            var record = SelectedRecord();
            if (record == null || sets == null || adding)
                return;

            adding = true;
            UpdateCommands();
            statusLabel.Text = $"Finding the sets that use '{record.Name}'...";
            try
            {
                var page = await sets.GetSetsContainingAsync(record.Id);
                if (IsDisposed)
                    return;
                statusLabel.Text = "";
                var items = page?.Items ?? Array.Empty<DrawingSetRecord>();
                if (items.Count == 0)
                {
                    ShowMessage($"'{record.Name}' is not in any drawing set.", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                var lines = items.Select(set => "- " + set.Name
                    + (string.IsNullOrWhiteSpace(set.Customer) ? "" : $" ({set.Customer})")
                    + (set.Archived ? " (archived)" : ""));
                var more = page.Total > items.Count ? $"{Environment.NewLine}...and {page.Total - items.Count:N0} more." : "";
                ShowMessage($"'{record.Name}' is in {page.Total:N0} drawing set{(page.Total == 1 ? "" : "s")}:"
                    + Environment.NewLine + string.Join(Environment.NewLine, lines) + more,
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) when (ex is IOException || ex is HttpRequestException || ex is TaskCanceledException)
            {
                // ServerTooOldException is an IOException too.
                Fail($"Could not list the sets that use '{record.Name}': {ex.Message}");
            }
            finally
            {
                adding = false;
                if (!IsDisposed)
                    UpdateCommands();
            }
        }

        /// <summary>
        /// Adds the selected drawing, with the entered quantity, to a chosen set (or a new one)
        /// and opens the set editor so the operator reviews and saves it.
        /// </summary>
        internal async Task AddSelectedToSetAsync()
        {
            var record = SelectedRecord();
            if (record == null || sets == null || adding)
                return;

            var (ok, listed) = ChooseSet();
            if (!ok || IsDisposed)
                return;

            DrawingSetRecord current = null;
            if (listed != null)
            {
                adding = true;
                UpdateCommands();
                statusLabel.Text = $"Reading set '{listed.Name}'...";
                try
                {
                    current = await sets.GetAsync(listed.Id);
                }
                catch (Exception ex) when (ex is IOException || ex is HttpRequestException || ex is TaskCanceledException)
                {
                    Fail($"Could not read set '{listed.Name}': {ex.Message}");
                    return;
                }
                finally
                {
                    adding = false;
                    if (!IsDisposed)
                        UpdateCommands();
                }

                if (IsDisposed)
                    return;
                statusLabel.Text = "";
                if (current == null || current.Archived)
                {
                    ShowMessage(current == null
                        ? $"Set '{listed.Name}' no longer exists on the server."
                        : $"Set '{listed.Name}' was archived. Restore it before adding drawings.",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }

            var edit = new DrawingSetEditSession(sets, current, Environment.UserName);
            var added = edit.AddDrawings(new[] { record }, (int)quantityBox.Value);
            if (added.Added.Count == 0)
            {
                ShowMessage($"'{record.Name}' is already in set '{current.Name}'. Edit the set to change its quantity.",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var saved = EditSet(edit);
            if (saved == null || IsDisposed)
                return;
            statusLabel.Text = $"Added '{record.Name}' to set '{saved.Name}' (revision {saved.Revision}).";
        }

        private async void EditButton_Click(object sender, EventArgs e) => await EditSelectedAsync();

        private async void ImportButton_Click(object sender, EventArgs e) => await ImportFilesAsync();

        /// <summary>Imports DXF, DWG or SVG files into the library, then reloads the page to list them.</summary>
        internal async Task ImportFilesAsync()
        {
            if (adding)
                return;
            var imported = ImportFiles();
            if (imported == null || imported.Count == 0 || IsDisposed)
                return;
            await RunAsync(session.RefreshAsync);
            if (!IsDisposed)
                statusLabel.Text = imported.Count == 1
                    ? $"Imported '{imported[0].Name}' revision {imported[0].Revision}."
                    : $"Imported {imported.Count} drawings.";
        }

        /// <summary>
        /// Edits the selected drawing's details, notes and nesting settings as a new library
        /// revision, then reloads the page so the list shows the saved revision.
        /// </summary>
        internal async Task EditSelectedAsync()
        {
            var record = SelectedRecord();
            if (record == null || adding || record.Archived)
                return;

            var saved = EditDrawing(new DrawingLibraryEditSession(library, record, Environment.UserName));
            if (saved == null || IsDisposed)
                return;
            await RunAsync(session.RefreshAsync);
            if (!IsDisposed)
                statusLabel.Text = $"Saved '{saved.Name}' revision {saved.Revision}.";
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Enter && drawingGrid.ContainsFocus && SelectedRecord() != null)
            {
                _ = ActivateSelectedAsync();
                return true;
            }

            return base.ProcessCmdKey(ref msg, keyData);
        }

        /// <summary>
        /// Downloads the selected revision, plans it against the nest, shows warnings or the
        /// refusal before anything changes, then applies it. The dialog is modal, so the nest
        /// cannot change between the plan and the apply.
        /// </summary>
        internal async Task AddSelectedAsync()
        {
            var record = SelectedRecord();
            if (record == null || adding || nest == null)
                return;

            adding = true;
            UpdateCommands();
            addedBanner.Hide();
            statusLabel.Text = $"Downloading '{record.Name}' revision {record.Revision}...";
            var quantity = (int)quantityBox.Value;
            try
            {
                var bytes = await library.GetRevisionPackageAsync(record.Id, record.Revision);
                if (IsDisposed)
                    return;
                if (bytes == null)
                {
                    statusLabel.Text = "";
                    ShowMessage($"Revision {record.Revision} of '{record.Name}' is no longer on the server.",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    await RunAsync(session.RefreshAsync);
                    return;
                }

                var contents = await Task.Run(() => DrawingPackage.Read(bytes));
                if (IsDisposed)
                    return;

                var insert = LibraryDrawingInsert.Plan(nest, serverUrl, record,
                    new LibraryPackage(bytes, contents.Drawing, contents.Units, contents.Warnings), quantity);
                if (insert.IsRefused)
                {
                    statusLabel.Text = "";
                    ShowMessage(insert.Refusal, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                if (insert.Warnings.Count > 0
                    && ShowMessage(string.Join(Environment.NewLine + Environment.NewLine, insert.Warnings)
                        + Environment.NewLine + Environment.NewLine + "Add it to the nest anyway?",
                        MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
                {
                    statusLabel.Text = "";
                    return;
                }

                insert.Apply();
                if (!AddedDrawings.Contains(insert.Drawing))
                    AddedDrawings.Add(insert.Drawing);
                RefreshNestTab();
                statusLabel.Text = "";
                addedBanner.Show(insert.Kind == LibraryInsertKind.AddQuantity
                    ? $"Added {quantity:N0} more of '{insert.Drawing.Name}' to the nest (now {insert.Drawing.Quantity.Required:N0} required)."
                    : $"Added '{insert.Drawing.Name}' revision {record.Revision} to the nest, quantity {quantity:N0}.");
                NestChanged?.Invoke(this, insert.Drawing);
            }
            catch (ServerTooOldException ex)
            {
                Fail(ex.Message);
            }
            catch (Exception ex) when (ex is IOException || ex is HttpRequestException || ex is TaskCanceledException)
            {
                // InvalidDataException (an unreadable package) is an IOException too.
                Fail($"Could not add '{record.Name}': {ex.Message}");
            }
            finally
            {
                adding = false;
                if (!IsDisposed)
                    UpdateCommands();
            }
        }

        private void Fail(string message)
        {
            if (IsDisposed)
                return;
            statusLabel.Text = "";
            ShowMessage(message, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        private Task RunAsync(Func<Task<bool>> request) => pager.RunAsync(request);

        private void Populate(DrawingLibraryPage page)
        {
            drawingGrid.Rows.Clear();
            foreach (var record in page?.Items ?? Array.Empty<DrawingLibraryRecord>())
            {
                var index = drawingGrid.Rows.Add(
                    record.Name,
                    record.Customer,
                    record.MaterialName,
                    record.MaterialGrade,
                    FormatThickness(record.Thickness),
                    FormatSize(record.Geometry),
                    record.Geometry is { IsMeasured: true } geometry ? geometry.Holes : null,
                    record.CutType.ToString(),
                    record.Settings?.CutFirst == true ? "Yes" : "",
                    record.Revision,
                    record.SavedAt == default ? "" : record.SavedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture));
                drawingGrid.Rows[index].Tag = record;
            }

            pager.ShowSortGlyphs();
            ShowDetails();
        }

        private DrawingLibraryRecord SelectedRecord() =>
            drawingGrid.CurrentRow?.Tag as DrawingLibraryRecord;

        private void UpdateCommands()
        {
            addButton.Enabled = !adding && (nest != null ? SelectedRecord() != null
                : AddToRelease != null && SelectedRecord() is { Archived: false });
            editButton.Enabled = !adding && SelectedRecord() is { Archived: false };
            exportButton.Enabled = !adding && SelectedRecord() != null;
            UpdateLabelQueueButton();
        }

        private void UpdateFilterLabel(bool showAll = false)
        {
            var text = BaseFilterText(showAll);
            filterLabel.Text = session.Filter.IsEmpty ? text : $"{text.TrimEnd('.')}. Filter: {session.Filter.Describe()}.";
            filterButton.Text = session.Filter.IsEmpty ? "Filter..." : "Filter (on)...";
        }

        private string BaseFilterText(bool showAll)
        {
            if (nest == null)
            {
                return AddToRelease != null
                    ? "Showing every active drawing. Double-click one to add it to the release."
                    : "Showing every active drawing. Double-click one to edit it.";
            }

            if (!session.IsFilteredToNest && !showAll)
                return "This nest has no material or thickness; showing every drawing.";

            var parts = new[]
            {
                session.Thickness is { } thickness ? FormatThickness(thickness) : "",
                session.MaterialName,
                session.MaterialGrade,
            }.Where(part => part.Length > 0);
            return showAll
                ? "Showing every drawing, including other materials and thicknesses."
                : $"Showing drawings for this nest: {string.Join(" ", parts)}";
        }

        // "4.25 x 2" in inches; blank until the server has measured the drawing, "?" when it could not.
        private static string FormatSize(DrawingGeometrySummary geometry) =>
            geometry == null ? ""
            : !geometry.IsMeasured ? "?"
            : $"{geometry.Length.ToString("0.###", CultureInfo.CurrentCulture)} x {geometry.Width.ToString("0.###", CultureInfo.CurrentCulture)}";

        private static string FormatThickness(double value) =>
            value.ToString("0.####", CultureInfo.CurrentCulture);

        /// <summary>
        /// Lists the nest's drawings (cutoffs excluded) with their required, nested and
        /// remaining quantities, and counts them on the tab.
        /// </summary>
        private void RefreshNestTab()
        {
            if (nest == null)
                return;
            if (nestGrid.IsCurrentCellInEditMode)
                nestGrid.CancelEdit();

            populatingNest = true;
            try
            {
                nestGrid.Rows.Clear();
                foreach (var drawing in nest.Drawings.Where(drawing => !drawing.IsCutOff))
                {
                    var index = nestGrid.Rows.Add(
                        drawing.Name,
                        LibraryText(drawing),
                        drawing.Quantity.Required,
                        drawing.Quantity.Nested,
                        drawing.Quantity.Remaining);
                    nestGrid.Rows[index].Tag = drawing;
                }
            }
            finally
            {
                populatingNest = false;
            }

            nestTab.Text = $"In This Nest ({nestGrid.Rows.Count:N0})";
            UpdateNestSummary();
        }

        // One click on a Required cell starts editing it; the other columns are read-only.
        private void NestGrid_CellClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex >= 0 && e.ColumnIndex == nestRequiredColumn.Index)
                nestGrid.BeginEdit(true);
        }

        private void NestGrid_CellValidating(object sender, DataGridViewCellValidatingEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex != nestRequiredColumn.Index)
                return;

            var valid = int.TryParse(Convert.ToString(e.FormattedValue, CultureInfo.CurrentCulture),
                NumberStyles.Integer, CultureInfo.CurrentCulture, out var value)
                && value >= 0 && value <= MaxQuantity;
            nestGrid.Rows[e.RowIndex].ErrorText = valid ? "" : $"Enter a whole number from 0 to {MaxQuantity:N0}.";
            e.Cancel = !valid;
        }

        private void NestGrid_CellValueChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (populatingNest || e.RowIndex < 0 || e.ColumnIndex != nestRequiredColumn.Index)
                return;

            var row = nestGrid.Rows[e.RowIndex];
            if (row.Tag is not Drawing drawing)
                return;

            // CellValidating runs only when focus leaves the cell; a commit by EndEdit skips it.
            if (row.Cells[e.ColumnIndex].Value is int value && value >= 0 && value <= MaxQuantity)
            {
                SetRequiredQuantity(row, drawing, value);
                return;
            }

            populatingNest = true;
            try
            {
                row.Cells[e.ColumnIndex].Value = drawing.Quantity.Required;
            }
            finally
            {
                populatingNest = false;
            }
        }

        private void SetRequiredQuantity(DataGridViewRow row, Drawing drawing, int value)
        {
            if (drawing.Quantity.Required == value)
                return;

            var before = drawing.Quantity.Required;
            drawing.Quantity.Required = value;
            QuantitiesChanged = true;
            populatingNest = true;
            try
            {
                row.Cells[nestRemainingColumn.Index].Value = drawing.Quantity.Remaining;
            }
            finally
            {
                populatingNest = false;
            }

            statusLabel.Text = $"'{drawing.Name}' now requires {value:N0} (was {before:N0}).";
            UpdateNestSummary();
            NestChanged?.Invoke(this, drawing);
        }

        private void UpdateNestSummary()
        {
            var drawings = nest.Drawings.Where(drawing => !drawing.IsCutOff).ToList();
            nestSummaryLabel.Text = drawings.Count == 0
                ? "This nest has no drawings yet. Add them from the Drawings tab."
                : $"{drawings.Count:N0} drawing{(drawings.Count == 1 ? "" : "s")}: "
                    + $"{drawings.Sum(drawing => drawing.Quantity.Required):N0} parts required, "
                    + $"{drawings.Sum(drawing => drawing.Quantity.Nested):N0} nested, "
                    + $"{drawings.Sum(drawing => drawing.Quantity.Remaining):N0} remaining.";
        }

        private string LibraryText(Drawing drawing)
        {
            if (drawing.Library == null)
                return "Not from the library";
            return string.Equals(drawing.Library.ServerKey, serverUrl, StringComparison.OrdinalIgnoreCase)
                ? $"Revision {drawing.Library.Revision}"
                : $"Revision {drawing.Library.Revision} (other server)";
        }

        private static string FormatRevision(DrawingLibraryRecord record)
        {
            var text = record.Revision.ToString(CultureInfo.CurrentCulture);
            if (record.SavedAt != default)
                text += $", saved {record.SavedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)}";
            if (!string.IsNullOrWhiteSpace(record.SavedBy))
                text += $" by {record.SavedBy}";
            return text;
        }

        private static string UnitSuffix(Units units) => units == Units.Millimeters ? "mm" : "in";

        private static string OrDash(string value) => string.IsNullOrWhiteSpace(value) ? "—" : value;
    }
}
