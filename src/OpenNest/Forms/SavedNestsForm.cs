using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenNest.Controls;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Engine.BestFit;
using OpenNest.IO;
using Timer = System.Windows.Forms.Timer;

namespace OpenNest.Forms;

/// <summary>
/// File &gt; Open (Database mode). The upper list browses saved nests on the shared nest
/// server one bounded page at a time; filtering, sorting and paging run on the server
/// through <see cref="NestBrowseSession"/>. The lower tabs show plates and drawings
/// from <see cref="NestDetailsSession"/> and on-demand version history beside a plate
/// preview. Nest Information edits a detached snapshot through guarded database saves, and
/// Duplicate saves a copy as a new nest (<see cref="SavedNestCopy"/>).
/// </summary>
public sealed class SavedNestsForm : Form
{
    // Rows this far before/after the highlight are warmed in the background once the
    // highlighted nest's own details are showing, so arrowing through the page mostly
    // hits the NestDetailsSession cache instead of downloading each nest on demand.
    private const int PrefetchWindow = 5;

    private const string IdColumn = "Id";
    private const string PartMatchesColumn = "PartMatches";
    private const string PlateSizeColumn = "PlateSize";
    private const string AreaColumn = "Area";
    private const string LoadingDetailsText = "Loading details...";
    private const string WindowTitle = "Open Nest — Database";
    private const string DuplicateTitle = "Duplicate Nest";

    private static readonly TimeSpan NameTimeout = TimeSpan.FromSeconds(3);

    private static readonly Font SectionFont = new(SystemFonts.MessageBoxFont.FontFamily, 14f);

    private readonly INestRepository repository;
    private readonly string serverUrl;
    private readonly NestBrowseSession session;
    private readonly BrowsePager<NestPage, NestSortField> pager;
    private NestDetailsSession details;
    private readonly SplitContainer split;
    private readonly DataGridView nestGrid;
    private readonly DataGridView platesGrid;
    private readonly DataGridView drawingsGrid;
    private readonly TabControl detailsTabs;
    private readonly TabPage versionsTab;
    private readonly TabPage platesTab;
    private readonly TabPage drawingsTab;
    private const string PlatesTabText = "Plates";
    private const string DrawingsTabText = "Drawings";
    private NestHistoryForm historyView;
    private Guid? historyId;
    // Historical version shown in the details and preview instead of the current one.
    private int? previewRevision;
    private int revisionGeneration;
    private readonly Dictionary<int, NestDetails> revisionDetails = new();
    private readonly Timer revisionTimer;
    private readonly SplitContainer detailsSplit;
    private readonly PlateView platePreview;
    private readonly Button previousPlateButton;
    private readonly Button nextPlateButton;
    private readonly Label plateLabel;
    private readonly Label detailsStatus;
    private readonly TextBox searchBox;
    private readonly TextBox partBox;
    private readonly CheckBox hideSupersededBox;
    private readonly Timer searchTimer;
    private readonly Timer detailsTimer;
    private readonly Button previousButton;
    private readonly Button nextButton;
    private readonly Label summaryLabel;
    private readonly ToolStripMenuItem openMenuItem;
    private readonly ToolStripMenuItem duplicateMenuItem;
    private readonly ToolStripMenuItem deleteMenuItem;
    private bool deleting;
    // Nest Information or Duplicate is reading or saving: the window waits and cannot close.
    private bool busy;
    private readonly Button infoButton;
    private readonly ToolStripMenuItem infoMenuItem;
    private readonly ToolStripMenuItem materialsMenuItem;
    private readonly Button materialsButton;

    internal Func<EditNestInfoForm, DialogResult> ShowNestInfoDialog { get; set; }
    internal Func<NestNameForm, DialogResult> ShowDuplicateNameDialog { get; set; }
    internal Func<string, bool> ConfirmIncompleteCopy { get; set; }
    private IReadOnlyList<Plate> previewPlates = Array.Empty<Plate>();
    private int previewIndex = -1;

    /// <summary>Set to the chosen record's id when the dialog closes with OK.</summary>
    public Guid SelectedId { get; private set; }

    /// <summary>
    /// The machines that name a listed nest's thickness when it stores no name of its own
    /// (see <see cref="ThicknessNames"/>); with none, only the standard gauges and fractions do.
    /// </summary>
    public IReadOnlyList<MachineConfig> ThicknessMachines { get; set; } = Array.Empty<MachineConfig>();

    public SavedNestsForm(INestRepository repository, string serverUrl = null)
    {
        this.repository = repository;
        this.serverUrl = serverUrl ?? "";
        var settings = Properties.Settings.Default;
        var sort = Enum.TryParse<NestSortField>(settings.SavedNestsSortColumn, out var savedSort)
            && Enum.IsDefined(savedSort) ? savedSort : NestSortField.SavedAt;
        session = new NestBrowseSession(repository, sort: sort, descending: settings.SavedNestsSortDescending);
        details = new NestDetailsSession(LoadDetailsAsync);
        FormClosed += (_, _) =>
        {
            settings.SavedNestsSortColumn = session.Sort.ToString();
            settings.SavedNestsSortDescending = session.Descending;
            settings.Save();
        };

        Text = WindowTitle;
        // Placed on the owner's screen in Load; see DialogBounds.
        StartPosition = FormStartPosition.Manual;
        ClientSize = new Size(1280, 800);
        MinimumSize = new Size(800, 560);
        MinimizeBox = false;
        ShowInTaskbar = false;

        // Nests: one server page, sorted by the server when a header is clicked.
        nestGrid = CreateGrid();
        // Several rows can be chosen for Get Materials; the other commands use the current row.
        nestGrid.MultiSelect = true;
        nestGrid.RowHeadersWidth = 64;
        // No row errors here; their reserved icon space shifted short row numbers off the right edge.
        nestGrid.ShowRowErrors = false;
        AddNestColumn("Nest name", NestSortField.Name, 170);
        AddNestColumn("Status", NestSortField.Status, 100);
        AddNestColumn("Modified", NestSortField.DateModified, 140);
        AddNestColumn("Plates", NestSortField.PlateCount, 60, alignRight: true);
        AddNestColumn("Parts", NestSortField.PartCount, 60, alignRight: true);
        AddNestColumn("Notes", NestSortField.Comments, 260);
        AddNestColumn("Customer", NestSortField.Customer, 160);
        AddNestColumn("Job #", NestSortField.JobNumber, 110);
        AddNestColumn("Made by", NestSortField.MadeBy, 90);
        AddNestColumn("Material", NestSortField.Material, 150);
        AddNestColumn("Grade", NestSortField.MaterialGrade, 80);
        AddNestColumn("Thickness", NestSortField.Thickness, 120, alignRight: true);
        AddNestColumn("Created", NestSortField.DateCreated, 140);
        AddNestColumn("Saved", NestSortField.SavedAt, 140);
        AddNestColumn("File size", NestSortField.FileSize, 80, alignRight: true);
        nestGrid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = IdColumn,
            ValueType = typeof(Guid),
            Visible = false,
            SortMode = DataGridViewColumnSortMode.NotSortable,
        });
        // Beside the name, and only while the list is filtered by part.
        var partMatches = GridStyle.AddTextColumn(
            nestGrid, PartMatchesColumn, "Matching parts (nested)", 260, typeof(string));
        partMatches.SortMode = DataGridViewColumnSortMode.NotSortable;
        partMatches.DisplayIndex = 1;
        partMatches.Visible = false;
        nestGrid.ColumnHeaderMouseClick += async (_, e) => await pager.SortByHeaderAsync(e);
        nestGrid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0)
                OpenSelected();
        };
        nestGrid.CellMouseDown += (_, e) =>
        {
            // Right-click highlights the row under the pointer before its menu opens, keeping
            // a multi-row selection that already includes it.
            if (e.Button == MouseButtons.Right && e.RowIndex >= 0 && !nestGrid.Rows[e.RowIndex].Selected)
                nestGrid.CurrentCell = nestGrid.Rows[e.RowIndex].Cells[0];
        };
        nestGrid.SelectionChanged += (_, _) =>
        {
            UpdateCommands();
            ScheduleDetails();
        };
        // With several rows selected the details follow the current row, which settles
        // after SelectionChanged.
        nestGrid.CurrentCellChanged += (_, _) =>
        {
            if (nestGrid.SelectedRows.Count > 1)
                ScheduleDetails();
        };

        var menu = new ContextMenuStrip();
        openMenuItem = new ToolStripMenuItem("Open", null, (_, _) => OpenSelected()) { ShortcutKeyDisplayString = "Enter" };
        duplicateMenuItem = new ToolStripMenuItem(
            "Duplicate...", null, async (_, _) => await DuplicateSelectedAsync());
        deleteMenuItem = new ToolStripMenuItem("Delete...", null, async (_, _) => await DeleteSelectedAsync());
        var refreshMenuItem = new ToolStripMenuItem("Refresh", null, async (_, _) => await RunAsync(session.RefreshAsync));
        infoMenuItem = new ToolStripMenuItem("Nest Information...", null, async (_, _) => await EditSelectedInfoAsync());
        materialsMenuItem = new ToolStripMenuItem("Get Materials...", null, (_, _) => ShowSelectedMaterials());
        var allMaterialsMenuItem = new ToolStripMenuItem("Get Materials for All Matching Nests...", null, (_, _) => ShowAllMatchingMaterials());
        menu.Items.AddRange(new ToolStripItem[]
        {
            openMenuItem, infoMenuItem, duplicateMenuItem, deleteMenuItem, new ToolStripSeparator(),
            materialsMenuItem, allMaterialsMenuItem, new ToolStripSeparator(), refreshMenuItem,
        });
        nestGrid.ContextMenuStrip = menu;

        // Details of the highlighted nest.
        platesGrid = CreateGrid();
        platesGrid.RowHeadersVisible = false;
        GridStyle.AddTextColumn(platesGrid, "Number", "#", 50, typeof(int), alignRight: true);
        GridStyle.AddTextColumn(platesGrid, "Duplicates", "Duplicates", 90, typeof(int), alignRight: true);
        GridStyle.AddTextColumn(platesGrid, PlateSizeColumn, "Plate size", 140, typeof(string));
        GridStyle.AddTextColumn(platesGrid, "Parts", "Parts", 70, typeof(int), alignRight: true);
        GridStyle.AddTextColumn(platesGrid, "Drawings", "Drawings", 80, typeof(int), alignRight: true);
        GridStyle.AddTextColumn(platesGrid, "Utilization", "Utilization", 90, typeof(double), alignRight: true, format: "P1");
        platesGrid.SelectionChanged += (_, _) =>
        {
            // Read the selected row: while this event runs, CurrentRow still names the
            // previously current row.
            if (SelectedPlateRow() is var row and >= 0)
                ShowPlate(row);
        };

        drawingsGrid = CreateGrid();
        drawingsGrid.RowHeadersVisible = false;
        GridStyle.AddTextColumn(drawingsGrid, "Drawing", "Drawing", 220, typeof(string));
        GridStyle.AddTextColumn(drawingsGrid, "Customer", "Customer", 160, typeof(string));
        GridStyle.AddTextColumn(drawingsGrid, "Required", "Required", 80, typeof(int), alignRight: true);
        GridStyle.AddTextColumn(drawingsGrid, "Nested", "Nested", 80, typeof(int), alignRight: true);
        GridStyle.AddTextColumn(drawingsGrid, "Remaining", "Remaining", 90, typeof(int), alignRight: true);
        GridStyle.AddTextColumn(drawingsGrid, AreaColumn, "Area", 100, typeof(double), alignRight: true, format: "0.###");

        detailsTabs = new TabControl { Dock = DockStyle.Fill };
        platesTab = ControlFactory.Tab(PlatesTabText, platesGrid);
        drawingsTab = ControlFactory.Tab(DrawingsTabText, drawingsGrid);
        detailsTabs.TabPages.Add(platesTab);
        detailsTabs.TabPages.Add(drawingsTab);
        versionsTab = new TabPage("Versions");
        detailsTabs.TabPages.Add(versionsTab);
        detailsTabs.SelectedIndexChanged += (_, _) => UpdateHistoryView();

        // Preview of one plate beside the tables; the buttons below it step through the plates.
        platePreview = new PlateView
        {
            Dock = DockStyle.Fill,
            AllowSelect = false,
            AllowDrop = false,
            DrawOrigin = false,
            ShowOverlapStatus = false,
            Cursor = Cursors.Default,
            TabStop = false,
            Visible = false,
        };
        platePreview.SizeChanged += (_, _) =>
        {
            if (platePreview.Visible)
                platePreview.ZoomToFit();
        };
        previousPlateButton = new Button { Text = "\u25C0", Width = 32, Enabled = false, AccessibleName = "Previous plate" };
        previousPlateButton.Click += (_, _) => ShowPlate(previewIndex - 1);
        nextPlateButton = new Button { Text = "\u25B6", Width = 32, Enabled = false, AccessibleName = "Next plate" };
        nextPlateButton.Click += (_, _) => ShowPlate(previewIndex + 1);
        plateLabel = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, AutoEllipsis = true };

        var plateBar = new TableLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, ColumnCount = 3, RowCount = 1 };
        plateBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        plateBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        plateBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        plateBar.Controls.Add(previousPlateButton, 0, 0);
        plateBar.Controls.Add(plateLabel, 1, 0);
        plateBar.Controls.Add(nextPlateButton, 2, 0);

        detailsSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = 6,
        };
        detailsSplit.Panel1.Controls.Add(detailsTabs);
        detailsSplit.Panel2.Controls.Add(platePreview);
        detailsSplit.Panel2.Controls.Add(plateBar);

        detailsStatus = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = SystemColors.GrayText,
            AutoEllipsis = true,
        };
        var detailsHeader = new Panel { Dock = DockStyle.Top, Height = 32 };
        detailsHeader.Controls.Add(detailsStatus);
        detailsHeader.Controls.Add(SectionLabel("Details", DockStyle.Left));

        split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterWidth = 6,
        };
        split.Panel1.Controls.Add(nestGrid);
        infoButton = new Button { Text = "Nest Information...", AutoSize = true, Anchor = AnchorStyles.Right };
        infoButton.Click += async (_, _) => await EditSelectedInfoAsync();
        materialsButton = new Button { Text = "Get Materials \u25BE", AutoSize = true, Anchor = AnchorStyles.Right };
        materialsButton.Click += (_, _) =>
        {
            var selected = SelectedNestRecords().Count;
            var total = session.Page?.Total ?? 0;
            var choices = new ContextMenuStrip();
            choices.Items.Add($"Selected Nests ({selected:N0})...", null, (_, _) => ShowSelectedMaterials())
                .Enabled = selected > 0;
            choices.Items.Add($"All Matching Nests ({total:N0})...", null, (_, _) => ShowAllMatchingMaterials())
                .Enabled = total > 0;
            choices.Closed += (_, _) => BeginInvoke(new Action(choices.Dispose));
            choices.Show(materialsButton, new Point(0, materialsButton.Height));
        };
        ShowNestInfoDialog = dialog => dialog.ShowDialog(this);
        ShowDuplicateNameDialog = dialog => dialog.ShowDialog(this);
        ConfirmIncompleteCopy = message => MessageBox.Show(
            this, message, DuplicateTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        FormClosing += (_, e) => e.Cancel = busy;
        split.Panel2.Controls.Add(detailsSplit);
        split.Panel2.Controls.Add(detailsHeader);

        // Find bar and paging.
        searchBox = new TextBox
        {
            Anchor = AnchorStyles.Left,
            Width = 370,
            Margin = new Padding(3, 3, 6, 3),
            MaxLength = NestQuery.MaxSearchLength,
            AccessibleName = "Find",
            PlaceholderText = "Find: name, customer, job #, material, made by, notes or status",
        };
        partBox = new TextBox
        {
            Anchor = AnchorStyles.Left,
            Width = 180,
            Margin = new Padding(3, 3, 6, 3),
            MaxLength = NestQuery.MaxSearchLength,
            AccessibleName = "Part",
            PlaceholderText = "Part: all or part of a name",
        };
        searchTimer = new Timer { Interval = 300 };
        searchTimer.Tick += async (_, _) =>
        {
            await SearchNowAsync();
        };
        searchBox.TextChanged += (_, _) => ScheduleSearch();
        partBox.TextChanged += (_, _) => ScheduleSearch();
        detailsTimer = new Timer { Interval = 250 };
        detailsTimer.Tick += async (_, _) =>
        {
            detailsTimer.Stop();
            if (SelectedNestId() is Guid id)
                await ShowDetailsAsync(id);
        };
        revisionTimer = new Timer { Interval = 250 };
        revisionTimer.Tick += async (_, _) =>
        {
            revisionTimer.Stop();
            await ShowSelectedRevisionAsync();
        };

        var refreshButton = new Button { Text = "Refresh", AutoSize = true, Anchor = AnchorStyles.Left };
        refreshButton.Click += async (_, _) => await RunAsync(session.RefreshAsync);
        previousButton = new Button { Text = "\u25C0", Width = 32, Enabled = false, Anchor = AnchorStyles.Right, AccessibleName = "Previous page" };
        previousButton.Click += async (_, _) => await RunAsync(session.PreviousPageAsync);
        nextButton = new Button { Text = "\u25B6", Width = 32, Enabled = false, Anchor = AnchorStyles.Right, AccessibleName = "Next page" };
        nextButton.Click += async (_, _) => await RunAsync(session.NextPageAsync);
        // Also carries load errors, so it takes the footer's free width and ellipsizes.
        summaryLabel = new Label
        {
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleRight,
            Margin = new Padding(12, 3, 6, 3),
        };
        pager = new BrowsePager<NestPage, NestSortField>(
            session, nestGrid, summaryLabel, previousButton, nextButton, "nests from the server")
        {
            Populate = Populate,
            Failed = () => UpdateTitle(""),
        };

        // Off by default: servers that predate the filter refuse it.
        hideSupersededBox = new CheckBox
        {
            Text = "Hide superseded",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(6, 3, 6, 3),
        };
        hideSupersededBox.CheckedChanged += async (_, _) =>
            await RunAsync(() => session.SetHideSupersededAsync(hideSupersededBox.Checked));

        // One toolbar row above the grid: the section title, what filters the list, then
        // the commands on the selected nests at the right edge. It comes first in the tab order.
        var toolbar = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 8,
            RowCount = 1,
            Padding = new Padding(3, 3, 3, 3),
            TabIndex = 0,
        };
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var nestsTitle = SectionLabel("Nests", DockStyle.None);
        nestsTitle.AutoSize = true;
        nestsTitle.Anchor = AnchorStyles.Left;
        toolbar.Controls.Add(nestsTitle, 0, 0);
        toolbar.Controls.Add(searchBox, 1, 0);
        toolbar.Controls.Add(partBox, 2, 0);
        toolbar.Controls.Add(hideSupersededBox, 3, 0);
        toolbar.Controls.Add(refreshButton, 4, 0);
        toolbar.Controls.Add(infoButton, 6, 0);
        toolbar.Controls.Add(materialsButton, 7, 0);

        // Footer under the grid: recovering deleted nests at the left, paging at the right.
        var recoveryButton = new Button { Text = "Deleted nests...", AutoSize = true, Anchor = AnchorStyles.Left };
        recoveryButton.Click += async (_, _) => await ShowDeletedAsync();
        var footer = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom,
            AutoSize = true,
            ColumnCount = 4,
            RowCount = 1,
            Padding = new Padding(3, 3, 3, 0),
            TabIndex = 2,
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.Controls.Add(recoveryButton, 0, 0);
        footer.Controls.Add(summaryLabel, 1, 0);
        footer.Controls.Add(previousButton, 2, 0);
        footer.Controls.Add(nextButton, 3, 0);

        nestGrid.TabIndex = 1;
        split.Panel1.Controls.Add(toolbar);
        split.Panel1.Controls.Add(footer);
        // Docked controls lay out from the highest index: the bars first, the grid fills the rest.
        split.Panel1.Controls.SetChildIndex(nestGrid, 0);

        Controls.Add(split);

        Load += (_, _) =>
        {
            DialogBounds.FitToOwnerScreen(this);

            // Minimum sizes are applied once the container has its real height; setting them
            // on the default-sized container throws.
            split.Panel1MinSize = 120;
            split.Panel2MinSize = 120;
            split.SplitterDistance = System.Math.Max(split.Panel1MinSize, split.Height * 3 / 5);
            detailsSplit.Panel1MinSize = 240;
            detailsSplit.Panel2MinSize = 160;
            detailsSplit.SplitterDistance = System.Math.Max(detailsSplit.Panel1MinSize, detailsSplit.Width * 3 / 5);
        };
        Shown += async (_, _) =>
        {
            nestGrid.Focus();
            await RunAsync(session.RefreshAsync);
        };
        UpdateCommands();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (busy)
            return true;
        switch (keyData)
        {
            case Keys.Enter when searchBox.Focused || partBox.Focused:
                // Run the typed search now instead of opening a row from the previous results.
                _ = SearchNowAsync();
                nestGrid.Focus();
                return true;
            case Keys.Enter when nestGrid.Focused:
                OpenSelected();
                return true;
            case Keys.Escape:
                DialogResult = DialogResult.Cancel;
                return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    private static DataGridView CreateGrid()
    {
        return GridStyle.Apply(new DataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None,
            StandardTab = true,
        });
    }

    private void AddNestColumn(string header, NestSortField sortField, int width, bool alignRight = false)
    {
        // Cells hold display text: the server has already sorted the page.
        var column = GridStyle.AddTextColumn(nestGrid, header, header, width, typeof(string), alignRight);
        column.SortMode = DataGridViewColumnSortMode.Programmatic;
        column.Tag = sortField;
    }

    private static Label SectionLabel(string text, DockStyle dock) =>
        new()
        {
            Text = text,
            Font = SectionFont,
            Dock = dock,
            AutoSize = dock == DockStyle.Left,
            Height = 32,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(0, 0, 12, 0),
        };

    /// <summary>
    /// Sends one browse request and renders its page. A request superseded by a newer one
    /// renders nothing; a failure clears the rows and shows the error in the summary line.
    /// Navigation follows only the latest request (<see cref="NestBrowseSession.IsLoading"/>).
    /// </summary>
    private Task RunAsync(Func<Task<bool>> request) => pager.RunAsync(request);

    /// <summary>Searches once typing in either box pauses.</summary>
    private void ScheduleSearch()
    {
        searchTimer.Stop();
        searchTimer.Start();
    }

    private Task SearchNowAsync()
    {
        searchTimer.Stop();
        return RunAsync(() => session.SetSearchAsync(searchBox.Text, partBox.Text));
    }

    private void UpdateCommands()
    {
        // Get Materials acts on every selected nest; the other commands on one.
        var hasSelection = SelectedNestId() != null && nestGrid.SelectedRows.Count == 1 && !busy && !deleting;
        openMenuItem.Enabled = hasSelection;
        infoButton.Enabled = hasSelection;
        infoMenuItem.Enabled = hasSelection;
        duplicateMenuItem.Enabled = hasSelection;
        deleteMenuItem.Enabled = hasSelection;
        materialsMenuItem.Enabled = nestGrid.SelectedRows.Count > 0 && !busy;
        materialsMenuItem.Text = nestGrid.SelectedRows.Count > 1
            ? $"Get Materials for {nestGrid.SelectedRows.Count:N0} Nests..."
            : "Get Materials...";
    }

    private void UpdateTitle(string summary)
    {
        var parts = new[] { WindowTitle, serverUrl, summary };
        Text = string.Join("    ", Array.FindAll(parts, part => part.Length > 0));
    }

    private void Populate(NestPage page)
    {
        nestGrid.Rows.Clear();
        nestGrid.Columns[PartMatchesColumn].Visible = page.PartMatches != null;
        for (var i = 0; i < page.Items.Count; i++)
        {
            var record = page.Items[i];
            var index = nestGrid.Rows.Add(
                record.Name,
                FormatStatus(record.Status),
                FormatDate(record.DateModified),
                record.PlateCount.ToString("N0", CultureInfo.CurrentCulture),
                record.PartCount.ToString("N0", CultureInfo.CurrentCulture),
                record.Comments,
                record.Customer,
                record.JobNumber,
                record.MadeBy,
                record.Material,
                record.MaterialGrade,
                ThicknessNames.Format(record, ThicknessMachines),
                FormatDate(record.DateCreated),
                FormatDate(record.SavedAt),
                FormatFileSize(record.FileSize),
                record.Id
            );
            // Row numbers count through the whole filtered list, not just this page.
            nestGrid.Rows[index].Tag = record;
            nestGrid.Rows[index].Cells[PartMatchesColumn].Value = page.PartMatches?[i].Describe();
            nestGrid.Rows[index].HeaderCell.Value = (page.Offset + i + 1).ToString("N0", CultureInfo.CurrentCulture);
        }

        pager.ShowSortGlyphs();

        if (nestGrid.Rows.Count > 0 && nestGrid.CurrentCell == null)
            nestGrid.CurrentCell = nestGrid.Rows[0].Cells[0];

        summaryLabel.Text = session.Summary;
        UpdateTitle(session.Summary);
    }

    private static string FormatStatus(NestStatus status) => NestStatuses.DisplayName(status);

    private static string FormatDate(DateTime value) =>
        value == default ? "" : value.ToString("g", CultureInfo.CurrentCulture);

    private static readonly string[] FileSizeUnits = { "B", "KB", "MB", "GB" };

    private static string FormatFileSize(long bytes)
    {
        double size = bytes;
        var unitIndex = 0;
        while (size >= 1024 && unitIndex < FileSizeUnits.Length - 1)
        {
            size /= 1024;
            unitIndex++;
        }

        return unitIndex == 0 ? $"{size:0} {FileSizeUnits[unitIndex]}" : $"{size:0.#} {FileSizeUnits[unitIndex]}";
    }

    /// <summary>
    /// The highlighted nest: the current row while it is selected. With several rows
    /// selected the details follow the row last clicked or arrowed to.
    /// </summary>
    private Guid? SelectedNestId()
    {
        // While SelectionChanged runs, CurrentRow still names the previously current row,
        // so a single selection is read from SelectedRows.
        var row = nestGrid.SelectedRows.Count == 1 ? nestGrid.SelectedRows[0]
            : nestGrid.CurrentRow is { Selected: true } current ? current : null;
        return row?.Cells[IdColumn].Value is Guid id ? id : null;
    }

    /// <summary>Every selected nest, in list order.</summary>
    private List<NestRecord> SelectedNestRecords() =>
        nestGrid.SelectedRows.Cast<DataGridViewRow>()
            .OrderBy(row => row.Index)
            .Select(row => row.Tag as NestRecord)
            .Where(record => record != null)
            .ToList();

    private void ShowSelectedMaterials()
    {
        var records = SelectedNestRecords();
        if (records.Count == 0)
            return;
        ShowMaterials(
            _ => Task.FromResult<IReadOnlyList<NestRecord>>(records),
            records.Count == 1 ? records[0].Name : $"{records.Count:N0} selected nests");
    }

    /// <summary>
    /// Lists materials for every nest the current search matches, across all pages, read
    /// from the server in the largest pages it allows.
    /// </summary>
    private void ShowAllMatchingMaterials()
    {
        var pageQuery = session.CapturePages();
        ShowMaterials(
            async token =>
            {
                var records = new List<NestRecord>();
                var seen = new HashSet<Guid>();
                var offset = 0;
                while (true)
                {
                    var page = await repository.QueryAsync(pageQuery(offset, NestQuery.MaxLimit), token);
                    foreach (var record in page.Items)
                        if (seen.Add(record.Id))
                            records.Add(record);
                    offset += page.Items.Count;
                    if (page.Items.Count == 0 || offset >= page.Total)
                        return records;
                }
            },
            session.MatchDescription);
    }

    private void ShowMaterials(Func<CancellationToken, Task<IReadOnlyList<NestRecord>>> records, string description)
    {
        using var dialog = new NestMaterialsForm(repository, records, description);
        dialog.ShowDialog(this);
    }

    /// <summary>
    /// Shows the highlighted nest's details after a short pause, so arrowing through the
    /// list downloads only the nest the highlight settles on.
    /// </summary>
    private void ScheduleDetails()
    {
        detailsTimer.Stop();
        var id = SelectedNestId();
        if (historyId != id)
            DropHistoryView();
        UpdateHistoryView();
        if (historyView?.SelectedHistoricalRevision != null)
        {
            // The Versions tab has an earlier version highlighted: show that one, not the current.
            revisionTimer.Stop();
            revisionTimer.Start();
            return;
        }

        if (id == null)
        {
            details.Clear();
            ShowDetailsMessage("");
            return;
        }

        if (id == details.NestId)
        {
            // Back on the nest already shown or loading (for example after arrowing away and
            // back before the pause ended): keep that result rather than downloading it again.
            if (details.Details != null)
            {
                PopulateDetails(details.Details);
                PrefetchNearby(id.Value);
                return;
            }

            if (details.IsLoading)
            {
                ShowDetailsMessage(LoadingDetailsText, keepPreview: true);
                return;
            }
        }

        ShowDetailsMessage(LoadingDetailsText, keepPreview: true);
        detailsTimer.Start();
    }

    private async Task ShowDetailsAsync(Guid id)
    {
        try
        {
            if (await details.LoadAsync(id) && !IsDisposed && previewRevision == null)
            {
                PopulateDetails(details.Details);
                PrefetchNearby(id);
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
                ShowDetailsMessage($"Could not load details: {ex.Message}");
        }
    }

    /// <summary>
    /// Warms the cache for the rows around the highlighted one (<see cref="PrefetchWindow"/>
    /// on each side) so arrowing to a nearby nest resolves from <see cref="NestDetailsSession"/>'s
    /// cache instead of a fresh download. Only the current page's rows are candidates.
    /// </summary>
    private void PrefetchNearby(Guid id)
    {
        var index = -1;
        for (var i = 0; i < nestGrid.Rows.Count; i++)
        {
            if (nestGrid.Rows[i].Cells[IdColumn].Value is Guid rowId && rowId == id)
            {
                index = i;
                break;
            }
        }

        if (index < 0)
            return;

        for (var offset = 1; offset <= PrefetchWindow; offset++)
        {
            PrefetchRow(index - offset);
            PrefetchRow(index + offset);
        }
    }

    private void PrefetchRow(int index)
    {
        if (index < 0 || index >= nestGrid.Rows.Count)
            return;
        if (nestGrid.Rows[index].Cells[IdColumn].Value is Guid id)
            details.Prefetch(id);
    }

    /// <summary>Downloads one nest's archive and reads its plates and drawings off the UI thread.</summary>
    private async Task<NestDetails> LoadDetailsAsync(Guid id, CancellationToken cancellationToken)
    {
        var file = await repository.GetFileAsync(id, cancellationToken)
            ?? throw new InvalidOperationException("This nest no longer exists on the server.");
        return await Task.Run(
            () =>
            {
                using var stream = new MemoryStream(file);
                return NestDetails.FromNest(new NestReader(stream) { BestFitStore = BestFitCacheStore.Shared }.Read());
            },
            cancellationToken);
    }

    /// <summary>
    /// Clears the details and shows <paramref name="message"/> in their place. With
    /// <paramref name="keepPreview"/> the last plate stays drawn until the next one replaces it,
    /// so stepping through nests does not blank the preview between each one.
    /// </summary>
    private void ShowDetailsMessage(string message, bool keepPreview = false)
    {
        previewPlates = Array.Empty<Plate>();
        previewIndex = -1;
        if (!keepPreview)
            platePreview.Visible = false;
        plateLabel.Text = "";
        previousPlateButton.Enabled = false;
        nextPlateButton.Enabled = false;

        platesGrid.Rows.Clear();
        drawingsGrid.Rows.Clear();
        platesTab.Text = PlatesTabText;
        drawingsTab.Text = DrawingsTabText;
        detailsStatus.Text = message;
    }

    private void PopulateDetails(NestDetails nestDetails)
    {
        var unit = nestDetails.Units == Units.Millimeters ? "mm" : "in";
        platesGrid.Columns[PlateSizeColumn].HeaderText = $"Plate size ({unit})";
        drawingsGrid.Columns[AreaColumn].HeaderText = $"Area ({unit}\u00B2)";

        ShowDetailsMessage("", keepPreview: nestDetails.PlateLayouts.Count > 0);
        platesTab.Text = $"{PlatesTabText} ({nestDetails.Plates.Count:N0})";
        drawingsTab.Text = $"{DrawingsTabText} ({nestDetails.Drawings.Count:N0})";
        previewPlates = nestDetails.PlateLayouts;
        foreach (var plate in nestDetails.Plates)
        {
            platesGrid.Rows.Add(
                plate.Number,
                plate.Duplicates,
                $"{plate.Width.ToString("0.###", CultureInfo.CurrentCulture)} x {plate.Length.ToString("0.###", CultureInfo.CurrentCulture)}",
                plate.PartCount,
                plate.DrawingCount,
                plate.Utilization);
        }

        foreach (var drawing in nestDetails.Drawings)
        {
            drawingsGrid.Rows.Add(
                drawing.Name,
                drawing.Customer,
                drawing.Required,
                drawing.Nested,
                drawing.Remaining,
                drawing.Area);
        }

        ShowPlate(0);
    }

    /// <summary>
    /// Shows one plate of the highlighted nest in the preview and highlights its row in the
    /// Plates table. Plate buttons and row selection both come through here.
    /// </summary>
    private void ShowPlate(int index)
    {
        if (index < 0 || index >= previewPlates.Count)
            return;

        if (index != previewIndex)
        {
            previewIndex = index;
            platePreview.Plate = previewPlates[index];
            platePreview.Visible = true;
            platePreview.ZoomToFit();
        }

        plateLabel.Text = $"Plate {index + 1:N0} of {previewPlates.Count:N0}";
        previousPlateButton.Enabled = index > 0;
        nextPlateButton.Enabled = index < previewPlates.Count - 1;
        if (index < platesGrid.Rows.Count && SelectedPlateRow() != index)
            platesGrid.CurrentCell = platesGrid.Rows[index].Cells[0];
    }

    private int SelectedPlateRow() => platesGrid.SelectedRows.Count > 0 ? platesGrid.SelectedRows[0].Index : -1;

    private void OpenSelected()
    {
        if (busy || nestGrid.SelectedRows.Count != 1 || SelectedNestId() is not Guid id)
            return;
        SelectedId = id;
        DialogResult = DialogResult.OK;
    }

    private void UpdateHistoryView()
    {
        if (detailsTabs.SelectedTab != versionsTab || SelectedNestId() is not Guid id || historyId == id)
            return;
        DropHistoryView();
        historyView = new NestHistoryForm(repository, serverUrl, id, embedded: true);
        historyId = id;
        historyView.RevisionSelected += (_, _) =>
        {
            revisionTimer.Stop();
            revisionTimer.Start();
        };
        historyView.HistoryChanged += (_, _) =>
        {
            // Let the history operation finish before refreshing the browse selection.
            BeginInvoke(new Action(async () =>
            {
                if (IsDisposed) return;
                details.Dispose();
                details = new NestDetailsSession(LoadDetailsAsync);
                ShowDetailsMessage("");
                await RunAsync(session.RefreshAsync);
            }));
        };
        versionsTab.Controls.Add(historyView);
        historyView.Show();
    }

    /// <summary>Disposes the embedded history and returns the details to the current version.</summary>
    private void DropHistoryView()
    {
        historyView?.Dispose();
        historyView = null;
        historyId = null;
        revisionTimer.Stop();
        revisionGeneration++;
        previewRevision = null;
        revisionDetails.Clear();
    }

    /// <summary>
    /// Shows the version highlighted in the Versions tab in the plates, drawings and preview.
    /// The current version comes from <see cref="NestDetailsSession"/>; earlier versions are
    /// downloaded once per embedded history view and kept, since saved versions never change.
    /// </summary>
    private async Task ShowSelectedRevisionAsync()
    {
        var view = historyView;
        var record = view?.SelectedHistoricalRevision;
        var run = ++revisionGeneration;
        if (record == null)
        {
            if (previewRevision != null)
            {
                previewRevision = null;
                ScheduleDetails();
            }
            return;
        }

        previewRevision = record.Revision;
        if (revisionDetails.TryGetValue(record.Revision, out var cached))
        {
            PopulateRevision(record, cached);
            return;
        }

        ShowDetailsMessage($"Loading version {record.Revision}...", keepPreview: true);
        try
        {
            var bytes = await view.DownloadRevisionAsync(record.Revision);
            if (bytes == null || IsDisposed || run != revisionGeneration)
                return;
            var nestDetails = await Task.Run(() =>
            {
                using var stream = new MemoryStream(bytes);
                return NestDetails.FromNest(new NestReader(stream) { BestFitStore = BestFitCacheStore.Shared }.Read());
            });
            if (IsDisposed || run != revisionGeneration)
                return;
            revisionDetails[record.Revision] = nestDetails;
            PopulateRevision(record, nestDetails);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!IsDisposed && run == revisionGeneration)
                ShowDetailsMessage($"Could not load version {record.Revision}: {ex.Message}");
        }
    }

    private void PopulateRevision(NestRecord record, NestDetails nestDetails)
    {
        PopulateDetails(nestDetails);
        detailsStatus.Text = $"Version {record.Revision} (historical)";
    }

    private async Task ShowDeletedAsync()
    {
        using var dialog = new NestHistoryForm(repository, serverUrl);
        dialog.ShowDialog(this);
        if (dialog.Changed && !IsDisposed)
        {
            details.Dispose();
            details = new NestDetailsSession(LoadDetailsAsync);
            ShowDetailsMessage("");
            await RunAsync(session.RefreshAsync);
        }
    }

    /// <summary>Edits a detached current snapshot without opening an MDI document.</summary>
    internal async Task EditSelectedInfoAsync()
    {
        if (busy || deleting || SelectedNestId() is not Guid id)
            return;
        summaryLabel.Text = "Loading nest information...";
        busy = true;
        Enabled = false;
        UpdateCommands();
        try
        {
            var snapshot = await NestHistorySession.ReadCurrentAsync(repository, id, serverUrl);
            if (IsDisposed) return;
            if (snapshot.Metadata.Revision < 1)
                throw new NotSupportedException("Upgrade the nest server and refresh before editing nest information.");
            var nest = await Task.Run(() =>
            {
                using var source = new MemoryStream(snapshot.Archive);
                var loaded = new NestReader(source) { BestFitStore = BestFitCacheStore.Shared }.Read();
                // Metadata-only revisions can be newer than the archived fields.
                NestRecordFactory.ApplyMetadata(loaded, snapshot.Metadata);
                return loaded;
            });
            if (IsDisposed) return;
            using var dialog = new EditNestInfoForm { AllowRename = true };
            dialog.SetMaterialCatalog(MachineSettings.LoadMaterials());
            dialog.SetMachine(MachineSettings.FindMachine(nest.Machine));
            dialog.SetThicknessMachines(MachineSettings.LoadThicknessNameMachines(nest));
            dialog.SetProcessPost(MachineSettings.ProcessPostFor(nest));
            dialog.LoadNestInfo(nest);
            _ = dialog.AddSavedJobsAsync(() => repository);
            while (true)
            {
                if (ShowNestInfoDialog(dialog) != DialogResult.OK)
                    return;
                // A declined duplicate name reopens the dialog with the user's edits intact.
                if (dialog.NestName == nest.Name
                    || await NestRenameConfirmation.ConfirmAsync(this, repository, dialog.NestName, id) != false)
                    break;
            }
            // Same default propagation as Nest > Nest Info in the open editor.
            using var manager = new PlateManager(nest);
            MachineSettings.SaveNestInfo(manager, dialog, nest);
            nest.DateLastModified = DateTime.Now;
            summaryLabel.Text = "Saving nest information...";
            var bytes = await Task.Run(() =>
            {
                using var output = new MemoryStream();
                new NestWriter(nest) { BestFitStore = BestFitCacheStore.Shared }.Write(output);
                return output.ToArray();
            });
            var save = new NestSaveSession();
            save.Bind(id, snapshot.ServerUrl, snapshot.Metadata.Revision);
            summaryLabel.Text = "Sending nest information...";
            var saved = await save.SaveAsync(repository, snapshot.ServerUrl, nest, bytes);
            var verified = await NestHistorySession.ReadCurrentAsync(repository, id, snapshot.ServerUrl);
            if (verified.Metadata.Revision != saved.Revision
                || !System.Linq.Enumerable.SequenceEqual(bytes, verified.Archive))
                throw new InvalidDataException("Could not verify the saved nest information.");
            if (IsDisposed) return;
            // Drop archive previews and embedded history, including prefetched snapshots.
            details.Dispose();
            details = new NestDetailsSession(LoadDetailsAsync);
            DropHistoryView();
            ShowDetailsMessage("");
            await RunAsync(session.RefreshAsync);
            HighlightNest(id);
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
                summaryLabel.Text = $"Could not edit nest information: {ex.Message} Refresh and reopen Nest Information before trying again; the save may already have reached the server.";
        }
        finally
        {
            busy = false;
            if (!IsDisposed)
            {
                Enabled = true;
                if (summaryLabel.Text == "Loading nest information...")
                    summaryLabel.Text = session.Summary;
                UpdateCommands();
            }
        }
    }

    /// <summary>Highlights a listed nest; false when the page does not hold it.</summary>
    private bool HighlightNest(Guid id)
    {
        foreach (DataGridViewRow row in nestGrid.Rows)
        {
            if (row.Cells[IdColumn].Value is Guid rowId && rowId == id)
            {
                nestGrid.CurrentCell = row.Cells[0];
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Saves a copy of the highlighted nest as a new nest, under a name the user confirms, and
    /// highlights it. The original is only read.
    /// </summary>
    internal async Task DuplicateSelectedAsync()
    {
        if (busy || deleting || nestGrid.SelectedRows.Count != 1 || SelectedNestId() is not Guid id)
            return;
        summaryLabel.Text = "Reading the nest...";
        busy = true;
        Enabled = false;
        UpdateCommands();
        var result = "";
        var unlisted = false;
        try
        {
            var copy = await SavedNestCopy.ReadAsync(repository, id, serverUrl);
            if (IsDisposed || !ConfirmReadWarnings(copy)
                || await AskCopyNameAsync(copy) is not string name)
                return;
            summaryLabel.Text = $"Saving {name}...";
            var saved = await copy.SaveAsync(
                repository, name, NewNestFactory.DefaultMadeBy, DateTime.Now);
            result = $"Duplicated {copy.SourceName} as {saved.Name}.";
            if (IsDisposed)
                return;
            await RunAsync(session.RefreshAsync);
            if (session.Page == null)
                result += " " + summaryLabel.Text; // why the list could not be read again
            else if (!HighlightNest(saved.Id))
            {
                unlisted = true;
                result += " The list does not show it with the current search, sort and page.";
            }
        }
        catch (Exception ex)
        {
            result = $"Could not duplicate the nest: {ex.Message}";
        }
        finally
        {
            busy = false;
            if (!IsDisposed)
            {
                Enabled = true;
                // So Enter opens the copy, and never another nest in its place. Taking the focus
                // can highlight the first row, so the highlight is cleared after it.
                nestGrid.Focus();
                if (unlisted)
                {
                    nestGrid.CurrentCell = null;
                    nestGrid.ClearSelection();
                }
                summaryLabel.Text = result.Length > 0 ? result : session.Summary;
                UpdateCommands();
            }
        }
    }

    // The copy is saved without whatever could not be read, and opening it later would not say so.
    private bool ConfirmReadWarnings(SavedNestCopy copy) =>
        copy.Warnings.Count == 0 || ConfirmIncompleteCopy(
            $"Some of \"{copy.SourceName}\" could not be read, so the copy will not have it:\n\n"
            + string.Join("\n", copy.Warnings) + "\n\nDuplicate it anyway?");

    /// <summary>
    /// The name for the copy, starting from the server's next nest name; null when the user
    /// cancels. Declining a name another nest has asks again.
    /// </summary>
    private async Task<string> AskCopyNameAsync(SavedNestCopy copy)
    {
        NestNameAllocation next;
        using (var timeout = new CancellationTokenSource(NameTimeout))
            next = await NestNameConflicts.TryAllocateAsync(
                repository, DateTime.Now.Year, timeout.Token);
        if (next != null)
            NewNestFactory.KeepCounterAbove(next);

        using var dialog = new NestNameForm(
            next?.Name ?? copy.SourceName + " - Copy", DuplicateTitle,
            $"Copy \"{copy.SourceName}\" to a new nest named:", "Duplicate");
        while (ShowDuplicateNameDialog(dialog) == DialogResult.OK)
        {
            if (await NestRenameConfirmation.ConfirmAsync(
                this, repository, dialog.NestName, Guid.Empty, DuplicateTitle) != false)
                return dialog.NestName;
        }

        return null;
    }

    private async Task DeleteSelectedAsync()
    {
        if (deleting || nestGrid.SelectedRows.Count != 1 || SelectedNestId() is not Guid id)
            return;

        var name = nestGrid.SelectedRows[0].Cells[0].Value?.ToString() ?? "";
        var selected = (NestRecord)nestGrid.SelectedRows[0].Tag;
        var confirm = MessageBox.Show(
            this,
            $"Hide '{name}' from the current list? All versions are retained. Use Deleted nests to recover it.",
            "Delete Nest",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning
        );
        if (confirm != DialogResult.Yes)
            return;

        deleting = true;
        UpdateCommands();
        try
        {
            if (selected.Revision < 1)
                throw new NotSupportedException("Upgrade the nest server and refresh before deleting a nest.");
            var hidden = await repository.DeleteAsync(id, selected.Revision);
            var verified = await repository.GetDeletedMetadataAsync(id);
            if (hidden.Id != id || !hidden.Deleted || verified == null || verified.Id != id
                || !verified.Deleted || verified.Revision < hidden.Revision)
                throw new InvalidDataException("Could not verify deletion. Refresh to reconcile; do not retry automatically.");
            if (!IsDisposed)
                await RunAsync(session.RefreshAsync);
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
                MessageBox.Show(
                    this,
                    $"Could not delete the nest: {ex.Message}",
                    "Delete Nest",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error
                );
        }
        finally
        {
            deleting = false;
            if (!IsDisposed)
                UpdateCommands();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            searchTimer.Dispose();
            detailsTimer.Dispose();
            revisionTimer.Dispose();
            session.Dispose();
            details.Dispose();
        }

        base.Dispose(disposing);
    }
}
