using System;
using System.Drawing;
using System.Windows.Forms;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Desktop;

namespace OpenNest.Controls
{
    public class CuttingPanel : Panel
    {
        // Every field label shares this column so inputs line up across sections.
        private const int FieldIndent = 16;
        private const int InputWidth = 100;
        // The leads column's width when the panel lays out side by side.
        private const int LeadsColumnWidth = 360;

        private static readonly Color HintColor = SystemColors.GrayText;

        // The whole panel: the source line above one column, or above the leads and option
        // columns side by side.
        private readonly TableLayoutPanel layout;
        // The column sections are being added to while the panel is built.
        private TableLayoutPanel column;
        private readonly ToolTip toolTip = new ToolTip { AutoPopDelay = 15000 };

        private readonly TabControl tabControl;
        private readonly LeadsEditor externalLeads = new LeadsEditor { Emphasis = ContourType.External };
        private readonly LeadsEditor internalLeads = new LeadsEditor { Emphasis = ContourType.Internal };

        private readonly CheckBox chkTabsEnabled;
        private readonly TableLayoutPanel tabOptions;
        private readonly NumericUpDown nudTabWidth;
        private readonly RadioButton rbSupportTab;
        private readonly RadioButton rbTabBySize;
        private readonly NumericUpDown nudTabSizeMin;
        private readonly NumericUpDown nudTabSizeMax;
        private readonly CheckBox chkSliceSlugs;
        private readonly ComboBox cboLabelMode;
        private readonly NumericUpDown nudBendLabelHeight;
        private readonly CheckBox chkGrainMarks;
        private readonly NumericUpDown nudPierceClearance;
        private readonly NumericUpDown nudPierceDiameter;
        private readonly NumericUpDown nudHeatStartLimit;
        private readonly NumericUpDown nudLongRapidRaise;

        // What the boxes show and the rules between them and the parameters. The heat start
        // limit is shown in the Options unit when the panel opened; the parameters keep degrees
        // Celsius.
        private readonly CuttingSettingsValues values =
            new(TemperatureRise.Parse(Properties.Settings.Default.TemperatureUnit));

        private readonly Label sourceLabel;
        private bool machineLeads;

        private readonly CheckBox chkRoundLeadInAngles;
        private readonly NumericUpDown nudLeadInAngleIncrement;

        private bool suppressEvents;

        public event EventHandler ParametersChanged;

        public ContourType? ActiveContourType
        {
            get
            {
                return tabControl.SelectedIndex switch
                {
                    0 => ContourType.External,
                    1 => ContourType.Internal,
                    _ => null,
                };
            }
            set
            {
                if (value == null)
                    return;

                var index = value.Value switch
                {
                    ContourType.External => 0,
                    // Circles share the internal leads.
                    ContourType.Internal or ContourType.ArcCircle => 1,
                    _ => -1,
                };

                if (index >= 0 && tabControl.SelectedIndex != index)
                    tabControl.SelectedIndex = index;
            }
        }

        public CuttingPanel()
            : this(showLeads: true) { }

        /// <param name="showLeads">
        /// False leaves out the lead-in and lead-out editors (Machine Configuration edits a
        /// thickness's leads on their own tabs); lead-in angle rounding stays.
        /// </param>
        /// <param name="sideBySide">
        /// True puts the leads in a column of their own beside the other settings, for a dialog;
        /// false stacks everything in one column, for a narrow side panel.
        /// </param>
        public CuttingPanel(bool showLeads, bool sideBySide = false)
        {
            AutoScroll = true;
            BackColor = Color.White;

            layout = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = sideBySide ? 2 : 1,
                Padding = new Padding(10, 2, 10, 10),
            };
            var leadsColumn = layout;
            var optionsColumn = layout;
            if (sideBySide)
            {
                layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, LeadsColumnWidth));
                layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                leadsColumn = CreateColumn(new Padding(0));
                optionsColumn = CreateColumn(new Padding(20, 0, 0, 0));
            }
            else
            {
                layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            }
            column = layout;

            // Where these settings are saved: the nest's machine thickness, or this PC.
            sourceLabel = new Label
            {
                AutoSize = true,
                ForeColor = HintColor,
                Margin = new Padding(0, 6, 0, 0),
                Visible = false,
            };
            layout.Controls.Add(sourceLabel);
            if (sideBySide)
            {
                layout.SetColumnSpan(sourceLabel, 2);
                layout.Controls.Add(leadsColumn, 0, 1);
                layout.Controls.Add(optionsColumn, 1, 1);
            }

            // Leads: one tab per contour type, sized for the type with the most fields.
            column = leadsColumn;
            if (showLeads)
                AddSection("Leads");

            tabControl = new TabControl
            {
                Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top,
                Margin = new Padding(0, 2, 0, 6),
            };

            var tabExternal = new TabPage("Outside") { Padding = new Padding(6), UseVisualStyleBackColor = true };
            var tabInternal = new TabPage("Holes") { Padding = new Padding(6), UseVisualStyleBackColor = true };
            toolTip.SetToolTip(tabControl, CuttingSettingsTips.LeadTabs);

            foreach (var (tab, leads) in new[] { (tabExternal, externalLeads), (tabInternal, internalLeads) })
            {
                leads.Dock = DockStyle.Fill;
                leads.LeadInChanged += (s, e) => OnParametersChanged();
                leads.LeadOutChanged += (s, e) => OnParametersChanged();
                tab.Controls.Add(leads);
            }

            tabControl.Controls.Add(tabExternal);
            tabControl.Controls.Add(tabInternal);
            if (showLeads)
                column.Controls.Add(tabControl);

            chkRoundLeadInAngles = new CheckBox
            {
                Text = "Round lead-in angles to every",
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 3, 0, 3),
            };
            nudLeadInAngleIncrement = CreateNumeric(
                CuttingSettingsValues.LeadInAngleIncrementSpec, values.LeadInAngleIncrement);
            nudLeadInAngleIncrement.Width = 56;
            nudLeadInAngleIncrement.Enabled = false;
            toolTip.SetToolTip(chkRoundLeadInAngles, CuttingSettingsTips.RoundLeadInAngles);
            column.Controls.Add(CreateInline(chkRoundLeadInAngles, nudLeadInAngleIncrement, CreateHint("°")));

            chkRoundLeadInAngles.CheckedChanged += (s, e) =>
            {
                nudLeadInAngleIncrement.Enabled = chkRoundLeadInAngles.Checked;
                OnParametersChanged();
            };
            nudLeadInAngleIncrement.ValueChanged += (s, e) => OnParametersChanged();

            // Tabs
            column = optionsColumn;
            AddSection("Tabs");

            chkTabsEnabled = new CheckBox
            {
                Text = "Add tabs to hold parts in the sheet",
                AutoSize = true,
                Margin = new Padding(0, 3, 0, 3),
            };
            toolTip.SetToolTip(chkTabsEnabled, CuttingSettingsTips.SupportTabs);
            column.Controls.Add(chkTabsEnabled);

            tabOptions = ControlFactory.SettingsGrid(FieldIndent);
            tabOptions.Enabled = false;

            nudTabWidth = CreateNumeric(CuttingSettingsValues.TabSizeSpec, values.TabSize);
            AddRow(tabOptions, "Tab size:", nudTabWidth, FieldIndent);

            // Plan Cutting tabs only the parts the plate's support grid cannot hold level.
            rbSupportTab = new RadioButton
            {
                Text = "Tab parts the support grid can't hold level",
                AutoSize = true,
                Checked = true,
                Margin = new Padding(0, 4, 0, 0),
            };
            toolTip.SetToolTip(rbSupportTab, CuttingSettingsTips.TabSupportGrid);
            AddSpanningRow(tabOptions, rbSupportTab);

            // Tabs the parts whose narrow side is in the range below, whatever the support grid.
            rbTabBySize = new RadioButton
            {
                Text = "Tab parts by size",
                AutoSize = true,
                Margin = new Padding(0, 2, 0, 2),
            };
            toolTip.SetToolTip(rbTabBySize, CuttingSettingsTips.TabBySize);
            AddSpanningRow(tabOptions, rbTabBySize);

            // The size range: the narrow side of each part's smallest bounding box, at any angle.
            // Tabs by size use it, and so do support grid tabs on a plate with no support bed. A
            // maximum of 0 tabs nothing.
            nudTabSizeMin = CreateNumeric(CuttingSettingsValues.TabSizeMinWidthSpec,
                values.TabSizeMinWidth);
            nudTabSizeMin.Width = 80;
            nudTabSizeMax = CreateNumeric(CuttingSettingsValues.TabSizeMaxWidthSpec,
                values.TabSizeMaxWidth);
            nudTabSizeMax.Width = 80;
            toolTip.SetToolTip(nudTabSizeMin, CuttingSettingsTips.TabSizeRange);
            toolTip.SetToolTip(nudTabSizeMax, CuttingSettingsTips.TabSizeRange);
            var sizeRange = CreateInline(
                nudTabSizeMin,
                CreateHint("to", new Padding(4, 0, 4, 0)),
                nudTabSizeMax
            );
            AddRow(tabOptions, "Narrow side from:", sizeRange, FieldIndent);
            column.Controls.Add(tabOptions);

            chkTabsEnabled.CheckedChanged += (s, e) =>
            {
                tabOptions.Enabled = chkTabsEnabled.Checked;
                OnParametersChanged();
            };

            // The two choices toggle together, so one handler sees every change.
            rbSupportTab.CheckedChanged += (s, e) => OnParametersChanged();
            nudTabWidth.ValueChanged += (s, e) => OnParametersChanged();
            nudTabSizeMin.ValueChanged += (s, e) => OnParametersChanged();
            nudTabSizeMax.ValueChanged += (s, e) => OnParametersChanged();

            // Cutouts: slugs that would tip are cut in pieces that drop between the supports.
            AddSection("Cutouts");

            chkSliceSlugs = new CheckBox
            {
                Text = "Slice slugs the support grid can't hold level",
                AutoSize = true,
                Margin = new Padding(0, 3, 0, 3),
            };
            toolTip.SetToolTip(chkSliceSlugs, CuttingSettingsTips.SliceSlugs);
            column.Controls.Add(chkSliceSlugs);
            chkSliceSlugs.CheckedChanged += (s, e) => OnParametersChanged();

            // Marks: the part number etched in each drawing's label box, and bend group letters.
            AddSection("Marks");

            var marksGrid = ControlFactory.SettingsGrid(0);
            cboLabelMode = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 200,
            };
            // Index order is the PartLabelMode value order.
            cboLabelMode.Items.AddRange(new object[] { "Off", "Part number", "Part number and bend groups" });
            cboLabelMode.SelectedIndex = (int)PartLabelMode.Off;
            AddRow(marksGrid, "Etch part label:", cboLabelMode, 0);
            toolTip.SetToolTip(cboLabelMode, CuttingSettingsTips.LabelMode);

            // 0 keeps the standard sizes: a half inch (12 mm) circle first.
            nudBendLabelHeight = CreateNumeric(CuttingSettingsValues.BendLabelHeightSpec,
                values.BendLabelHeight);
            nudBendLabelHeight.Enabled = false;
            // The hint sits beside the box: the label list above widens the grid's hint column.
            AddRow(marksGrid, "Bend letter size:", CreateInline(nudBendLabelHeight, CreateHint("0 = auto")), 0);
            toolTip.SetToolTip(nudBendLabelHeight, CuttingSettingsTips.BendLabelHeight);
            column.Controls.Add(marksGrid);
            cboLabelMode.SelectedIndexChanged += (s, e) =>
            {
                nudBendLabelHeight.Enabled = cboLabelMode.SelectedIndex == (int)PartLabelMode.PartNumberAndBendGroups;
                OnParametersChanged();
            };
            nudBendLabelHeight.ValueChanged += (s, e) =>
            {
                // 0 is automatic; any other size is at least the smallest standard one (see
                // CuttingSettingsValues.BendLabelHeight). Showing the corrected value fires this
                // again, with nothing left to change.
                values.BendLabelHeight = nudBendLabelHeight.Value;
                if (nudBendLabelHeight.Value != values.BendLabelHeight)
                {
                    nudBendLabelHeight.Value = values.BendLabelHeight;
                    return;
                }
                OnParametersChanged();
            };

            chkGrainMarks = new CheckBox
            {
                Text = "Etch the grain on drops",
                AutoSize = true,
                Margin = new Padding(0, 3, 0, 3),
            };
            toolTip.SetToolTip(chkGrainMarks, CuttingSettingsTips.GrainMarks);
            column.Controls.Add(chkGrainMarks);
            chkGrainMarks.CheckedChanged += (s, e) => OnParametersChanged();

            // Pierce
            AddSection("Pierce");

            var pierceGrid = ControlFactory.SettingsGrid(0);
            nudPierceClearance = CreateNumeric(CuttingSettingsValues.PierceClearanceSpec,
                values.PierceClearance);
            AddRow(pierceGrid, "Clearance from contour:", nudPierceClearance, 0);
            toolTip.SetToolTip(nudPierceClearance, CuttingSettingsTips.PierceClearance);

            // 0 turns the pierce zone off; see docs/geometry/pierce-zone.md.
            nudPierceDiameter = CreateNumeric(CuttingSettingsValues.PierceDiameterSpec,
                values.PierceDiameter);
            AddRow(pierceGrid, "Pierce zone diameter:", nudPierceDiameter, 0, "0 = off");
            toolTip.SetToolTip(nudPierceDiameter, CuttingSettingsTips.PierceDiameter);
            column.Controls.Add(pierceGrid);

            nudPierceClearance.ValueChanged += (s, e) => OnParametersChanged();
            nudPierceDiameter.ValueChanged += (s, e) => OnParametersChanged();

            // Heat: the part order spreads the cut's heat; see docs/plate-heat-map.md.
            AddSection("Heat");

            var heatGrid = ControlFactory.SettingsGrid(0);
            nudHeatStartLimit = CreateNumeric(values.HeatStartLimitSpec, values.HeatStartLimit);
            AddRow(heatGrid,
                $"Don't start above ({TemperatureRise.Symbol(values.TemperatureUnit)} rise):",
                nudHeatStartLimit, 0, "0 = off");
            toolTip.SetToolTip(nudHeatStartLimit, CuttingSettingsTips.HeatStartLimit);
            column.Controls.Add(heatGrid);
            nudHeatStartLimit.ValueChanged += (s, e) => OnParametersChanged();

            // Head raise: Plan Cutting marks long rapids and posts follow the marks; see docs/cutting-planner.md.
            AddSection("Head raise");

            var raiseGrid = ControlFactory.SettingsGrid(0);
            nudLongRapidRaise = CreateNumeric(
                CuttingSettingsValues.LongRapidRaiseDistanceSpec, values.LongRapidRaiseDistance);
            AddRow(raiseGrid, "Safety raise rapids over:", nudLongRapidRaise, 0, "0 = off");
            toolTip.SetToolTip(nudLongRapidRaise, CuttingSettingsTips.LongRapidRaise);
            column.Controls.Add(raiseGrid);
            nudLongRapidRaise.ValueChanged += (s, e) => OnParametersChanged();

            Controls.Add(layout);

            // Sized for the type with the most fields, so picking one never moves the sections below;
            // the tab strip, page padding and borders take the rest.
            tabControl.Height = externalLeads.GetTallestHeight() + Font.Height + 28;
            UpdatePreviews();
        }

        public override Size GetPreferredSize(Size proposedSize) => layout.GetPreferredSize(proposedSize);

        /// <summary>Where these settings are saved, shown above them; null or empty hides the line.</summary>
        public string Source
        {
            get => sourceLabel.Text;
            set
            {
                sourceLabel.Text = value ?? "";
                sourceLabel.Visible = !string.IsNullOrEmpty(value);
            }
        }

        /// <summary>
        /// Offers only the leads a machine thickness can hold: no Line + Line, no arc sweep (leads
        /// are half circles), a clean hole's kerf from the thickness and no clean hole outside.
        /// </summary>
        public bool MachineLeads
        {
            get => machineLeads;
            set
            {
                machineLeads = value;
                foreach (var (leads, contour) in new[]
                    { (externalLeads, ContourType.External), (internalLeads,
                        ContourType.Internal) })
                {
                    var options = LeadOptions.For(value, contour);
                    leads.AllowLineLine = options.AllowLineLine;
                    leads.ShowArcSweep = options.ShowArcSweep;
                    leads.ShowCleanHoleKerf = options.ShowCleanHoleKerf;
                    leads.AllowCleanHole = options.AllowCleanHole;
                }
            }
        }

        /// <summary>
        /// The units the lengths are in (the nest's, or the machine's in Machine Configuration),
        /// which set the bend letter size's minimum: a quarter inch, or 6 mm. Inches by default.
        /// </summary>
        public Units LengthUnits
        {
            get => values.LengthUnits;
            set
            {
                // A size already shown below the new minimum is raised to it.
                values.LengthUnits = value;
                nudBendLabelHeight.Value = values.BendLabelHeight;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                toolTip.Dispose();
            base.Dispose(disposing);
        }

        // Settings the panel has no field for (kerf, the machine/material/thickness stamp,
        // sequencing) come back unchanged from the parameters last loaded.
        public CuttingParameters BuildParameters()
        {
            ReadControls();
            return values.Build();
        }

        /// <summary>
        /// The shown parameters, or null with the message to show when a value cannot be saved
        /// (see <see cref="CuttingSettingsValues.Validate"/>).
        /// </summary>
        public string TryBuildParameters(out CuttingParameters parameters)
        {
            ReadControls();
            return values.TryBuild(out parameters);
        }

        public void LoadFromParameters(CuttingParameters p)
        {
            suppressEvents = true;
            // A box the parameters have no value for (no tab settings) keeps what it shows.
            ReadControls();
            values.Load(p);

            externalLeads.LeadIn = values.ExternalLeadIn;
            externalLeads.LeadOut = values.ExternalLeadOut;
            internalLeads.LeadIn = values.InternalLeadIn;
            internalLeads.LeadOut = values.InternalLeadOut;

            chkTabsEnabled.Checked = values.SupportTabs;
            rbTabBySize.Checked = values.TabBySize;
            rbSupportTab.Checked = !values.TabBySize;
            nudTabWidth.Value = values.TabSize;
            nudTabSizeMin.Value = values.TabSizeMinWidth;
            nudTabSizeMax.Value = values.TabSizeMaxWidth;
            tabOptions.Enabled = chkTabsEnabled.Checked;
            chkSliceSlugs.Checked = values.SliceTippingSlugs;
            cboLabelMode.SelectedIndex = (int)values.LabelMode;
            nudBendLabelHeight.Value = values.BendLabelHeight;
            nudBendLabelHeight.Enabled = values.BendLabelHeightEnabled;
            chkGrainMarks.Checked = values.EtchGrainMarks;
            nudPierceClearance.Value = values.PierceClearance;
            nudPierceDiameter.Value = values.PierceDiameter;
            nudHeatStartLimit.Value = values.HeatStartLimit;
            nudLongRapidRaise.Value = values.LongRapidRaiseDistance;
            chkRoundLeadInAngles.Checked = values.RoundLeadInAngles;
            nudLeadInAngleIncrement.Value = values.LeadInAngleIncrement;
            nudLeadInAngleIncrement.Enabled = values.RoundLeadInAngles;

            suppressEvents = false;
            UpdatePreviews();
        }

        // What the boxes show, into the values the parameters are built from.
        private void ReadControls()
        {
            values.ExternalLeadIn = externalLeads.LeadIn;
            values.ExternalLeadOut = externalLeads.LeadOut;
            values.InternalLeadIn = internalLeads.LeadIn;
            values.InternalLeadOut = internalLeads.LeadOut;
            values.SupportTabs = chkTabsEnabled.Checked;
            values.TabBySize = rbTabBySize.Checked;
            values.TabSize = nudTabWidth.Value;
            values.TabSizeMinWidth = nudTabSizeMin.Value;
            values.TabSizeMaxWidth = nudTabSizeMax.Value;
            values.SliceTippingSlugs = chkSliceSlugs.Checked;
            values.LabelMode = (PartLabelMode)System.Math.Max(0, cboLabelMode.SelectedIndex);
            values.BendLabelHeight = nudBendLabelHeight.Value;
            values.EtchGrainMarks = chkGrainMarks.Checked;
            values.PierceClearance = nudPierceClearance.Value;
            values.PierceDiameter = nudPierceDiameter.Value;
            values.HeatStartLimit = nudHeatStartLimit.Value;
            values.LongRapidRaiseDistance = nudLongRapidRaise.Value;
            values.RoundLeadInAngles = chkRoundLeadInAngles.Checked;
            values.LeadInAngleIncrement = nudLeadInAngleIncrement.Value;
        }

        private void UpdatePreviews()
        {
            var parameters = BuildParameters();
            externalLeads.PreviewParameters = parameters;
            internalLeads.PreviewParameters = parameters;
        }

        internal NumericUpDown HeatStartLimitBox => nudHeatStartLimit;

        internal NumericUpDown LongRapidRaiseBox => nudLongRapidRaise;

        internal NumericUpDown BendLabelHeightBox => nudBendLabelHeight;

        private void OnParametersChanged()
        {
            if (suppressEvents)
                return;
            UpdatePreviews();
            ParametersChanged?.Invoke(this, EventArgs.Empty);
        }

        private void AddSection(string title)
        {
            var header = new Label
            {
                Text = title,
                AutoSize = false,
                Height = Font.Height + 10,
                Anchor = AnchorStyles.Left | AnchorStyles.Right,
                TextAlign = ContentAlignment.BottomLeft,
                Font = new Font(Font, FontStyle.Bold),
                Margin = new Padding(0, column.Controls.Count == (column == layout ? 1 : 0) ? 4 : 12, 0, 4),
                Padding = new Padding(0, 0, 0, 3),
            };
            header.Paint += (s, e) =>
                e.Graphics.DrawLine(SystemPens.ControlLight, 0, header.Height - 1, header.Width, header.Height - 1);
            column.Controls.Add(header);
        }

        // One column of sections, in a cell of the side-by-side layout.
        private static TableLayoutPanel CreateColumn(Padding margin)
        {
            var result = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Margin = margin,
            };
            result.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            return result;
        }

        private static void AddRow(
            TableLayoutPanel grid,
            string label,
            Control input,
            int indent,
            string hint = null
        )
        {
            var row = NextRow(grid);
            var text = new Label
            {
                Text = label,
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 0, 4, 0),
            };
            grid.Controls.Add(text, 0, row);

            input.Anchor = AnchorStyles.Left;
            input.Margin = new Padding(0, 2, 0, 2);
            grid.Controls.Add(input, 1, row);

            if (hint != null)
                grid.Controls.Add(CreateHint(hint, new Padding(4, 0, 0, 0)), 2, row);
        }

        private static void AddSpanningRow(TableLayoutPanel grid, Control control)
        {
            var row = NextRow(grid);
            grid.Controls.Add(control, 0, row);
            grid.SetColumnSpan(control, grid.ColumnCount);
        }

        private static int NextRow(TableLayoutPanel grid)
        {
            var row = grid.RowCount;
            grid.RowCount = row + 1;
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            return row;
        }

        private static FlowLayoutPanel CreateInline(params Control[] controls)
        {
            var flow = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false,
                Margin = new Padding(0),
            };
            foreach (var control in controls)
            {
                control.Anchor = AnchorStyles.Left;
                flow.Controls.Add(control);
            }
            return flow;
        }

        private static Label CreateHint(string text, Padding? margin = null) =>
            new Label
            {
                Text = text,
                AutoSize = true,
                ForeColor = HintColor,
                Anchor = AnchorStyles.Left,
                Margin = margin ?? new Padding(2, 0, 0, 0),
            };

        private static NumericUpDown CreateNumeric(NumberSpec spec, decimal value)
        {
            return new NumericUpDown
            {
                Width = InputWidth,
                DecimalPlaces = spec.Decimals,
                Increment = spec.Increment,
                Minimum = spec.Minimum,
                Maximum = spec.Maximum,
                Value = value,
                TextAlign = HorizontalAlignment.Right,
            };
        }
    }
}
