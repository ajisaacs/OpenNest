using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using OpenNest.Desktop;
using OpenNest.Reporting;

namespace OpenNest.Forms
{
    /// <summary>
    /// File &gt; Part Labels: which label sheet, which plates, the barcode, labels per part,
    /// where on a partly used sheet to start, and per drawing whether its parts get their own
    /// labels, box labels or none (Auto shows what it decided), the most a box label's parts weigh and
    /// how many box labels that splits each drawing into, with the label and sheet count. The
    /// drawings have a Parts tab of their own, and the dialog resizes, so a long list shows at once.
    /// View Labels closes it; the caller writes and shows the PDF. See docs/part-labels.md.
    /// Opened on library drawings instead of a nest (the Drawing Library's Print Labels), it has
    /// no plates: the Parts tab opens first and its Qty column takes how many of each drawing to label.
    /// </summary>
    public partial class PartLabelsForm : Form
    {
        private readonly Nest nest;
        // Library mode: the drawings, in row order, with the quantities as first given.
        private readonly IReadOnlyList<LibraryLabelItem> libraryItems;
        private readonly PartLabelSettings saved;
        // Each drawing is checked for room once per layout, however often the count changes.
        private readonly PartLabelFit fit = new();
        private readonly double catalogDensity;
        private bool updating;

        /// <param name="catalogDensity">
        /// The machine catalog's density for the nest material (<see cref="PartLabelExport.CatalogDensity"/>),
        /// to weigh parts whose material has none.
        /// </param>
        public PartLabelsForm(Nest nest, PartLabelSettings saved, double catalogDensity = 0)
        {
            this.nest = nest ?? throw new ArgumentNullException(nameof(nest));
            saved ??= new PartLabelSettings();
            this.saved = saved;
            this.catalogDensity = catalogDensity;
            InitializeComponent();
            OpenNest.Controls.GridStyle.SizeColumnsOnceToContent(drawingsGrid);
            OpenNest.Controls.DataGridViewExtensions.SingleClickDropDown(drawingsGrid);
            FillChoices();

            updating = true;
            foreach (var layout in LabelSheetLayout.BuiltIn)
                layoutCombo.Items.Add(layout.Name);
            var index = LabelSheetLayout.BuiltIn.ToList().IndexOf(saved.Layout);
            layoutCombo.SelectedIndex = index >= 0 ? index : 0;
            sheetPicker.SheetLayout = SelectedLayout;
            sheetPicker.SetStart(saved.StartRow, saved.StartColumn);
            barcodeBox.Checked = saved.Barcode;
            boxesPerPlateBox.Checked = saved.BoxLabelsPerPlate;
            boxWeightBox.Value = (decimal)System.Math.Clamp(saved.MaxBoxWeight, 0, PartLabelSettings.MaximumBoxWeight);
            offsetXBox.Value = (decimal)System.Math.Clamp(saved.OffsetX, -PartLabelOptions.MaximumOffset, PartLabelOptions.MaximumOffset);
            offsetYBox.Value = (decimal)System.Math.Clamp(saved.OffsetY, -PartLabelOptions.MaximumOffset, PartLabelOptions.MaximumOffset);
            FillDrawings();
            for (var number = 1; number <= nest.Plates.Count; number++)
            {
                var plate = nest.Plates[number - 1];
                var parts = plate?.Parts.Count(part => part?.IsProduced == true) ?? 0;
                if (parts == 0)
                    continue;
                var copies = plate.Quantity > 1 ? $", {plate.Quantity} sheets" : "";
                platesList.Items.Add(new PlateItem(number, $"Plate {number}: {parts} part{(parts == 1 ? "" : "s")}{copies}"), true);
            }
            updating = false;
            UpdateSummary();
        }

        /// <summary>Labels for library drawings, with no nest: one row per item, its quantity editable.</summary>
        public PartLabelsForm(IReadOnlyList<LibraryLabelItem> items, PartLabelSettings saved)
        {
            libraryItems = items ?? throw new ArgumentNullException(nameof(items));
            saved ??= new PartLabelSettings();
            this.saved = saved;
            InitializeComponent();
            Text = "Part Labels: Drawing Library";
            OpenNest.Controls.GridStyle.SizeColumnsOnceToContent(drawingsGrid);
            OpenNest.Controls.DataGridViewExtensions.SingleClickDropDown(drawingsGrid);
            FillChoices();
            platesGroup.Visible = false;
            boxesPerPlateBox.Visible = false;
            quantityColumn.ReadOnly = false;
            quantityColumn.ToolTipText = "How many of this part to label";
            drawingsGrid.CellValidating += drawingsGrid_CellValidating;

            updating = true;
            foreach (var layout in LabelSheetLayout.BuiltIn)
                layoutCombo.Items.Add(layout.Name);
            var index = LabelSheetLayout.BuiltIn.ToList().IndexOf(saved.Layout);
            layoutCombo.SelectedIndex = index >= 0 ? index : 0;
            sheetPicker.SheetLayout = SelectedLayout;
            sheetPicker.SetStart(saved.StartRow, saved.StartColumn);
            barcodeBox.Checked = saved.Barcode;
            boxWeightBox.Value = (decimal)System.Math.Clamp(saved.MaxBoxWeight, 0, PartLabelSettings.MaximumBoxWeight);
            offsetXBox.Value = (decimal)System.Math.Clamp(saved.OffsetX, -PartLabelOptions.MaximumOffset, PartLabelOptions.MaximumOffset);
            offsetYBox.Value = (decimal)System.Math.Clamp(saved.OffsetY, -PartLabelOptions.MaximumOffset, PartLabelOptions.MaximumOffset);
            FillDrawings();
            tabs.SelectedTab = partsTab;
            updating = false;
            UpdateSummary();
        }

        private PartLabelsForm()
        {
            InitializeComponent();
        }

        /// <summary>
        /// The Label dropdown's choices, with the column kept wide enough for the longest: the grid
        /// sizes its columns once, to choices that are mostly Auto when the dialog opens.
        /// </summary>
        private void FillChoices()
        {
            const int cellPadding = 12;
            var texts = Enum.GetValues<PartLabelChoice>().Select(PartLabelExport.ChoiceText).ToArray();
            choiceColumn.Items.AddRange(texts);
            var longest = texts.Max(text => TextRenderer.MeasureText(text, drawingsGrid.Font).Width);
            choiceColumn.MinimumWidth = longest + SystemInformation.VerticalScrollBarWidth + cellPadding;
        }

        private bool IsLibrary => libraryItems != null;

        /// <summary>Library mode: the drawings with the quantities as entered, in row order; null for a nest.</summary>
        internal IReadOnlyList<LibraryLabelItem> Items => IsLibrary
            ? libraryItems.Select((item, row) => item with { Quantity = RowQuantity(row) }).ToList()
            : null;

        private long RowQuantity(int row) =>
            long.TryParse(drawingsGrid.Rows[row].Cells[quantityColumn.Index].Value?.ToString(),
                System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.CurrentCulture, out var quantity)
            && quantity >= 0 ? quantity : 0;

        /// <summary>Sets a library row's quantity as typing it would; for tests.</summary>
        internal void SetQuantity(int row, long quantity) =>
            drawingsGrid.Rows[row].Cells[quantityColumn.Index].Value = quantity.ToString(System.Globalization.CultureInfo.CurrentCulture);

        private void drawingsGrid_CellValidating(object sender, DataGridViewCellValidatingEventArgs e)
        {
            if (e.ColumnIndex != quantityColumn.Index)
                return;
            var text = e.FormattedValue?.ToString()?.Trim() ?? "";
            if (long.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.CurrentCulture,
                    out var quantity) && quantity >= 0 && quantity <= LibraryLabelBuilder.MaximumLabels)
            {
                drawingsGrid.Rows[e.RowIndex].ErrorText = "";
                return;
            }
            drawingsGrid.Rows[e.RowIndex].ErrorText = $"Enter a whole number from 0 to {LibraryLabelBuilder.MaximumLabels:N0}.";
            e.Cancel = true;
        }

        /// <summary>Opens the alignment test page for a layout, moved by the offset (inches right, down); set by the caller.</summary>
        internal Action<LabelSheetLayout, double, double> ShowAlignmentPage { get; set; }

        private LabelSheetLayout SelectedLayout =>
            LabelSheetLayout.BuiltIn[System.Math.Max(0, layoutCombo.SelectedIndex)];

        /// <summary>The choices to remember, other nests' drawing choices kept and Skip once left out.</summary>
        internal PartLabelSettings Settings => (saved with
        {
            Layout = SelectedLayout,
            Barcode = barcodeBox.Checked,
            StartRow = sheetPicker.StartRow,
            StartColumn = sheetPicker.StartColumn,
            BoxLabelsPerPlate = boxesPerPlateBox.Checked,
            MaxBoxWeight = (double)boxWeightBox.Value,
            OffsetX = (double)offsetXBox.Value,
            OffsetY = (double)offsetYBox.Value,
        }).Remember(GridChoices());

        /// <summary>The choices for this print, drawings skipped once included.</summary>
        private PartLabelSettings PrintSettings => Settings.WithChoices(GridChoices());

        /// <summary>The builder options as chosen.</summary>
        internal PartLabelOptions Options => PrintSettings.ToOptions(ChosenPlates(), (int)copiesBox.Value, fit, catalogDensity);

        /// <summary>The count line: "47 labels on 2 sheets", or "112 part labels + 6 box labels on 4 sheets".</summary>
        internal string Summary => summaryLabel.Text;

        internal bool CanView => okButton.Enabled;

        /// <summary>Test seams: the dialog's own controls.</summary>
        internal ComboBox LayoutCombo => layoutCombo;
        internal CheckedListBox PlatesList => platesList;
        internal RadioButton ChosenPlatesRadio => chosenPlatesRadio;
        internal NumericUpDown CopiesBox => copiesBox;
        internal Controls.LabelSheetPicker SheetPicker => sheetPicker;
        internal DataGridView DrawingsGrid => drawingsGrid;
        internal TabControl Tabs => tabs;
        internal TabPage PartsTab => partsTab;
        internal CheckBox BoxesPerPlateBox => boxesPerPlateBox;
        internal NumericUpDown BoxWeightBox => boxWeightBox;
        internal NumericUpDown OffsetXBox => offsetXBox;
        internal NumericUpDown OffsetYBox => offsetYBox;
        internal Button AlignmentButton => alignmentButton;

        /// <summary>Sets a drawing's choice as its Label dropdown would; for tests.</summary>
        internal void SetChoice(string drawingName, PartLabelChoice choice)
        {
            var row = drawingsGrid.Rows.Cast<DataGridViewRow>()
                .First(item => string.Equals((string)item.Tag, drawingName, StringComparison.OrdinalIgnoreCase));
            row.Cells[choiceColumn.Index].Value = PartLabelExport.ChoiceText(choice);
        }

        /// <summary>What the Prints column says for a drawing; for tests.</summary>
        internal string PrintsFor(string drawingName) => (string)drawingsGrid.Rows.Cast<DataGridViewRow>()
            .First(item => string.Equals((string)item.Tag, drawingName, StringComparison.OrdinalIgnoreCase))
            .Cells[printsColumn.Index].Value;

        /// <summary>What the Box labels column says for a drawing; for tests.</summary>
        internal string BoxLabelsFor(string drawingName) => (string)drawingsGrid.Rows.Cast<DataGridViewRow>()
            .First(item => string.Equals((string)item.Tag, drawingName, StringComparison.OrdinalIgnoreCase))
            .Cells[splitColumn.Index].Value;

        /// <summary>One row per part drawing: its name, nest-wide quantity and saved choice.</summary>
        private void FillDrawings()
        {
            if (IsLibrary)
            {
                drawingsGrid.Rows.Clear();
                foreach (var item in libraryItems)
                {
                    var name = item.Drawing.Name ?? "";
                    var row = drawingsGrid.Rows.Add(name,
                        item.Quantity.ToString(System.Globalization.CultureInfo.CurrentCulture),
                        PartLabelExport.ChoiceText(saved.ChoiceFor(name)), "", "");
                    drawingsGrid.Rows[row].Tag = name;
                }
                partsTab.Text = $"Parts ({drawingsGrid.Rows.Count})";
                UpdateDecisions();
                return;
            }
            var quantities = new Dictionary<Drawing, long>(ReferenceEqualityComparer.Instance);
            foreach (var plate in nest.Plates.Where(plate => plate != null))
            {
                foreach (var part in plate.Parts.Where(part => part?.IsProduced == true))
                    quantities[part.BaseDrawing] = quantities.GetValueOrDefault(part.BaseDrawing) + plate.Quantity;
            }
            drawingsGrid.Rows.Clear();
            foreach (var (drawing, _, _) in PartLabelBuilder.Decisions(nest,
                new PartLabelOptions { Layout = SelectedLayout, Choices = saved.Choices, Fit = fit }))
            {
                if (!quantities.TryGetValue(drawing, out var quantity))
                    continue;
                var name = drawing.Name ?? "";
                var index = drawingsGrid.Rows.Add(name, quantity.ToString(), PartLabelExport.ChoiceText(saved.ChoiceFor(name)), "", "");
                drawingsGrid.Rows[index].Tag = name;
            }
            partsTab.Text = $"Parts ({drawingsGrid.Rows.Count})";
            UpdateDecisions();
        }

        /// <summary>
        /// The Prints and Box labels columns: what each drawing gets with the current layout and
        /// choices, and how many box labels its weight splits it into.
        /// </summary>
        private void UpdateDecisions()
        {
            var options = new PartLabelOptions
            {
                Layout = SelectedLayout,
                Choices = GridChoices(),
                Fit = fit,
                MaxBoxWeight = (double)boxWeightBox.Value,
                CatalogDensity = catalogDensity,
            };
            if (IsLibrary)
            {
                // Rows follow the items one to one, so same-named drawings keep their own rows.
                var items = Items;
                var decisions = LibraryLabelBuilder.Decisions(items, options);
                for (var row = 0; row < items.Count; row++)
                {
                    var (item, choice, kind) = decisions[row];
                    drawingsGrid.Rows[row].Cells[printsColumn.Index].Value = PartLabelExport.PrintsText(choice, kind);
                    drawingsGrid.Rows[row].Cells[splitColumn.Index].Value = kind == PartLabelKind.Box && item.Quantity > 0
                        ? LibraryLabelBuilder.SplitFor(item, options).Describe(item.Quantity)
                        : "";
                }
                return;
            }
            var splits = PartLabelBuilder.BoxSplits(nest, options)
                .GroupBy(item => item.Drawing.Name ?? "", StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First().Text, StringComparer.OrdinalIgnoreCase);
            var kinds = PartLabelBuilder.Decisions(nest, options)
                .GroupBy(item => item.Drawing.Name ?? "", StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
            foreach (DataGridViewRow row in drawingsGrid.Rows)
            {
                row.Cells[printsColumn.Index].Value = kinds.TryGetValue((string)row.Tag, out var decision)
                    ? PartLabelExport.PrintsText(decision.Choice, decision.Kind)
                    : "";
                row.Cells[splitColumn.Index].Value = splits.GetValueOrDefault((string)row.Tag, "");
            }
        }

        /// <summary>Each row's drawing name and Label choice.</summary>
        private Dictionary<string, PartLabelChoice> GridChoices()
        {
            var choices = new Dictionary<string, PartLabelChoice>(StringComparer.OrdinalIgnoreCase);
            foreach (DataGridViewRow row in drawingsGrid.Rows)
            {
                var text = row.Cells[choiceColumn.Index].Value as string;
                var choice = Enum.GetValues<PartLabelChoice>().FirstOrDefault(item => PartLabelExport.ChoiceText(item) == text);
                choices[(string)row.Tag] = choice;
            }
            return choices;
        }

        /// <summary>The plates checked when "These plates" is chosen; null for every plate.</summary>
        private IReadOnlyCollection<int> ChosenPlates(int changedIndex = -1, CheckState changedTo = CheckState.Unchecked)
        {
            if (!chosenPlatesRadio.Checked)
                return null;
            var chosen = new List<int>();
            for (var i = 0; i < platesList.Items.Count; i++)
            {
                var isChecked = i == changedIndex ? changedTo == CheckState.Checked : platesList.GetItemChecked(i);
                if (isChecked)
                    chosen.Add(((PlateItem)platesList.Items[i]).Number);
            }
            return chosen;
        }

        private void UpdateSummary(IReadOnlyCollection<int> plates = null, bool usePlates = false)
        {
            if (updating)
                return;
            platesList.Enabled = chosenPlatesRadio.Checked;
            if (IsLibrary)
            {
                var libraryOptions = PrintSettings.ToOptions(null, (int)copiesBox.Value, fit);
                var items = Items;
                var labels = LibraryLabelBuilder.Count(items, libraryOptions);
                var noWeight = labels.Boxes > 0 && LibraryLabelBuilder.BoxSplits(items, libraryOptions).Any(item => item.Split.NoWeight);
                var tooMany = labels.Total > LibraryLabelBuilder.MaximumLabels;
                summaryLabel.Text = tooMany
                    ? $"{labels.Total:N0} labels: more than {LibraryLabelBuilder.MaximumLabels:N0}, print fewer at a time."
                    : PartLabelExport.Summary(labels, SelectedLayout, sheetPicker.StartRow, sheetPicker.StartColumn, noWeight,
                        LibraryLabelBuilder.SkippedCount(items, libraryOptions));
                okButton.Enabled = labels.Total > 0 && !tooMany;
                return;
            }
            var chosen = usePlates ? plates : ChosenPlates();
            var options = PrintSettings.ToOptions(chosen, (int)copiesBox.Value, fit, catalogDensity);
            var count = chosen is { Count: 0 } ? default : PartLabelBuilder.Count(nest, options);
            var unweighed = count.Boxes > 0 && PartLabelBuilder.BoxSplits(nest, options).Any(item => item.Split.NoWeight);
            summaryLabel.Text = PartLabelExport.Summary(count, SelectedLayout, sheetPicker.StartRow, sheetPicker.StartColumn,
                unweighed, PartLabelBuilder.Skipped(nest, options).Count);
            okButton.Enabled = count.Total > 0;
        }

        private void layoutCombo_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (updating)
                return;
            sheetPicker.SheetLayout = SelectedLayout;
            UpdateDecisions();
            UpdateSummary();
        }

        // Commit a Label dropdown's pick at once, so the count follows it without leaving the cell.
        private void drawingsGrid_CurrentCellDirtyStateChanged(object sender, EventArgs e)
        {
            if (drawingsGrid.IsCurrentCellDirty)
                drawingsGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        }

        private void drawingsGrid_CellValueChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (updating || e.RowIndex < 0 || (e.ColumnIndex != choiceColumn.Index && e.ColumnIndex != quantityColumn.Index))
                return;
            UpdateDecisions();
            UpdateSummary();
        }

        private void Option_Changed(object sender, EventArgs e) => UpdateSummary();

        private void boxWeightBox_ValueChanged(object sender, EventArgs e)
        {
            if (updating)
                return;
            UpdateDecisions();
            UpdateSummary();
        }

        // ItemCheck fires before the box changes, so count with the new state.
        private void platesList_ItemCheck(object sender, ItemCheckEventArgs e) =>
            UpdateSummary(ChosenPlates(e.Index, e.NewValue), true);

        private void PartLabelsForm_HelpRequested(object sender, HelpEventArgs e)
        {
            OpenNest.Help.HelpTopics.Show(this, OpenNest.Help.HelpTopics.PartLabels);
            e.Handled = true;
        }

        private void alignmentButton_Click(object sender, EventArgs e) => ShowAlignmentPage?.Invoke(SelectedLayout,
            (double)offsetXBox.Value, (double)offsetYBox.Value);

        private sealed record PlateItem(int Number, string Text)
        {
            public override string ToString() => Text;
        }
    }
}
