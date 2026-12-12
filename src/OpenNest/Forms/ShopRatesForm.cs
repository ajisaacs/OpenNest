using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using OpenNest.Data;
using OpenNest.Desktop.Estimating;
using OpenNest.Help;

namespace OpenNest.Forms
{
    /// <summary>
    /// Edits the shop rates cost estimates turn into money (Tools &gt; Shop Rates): per-machine
    /// hourly rate, material prices by weight, markup, setup, labor rate, handling (sheet
    /// loading and part unloading) and the remnant credit. Saves where the rates are read (the nest server once it holds them) and
    /// keeps fields it does not know. See docs/nest-estimates.md.
    /// </summary>
    public partial class ShopRatesForm : Form
    {
        // The rates Save keeps unknown fields from; Fold into hourly rate replaces it.
        private ShopRates original;
        private readonly string[] materialNames;
        // The unit the weights on screen are in.
        private WeightUnit weightUnit;

        /// <param name="rates">The rates as read; fields this dialog does not know are kept on save.</param>
        /// <param name="machineNames">The machines on file, each offered a rate.</param>
        /// <param name="materialNames">Material names offered while typing a material.</param>
        /// <param name="source">Where the rates are saved, and whether they can be saved there now.</param>
        public ShopRatesForm(ShopRates rates, IEnumerable<string> machineNames, IEnumerable<string> materialNames,
            (string Text, bool ReadOnly) source)
        {
            InitializeComponent();

            original = rates ?? new ShopRates();
            this.materialNames = (materialNames ?? Enumerable.Empty<string>())
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)
                .ToArray();
            ShowValues(ShopRatesEdit.From(original, machineNames));

            sourceLabel.Text = source.Text;
            IsReadOnly = source.ReadOnly;
            saveButton.Enabled = !source.ReadOnly;
            // Nothing typed here could be saved, so show the values without inviting edits.
            foreach (var group in new Control[] { otherGroup, remnantGroup, handlingGroup })
                group.Enabled = !source.ReadOnly;
            foreach (var grid in new[] { machinesGrid, materialsGrid })
            {
                grid.ReadOnly = source.ReadOnly;
                grid.AllowUserToDeleteRows = !source.ReadOnly;
            }
            materialsGrid.AllowUserToAddRows = !source.ReadOnly;
            weightUnitBox.Enabled = !source.ReadOnly;
            foldEfficiencyButton.Enabled = !source.ReadOnly;
            UpdateRemnantBoxes();
            UpdateEfficiencyNotice();
        }

        private ShopRatesForm()
        {
            InitializeComponent();
            machinesGrid.CellEndEdit += (_, _) => UpdateEfficiencyNotice();
            machinesGrid.UserDeletedRow += (_, _) => UpdateEfficiencyNotice();
        }

        /// <summary>Whether the rates are shown read-only (the shared copy while the server cannot be reached).</summary>
        public bool IsReadOnly { get; }

        /// <summary>Saves the rates; throws <see cref="IOException"/> when they cannot be saved. Replaceable for tests.</summary>
        internal Action<ShopRates> SaveRates { get; set; } = MachineSettings.SaveShopRates;

        /// <summary>Shows a problem to the user; replaceable for tests.</summary>
        internal Action<string, MessageBoxIcon> ShowMessage { get; set; }

        /// <summary>The rates saved when the dialog closed with OK.</summary>
        public ShopRates SavedRates { get; private set; }

        /// <summary>
        /// Opens Shop Rates over <paramref name="owner"/> with the stored rates, the machines on file
        /// and the catalog's materials; true when the user saved them.
        /// </summary>
        public static bool ShowAndSave(IWin32Window owner)
        {
            var rates = MachineSettings.LoadShopRates(out var status);
            SharedSettings.WarnIfOffline(owner);
            if (status == ShopRatesStatus.Invalid)
                MessageBox.Show(owner, "The saved shop rates could not be read. Saving here replaces them.",
                    "Shop Rates", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            using var form = new ShopRatesForm(rates,
                MachineSettings.LoadMachines().Select(m => m.Name),
                MachineSettings.LoadMaterials().Select(m => m.Name),
                SharedSettings.ShopRatesSource());
            return form.ShowDialog(owner) == DialogResult.OK;
        }

        /// <summary>The values shown, as Save checks them.</summary>
        public ShopRatesEdit GetValues()
        {
            EndGridEdits();
            return new ShopRatesEdit
            {
                Machines = machinesGrid.Rows.Cast<DataGridViewRow>()
                    .Where(row => !row.IsNewRow)
                    .Select(row => new MachineRateRow(Cell(row, 0), Cell(row, 1), row.Tag is not false, Cell(row, 2), Cell(row, 3)))
                    .ToList(),
                Materials = materialsGrid.Rows.Cast<DataGridViewRow>()
                    .Where(row => !row.IsNewRow)
                    .Select(row => new MaterialPriceRow(Cell(row, 0), Cell(row, 1), Cell(row, 2)))
                    .ToList(),
                WeightUnit = weightUnit,
                MaterialMarkup = (double)markupBox.Value,
                SetupMinutes = (double)setupBox.Value,
                LaborRate = (double)laborBox.Value,
                RemnantCreditEnabled = remnantEnabledBox.Checked,
                SalvageRate = (double)salvageBox.Value,
                MinimumDimension = (double)minimumBox.Value,
                LoadMinutesPerSheet = (double)loadBox.Value,
                OnePersonMinutes = (double)onePersonBox.Value,
                TwoPeopleMinutes = (double)twoPeopleBox.Value,
                CraneMinutes = (double)craneBox.Value,
                TwoPeopleWeight = (double)twoPeopleWeightBox.Value,
                CraneWeight = (double)craneWeightBox.Value,
                FlimsyRatio = (double)flimsyBox.Value,
            };
        }

        private void ShowValues(ShopRatesEdit values)
        {
            ShowWeightUnit(values.WeightUnit);
            machinesGrid.Rows.Clear();
            foreach (var machine in values.Machines)
            {
                var index = machinesGrid.Rows.Add(machine.Machine, machine.HourlyRate, machine.PackingRate, machine.SetupMinutes);
                var row = machinesGrid.Rows[index];
                row.Tag = machine.OnFile;
                if (!machine.OnFile)
                    row.Cells[0].ToolTipText = "Not a machine on file; delete the row to drop its rate.";
            }
            materialsGrid.Rows.Clear();
            foreach (var material in values.Materials)
                materialsGrid.Rows.Add(material.Name, material.Grade, material.Price);

            markupBox.Value = Clamp(markupBox, values.MaterialMarkup);
            setupBox.Value = Clamp(setupBox, values.SetupMinutes);
            laborBox.Value = Clamp(laborBox, values.LaborRate);
            remnantEnabledBox.Checked = values.RemnantCreditEnabled;
            salvageBox.Value = Clamp(salvageBox, values.SalvageRate);
            minimumBox.Value = Clamp(minimumBox, values.MinimumDimension);
            loadBox.Value = Clamp(loadBox, values.LoadMinutesPerSheet);
            onePersonBox.Value = Clamp(onePersonBox, values.OnePersonMinutes);
            twoPeopleBox.Value = Clamp(twoPeopleBox, values.TwoPeopleMinutes);
            craneBox.Value = Clamp(craneBox, values.CraneMinutes);
            twoPeopleWeightBox.Value = Clamp(twoPeopleWeightBox, values.TwoPeopleWeight);
            craneWeightBox.Value = Clamp(craneWeightBox, values.CraneWeight);
            flimsyBox.Value = Clamp(flimsyBox, values.FlimsyRatio);
        }

        // Labels every weight with its unit. The box is set last: choosing the unit already shown
        // converts nothing.
        private void ShowWeightUnit(WeightUnit unit)
        {
            weightUnit = unit;
            var shortName = WeightUnitHelper.GetShortString(unit);
            packingColumn.HeaderText = $"Packing / {shortName}";
            packingColumn.ToolTipText = $"Money per {WeightUnitHelper.GetLongString(unit)} of finished parts to pack them for "
                + "shipping (skid and wrap), as an outside shop charges it. Blank: none.";
            priceColumn.HeaderText = $"Price per {shortName}";
            twoPeopleWeightBox.Suffix = shortName;
            craneWeightBox.Suffix = shortName;
            weightUnitBox.SelectedIndex = (int)unit;
        }

        // Converts what is typed, so the rates mean the same in the new unit.
        private void weightUnitBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            var chosen = (WeightUnit)weightUnitBox.SelectedIndex;
            if (chosen != weightUnit)
                ShowValues(GetValues().ConvertTo(chosen));
        }

        // Scrolling past the closed list must not convert every price.
        private void weightUnitBox_MouseWheel(object sender, MouseEventArgs e)
        {
            if (!weightUnitBox.DroppedDown && e is HandledMouseEventArgs handled)
                handled.Handled = true;
        }

        private static decimal Clamp(NumericUpDown box, double value) =>
            double.IsFinite(value)
                ? System.Math.Clamp((decimal)value, box.Minimum, box.Maximum)
                : box.Minimum;

        private static string Cell(DataGridViewRow row, int column) => row.Cells[column].Value?.ToString() ?? "";

        private void EndGridEdits()
        {
            machinesGrid.EndEdit();
            materialsGrid.EndEdit();
        }

        private void saveButton_Click(object sender, EventArgs e)
        {
            if (IsReadOnly)
                return;
            if (!GetValues().TryBuild(original, out var rates, out var errors))
            {
                ShowProblem("The shop rates were not saved:\n\n" + string.Join("\n", errors), MessageBoxIcon.Warning);
                return;
            }
            try
            {
                SaveRates(rates);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ShowProblem("The shop rates could not be saved.\n\n" + ex.Message, MessageBoxIcon.Error);
                return;
            }
            SavedRates = rates;
            DialogResult = DialogResult.OK;
        }

        private void ShowProblem(string text, MessageBoxIcon icon)
        {
            if (ShowMessage != null)
                ShowMessage(text, icon);
            else
                MessageBox.Show(this, text, "Shop Rates", MessageBoxButtons.OK, icon);
        }

        // An older version's efficiency is kept but no longer applied: say so, without a modal.
        private void UpdateEfficiencyNotice()
        {
            // Figured from the rows and rates as shown, so a rename, delete or retyped rate shows
            // what Fold would do rather than the stored math.
            var notices = GetValues().EfficiencyNotices(original);
            efficiencyNotice.Text = string.Join(" ", notices);
            efficiencyPanel.Visible = notices.Count > 0;
        }

        // Folds each stored efficiency into the rate typed for its machine; Save stores it.
        private void foldEfficiencyButton_Click(object sender, EventArgs e)
        {
            if (IsReadOnly)
                return;
            var values = GetValues().FoldEfficiencies(original, out var folded);
            original = folded;
            var rows = machinesGrid.Rows.Cast<DataGridViewRow>().Where(row => !row.IsNewRow).ToList();
            for (var i = 0; i < rows.Count && i < values.Machines.Count; i++)
                rows[i].Cells[1].Value = values.Machines[i].HourlyRate;
            UpdateEfficiencyNotice();
        }

        private void remnantEnabledBox_CheckedChanged(object sender, EventArgs e) => UpdateRemnantBoxes();

        private void UpdateRemnantBoxes()
        {
            salvageBox.Enabled = remnantEnabledBox.Checked;
            minimumBox.Enabled = remnantEnabledBox.Checked;
        }

        // Offers the catalog's material names while a material name is typed.
        private void materialsGrid_EditingControlShowing(object sender, DataGridViewEditingControlShowingEventArgs e)
        {
            if (e.Control is not TextBox box)
                return;
            if (materialsGrid.CurrentCell?.ColumnIndex == materialNameColumn.Index && materialNames.Length > 0)
            {
                var source = new AutoCompleteStringCollection();
                source.AddRange(materialNames);
                box.AutoCompleteCustomSource = source;
                box.AutoCompleteSource = AutoCompleteSource.CustomSource;
                box.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
            }
            else
                box.AutoCompleteMode = AutoCompleteMode.None;
        }

        private void helpLink_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e) =>
            HelpTopics.Show(this, HelpTopics.ShopRates);
    }
}
