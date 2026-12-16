using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenNest.Controls;
using OpenNest.Data;
using OpenNest.Desktop;

namespace OpenNest.Forms
{
    /// <summary>
    /// The Library tab's Import Files: reads DXF, DWG and
    /// SVG files and saves each straight into the server's drawing library, with no nest, through
    /// <see cref="LibraryFileImport"/> (the code the MCP <c>add_library_drawing</c> tool uses). The details
    /// at the top apply to every file added, or with Apply to All / Selected, and each row can be
    /// edited. A file whose name an active library drawing already has is saved as that drawing's
    /// next revision, a separate drawing, or skipped, as its Save As column says; one name shared by
    /// several drawings is skipped unless the operator chooses a separate drawing.
    /// </summary>
    public partial class ImportFilesToLibraryForm : Form
    {
        internal const string NewDrawing = "New drawing";
        internal const string NewRevision = "New revision";
        internal const string Skip = "Skip";

        private readonly IDrawingLibraryStore library;
        private readonly LibraryFileImport import;
        private DrawingLibraryChoices choices = DrawingLibraryChoices.Empty;
        private bool busy;

        /// <summary>Shows a message and returns the operator's answer; replaced by tests.</summary>
        internal Func<string, MessageBoxButtons, MessageBoxIcon, DialogResult> ShowMessage { get; set; }

        /// <summary>Asks for files to add; replaced by tests.</summary>
        internal Func<string[]> ChooseFiles { get; set; }

        /// <param name="units">Units the files are read in and thicknesses typed in (the new-nest default).</param>
        /// <param name="cutType">Cut type of the new library drawings.</param>
        public ImportFilesToLibraryForm(IDrawingLibraryStore library, string serverUrl, Units units, CutType cutType,
            string savedBy)
        {
            InitializeComponent();
            GridStyle.Apply(drawingGrid);
            drawingGrid.SingleClickDropDown();
            this.library = library ?? throw new ArgumentNullException(nameof(library));
            import = new LibraryFileImport(library, serverUrl, savedBy, units, cutType);
            actionColumn.Items.AddRange(NewDrawing, NewRevision, Skip);
            // The material, grade and thickness cells list what the boxes above list, for their row.
            materialColumn.ItemsForRow = _ => choices.Materials;
            gradeColumn.ItemsForRow = index => choices.GradesOf(RowAt(index)?.MaterialName);
            thicknessColumn.ItemsForRow = index => ThicknessItems(RowAt(index));
            thicknessBox.Units = units;
            thicknessLabel.Text = $"Thickness ({UnitsHelper.GetShortString(units)}):";
            Text = $"Import Files to Drawing Library — {serverUrl}";
            ShowMessage = (text, buttons, icon) => MessageBox.Show(this, text, "Import Files to Drawing Library", buttons, icon);
            ChooseFiles = () =>
            {
                using var dialog = new OpenFileDialog
                {
                    Title = "Import Files to Drawing Library",
                    Filter = "Drawing files (*.dxf;*.dwg;*.svg)|*.dxf;*.dwg;*.svg|All files (*.*)|*.*",
                    Multiselect = true,
                };
                return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileNames : null;
            };
            UpdateCommands();
        }

        /// <summary>
        /// Shows the dialog over <paramref name="owner"/> in the new-nest default units and the last
        /// library cut type; returns the revisions it saved.
        /// </summary>
        public static List<DrawingLibraryRecord> ShowImport(IWin32Window owner, IDrawingLibraryStore library, string serverUrl)
        {
            var defaults = MachineSettings.LoadSavedNestDefaults(out _);
            var cutType = Enum.TryParse<CutType>(Properties.Settings.Default.DrawingLibraryCutType, out var saved)
                && Enum.IsDefined(saved) ? saved : CutType.Laser;
            using var form = new ImportFilesToLibraryForm(library, serverUrl, defaults.Units, cutType, Environment.UserName);
            form.ShowDialog(owner);
            return form.Imported;
        }

        /// <summary>Files to add when the dialog is first shown; asks for them when empty.</summary>
        public IReadOnlyList<string> InitialFiles { get; set; } = Array.Empty<string>();

        /// <summary>The library revisions saved while the dialog was open.</summary>
        public List<DrawingLibraryRecord> Imported { get; } = new();

        internal IReadOnlyList<LibraryImportRow> Rows =>
            drawingGrid.Rows.Cast<DataGridViewRow>().Select(r => (LibraryImportRow)r.Tag).ToList();

        /// <summary>Completes when the library's materials and customers have been read.</summary>
        internal Task ChoicesLoaded { get; private set; } = Task.CompletedTask;

        private async void ImportFilesToLibraryForm_Shown(object sender, EventArgs e)
        {
            ChoicesLoaded = LoadChoicesAsync();
            var files = InitialFiles.Count > 0 ? InitialFiles.ToArray() : ChooseFiles();
            if (files is { Length: > 0 })
                await AddFilesAsync(files);
        }

        /// <summary>Fills the drop-downs from the post materials at once, then from the library.</summary>
        internal async Task LoadChoicesAsync()
        {
            var catalog = PostProcessorMaterials.Names.Select(name => new MaterialConfig { Name = name }).ToList();
            ApplyChoices(DrawingLibraryChoices.From(Array.Empty<DrawingLibraryRecord>(), import.Units, catalog));
            try
            {
                var loaded = await DrawingLibraryChoices.LoadAsync(library, import.Units, null, catalog);
                if (!IsDisposed)
                    ApplyChoices(loaded);
            }
            catch (Exception ex) when (ex is IOException || ex is HttpRequestException || ex is TaskCanceledException
                || ex is ArgumentException)
            {
                // The drop-downs are suggestions; typing still works without them.
            }
        }

        private void ApplyChoices(DrawingLibraryChoices loaded)
        {
            choices = loaded;
            SetItems(customerBox, choices.Customers);
            SetItems(materialBox, choices.Materials);
            RefreshGrades();
        }

        private void MaterialBox_TextChanged(object sender, EventArgs e) => RefreshGrades();

        private void GradeBox_TextChanged(object sender, EventArgs e) =>
            thicknessBox.SetUsedValues(choices.ThicknessesOf(materialBox.Text, gradeBox.Text));

        private void RefreshGrades()
        {
            SetItems(gradeBox, choices.GradesOf(materialBox.Text));
            thicknessBox.SetUsedValues(choices.ThicknessesOf(materialBox.Text, gradeBox.Text));
        }

        // Replaces a drop-down's list, keeping what is typed.
        private static void SetItems(ComboBox box, IReadOnlyList<string> items)
        {
            if (box.Items.Cast<string>().SequenceEqual(items))
                return;
            var text = box.Text;
            box.BeginUpdate();
            box.Items.Clear();
            box.Items.AddRange(items.ToArray<object>());
            box.EndUpdate();
            if (box.Text != text)
                box.Text = text;
        }

        private async void AddFilesButton_Click(object sender, EventArgs e)
        {
            var files = ChooseFiles();
            if (files is { Length: > 0 })
                await AddFilesAsync(files);
        }

        private void ImportFilesToLibraryForm_DragEnter(object sender, DragEventArgs e)
        {
            e.Effect = !busy && e.Data?.GetData(DataFormats.FileDrop) is string[] files && files.Any(LibraryFileImport.CanImport)
                ? DragDropEffects.Copy
                : DragDropEffects.None;
        }

        private async void ImportFilesToLibraryForm_DragDrop(object sender, DragEventArgs e)
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] files)
                await AddFilesAsync(files.Where(LibraryFileImport.CanImport));
        }

        /// <summary>
        /// Reads the files (skipping ones already listed) with the batch details, then checks the
        /// library for their names.
        /// </summary>
        internal async Task AddFilesAsync(IEnumerable<string> paths)
        {
            if (busy)
                return;
            var listed = Rows.Select(r => r.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var files = paths.Where(p => !string.IsNullOrWhiteSpace(p) && listed.Add(p)).ToList();
            if (files.Count == 0)
                return;

            SetBusy(true, $"Reading {Files(files.Count)}...");
            var added = new List<LibraryImportRow>();
            try
            {
                foreach (var path in files)
                {
                    var row = await Task.Run(() => import.Read(path));
                    if (IsDisposed)
                        return;
                    ApplyBatch(row);
                    if (row.Drawing == null)
                        row.Action = LibraryImportAction.Skip;
                    var index = drawingGrid.Rows.Add();
                    drawingGrid.Rows[index].Tag = row;
                    ShowRow(drawingGrid.Rows[index]);
                    added.Add(row);
                }
                summaryLabel.Text = "Checking the library for these names...";
                foreach (var row in added.Where(r => r.Drawing != null))
                    await CheckNameAsync(row);
            }
            finally
            {
                if (!IsDisposed)
                    SetBusy(false, Summary());
            }
        }

        private async Task CheckNameAsync(LibraryImportRow row)
        {
            try
            {
                await import.CheckNameAsync(row);
            }
            catch (Exception ex) when (ex is IOException || ex is HttpRequestException || ex is TaskCanceledException)
            {
                row.SaveError = $"could not check the library: {ex.Message}";
            }
            if (!IsDisposed && GridRowOf(row) is { } gridRow)
                ShowRow(gridRow);
        }

        private void RemoveButton_Click(object sender, EventArgs e)
        {
            if (busy)
                return;
            foreach (var row in drawingGrid.SelectedRows.Cast<DataGridViewRow>().ToList())
                drawingGrid.Rows.Remove(row);
            summaryLabel.Text = Summary();
            UpdateCommands();
        }

        private void ApplyAllButton_Click(object sender, EventArgs e) =>
            ApplyBatch(drawingGrid.Rows.Cast<DataGridViewRow>());

        private void ApplySelectedButton_Click(object sender, EventArgs e) =>
            ApplyBatch(drawingGrid.SelectedRows.Cast<DataGridViewRow>());

        private void ApplyBatch(IEnumerable<DataGridViewRow> gridRows)
        {
            if (busy)
                return;
            drawingGrid.EndEdit();
            foreach (var gridRow in gridRows)
            {
                var row = (LibraryImportRow)gridRow.Tag;
                if (row.Result != null)
                    continue;
                ApplyBatch(row);
                ShowRow(gridRow);
            }
            summaryLabel.Text = Summary();
        }

        // The batch details onto one row; blank ones leave the row's value.
        private void ApplyBatch(LibraryImportRow row)
        {
            if (!string.IsNullOrWhiteSpace(customerBox.Text))
                row.Customer = customerBox.Text.Trim();
            if (!string.IsNullOrWhiteSpace(materialBox.Text))
            {
                row.MaterialName = materialBox.Text.Trim();
                row.MaterialGrade = gradeBox.Text.Trim();
            }
            else if (!string.IsNullOrWhiteSpace(gradeBox.Text))
                row.MaterialGrade = gradeBox.Text.Trim();
            if (thicknessBox.TryGetValue(out var thickness) && thickness > 0)
                row.Thickness = thickness;
        }

        private void DrawingGrid_CurrentCellDirtyStateChanged(object sender, EventArgs e)
        {
            // Commit a Save As choice at once, so the Library column follows it.
            if (drawingGrid.CurrentCell?.OwningColumn == actionColumn && drawingGrid.IsCurrentCellDirty)
                drawingGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        }

        private void DrawingGrid_CellValidating(object sender, DataGridViewCellValidatingEventArgs e)
        {
            if (e.RowIndex < 0 || drawingGrid.Columns[e.ColumnIndex] != thicknessColumn)
                return;
            var text = Convert.ToString(e.FormattedValue, CultureInfo.CurrentCulture);
            if (!string.IsNullOrWhiteSpace(text) && !StandardThicknesses.TryParse(text, import.Units, out _))
            {
                drawingGrid.Rows[e.RowIndex].ErrorText = $"'{text}' is not a thickness.";
                e.Cancel = true;
            }
            else
                drawingGrid.Rows[e.RowIndex].ErrorText = "";
        }

        private async void DrawingGrid_CellEndEdit(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0)
                return;
            var gridRow = drawingGrid.Rows[e.RowIndex];
            var row = (LibraryImportRow)gridRow.Tag;
            var text = Convert.ToString(gridRow.Cells[e.ColumnIndex].Value, CultureInfo.CurrentCulture)?.Trim() ?? "";
            var column = drawingGrid.Columns[e.ColumnIndex];
            if (column == nameColumn)
                row.Name = text;
            else if (column == customerColumn)
                row.Customer = text;
            else if (column == materialColumn)
                row.MaterialName = text;
            else if (column == gradeColumn)
                row.MaterialGrade = text;
            else if (column == thicknessColumn)
                row.Thickness = StandardThicknesses.TryParse(text, import.Units, out var thickness) ? thickness : 0;
            else if (column == actionColumn)
                row.Action = text switch
                {
                    Skip => LibraryImportAction.Skip,
                    NewRevision => LibraryImportAction.Revise,
                    _ => row.SameName is { Count: > 0 } ? LibraryImportAction.AddSeparate : LibraryImportAction.Add,
                };
            ShowRow(gridRow);
            if (column == nameColumn && row.Drawing != null && row.Result == null && !row.NameChecked && !busy)
            {
                // A new name is checked again; a choice made for the old one does not carry over.
                if (row.Action != LibraryImportAction.Skip)
                    row.Action = LibraryImportAction.Add;
                await CheckNameAsync(row);
            }
            if (!IsDisposed)
            {
                summaryLabel.Text = Summary();
                UpdateButtons();
            }
        }

        private void DrawingGrid_SelectionChanged(object sender, EventArgs e) => UpdateButtons();

        private const string NoEditableRowSelected = "Select rows that are not saved yet and whose file was read.";

        // A right-click on a row outside the selection selects that row alone, so the menu acts on it.
        private void DrawingGrid_CellMouseDown(object sender, DataGridViewCellMouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right || e.RowIndex < 0 || drawingGrid.Rows[e.RowIndex].Selected)
                return;
            if (!drawingGrid.EndEdit())
                return;

            drawingGrid.ClearSelection();
            drawingGrid.CurrentCell = drawingGrid.Rows[e.RowIndex].Cells[System.Math.Max(e.ColumnIndex, 0)];
        }

        private void RowsMenu_Opening(object sender, System.ComponentModel.CancelEventArgs e)
        {
            // The menu acts on the rows as they stand: a cell still being typed in is committed
            // first, and text its cell refuses is dropped, as Esc would.
            if (!drawingGrid.EndEdit())
            {
                var refused = drawingGrid.CurrentCell;
                drawingGrid.CancelEdit();
                drawingGrid.EndEdit();
                if (refused != null)
                    drawingGrid.Rows[refused.RowIndex].ErrorText = "";
            }

            FillSetMenus();
            e.Cancel = busy || drawingGrid.SelectedRows.Count == 0;
        }

        // The selected rows that take a value: those saved already or whose file could not be read stay locked.
        private List<LibraryImportRow> SelectedEditableRows() =>
            drawingGrid.SelectedRows.Cast<DataGridViewRow>()
                .Select(r => (LibraryImportRow)r.Tag)
                .Where(r => r.Result == null && r.Drawing != null)
                .ToList();

        // Material, Grade and Thickness list what the drop-downs above list; the one picked is
        // set on every selected row that can still be edited.
        private void FillSetMenus()
        {
            var rows = SelectedEditableRows();
            var any = rows.Count > 0;

            FillSetMenu(
                mnuSetMaterial,
                any ? choices.Materials : Array.Empty<string>(),
                name => name,
                (row, name) =>
                {
                    // A grade of another material does not carry over.
                    if (SharedListNames.Key(row.MaterialName) != SharedListNames.Key(name)
                        && choices.FindGrade(name, row.MaterialGrade) == null)
                        row.MaterialGrade = "";
                    row.MaterialName = name;
                },
                any ? "The library has no materials yet. Type the material in its cell." : NoEditableRowSelected
            );

            // A grade belongs to one material, so the rows must share theirs.
            var materials = rows.Select(r => SharedListNames.Key(r.MaterialName)).Distinct().ToList();
            var oneMaterial = materials.Count == 1 && materials[0].Length > 0;
            FillSetMenu(
                mnuSetGrade,
                oneMaterial ? choices.GradesOf(rows[0].MaterialName) : Array.Empty<string>(),
                grade => grade,
                (row, grade) => row.MaterialGrade = grade,
                !any ? NoEditableRowSelected
                    : oneMaterial ? "The library has no grades for this material. Type the grade in its cell."
                    : "Select rows of one material to set their grade."
            );

            FillSetMenu(
                mnuSetThickness,
                any
                    ? rows.SelectMany(r => choices.ThicknessesOf(r.MaterialName, r.MaterialGrade)).Distinct().OrderBy(t => t).ToList()
                    : new List<double>(),
                thickness => StandardThicknesses.FormatNumber(thickness, import.Units),
                (row, thickness) => row.Thickness = thickness,
                any ? "No library drawing of this material uses a thickness yet. Type the thickness in its cell." : NoEditableRowSelected
            );
        }

        // An empty list leaves the menu disabled, with why as its tooltip.
        private void FillSetMenu<T>(
            ToolStripMenuItem menu,
            IReadOnlyList<T> values,
            Func<T, string> text,
            Action<LibraryImportRow, T> set,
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

        private void SetOnSelected(Action<LibraryImportRow> set)
        {
            if (busy || !drawingGrid.EndEdit())
                return;

            foreach (var row in SelectedEditableRows())
            {
                set(row);
                if (GridRowOf(row) is { } gridRow)
                    ShowRow(gridRow);
            }
            summaryLabel.Text = Summary();
            UpdateButtons();
        }

        private async void ImportButton_Click(object sender, EventArgs e) => await ImportAsync();

        /// <summary>
        /// Saves every row not yet saved or skipped, after asking about rows that cannot be saved
        /// and about materials no library drawing uses yet. Returns how many were saved.
        /// </summary>
        internal async Task<int> ImportAsync()
        {
            if (busy)
                return 0;
            drawingGrid.EndEdit();
            var pending = Rows.Where(r => r.Result == null && r.Action != LibraryImportAction.Skip).ToList();
            if (pending.Count == 0)
                return 0;

            SetBusy(true, "Checking the library...");
            var saved = 0;
            try
            {
                await ChoicesLoaded;
                foreach (var row in pending.Where(r => r.Drawing != null && !r.NameChecked))
                    await CheckNameAsync(row);
                if (IsDisposed)
                    return 0;

                // Spelled as the library spells them, so releases group them with the drawings there.
                foreach (var row in pending)
                {
                    row.MaterialName = choices.FindMaterial(row.MaterialName) ?? row.MaterialName?.Trim() ?? "";
                    row.MaterialGrade = choices.FindGrade(row.MaterialName, row.MaterialGrade) ?? row.MaterialGrade?.Trim() ?? "";
                }

                var refused = pending.Where(r => import.GetError(r) != null).ToList();
                var ready = pending.Except(refused).Where(r => r.Action != LibraryImportAction.Skip).ToList();
                if (refused.Count > 0)
                {
                    var list = string.Join(Environment.NewLine, refused.Take(15).Select(r => $"• {r.Name}: {import.GetError(r)}"));
                    if (ready.Count == 0)
                    {
                        ShowMessage($"Nothing can be imported yet:{Environment.NewLine}{list}", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return 0;
                    }
                    if (ShowMessage($"{Files(refused.Count)} can't be imported yet:{Environment.NewLine}{list}"
                        + $"{Environment.NewLine}{Environment.NewLine}Import the other {Files(ready.Count)}?",
                        MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
                        return 0;
                }

                var newMaterials = ready
                    .Select(r => choices.FindMaterial(r.MaterialName) == null ? r.MaterialName
                        : r.MaterialGrade.Length > 0 && choices.FindGrade(r.MaterialName, r.MaterialGrade) == null ? $"{r.MaterialName} {r.MaterialGrade}"
                        : null)
                    .Where(m => m != null)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (newMaterials.Count > 0 && ShowMessage(
                        "No library drawing uses " + string.Join(", ", newMaterials.Select(m => $"'{m}'")) + " yet. "
                        + "Check the spelling: Make Nests groups drawings by material and grade."
                        + $"{Environment.NewLine}{Environment.NewLine}Import anyway?",
                        MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
                    return 0;

                foreach (var row in ready)
                {
                    summaryLabel.Text = $"Saving '{row.Name}' ({saved + 1} of {ready.Count})...";
                    try
                    {
                        var result = await import.SaveAsync(row);
                        if (result != null)
                        {
                            saved++;
                            Imported.Add(result.Saved);
                        }
                    }
                    catch (Exception ex) when (ex is IOException || ex is HttpRequestException || ex is TaskCanceledException
                        || ex is ArgumentException || ex is DrawingLibraryConflictException)
                    {
                        row.SaveError = ex.Message;
                    }
                    if (IsDisposed)
                        return saved;
                    if (GridRowOf(row) is { } gridRow)
                        ShowRow(gridRow);
                }
                return saved;
            }
            finally
            {
                if (!IsDisposed)
                {
                    SetBusy(false, Summary());
                    if (saved > 0)
                        summaryLabel.Text = $"Imported {Files(saved)}. " + summaryLabel.Text;
                }
            }
        }

        private void ImportFilesToLibraryForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (busy && e.CloseReason == CloseReason.UserClosing)
                e.Cancel = true;
            else if (Imported.Count > 0)
                DialogResult = DialogResult.OK;
        }

        private LibraryImportRow RowAt(int index) =>
            index >= 0 && index < drawingGrid.Rows.Count ? drawingGrid.Rows[index].Tag as LibraryImportRow : null;

        // The thicknesses library drawings of the row's material and grade use, then the standard ones.
        private IEnumerable<string> ThicknessItems(LibraryImportRow row)
        {
            var used = row == null ? Array.Empty<double>() : choices.ThicknessesOf(row.MaterialName, row.MaterialGrade);
            return used.Select(t => StandardThicknesses.Format(t, import.Units))
                .Concat(StandardThicknesses.Entries.Select(entry => StandardThicknesses.Label(entry, import.Units)));
        }

        private DataGridViewRow GridRowOf(LibraryImportRow row) =>
            drawingGrid.Rows.Cast<DataGridViewRow>().FirstOrDefault(r => r.Tag == row);

        private void ShowRow(DataGridViewRow gridRow)
        {
            var row = (LibraryImportRow)gridRow.Tag;
            var (x, y) = row.Size;
            gridRow.Cells[fileColumn.Index].Value = Path.GetFileName(row.Path);
            gridRow.Cells[fileColumn.Index].ToolTipText = row.Path;
            gridRow.Cells[nameColumn.Index].Value = row.Name;
            gridRow.Cells[customerColumn.Index].Value = row.Customer;
            gridRow.Cells[materialColumn.Index].Value = row.MaterialName;
            gridRow.Cells[gradeColumn.Index].Value = row.MaterialGrade;
            gridRow.Cells[thicknessColumn.Index].Value = row.Thickness > 0
                ? StandardThicknesses.FormatNumber(row.Thickness, import.Units) : "";
            gridRow.Cells[sizeColumn.Index].Value = row.Drawing == null ? ""
                : $"{Number(x)} x {Number(y)}";
            gridRow.Cells[actionColumn.Index].Value = row.Action switch
            {
                LibraryImportAction.Skip => Skip,
                LibraryImportAction.Revise => NewRevision,
                _ => NewDrawing,
            };
            gridRow.Cells[statusColumn.Index].Value = Describe(row);
            gridRow.Cells[statusColumn.Index].ToolTipText = Describe(row);
            SetReadOnly(gridRow);
        }

        // Saved and unreadable rows can't be edited; the file, size and library columns never can.
        private void SetReadOnly(DataGridViewRow gridRow)
        {
            var row = (LibraryImportRow)gridRow.Tag;
            gridRow.ReadOnly = busy || row.Result != null || row.Drawing == null;
            if (!gridRow.ReadOnly)
            {
                gridRow.Cells[fileColumn.Index].ReadOnly = true;
                gridRow.Cells[sizeColumn.Index].ReadOnly = true;
                gridRow.Cells[statusColumn.Index].ReadOnly = true;
            }
        }

        /// <summary>The Library column: what the row will do or did.</summary>
        internal string Describe(LibraryImportRow row)
        {
            if (row.Result is { } result)
            {
                return result.Outcome switch
                {
                    DrawingLibrarySaveOutcome.Created => "Added to the library.",
                    DrawingLibrarySaveOutcome.Revised => $"Saved as revision {result.Saved.Revision}.",
                    _ => $"Unchanged: revision {result.Saved.Revision} already holds this file.",
                };
            }
            if (row.Drawing == null)
                return $"Can't read the file: {row.ImportError}.";
            if (row.SaveError != null)
                return $"Not saved: {row.SaveError}.";
            if (!row.NameChecked)
                return "Checking the library...";
            var same = row.SameName;
            var existing = same.Count == 1
                ? $"'{same[0].Name}' is in the library (revision {same[0].Revision}, {DescribeMaterial(same[0])})"
                : same.Count > 1 ? $"{same.Count} library drawings have this name" : null;
            return row.Action switch
            {
                LibraryImportAction.Skip when existing != null => existing + "; skipped.",
                LibraryImportAction.Skip => "Skipped.",
                LibraryImportAction.Revise => existing + "; saves its next revision.",
                LibraryImportAction.AddSeparate => existing + "; adds a separate drawing with the same name.",
                _ => import.GetError(row) is { } error ? $"Can't import yet: {error}." : "New library drawing.",
            };
        }

        private string DescribeMaterial(DrawingLibraryRecord record)
        {
            var material = string.Join(" ", new[] { record.MaterialName, record.MaterialGrade }.Where(s => !string.IsNullOrWhiteSpace(s)));
            return (material.Length == 0 ? "no material" : material) + ", "
                + (record.Thickness > 0 ? StandardThicknesses.FormatNumber(record.Thickness, record.Units) + " " + UnitsHelper.GetShortString(record.Units) : "no thickness");
        }

        private string Summary()
        {
            var rows = Rows;
            if (rows.Count == 0)
                return "Add DXF, DWG or SVG files, or drop them here.";
            var done = rows.Count(r => r.Result != null);
            var waiting = rows.Count(r => r.Result == null && r.Action != LibraryImportAction.Skip);
            var skipped = rows.Count(r => r.Result == null && r.Action == LibraryImportAction.Skip);
            var parts = new List<string> { $"{Files(rows.Count)} listed" };
            if (done > 0)
                parts.Add($"{done} imported");
            if (waiting > 0)
                parts.Add($"{waiting} to import");
            if (skipped > 0)
                parts.Add($"{skipped} skipped");
            return string.Join(", ", parts) + ".";
        }

        private void SetBusy(bool value, string text)
        {
            busy = value;
            summaryLabel.Text = text;
            UseWaitCursor = value;
            UpdateCommands();
        }

        private void UpdateCommands()
        {
            UpdateButtons();
            foreach (DataGridViewRow gridRow in drawingGrid.Rows)
                SetReadOnly(gridRow);
        }

        private void UpdateButtons()
        {
            addFilesButton.Enabled = !busy;
            removeButton.Enabled = !busy && drawingGrid.SelectedRows.Count > 0;
            applyAllButton.Enabled = !busy && drawingGrid.Rows.Count > 0;
            applySelectedButton.Enabled = !busy && drawingGrid.SelectedRows.Count > 0;
            importButton.Enabled = !busy && Rows.Any(r => r.Result == null && r.Action != LibraryImportAction.Skip);
        }

        private static string Number(double value) => value.ToString("0.###", CultureInfo.CurrentCulture);

        private static string Files(int count) => count == 1 ? "1 file" : $"{count} files";
    }
}
