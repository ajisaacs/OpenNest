using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using OpenNest.Controls;
using OpenNest.Data;
using OpenNest.IO;
using OpenNest.IO.Bom;

namespace OpenNest.Forms
{
    /// <summary>
    /// File &gt; Import BOM in File mode: reads a BOM, or a nest package's part list, as soon as
    /// it is chosen, shows its parts above the nests they would make (one per material and
    /// thickness, on the plate sizes the machine lists for them) and creates those nests. With
    /// Nest after creating ticked, the main window then runs Auto Nest on each of them. See
    /// docs/bom-import.md.
    /// </summary>
    public partial class BomImportForm : Form
    {
        private const string Guide =
            "Choose a BOM file to list its parts, or drop it here.\n\n"
            + "OpenNest reads the workbook's sheet with a File Name or Part Name column (its Parts sheet first) "
            + "and uses the Qty, Material, Thickness and Description columns it finds. "
            + "A part list from File > Export Package works as it is.";

        private static readonly Color NeedsInputBackColor = Color.FromArgb(255, 236, 179);
        private static readonly Color ReadyForeColor = Color.FromArgb(30, 120, 50);
        private static readonly Color AttentionForeColor = Color.FromArgb(176, 96, 0);
        private const string PlateSizesColumn = "Plate Sizes";
        private const string NoDrawingSelected = "Select rows that have a drawing.";

        private readonly BindingList<BomPartRow> _parts;
        private readonly DataTable _groups;
        private readonly Dictionary<string, BomGroupPlateSettings> _groupSettings;
        private readonly NestDefaults _defaults;
        private readonly Func<List<MachineConfig>> _loadMachines;
        private readonly List<MachineConfig> _machines;
        // The plate sizes each group's machine settings list, as text; blank when they list none.
        private readonly Dictionary<string, string> _machineSizes = new();
        // The plate sizes each nest's row shows, exactly: its text is rounded for reading.
        private readonly Dictionary<string, List<PlateOption>> _shownSizes = new();
        private readonly ToolTip _cellError;
        private readonly AutoCompleteStringCollection _materialNames = new();

        // What the dialog itself last filled in: typing over either keeps the operator's choice.
        private string _suggestedFolder = "";
        private string _suggestedJobName = "";
        // The BOM and folder the rows were last read from, as typed.
        private string _bomPath = "";
        private string _folder = "";
        // True while many rows change at once; the groups are rebuilt once afterwards.
        private bool _bulk;
        // The other selected rows when a cell edit began, which take the typed value too.
        private List<BomPartRow> _editTogether;
        private bool _editCommitted;
        // True when the press now on Create is what loaded the list (it left the BOM or folder
        // box with new text): that click must not make nests the operator has not seen.
        private bool _skipCreate;
        private readonly List<Nest> _created = new();

        /// <summary>Opens a created nest in its own tab; the main window's, so the tab is one of its own.</summary>
        internal Action<Nest> ShowNest { get; set; }

        /// <summary>The nests the last Create made and opened, in the order of Nests to create.</summary>
        internal IReadOnlyList<Nest> CreatedNests => _created;

        /// <summary>True when Auto Nest is to run on the created nests once the dialog has closed.</summary>
        internal bool NestAfterCreate => chkNestAfter.Checked;

        /// <summary>Asks for a row's drawing file; null when the operator cancels. Replaceable for tests.</summary>
        internal Func<string> ChooseDrawingFile { get; set; }

        /// <summary>Shows what went wrong creating nests; replaceable for tests.</summary>
        internal Action<string, MessageBoxIcon> ShowMessage { get; set; }

        /// <summary>True while the mouse is held down on the Create button; replaceable for tests.</summary>
        internal Func<bool> PressingCreate { get; set; }

        public BomImportForm()
            : this(MachineSettings.LoadSavedNestDefaults(out _), MachineSettings.LoadMachines)
        {
        }

        /// <param name="defaults">What new nests start from (Tools &gt; Nest Defaults).</param>
        /// <param name="loadMachines">Reads the machines on file: now, and again when the nests are created.</param>
        internal BomImportForm(NestDefaults defaults, Func<List<MachineConfig>> loadMachines)
        {
            _defaults = defaults ?? throw new ArgumentNullException(nameof(defaults));
            _loadMachines = loadMachines ?? throw new ArgumentNullException(nameof(loadMachines));
            InitializeComponent();
            GridStyle.Apply(dgvParts, sizeColumns: false);
            GridStyle.Apply(dgvGroups, sizeColumns: false);
            dgvParts.BorderStyle = BorderStyle.FixedSingle;
            dgvGroups.BorderStyle = BorderStyle.FixedSingle;

            _parts = new BindingList<BomPartRow>();
            _parts.ListChanged += Parts_ListChanged;
            dgvParts.AutoGenerateColumns = false;
            dgvParts.DataSource = _parts;

            _groups = NewGroupTable();
            _groupSettings = new Dictionary<string, BomGroupPlateSettings>();
            dgvGroups.AutoGenerateColumns = false;
            dgvGroups.DataSource = _groups;

            _machines = _loadMachines() ?? new List<MachineConfig>();
            _materialNames.AddRange(BomMaterial.Names(Catalog(_machines)).ToArray());

            // Only the operator's own click is remembered, so a test or a host setting it is not.
            chkNestAfter.Checked = Properties.Settings.Default.BomNestAfterCreate;
            chkNestAfter.Click += NestAfter_Click;

            _cellError = new ToolTip(components);
            ChooseDrawingFile = AskForDrawingFile;
            PressingCreate = () =>
                MouseButtons.HasFlag(MouseButtons.Left)
                && btnCreateNests.ClientRectangle.Contains(btnCreateNests.PointToClient(Cursor.Position));
            ShowMessage = (text, icon) => MessageBox.Show(this, text, Text, MessageBoxButtons.OK, icon);
            lblEmpty.Text = Guide;
            RefreshAll();
        }

        private static IEnumerable<MaterialConfig> Catalog(IEnumerable<MachineConfig> machines) =>
            machines.Where(m => m != null).SelectMany(m => m.Materials ?? new List<MaterialConfig>());

        #region BOM and Folder

        private void BrowseBom_Click(object sender, EventArgs e)
        {
            var fileName = BomFileDialog.Show(this);
            if (fileName != null)
                LoadBom(fileName);
        }

        private void BrowseDxf_Click(object sender, EventArgs e)
        {
            using var dlg = new FolderBrowserDialog
            {
                Description = "Select the folder of the BOM's drawings",
                UseDescriptionForTitle = true,
                SelectedPath = Directory.Exists(txtDxfFolder.Text.Trim()) ? txtDxfFolder.Text.Trim() : "",
            };

            if (dlg.ShowDialog(this) == DialogResult.OK)
                SetFolder(dlg.SelectedPath);
        }

        private void BomFile_Validated(object sender, EventArgs e)
        {
            if (CleanPath(txtBomFile.Text) == _bomPath)
                return;

            LoadBom(txtBomFile.Text);
            _skipCreate = PressingCreate();
        }

        private void DxfFolder_Validated(object sender, EventArgs e)
        {
            if (CleanPath(txtDxfFolder.Text) == _folder)
                return;

            SetFolder(txtDxfFolder.Text);
            _skipCreate = PressingCreate();
        }

        // Enter in a box does what leaving it does, without closing or beeping.
        private void CommitBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter)
                return;

            e.Handled = e.SuppressKeyPress = true;
            if (sender == txtBomFile)
                LoadBom(txtBomFile.Text);
            else
                SetFolder(txtDxfFolder.Text);
        }

        private void BomImportForm_DragEnter(object sender, DragEventArgs e)
        {
            if (DroppedPath(e) != null)
                e.Effect = DragDropEffects.Copy;
        }

        private void BomImportForm_DragDrop(object sender, DragEventArgs e)
        {
            var path = DroppedPath(e);
            if (path == null)
                return;

            if (Directory.Exists(path))
                SetFolder(path);
            else
                LoadBom(path);
        }

        // One workbook (the BOM) or one folder (its drawings).
        private static string DroppedPath(DragEventArgs e)
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is not string[] { Length: 1 } paths)
                return null;

            var extension = Path.GetExtension(paths[0]);
            var isWorkbook =
                extension.Equals(".xlsx", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".xlsm", StringComparison.OrdinalIgnoreCase);
            return isWorkbook || Directory.Exists(paths[0]) ? paths[0] : null;
        }

        // Explorer's "Copy as path" wraps the path in quotes.
        private static string CleanPath(string text) => (text ?? "").Trim().Trim('"').Trim();

        /// <summary>
        /// Reads the BOM at <paramref name="path"/> and lists its parts, matched to the drawings
        /// folder. The folder and job name follow the BOM unless the operator typed their own.
        /// A BOM that cannot be read leaves the list empty and says why.
        /// </summary>
        internal void LoadBom(string path)
        {
            path = CleanPath(path);
            _bomPath = path;
            txtBomFile.Text = path;

            if (path.Length == 0)
            {
                ShowNoParts(Guide);
                return;
            }

            if (!File.Exists(path))
            {
                ShowNoParts("The BOM file does not exist:\n" + path);
                return;
            }

            var folder = CleanPath(txtDxfFolder.Text);
            if (folder.Length == 0 || folder == _suggestedFolder)
            {
                folder = _suggestedFolder = Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
                txtDxfFolder.Text = folder;
            }
            _folder = folder;

            if (txtJobName.Text.Trim().Length == 0 || txtJobName.Text == _suggestedJobName)
                txtJobName.Text = _suggestedJobName = BomImportRows.JobName(path);

            List<BomPartRow> rows;
            UseWaitCursor = true;
            try
            {
                List<BomItem> items;
                using (var reader = new BomReader(path))
                    items = reader.GetItems();
                rows = BomImportRows.Build(items, folder);
            }
            catch (Exception ex)
            {
                ShowNoParts("Could not read the BOM.\n\n" + ex.Message);
                return;
            }
            finally
            {
                UseWaitCursor = false;
            }

            if (rows.Count == 0)
                ShowNoParts("The BOM has no part rows.");
            else
                LoadRows(rows);
        }

        // Matches the listed rows to the drawings folder, keeping what was typed in them. The
        // same folder is matched again: a drawing may have been added to it since.
        private void SetFolder(string folder)
        {
            folder = CleanPath(folder);
            txtDxfFolder.Text = folder;
            _folder = folder;
            if (_parts.Count > 0)
                Change(() => BomImportRows.Rematch(_parts, folder));
        }

        private void ShowNoParts(string message)
        {
            LoadRows(Array.Empty<BomPartRow>());
            lblEmpty.Text = message;
        }

        #endregion

        #region Parts

        /// <summary>
        /// Shows <paramref name="rows"/> in the Parts table, in their order, and
        /// rebuilds the nests and summary from them.
        /// </summary>
        internal void LoadRows(IEnumerable<BomPartRow> rows)
        {
            // Plate settings typed for one BOM's nests are not another's.
            _groups.Rows.Clear();
            _groupSettings.Clear();
            _shownSizes.Clear();
            _editTogether = null;

            _parts.RaiseListChangedEvents = false;
            _parts.Clear();
            foreach (var row in rows)
                _parts.Add(row);
            _parts.RaiseListChangedEvents = true;
            _parts.ResetBindings();

            lblEmpty.Text = Guide;
            RefreshAll();
        }

        // Changes many rows as one edit: the nests and summary are rebuilt once.
        private void Change(Action change)
        {
            _bulk = true;
            try
            {
                change();
            }
            finally
            {
                _bulk = false;
            }
            RefreshAll();
        }

        private void RefreshAll()
        {
            var any = _parts.Count > 0;
            dgvParts.Visible = any;
            lblEmpty.Visible = !any;
            lblPartsHint.Visible = any;
            lblParts.Text = any ? $"Parts ({_parts.Count})" : "Parts";
            dgvParts.Invalidate();
            RebuildGroups();
            UpdateSummary();
        }

        private BomPartRow PartAt(int rowIndex) =>
            rowIndex >= 0 && rowIndex < dgvParts.Rows.Count
                ? dgvParts.Rows[rowIndex].DataBoundItem as BomPartRow
                : null;

        private void Parts_ListChanged(object sender, ListChangedEventArgs e)
        {
            if (_bulk)
                return;

            if (e.ListChangedType == ListChangedType.ItemDeleted)
            {
                RefreshAll();
                return;
            }

            if (e.ListChangedType != ListChangedType.ItemChanged)
                return;

            switch (e.PropertyDescriptor?.Name)
            {
                case nameof(BomPartRow.Material):
                case nameof(BomPartRow.Thickness):
                case nameof(BomPartRow.Qty):
                case nameof(BomPartRow.DxfPath):
                    RebuildGroups();
                    UpdateSummary();
                    break;
            }
        }

        private void DgvParts_CellBeginEdit(object sender, DataGridViewCellCancelEventArgs e)
        {
            _editTogether = null;
            _editCommitted = false;

            // Rows without a drawing can never be imported, so they stay locked.
            if (PartAt(e.RowIndex) is not { IsEditable: true } part)
            {
                e.Cancel = true;
                return;
            }

            if (dgvParts.Rows[e.RowIndex].Selected && dgvParts.SelectedRows.Count > 1)
                _editTogether = dgvParts.SelectedRows.Cast<DataGridViewRow>()
                    .Select(r => r.DataBoundItem as BomPartRow)
                    .Where(p => p != null && p != part && p.IsEditable)
                    .ToList();
        }

        private void DgvParts_CellValidating(object sender, DataGridViewCellValidatingEventArgs e)
        {
            if (!dgvParts.IsCurrentCellInEditMode)
                return;

            var text = e.FormattedValue?.ToString();
            string error = null;

            if (e.ColumnIndex == colQty.Index && !BomQuantity.TryParse(text, out _))
                error = "Enter a whole number of 1 or more.";
            else if (
                e.ColumnIndex == colThickness.Index
                && !string.IsNullOrEmpty(text)
                && !BomThickness.TryParse(text, out _)
            )
                error = "Enter a thickness greater than 0 (0.375 or 3/8), or leave it blank.";

            ShowCellError(dgvParts, e.RowIndex, e.ColumnIndex, error);
            if (error != null)
                e.Cancel = true;
        }

        // The editing box covers the cell's own error mark, so the reason is shown under it.
        private void ShowCellError(DataGridView grid, int rowIndex, int columnIndex, string error)
        {
            grid.Rows[rowIndex].Cells[columnIndex].ErrorText = error ?? "";
            if (!grid.IsHandleCreated)
                return;

            if (error == null)
            {
                _cellError.Hide(grid);
                return;
            }

            var cell = grid.GetCellDisplayRectangle(columnIndex, rowIndex, cutOverflow: true);
            _cellError.Show(error + " Esc leaves the cell as it was.", grid, cell.Left, cell.Bottom + 2, 6000);
        }

        // CellValidating refuses bad text when the operator commits a cell. A
        // programmatic EndEdit() skips validation, so parsing keeps the row's
        // current value rather than storing text validation would refuse. The
        // grid ignores a null parsed value, so a blank thickness is left to the
        // column's DataSourceNullValue (null).
        private void DgvParts_CellParsing(object sender, DataGridViewCellParsingEventArgs e)
        {
            var text = e.Value?.ToString() ?? "";
            var part = PartAt(e.RowIndex);

            if (e.ColumnIndex == colQty.Index)
            {
                _editCommitted = BomQuantity.TryParse(text, out var qty);
                if (_editCommitted)
                    Parsed(e, qty);
                else if (part?.Qty is int current)
                    Parsed(e, current);
            }
            else if (e.ColumnIndex == colThickness.Index)
            {
                _editCommitted = text.Length == 0 || BomThickness.TryParse(text, out _);
                if (BomThickness.TryParse(text, out var thickness))
                    Parsed(e, thickness);
                else if (text.Length > 0 && part?.Thickness is double current)
                    Parsed(e, current);
            }
            else if (e.ColumnIndex == colMaterial.Index)
            {
                _editCommitted = true;
                Parsed(e, text.Trim());
            }
        }

        private static void Parsed(DataGridViewCellParsingEventArgs e, object value)
        {
            e.Value = value;
            e.ParsingApplied = true;
        }

        private void DgvParts_CellEndEdit(object sender, DataGridViewCellEventArgs e)
        {
            ShowCellError(dgvParts, e.RowIndex, e.ColumnIndex, null);

            var others = _editTogether;
            _editTogether = null;
            if (others == null || others.Count == 0 || !_editCommitted || PartAt(e.RowIndex) is not { } part)
                return;

            // The value typed in one of several selected rows fills them all.
            Change(() =>
            {
                foreach (var other in others)
                {
                    if (e.ColumnIndex == colMaterial.Index)
                        other.Material = part.Material;
                    else if (e.ColumnIndex == colThickness.Index)
                        other.Thickness = part.Thickness;
                    else if (e.ColumnIndex == colQty.Index)
                        other.Qty = part.Qty;
                }
            });
        }

        // Suggests the materials on file and those already in the BOM while one is typed.
        private void DgvParts_EditingControlShowing(object sender, DataGridViewEditingControlShowingEventArgs e)
        {
            if (e.Control is not TextBox box)
                return;

            if (dgvParts.CurrentCell?.ColumnIndex != colMaterial.Index)
            {
                box.AutoCompleteMode = AutoCompleteMode.None;
                return;
            }

            var names = new AutoCompleteStringCollection();
            names.AddRange(_materialNames.Cast<string>()
                .Concat(_parts.Select(p => p.Material?.Trim()).Where(m => !string.IsNullOrEmpty(m)))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray());
            box.AutoCompleteCustomSource = names;
            box.AutoCompleteSource = AutoCompleteSource.CustomSource;
            box.AutoCompleteMode = AutoCompleteMode.Suggest;
        }

        private void DgvParts_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            var part = PartAt(e.RowIndex);
            if (part == null)
                return;

            if (e.ColumnIndex == colStatus.Index)
            {
                e.CellStyle.ForeColor = e.CellStyle.SelectionForeColor =
                    part.Status == BomRowStatus.Ready ? ReadyForeColor : AttentionForeColor;
                return;
            }

            if (!part.IsEditable)
            {
                e.CellStyle.ForeColor = e.CellStyle.SelectionForeColor = Color.Gray;
                return;
            }

            var needsValue =
                (e.ColumnIndex == colMaterial.Index && string.IsNullOrWhiteSpace(part.Material))
                || (e.ColumnIndex == colThickness.Index && !(part.Thickness > 0 && double.IsFinite(part.Thickness.Value)))
                || (e.ColumnIndex == colQty.Index && !(part.Qty >= 1));
            if (needsValue)
                e.CellStyle.BackColor = e.CellStyle.SelectionBackColor = NeedsInputBackColor;
        }

        private void DgvParts_CellToolTipTextNeeded(
            object sender,
            DataGridViewCellToolTipTextNeededEventArgs e
        )
        {
            if (PartAt(e.RowIndex) is not { } part)
                return;

            if (e.ColumnIndex == colQty.Index && part.QtyAssumed)
                e.ToolTipText = "The BOM has no quantity for this part; 1 is used.";
            else if (e.ColumnIndex == colFileName.Index && !string.IsNullOrWhiteSpace(part.DxfPath))
                e.ToolTipText = part.DxfPath;
            else if (e.ColumnIndex == colStatus.Index)
                e.ToolTipText = part.Status switch
                {
                    BomRowStatus.NoDrawing =>
                        "The drawings folder has no .dxf or .dwg of this name. Double-click to choose the file.",
                    BomRowStatus.SeveralDrawings =>
                        "More than one subfolder holds a drawing of this name. Double-click to choose the file.",
                    BomRowStatus.NoFileName =>
                        "The BOM names no file for this row. Double-click to choose one.",
                    _ => "",
                };
        }

        private void Grid_DataError(object sender, DataGridViewDataErrorEventArgs e)
        {
            // Never show the grid's default error dialog; keep the edit open instead.
            e.ThrowException = false;
            e.Cancel = true;
            if (e.RowIndex >= 0 && e.ColumnIndex >= 0)
                ((DataGridView)sender).Rows[e.RowIndex].Cells[e.ColumnIndex].ErrorText = "This value cannot be used.";
        }

        #endregion

        #region Drawing Files and Rows

        // A right-click acts on the row under it, as in Explorer.
        private void DgvParts_CellMouseDown(object sender, DataGridViewCellMouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right || e.RowIndex < 0 || dgvParts.Rows[e.RowIndex].Selected)
                return;
            if (!dgvParts.EndEdit())
                return;

            dgvParts.ClearSelection();
            dgvParts.CurrentCell = dgvParts.Rows[e.RowIndex].Cells[System.Math.Max(e.ColumnIndex, 0)];
        }

        private void PartsMenu_Opening(object sender, CancelEventArgs e)
        {
            // The menu acts on the rows as they stand: a cell still being typed in is committed
            // first, and text its cell refuses is dropped, as Esc would.
            if (!dgvParts.EndEdit())
            {
                var refused = dgvParts.CurrentCell;
                dgvParts.CancelEdit();
                dgvParts.EndEdit();
                if (refused != null)
                    ShowCellError(dgvParts, refused.RowIndex, refused.ColumnIndex, null);
            }

            mnuChooseDrawing.Enabled = dgvParts.SelectedRows.Count == 1;
            mnuRemoveRows.Enabled = dgvParts.SelectedRows.Count > 0;
            FillSetMenus();
            e.Cancel = dgvParts.SelectedRows.Count == 0;
        }

        // The selected rows that take a value: those without a drawing stay locked.
        private List<BomPartRow> SelectedEditableParts() =>
            dgvParts.SelectedRows.Cast<DataGridViewRow>()
                .Select(r => r.DataBoundItem as BomPartRow)
                .Where(p => p is { IsEditable: true })
                .ToList();

        // Material, Grade and Thickness list what the machines have on file; the one picked is
        // set on every selected row that has a drawing.
        private void FillSetMenus()
        {
            var rows = SelectedEditableParts();
            var catalog = Catalog(_machines).ToList();
            var any = rows.Count > 0;

            FillSetMenu(
                mnuSetMaterial,
                any ? BomMaterial.MaterialNames(catalog) : Array.Empty<string>(),
                name => name,
                (row, name) => row.Material = name,
                any ? "The machines have no materials on file. Type the material in its cell." : NoDrawingSelected
            );

            // A grade belongs to one material, so the rows must share theirs.
            var oneMaterial = rows
                .Select(r => SharedListNames.Key(BomMaterial.Resolve(r.Material, catalog).Name))
                .Distinct()
                .Count() == 1;
            FillSetMenu(
                mnuSetGrade,
                oneMaterial ? BomMaterial.Grades(rows[0].Material, catalog) : Array.Empty<string>(),
                grade => grade,
                (row, grade) => row.Material = BomMaterial.WithGrade(row.Material, grade, catalog),
                !any ? NoDrawingSelected
                    : oneMaterial ? "The machines have no grades on file for this material."
                    : "Select rows of one material to set their grade."
            );

            FillSetMenu(
                mnuSetThickness,
                // In the units of the nests being made, whatever units a machine is set up in.
                any ? BomMaterial.Thicknesses(rows.Select(r => r.Material), _machines, _defaults.Units) : Array.Empty<double>(),
                thickness => thickness.ToString("0.####"),
                (row, thickness) => row.Thickness = thickness,
                any ? "The machines have no thicknesses on file. Type the thickness in its cell." : NoDrawingSelected
            );
        }

        // An empty list leaves the menu disabled, with why as its tooltip.
        private void FillSetMenu<T>(
            ToolStripMenuItem menu,
            IReadOnlyList<T> values,
            Func<T, string> text,
            Action<BomPartRow, T> set,
            string whyEmpty
        )
        {
            var old = menu.DropDownItems.Cast<ToolStripItem>().ToList();
            menu.DropDownItems.Clear();
            foreach (var item in old)
                item.Dispose();

            foreach (var value in values)
            {
                // An ampersand in a name is not a shortcut mark.
                var item = new ToolStripMenuItem(text(value).Replace("&", "&&"));
                item.Click += (_, _) => SetOnSelected(row => set(row, value));
                menu.DropDownItems.Add(item);
            }

            menu.Enabled = values.Count > 0;
            menu.ToolTipText = values.Count > 0 ? "" : whyEmpty;
        }

        private void SetOnSelected(Action<BomPartRow> set)
        {
            if (!dgvParts.EndEdit())
                return;

            var rows = SelectedEditableParts();
            Change(() =>
            {
                foreach (var row in rows)
                    set(row);
            });
        }

        private void DgvParts_CellDoubleClick(object sender, DataGridViewCellEventArgs e)
        {
            // Rows with a drawing start an edit on a double-click instead.
            if (PartAt(e.RowIndex) is { IsEditable: false } part)
                ChooseDrawing(part);
        }

        private void ChooseDrawing_Click(object sender, EventArgs e)
        {
            if (dgvParts.SelectedRows.Count == 1 && dgvParts.SelectedRows[0].DataBoundItem is BomPartRow part)
                ChooseDrawing(part);
        }

        private void ChooseDrawing(BomPartRow part)
        {
            if (!dgvParts.EndEdit())
                return;

            var path = ChooseDrawingFile();
            if (!string.IsNullOrWhiteSpace(path))
                Change(() => part.ChooseDrawing(path));
        }

        private string AskForDrawingFile()
        {
            using var dialog = new OpenFileDialog
            {
                Title = "Choose Drawing File",
                Filter = "Drawings|*.dxf;*.dwg|All Files|*.*",
                InitialDirectory = Directory.Exists(_folder) ? _folder : "",
            };
            return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
        }

        private void RemoveRows_Click(object sender, EventArgs e)
        {
            if (!dgvParts.EndEdit())
                return;

            var remove = dgvParts.SelectedRows.Cast<DataGridViewRow>()
                .Select(r => r.DataBoundItem as BomPartRow)
                .Where(p => p != null)
                .ToList();
            Change(() =>
            {
                foreach (var part in remove)
                    _parts.Remove(part);
            });
        }

        #endregion

        #region Nests

        private static DataTable NewGroupTable()
        {
            var table = new DataTable();
            table.Columns.Add("Material", typeof(string));
            table.Columns.Add("Thickness", typeof(double));
            table.Columns.Add("Parts", typeof(int));
            table.Columns.Add("Total Qty", typeof(int));
            table.Columns.Add(PlateSizesColumn, typeof(string));
            table.Columns.Add("Part Spacing", typeof(double));
            table.Columns.Add("Edge Left", typeof(double));
            table.Columns.Add("Edge Bottom", typeof(double));
            table.Columns.Add("Edge Right", typeof(double));
            table.Columns.Add("Edge Top", typeof(double));
            return table;
        }

        private void RebuildGroups()
        {
            // Keep what was typed for each nest before its row is rebuilt.
            SaveGroupSettings();

            var groups = BomImportGroups.Build(_parts);
            var machine = MachineSettings.DefaultMachine(_defaults, _machines);

            _groups.Rows.Clear();
            foreach (var group in groups)
            {
                var plate = PlateSettings(group, machine);
                _shownSizes[group.Key] = plate.PlateSizes;
                _groups.Rows.Add(
                    group.Material,
                    group.Thickness,
                    group.Parts.Count,
                    group.TotalQty,
                    BomPlateSizes.Format(plate.PlateSizes),
                    plate.PartSpacing,
                    plate.EdgeLeft,
                    plate.EdgeBottom,
                    plate.EdgeRight,
                    plate.EdgeTop
                );
            }

            var count = groups.Count;
            lblNests.Text = count == 0 ? "Nests to create" : $"Nests to create ({count})";
            btnCreateNests.Text = count <= 1 ? "Create Nest" : $"Create {count} Nests";
            btnCreateNests.Enabled = count > 0;
            UpdateNestNames();
        }

        // What was typed for the group's nest, or the machine's plate sizes and spacing for its
        // material and thickness; the nest defaults' plate when the machine lists no sizes.
        private BomGroupPlateSettings PlateSettings(BomImportGroup group, MachineConfig machine)
        {
            var nest = new Nest { Thickness = group.Thickness, Material = GroupMaterial(group, _machines) };
            _defaults.ApplyTo(nest);
            MachineCuttingDefaults.ApplySpacingTo(nest, machine);
            var listed = MachineCuttingDefaults.PlateOptionsFor(machine, nest);
            _machineSizes[group.Key] = BomPlateSizes.Format(listed);

            if (_groupSettings.TryGetValue(group.Key, out var typed))
                return typed;

            var defaults = NestDefaults.FromNest(nest);
            return WithSizes(
                new BomGroupPlateSettings
                {
                    PartSpacing = defaults.PartSpacing,
                    EdgeLeft = defaults.EdgeSpacing.Left,
                    EdgeBottom = defaults.EdgeSpacing.Bottom,
                    EdgeRight = defaults.EdgeSpacing.Right,
                    EdgeTop = defaults.EdgeSpacing.Top,
                },
                listed.Count > 0 ? listed : new List<PlateOption> { DefaultPlate() }
            );
        }

        private PlateOption DefaultPlate() => new() { Width = _defaults.Size.Width, Length = _defaults.Size.Length };

        // The first size is the nest's own plate; Auto Nest chooses among them all.
        private static BomGroupPlateSettings WithSizes(BomGroupPlateSettings settings, List<PlateOption> sizes)
        {
            settings.PlateSizes = sizes;
            settings.PlateWidth = sizes[0].Width;
            settings.PlateLength = sizes[0].Length;
            return settings;
        }

        // "Steel A36" is the material Steel of grade A36 when the machines have it so.
        private static Material GroupMaterial(BomImportGroup group, IEnumerable<MachineConfig> machines) =>
            BomMaterial.Resolve(group.Material, Catalog(machines));

        // Settings stay for a group that leaves the list, so they are there when it returns.
        private void SaveGroupSettings()
        {
            foreach (DataRow row in _groups.Rows)
            {
                var material = row["Material"]?.ToString() ?? "";
                var thickness = row["Thickness"] is double t ? t : 0;
                var key = BomImportGroups.Key(material, thickness);
                var text = row[PlateSizesColumn]?.ToString();
                // Sizes nobody retyped keep their exact values, not the text's rounded ones. The
                // cell refuses text that is not plate sizes, so the last case only guards a blank.
                if (_shownSizes.TryGetValue(key, out var sizes) && BomPlateSizes.Format(sizes) == text)
                    sizes = sizes.ToList();
                else if (!BomPlateSizes.TryParse(text, out sizes))
                    sizes = new List<PlateOption> { DefaultPlate() };

                _groupSettings[key] = WithSizes(
                    new BomGroupPlateSettings
                    {
                        PartSpacing = row["Part Spacing"] is double ps ? ps : _defaults.PartSpacing,
                        EdgeLeft = row["Edge Left"] is double el ? el : _defaults.EdgeSpacing.Left,
                        EdgeBottom = row["Edge Bottom"] is double eb ? eb : _defaults.EdgeSpacing.Bottom,
                        EdgeRight = row["Edge Right"] is double er ? er : _defaults.EdgeSpacing.Right,
                        EdgeTop = row["Edge Top"] is double et ? et : _defaults.EdgeSpacing.Top,
                    },
                    sizes
                );
            }
        }

        private void DgvGroups_CellValidating(object sender, DataGridViewCellValidatingEventArgs e)
        {
            var column = dgvGroups.Columns[e.ColumnIndex];
            if (!dgvGroups.IsCurrentCellInEditMode || column.ReadOnly)
                return;

            var text = e.FormattedValue?.ToString();
            string error = null;
            if (column == colPlateSizes)
            {
                if (!BomPlateSizes.TryParse(text, out _))
                    error = $"Enter plate sizes as width x length, such as {SizesExample}.";
            }
            else if (!double.TryParse(text, out var spacing) || !double.IsFinite(spacing) || spacing < 0)
            {
                error = "Enter a spacing of 0 or more.";
            }

            ShowCellError(dgvGroups, e.RowIndex, e.ColumnIndex, error);
            e.Cancel = error != null;
        }

        // Two sizes as this PC writes them: with semicolons where the decimal mark is a comma.
        private static string SizesExample =>
            BomPlateSizes.Format(
                new[] { new PlateOption { Width = 48, Length = 96 }, new PlateOption { Width = 60, Length = 120 } }
            );

        // Typed plate sizes are shown the one way every nest's are.
        private void DgvGroups_CellParsing(object sender, DataGridViewCellParsingEventArgs e)
        {
            if (
                dgvGroups.Columns[e.ColumnIndex] != colPlateSizes
                || !BomPlateSizes.TryParse(e.Value?.ToString(), out var sizes)
            )
                return;

            e.Value = BomPlateSizes.Format(sizes);
            e.ParsingApplied = true;
        }

        private void DgvGroups_CellToolTipTextNeeded(object sender, DataGridViewCellToolTipTextNeededEventArgs e)
        {
            if (
                e.RowIndex < 0
                || e.ColumnIndex != colPlateSizes.Index
                || (dgvGroups.Rows[e.RowIndex].DataBoundItem as DataRowView)?.Row is not { } row
            )
                return;

            var key = BomImportGroups.Key(row["Material"]?.ToString(), row["Thickness"] is double t ? t : 0);
            var listed = _machineSizes.TryGetValue(key, out var sizes) ? sizes : "";
            var shown = row[PlateSizesColumn]?.ToString() ?? "";
            if (listed.Length == 0 && shown == BomPlateSizes.Format(new[] { DefaultPlate() }))
                e.ToolTipText =
                    "The machine lists no plate sizes for this material and thickness, so the nest default is used. "
                    + $"Type sizes as {SizesExample} to use others.";
            else if (shown == listed)
                e.ToolTipText =
                    "The plate sizes the machine lists for this material and thickness. Auto Nest chooses among them; "
                    + "the first is the nest's first plate.";
            else
                e.ToolTipText =
                    "Typed here. The machine lists "
                    + (listed.Length == 0 ? "no plate sizes for this material and thickness." : listed + ".");
        }

        private void DgvGroups_CellEndEdit(object sender, DataGridViewCellEventArgs e)
        {
            ShowCellError(dgvGroups, e.RowIndex, e.ColumnIndex, null);
        }

        private void JobName_TextChanged(object sender, EventArgs e) => UpdateNestNames();

        // Shows what the job name is for: the first nest's name, or how names are made.
        private void UpdateNestNames()
        {
            var first = BomImportGroups.Build(_parts).FirstOrDefault();
            lblNestNames.Text = first == null
                ? "Each nest is named: job name - thickness material"
                : $"Nests are named like \"{BomNestBuilder.NestName(txtJobName.Text.Trim(), first)}\"";
        }

        #endregion

        #region Summary

        private void UpdateSummary()
        {
            if (_parts.Count == 0)
            {
                lblSummary.Text = "";
                return;
            }

            var summary = BomImportSummary.Describe(_parts);
            if (_folder.Length > 0 && !Directory.Exists(_folder))
                summary = "The drawings folder does not exist. " + summary;
            lblSummary.Text = summary;
        }

        #endregion

        #region Create Nests

        // A click is over at mouse-up whether or not it reached Create.
        private void CreateNests_MouseUp(object sender, MouseEventArgs e) => _skipCreate = false;

        private void CreateNests_Click(object sender, EventArgs e)
        {
            if (_skipCreate)
            {
                _skipCreate = false;
                return;
            }

            if (_parts.Count == 0 || !dgvParts.EndEdit() || !dgvGroups.EndEdit())
                return;

            // Save latest group edits
            SaveGroupSettings();

            var groups = BomImportGroups.Build(_parts);
            if (groups.Count == 0)
                return;

            var jobName = txtJobName.Text.Trim();
            _created.Clear();
            var importErrors = new List<string>();
            // Read when the nests are created, like New does.
            var machines = _loadMachines() ?? new List<MachineConfig>();
            var machine = MachineSettings.DefaultMachine(_defaults, machines);
            var clamps = MachineSettings.LoadClampSettings(machine);

            foreach (var group in groups)
            {
                var result = BomNestBuilder.Build(
                    group,
                    PlateSettings(group, machine),
                    jobName,
                    nest =>
                    {
                        // As New does: saved defaults, then the machine clamps and grid in those units.
                        _defaults.ApplyTo(nest);
                        clamps.ApplyToNewNest(nest);
                        MachineSettings.AssignMachine(nest, machine);
                        nest.MadeBy = NewNestFactory.DefaultMadeBy;
                    },
                    GroupMaterial(group, machines)
                );
                importErrors.AddRange(result.Errors);

                if (result.Nest == null)
                    continue;

                ShowNest?.Invoke(result.Nest);
                _created.Add(result.Nest);
            }

            // The new nests are on screen, so only what went wrong needs saying.
            var nestsCreated = _created.Count;
            if (importErrors.Count > 0)
                ShowMessage(
                    $"{nestsCreated} nest{(nestsCreated != 1 ? "s" : "")} created.\n\n"
                    + $"{importErrors.Count} drawing{(importErrors.Count != 1 ? "s" : "")} could not be imported:\n"
                    + string.Join("\n", importErrors),
                    MessageBoxIcon.Warning
                );

            if (nestsCreated > 0)
                Close();
        }

        private void NestAfter_Click(object sender, EventArgs e)
        {
            Properties.Settings.Default.BomNestAfterCreate = chkNestAfter.Checked;
            Properties.Settings.Default.Save();
        }

        #endregion

        private void BtnClose_Click(object sender, EventArgs e)
        {
            Close();
        }

        // A cell holding text its grid refuses must not keep the dialog from closing.
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            dgvParts.CancelEdit();
            dgvGroups.CancelEdit();
            e.Cancel = false;
            base.OnFormClosing(e);
        }
    }
}
