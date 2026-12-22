using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Desktop;

namespace OpenNest.Controls
{
    /// <summary>
    /// Edits one contour type's lead-in and lead-out: a type list for each, the chosen type's
    /// fields below it, and a <see cref="LeadPreview"/> filling the rest. The Cutting Parameters dialog and
    /// Machine Configuration both use it; the options hide what a host cannot hold.
    /// </summary>
    public class LeadsEditor : UserControl
    {
        // Every field label shares this column so inputs line up across hosts.
        private const int FieldIndent = 16;
        private const int InputWidth = 100;
        // The preview's least height, below the type with the most fields.
        private const int PreviewHeight = 110;

        private static readonly Color HintColor = SystemColors.GrayText;

        // Every lead's Feed %, below its type's fields whatever the type.
        private static readonly LeadField FeedField = new(LeadChoices.FeedPercent, "Feed:",
            LeadFeed.Full, LeadChoices.FeedPercentSpec, IsAngle: false);

        private readonly TableLayoutPanel content;
        private readonly ComboBox leadInCombo;
        private readonly ComboBox leadOutCombo;
        private readonly TableLayoutPanel leadInFields;
        private readonly TableLayoutPanel leadOutFields;
        private readonly LeadPreview preview = new();

        private bool allowCleanHole = true;
        private bool allowLineLine = true;
        private bool showArcSweep = true;
        private bool showCleanHoleKerf = true;
        private string lengthUnit;
        private bool loading;

        /// <summary>Raised when the user changes the lead-in's type or fields.</summary>
        public event EventHandler LeadInChanged;

        /// <summary>Raised when the user changes the lead-out's type or fields.</summary>
        public event EventHandler LeadOutChanged;

        public LeadsEditor()
        {
            BackColor = Color.White;

            content = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
            };

            leadInCombo = CreateCombo();
            var leadInType = ControlFactory.SettingsGrid(0);
            AddRow(leadInType, "Lead-in:", leadInCombo, 0, bold: true);
            content.Controls.Add(leadInType);
            leadInFields = ControlFactory.SettingsGrid(FieldIndent);
            content.Controls.Add(leadInFields);

            leadOutCombo = CreateCombo();
            var leadOutType = ControlFactory.SettingsGrid(0);
            leadOutType.Margin = new Padding(0, 8, 0, 0);
            AddRow(leadOutType, "Lead-out:", leadOutCombo, 0, bold: true);
            content.Controls.Add(leadOutType);
            leadOutFields = ControlFactory.SettingsGrid(FieldIndent);
            content.Controls.Add(leadOutFields);

            // The preview fills whatever the fields leave, so it grows for types with fewer.
            preview.Dock = DockStyle.Fill;
            preview.Margin = new Padding(0, 6, 0, 0);
            Controls.Add(preview);
            Controls.Add(content);
            preview.BringToFront();

            FillCombo(leadInCombo, LeadInTypes(), LeadChoices.None);
            FillCombo(leadOutCombo, LeadChoices.LeadOutTypes, LeadChoices.None);
            leadInCombo.SelectedIndexChanged += (s, e) =>
            {
                BuildLeadInFields();
                if (!loading)
                    LeadInChanged?.Invoke(this, EventArgs.Empty);
            };
            leadOutCombo.SelectedIndexChanged += (s, e) =>
            {
                BuildLeadOutFields();
                if (!loading)
                    LeadOutChanged?.Invoke(this, EventArgs.Empty);
            };
        }

        /// <summary>The contour the preview draws strong; the other one's leads are faint.</summary>
        [DefaultValue(ContourType.External)]
        public ContourType Emphasis
        {
            get => preview.Emphasis;
            set
            {
                preview.Emphasis = value;
                preview.Invalidate();
            }
        }

        /// <summary>Whether Clean Hole is offered; a lead already of that type still shows.</summary>
        [DefaultValue(true)]
        public bool AllowCleanHole
        {
            get => allowCleanHole;
            set
            {
                allowCleanHole = value;
                ReloadLeadInTypes();
            }
        }

        /// <summary>Whether Line + Line is offered; a lead already of that type still shows.</summary>
        [DefaultValue(true)]
        public bool AllowLineLine
        {
            get => allowLineLine;
            set
            {
                allowLineLine = value;
                ReloadLeadInTypes();
            }
        }

        /// <summary>Whether an arc lead-in shows its sweep angle; hidden, it is the default half circle.</summary>
        [DefaultValue(true)]
        public bool ShowArcSweep
        {
            get => showArcSweep;
            set
            {
                showArcSweep = value;
                RebuildFields();
            }
        }

        /// <summary>Whether a clean-hole lead-in shows its kerf; hidden, the host supplies it.</summary>
        [DefaultValue(true)]
        public bool ShowCleanHoleKerf
        {
            get => showCleanHoleKerf;
            set
            {
                showCleanHoleKerf = value;
                RebuildFields();
            }
        }

        /// <summary>A unit shown after each length field, or null for none.</summary>
        [DefaultValue(null)]
        public string LengthUnit
        {
            get => lengthUnit;
            set
            {
                lengthUnit = value;
                RebuildFields();
            }
        }

        /// <summary>The whole plate's leads, which the preview draws.</summary>
        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public CuttingParameters PreviewParameters
        {
            get => preview.Parameters;
            set => preview.Parameters = value;
        }

        /// <summary>Whether the type lists and fields take edits; the preview stays.</summary>
        [DefaultValue(true)]
        public bool FieldsEnabled
        {
            get => content.Enabled;
            set => content.Enabled = value;
        }

        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public LeadIn LeadIn
        {
            get => LeadChoices.BuildLeadIn((string)leadInCombo.SelectedItem, key =>
                GetParam(leadInFields, key));
            set
            {
                loading = true;
                FillCombo(leadInCombo, LeadInTypes(), LeadChoices.TypeOf(value));
                SetParams(leadInFields, LeadChoices.Values(value));
                loading = false;
            }
        }

        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public LeadOut LeadOut
        {
            get => LeadChoices.BuildLeadOut((string)leadOutCombo.SelectedItem, key =>
                GetParam(leadOutFields, key));
            set
            {
                loading = true;
                FillCombo(leadOutCombo, LeadChoices.LeadOutTypes, LeadChoices.TypeOf(value));
                SetParams(leadOutFields, LeadChoices.Values(value));
                loading = false;
            }
        }

        /// <summary>
        /// The height that fits the lead-in and lead-out with the most fields above the preview's
        /// least height, so a host can size for it and picking a type never clips its fields.
        /// </summary>
        public int GetTallestHeight()
        {
            var (savedIn, savedOut) = (LeadIn, LeadOut);
            loading = true;

            var tallestLeadIn = 0;
            foreach (var type in leadInCombo.Items.Cast<string>().ToList())
            {
                leadInCombo.SelectedItem = type;
                tallestLeadIn = System.Math.Max(tallestLeadIn, leadInFields.GetPreferredSize(Size.Empty).Height);
            }
            var tallestLeadOut = 0;
            foreach (var type in leadOutCombo.Items.Cast<string>().ToList())
            {
                leadOutCombo.SelectedItem = type;
                tallestLeadOut = System.Math.Max(tallestLeadOut, leadOutFields.GetPreferredSize(Size.Empty).Height);
            }

            leadInCombo.SelectedItem = LeadChoices.None;
            leadOutCombo.SelectedItem = LeadChoices.None;
            var rows = content.GetPreferredSize(Size.Empty).Height;
            loading = false;
            LeadIn = savedIn;
            LeadOut = savedOut;
            return rows + tallestLeadIn + tallestLeadOut + PreviewHeight + Padding.Vertical;
        }

        private LeadOptions Options => new(allowCleanHole, allowLineLine, showArcSweep,
            showCleanHoleKerf);

        private IEnumerable<string> LeadInTypes() => LeadChoices.LeadInTypes(Options);

        // Keeps the values while the fields are laid out again.
        private void RebuildFields()
        {
            var (leadIn, leadOut) = (LeadIn, LeadOut);
            loading = true;
            BuildLeadInFields();
            BuildLeadOutFields();
            loading = false;
            LeadIn = leadIn;
            LeadOut = leadOut;
        }

        private void ReloadLeadInTypes()
        {
            var lead = LeadIn;
            LeadIn = lead;
        }

        // A type the list does not offer still shows when it is the lead's.
        private static void FillCombo(ComboBox combo, IEnumerable<string> types, string selected)
        {
            var items = LeadChoices.Offered(types, selected);
            if (combo.Items.Cast<string>().SequenceEqual(items))
            {
                combo.SelectedItem = selected;
                return;
            }
            combo.Items.Clear();
            combo.Items.AddRange(items.ToArray());
            combo.SelectedItem = selected;
        }

        private void BuildLeadInFields() =>
            BuildFields(leadInFields, LeadChoices.LeadInFields((string)leadInCombo.SelectedItem,
                Options), HasLead(leadInCombo));

        private void BuildLeadOutFields() =>
            BuildFields(leadOutFields,
                LeadChoices.LeadOutFields((string)leadOutCombo.SelectedItem),
                HasLead(leadOutCombo));

        private static bool HasLead(ComboBox combo) =>
            combo.SelectedItem is string type && type != LeadChoices.None;

        // The Feed % row comes last and keeps its value when the type changes; with no lead it
        // shows but takes no edits.
        private void BuildFields(TableLayoutPanel grid, IReadOnlyList<LeadField> fields,
            bool hasLead)
        {
            var feed = GetParam(grid, LeadChoices.FeedPercent) ?? FeedField.Default;
            ClearRows(grid);
            foreach (var field in fields)
                AddNumeric(grid, field, field.IsAngle ? "°" : lengthUnit, field.Default);
            AddNumeric(grid, FeedField, "%", feed).Enabled = hasLead;
        }

        private NumericUpDown AddNumeric(TableLayoutPanel grid, LeadField field, string hint,
            double value)
        {
            var nud = new NumericUpDown
            {
                Width = InputWidth,
                DecimalPlaces = field.Spec.Decimals,
                Increment = field.Spec.Increment,
                Minimum = field.Spec.Minimum,
                Maximum = field.Spec.Maximum,
                TextAlign = HorizontalAlignment.Right,
                Tag = field.Key,
            };
            nud.Value = field.Spec.Clamp(value);
            var leadInField = grid == leadInFields;
            nud.ValueChanged += (s, e) =>
            {
                if (loading)
                    return;
                (leadInField ? LeadInChanged : LeadOutChanged)?.Invoke(this, EventArgs.Empty);
            };
            AddRow(grid, field.Label, nud, FieldIndent, hint);
            return nud;
        }

        private static void SetParams(Panel panel, IReadOnlyDictionary<string, double> values)
        {
            foreach (Control c in panel.Controls)
            {
                if (c is NumericUpDown nud && values.TryGetValue((string)nud.Tag, out var value))
                    nud.Value = double.IsFinite(value)
                        ? System.Math.Clamp((decimal)value, nud.Minimum, nud.Maximum)
                        : nud.Minimum;
            }
        }

        private static double? GetParam(Panel panel, string key)
        {
            foreach (Control c in panel.Controls)
            {
                if (c is NumericUpDown nud && (string)nud.Tag == key)
                    return (double)nud.Value;
            }
            return null;
        }

        private static void AddRow(
            TableLayoutPanel grid,
            string label,
            Control input,
            int indent,
            string hint = null,
            bool bold = false
        )
        {
            var row = grid.RowCount;
            grid.RowCount = row + 1;
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var text = new Label
            {
                Text = label,
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 0, 4, 0),
            };
            if (bold)
                text.Font = new Font(text.Font, FontStyle.Bold);
            grid.Controls.Add(text, 0, row);

            input.Anchor = AnchorStyles.Left;
            input.Margin = new Padding(0, 2, 0, 2);
            grid.Controls.Add(input, 1, row);

            if (hint != null)
                grid.Controls.Add(
                    new Label
                    {
                        Text = hint,
                        AutoSize = true,
                        ForeColor = HintColor,
                        Anchor = AnchorStyles.Left,
                        Margin = new Padding(4, 0, 0, 0),
                    },
                    2,
                    row
                );
        }

        private static void ClearRows(TableLayoutPanel grid)
        {
            grid.SuspendLayout();
            while (grid.Controls.Count > 0)
                grid.Controls[0].Dispose();
            grid.RowStyles.Clear();
            grid.RowCount = 0;
            grid.ResumeLayout();
        }

        private static ComboBox CreateCombo() =>
            new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 150,
            };
    }
}
