using System;
using System.Drawing;
using System.Windows.Forms;
using OpenNest.Desktop;
using NumericUpDown = OpenNest.Controls.NumericUpDown;

namespace OpenNest.Forms
{
    public partial class CutParametersForm : Form
    {
        private Units units;
        private readonly NumericUpDown holeFeedBox;
        private readonly CutTimeMachineBox machineBox;
        private readonly CheckBox skipEtchBox;
        private readonly Label processLabel;
        private Nest nest;
        private CutTimeProcess process;
        // The exact values the boxes were filled with; a box rounds what it shows (see CutTimeEntry.Entered).
        private decimal shownFeed, shownHoleFeed, shownRapid, shownPierce;

        public CutParametersForm()
        {
            InitializeComponent();

            label1.Text = "Outside feed :";
            holeFeedBox = new NumericUpDown
            {
                Anchor = numericUpDown1.Anchor,
                Minimum = numericUpDown1.Minimum,
                Maximum = numericUpDown1.Maximum,
                Size = numericUpDown1.Size,
            };
            machineBox = new CutTimeMachineBox { Anchor = AnchorStyles.Left | AnchorStyles.Right };
            skipEtchBox = new CheckBox { Text = "Skip etch-only contours", AutoSize = true, Anchor = AnchorStyles.Left };
            processLabel = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Visible = false };

            // Rows after the designer's feed, rapid and pierce; the process note shows only when used.
            tableLayoutPanel1.RowCount = 7;
            tableLayoutPanel1.RowStyles.Clear();
            for (var i = 0; i < 6; i++)
                tableLayoutPanel1.RowStyles.Add(new RowStyle(SizeType.Percent, 100F / 6));
            tableLayoutPanel1.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tableLayoutPanel1.Controls.Add(RowLabel("Hole feed :"), 0, 3);
            tableLayoutPanel1.Controls.Add(holeFeedBox, 1, 3);
            tableLayoutPanel1.Controls.Add(RowLabel("Acceleration :"), 0, 4);
            tableLayoutPanel1.Controls.Add(machineBox, 1, 4);
            tableLayoutPanel1.Controls.Add(skipEtchBox, 1, 5);
            tableLayoutPanel1.Controls.Add(processLabel, 0, 6);
            tableLayoutPanel1.SetColumnSpan(processLabel, 2);
            Height += LogicalToDeviceUnits(120);

            Units = OpenNest.Units.Inches;
        }

        private static Label RowLabel(string text) =>
            new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right };

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            process = SavedCutParameters.ProcessFor(nest);
            var saved = SavedCutParameters.Load(units, process);
            if (process != null)
            {
                // Wraps within the table rather than widening the dialog.
                var width = tableLayoutPanel1.DisplayRectangle.Width - processLabel.Margin.Horizontal;
                processLabel.MaximumSize = new Size(width, 0);
                processLabel.Text = process.Note;
                processLabel.Visible = true;
                Height += processLabel.GetPreferredSize(new Size(width, 0)).Height + processLabel.Margin.Vertical;
            }
            numericUpDown1.Value = shownFeed = Clamp(numericUpDown1, saved.Feedrate);
            holeFeedBox.Value = shownHoleFeed = Clamp(holeFeedBox, saved.HoleFeedrate ?? saved.Feedrate);
            numericUpDown2.Value = shownRapid = Clamp(numericUpDown2, saved.RapidTravelRate);
            numericUpDown3.Value = shownPierce = Clamp(numericUpDown3, saved.PierceTime.TotalSeconds);
            skipEtchBox.Checked = saved.SkipScribe;
        }

        private static decimal Clamp(System.Windows.Forms.NumericUpDown box, double value) =>
            CutTimeEntry.Clamp(value, box.Minimum, box.Maximum);

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            base.OnClosing(e);

            SavedCutParameters.Save(GetCutParameters(), process);
            machineBox.SaveChoice();
        }

        /// <summary>
        /// The nest timed: its units, and the rates its machine sets for its thickness, which
        /// fill the boxes in place of the saved values and are not saved as them.
        /// </summary>
        public Nest Nest
        {
            get { return nest; }
            set
            {
                nest = value;
                if (value != null)
                    Units = value.Units;
            }
        }

        public Units Units
        {
            get { return units; }
            set
            {
                units = value;
                SetUnits(value);
            }
        }

        private void SetUnits(Units units)
        {
            var suffix = UnitsHelper.GetShortTimeUnitPair(units);

            numericUpDown1.Suffix = " " + suffix;
            numericUpDown2.Suffix = " " + suffix;
            holeFeedBox.Suffix = " " + suffix;
        }

        public CutParameters GetCutParameters() =>
            CutTimeEntry.Parameters(Entered(numericUpDown1, shownFeed), Entered(holeFeedBox, shownHoleFeed),
                Entered(numericUpDown2, shownRapid), Entered(numericUpDown3, shownPierce), skipEtchBox.Checked, units,
                machineBox.Machine, process?.EtchFeedrate);

        private static decimal Entered(System.Windows.Forms.NumericUpDown box, decimal shown) =>
            CutTimeEntry.Entered(box.Value, shown, box.DecimalPlaces);
    }
}
