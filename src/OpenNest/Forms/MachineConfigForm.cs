using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Forms;
using OpenNest.Clamps;
using OpenNest.CNC.Thermal;
using OpenNest.CutOffs;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Estimating;
using OpenNest.Shapes;
using OpenNest.Support;
using ControlFactory = OpenNest.Controls.ControlFactory;

namespace OpenNest.Forms
{
    public partial class MachineConfigForm : Form
    {
        private static readonly string[] AssistGasOptions = { "O2", "N2", "Air" };

        private static readonly string[] CutOffDirectionOptions = Enum.GetNames<CutDirection>();

        private readonly IDataProvider _provider;
        private readonly IReadOnlyList<IPostProcessor> _posts;
        private readonly HashSet<Guid> _pendingDeletes = new();

        private MachineConfig _currentMachine;
        private TreeNode _currentMachineNode;
        private bool _dirty;

        // The tab last shown for each kind of node, so moving between thicknesses (or machines)
        // keeps the same tab open.
        private string _machineTab;
        private string _thicknessTab;

        private MachineConfigForm()
        {
            InitializeComponent();
            _tree.AfterSelect += Tree_AfterSelect;
            _tree.MouseDown += Tree_MouseDown;
        }

        /// <param name="provider">The machines to edit.</param>
        /// <param name="posts">The posts a machine can be given: every one loaded, hidden or not.</param>
        public MachineConfigForm(IDataProvider provider, IReadOnlyList<IPostProcessor> posts = null)
            : this()
        {
            _provider = provider;
            _posts = posts ?? Array.Empty<IPostProcessor>();
            LoadTree();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_dirty)
            {
                var result = MessageBox.Show(
                    "You have unsaved changes. Save before closing?",
                    "Unsaved Changes",
                    MessageBoxButtons.YesNoCancel,
                    MessageBoxIcon.Warning
                );
                if (result == DialogResult.Cancel)
                {
                    e.Cancel = true;
                    return;
                }
                if (result == DialogResult.Yes)
                    SaveAll();
            }

            base.OnFormClosing(e);
        }

        private void MarkDirty() => _dirty = true;

        private void LoadTree()
        {
            _tree.Nodes.Clear();
            _pendingDeletes.Clear();
            _dirty = false;

            foreach (var summary in _provider.GetMachines())
            {
                var machine = _provider.GetMachine(summary.Id);
                if (machine is null)
                    continue;

                // Blank names get their standard gauge or fraction now, so the tree and nest
                // reports show them; closing then offers to save what was filled.
                if (FillBlankThicknessNames(machine))
                    MarkDirty();
                _tree.Nodes.Add(BuildMachineNode(machine));
            }

            _tree.ExpandAll();
            if (_tree.Nodes.Count > 0)
                _tree.SelectedNode = _tree.Nodes[0];
        }

        /// <summary>
        /// Selects the most specific node the nest's machine has on file for its material: the
        /// thickness the cutting defaults use, else the grade, else the material, else the
        /// machine. Returns the selected node, or null (selection unchanged) when the nest's
        /// machine is not in the tree.
        /// </summary>
        public TreeNode SelectNestMaterial(Nest nest)
        {
            ArgumentNullException.ThrowIfNull(nest);
            var machineNode = _tree.Nodes.Cast<TreeNode>()
                .FirstOrDefault(n => n.Tag is MachineConfig m && m.Id == nest.Machine?.Id);
            if (machineNode is null)
                return null;

            var machine = (MachineConfig)machineNode.Tag;
            var node = FindNestMaterialNode(machineNode, machine, nest) ?? machineNode;
            _tree.SelectedNode = node;
            node.EnsureVisible();
            return node;
        }

        private static TreeNode FindNestMaterialNode(
            TreeNode machineNode,
            MachineConfig machine,
            Nest nest
        )
        {
            var name = nest.Material?.Name;
            if (string.IsNullOrWhiteSpace(name))
                return null;

            var key = SharedListNames.Key(name);
            var groupNode = machineNode.Nodes.Cast<TreeNode>()
                .FirstOrDefault(n => n.Tag is string group && SharedListNames.Key(group) == key);
            if (groupNode is null)
                return null;

            var grade = nest.Material.Grade;
            var material = string.IsNullOrWhiteSpace(grade)
                ? machine.GetMaterial(name)
                : machine.GetMaterial(name, grade);
            var gradeNode = groupNode.Nodes.Cast<TreeNode>()
                .FirstOrDefault(n => ReferenceEquals(n.Tag, material));
            if (gradeNode is null)
                return groupNode;

            var thickness = MachineCuttingDefaults.Find(machine, nest);
            return gradeNode.Nodes.Cast<TreeNode>()
                .FirstOrDefault(n => ReferenceEquals(n.Tag, thickness)) ?? gradeNode;
        }

        private static TreeNode BuildMachineNode(MachineConfig machine)
        {
            var machineNode = new TreeNode(machine.Name) { Tag = machine };
            foreach (var group in machine.Materials.GroupBy(m => SharedListNames.Key(m.Name)))
                machineNode.Nodes.Add(BuildMaterialGroupNode(group.First().Name, group));
            return machineNode;
        }

        private static TreeNode BuildMaterialGroupNode(
            string name,
            IEnumerable<MaterialConfig> grades
        )
        {
            var groupNode = new TreeNode(name) { Tag = name };
            foreach (var grade in grades)
                groupNode.Nodes.Add(BuildGradeNode(grade));
            return groupNode;
        }

        private static TreeNode BuildGradeNode(MaterialConfig material)
        {
            var node = new TreeNode(GradeLabel(material)) { Tag = material };
            foreach (var thickness in material.Thicknesses)
                node.Nodes.Add(BuildThicknessNode(thickness));
            return node;
        }

        private static string GradeLabel(MaterialConfig material) =>
            string.IsNullOrWhiteSpace(material.Grade) ? "(no grade)" : material.Grade;

        private static string GradeLabelOf(MaterialConfig material) =>
            string.IsNullOrWhiteSpace(material.Grade) ? material.Name : $"{material.Name} {material.Grade}";

        private static TreeNode BuildThicknessNode(ThicknessConfig thickness) =>
            new(ThicknessLabel(thickness)) { Tag = thickness };

        private static string ThicknessLabel(ThicknessConfig thickness)
        {
            var value = thickness.Value.ToString("0.####");
            return string.IsNullOrWhiteSpace(thickness.Name) ? value : $"{value} ({thickness.Name.Trim()})";
        }

        private void Tree_AfterSelect(object sender, TreeViewEventArgs e)
        {
            _detailPanel.Controls.Clear();
            if (e.Node?.Tag is null)
                return;

            switch (e.Node.Tag)
            {
                case MachineConfig machine:
                    _currentMachine = machine;
                    _currentMachineNode = e.Node;
                    ShowMachineDetails(machine, e.Node);
                    break;
                case string groupName:
                    _currentMachineNode = e.Node.Parent;
                    _currentMachine = _currentMachineNode?.Tag as MachineConfig;
                    ShowMaterialGroupDetails(groupName);
                    break;
                case MaterialConfig material:
                    _currentMachineNode = e.Node.Parent?.Parent;
                    _currentMachine = _currentMachineNode?.Tag as MachineConfig;
                    ShowMaterialDetails(material, e.Node);
                    break;
                case ThicknessConfig thickness:
                    _currentMachineNode = e.Node.Parent?.Parent?.Parent;
                    _currentMachine = _currentMachineNode?.Tag as MachineConfig;
                    ShowThicknessDetails(thickness, e.Node);
                    break;
            }
        }

        private void Tree_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right)
                return;

            var node = _tree.GetNodeAt(e.Location);
            if (node is not null)
                _tree.SelectedNode = node;

            BuildContextMenu(node).Show(_tree, e.Location);
        }

        private ContextMenuStrip BuildContextMenu(TreeNode node)
        {
            var menu = new ContextMenuStrip();

            switch (node?.Tag)
            {
                case MachineConfig:
                    menu.Items.Add("Add Material", null, AddMaterial_Click);
                    menu.Items.Add("Copy Machine", null, CopyMachine_Click);
                    menu.Items.Add(new ToolStripSeparator());
                    menu.Items.Add("Delete Machine", null, RemoveMachine_Click);
                    break;
                case string:
                    menu.Items.Add("Add Grade", null, AddGrade_Click);
                    menu.Items.Add(new ToolStripSeparator());
                    menu.Items.Add("Delete Material", null, RemoveMaterial_Click);
                    break;
                case MaterialConfig:
                    menu.Items.Add("Add Thickness", null, AddThickness_Click);
                    menu.Items.Add(new ToolStripSeparator());
                    menu.Items.Add("Delete Grade", null, RemoveGrade_Click);
                    break;
                case ThicknessConfig:
                    menu.Items.Add("Copy Tabs && Pierce To...", null, CopyCuttingSettings_Click);
                    menu.Items.Add(new ToolStripSeparator());
                    menu.Items.Add("Delete Thickness", null, RemoveThickness_Click);
                    break;
                default:
                    menu.Items.Add("Add Machine", null, AddMachine_Click);
                    break;
            }

            return menu;
        }

        // Indexed by MachineTableType.
        private static readonly string[] TableLabels = { "Two pallets (shuttle)", "Single table" };

        private void ShowMachineDetails(MachineConfig machine, TreeNode node)
        {
            var group = CreateGroup("General");
            var layout = CreateDetailLayout();
            var row = 0;

            AddField(
                layout,
                ref row,
                "Name:",
                CreateTextBox(
                    machine.Name,
                    v =>
                    {
                        machine.Name = v;
                        node.Text = v;
                        MarkDirty();
                    }
                )
            );
            AddField(
                layout,
                ref row,
                "Type:",
                CreateEnumCombo(machine.Type, v =>
                {
                    machine.Type = v;
                    MarkDirty();
                })
            );

            var unitsCombo = CreateEnumCombo(machine.Units, v =>
            {
                machine.Units = v;
                MarkDirty();
            });
            var previousUnits = machine.Units;
            unitsCombo.Tag = previousUnits;
            unitsCombo.SelectedIndexChanged += (s, e2) =>
            {
                var before = (UnitSystem)unitsCombo.Tag;
                if (!Enum.TryParse<UnitSystem>(unitsCombo.SelectedItem?.ToString(), out var after)
                    || after == before)
                    return;

                var confirm = MessageBox.Show(
                    "Changing units does not convert existing thickness, kerf, lead, motion, clamp "
                        + "and cut-time process (feed and pierce) values — they will keep their current "
                        + "numbers, and the rapid speed and process feeds switch between in/min and mm/s. Continue?",
                    "Change Units",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning
                );
                if (confirm != DialogResult.Yes)
                {
                    unitsCombo.SelectedItem = before.ToString();
                    return;
                }

                unitsCombo.Tag = after;
            };
            AddField(layout, ref row, "Units:", unitsCombo);
            AddField(layout, ref row, "Post:", CreatePostCombo(machine));
            AddField(layout, ref row, "Table:", CreateDropdown(TableLabels[(int)machine.TableType], TableLabels, v =>
            {
                // Picking the shown value again keeps a table type a newer OpenNest stored.
                var table = v == TableLabels[(int)MachineTableType.SingleTable]
                    ? MachineTableType.SingleTable
                    : MachineTableType.TwoPallet;
                if (table == machine.TableType)
                    return;
                machine.TableType = table;
                MarkDirty();
            }));
            layout.RowCount = row + 1;
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var tableNote = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(420, 0),
                ForeColor = SystemColors.GrayText,
                Text = "For Cost Estimate's idle. With two pallets the operator loads and unloads one while "
                    + "the other cuts, so the machine waits only when that takes longer than the cut. A single "
                    + "table waits through every load and unload.",
            };
            layout.Controls.Add(tableNote, 0, row);
            layout.SetColumnSpan(tableNote, 2);

            group.Controls.Add(layout);
            var general = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            // Docked to the top, so the last added sits first.
            general.Controls.Add(BuildMotionGroup(machine, unitsCombo));
            general.Controls.Add(group);

            var tabs = new TabControl { Dock = DockStyle.Fill };
            tabs.TabPages.Add(ControlFactory.Tab("General", general));
            tabs.TabPages.Add(ControlFactory.Tab("Clamps", BuildClampsTab(machine)));
            tabs.TabPages.Add(ControlFactory.Tab("Support Bed", BuildSupportBedTab(machine)));
            RememberTab(tabs, _machineTab, t => _machineTab = t);

            var host = new Panel { Dock = DockStyle.Fill, Height = 420 };
            host.Controls.Add(tabs);
            _detailPanel.Controls.Add(host);
        }

        // The post the toolbar's Post button uses for nests on this machine. One that is not
        // installed on this PC stays listed, so opening the machine here never loses the pick.
        private ComboBox CreatePostCombo(MachineConfig machine)
        {
            var keys = new List<string> { null };
            var combo = new ComboBox { Name = "postCombo", DropDownStyle = ComboBoxStyle.DropDownList, Width = InputWidth };
            combo.Items.Add("Not set");
            foreach (var post in _posts)
            {
                keys.Add(SharedSettings.PostKey(post));
                combo.Items.Add(post.Name);
            }

            var stored = string.IsNullOrWhiteSpace(machine.PostProcessor) ? null : machine.PostProcessor;
            if (!keys.Contains(stored))
            {
                keys.Add(stored);
                combo.Items.Add($"{MachinePost.ShortName(stored)} (not installed)");
            }

            combo.SelectedIndex = keys.IndexOf(stored);
            combo.SelectedIndexChanged += (s, e) =>
            {
                machine.PostProcessor = keys[combo.SelectedIndex];
                MarkDirty();
            };
            return combo;
        }

        // The machine's edge-clamp rail, which new nests assigned the machine copy. The first edit
        // stores the shown values (the default clamp size, off, when it has none) with the change.
        private Control BuildClampsTab(MachineConfig machine)
        {
            var shown = machine.GetClampSettings();
            var editor = new ClampRailEditor(null, shown.Units, shown.Enabled);
            editor.LoadMachineDefaults(shown);

            MachineClamps Clamps() => machine.Clamps ??= new MachineClamps
            {
                Enabled = shown.Enabled,
                Width = shown.Width,
                Depth = shown.Depth,
                RemovalMinutes = shown.RemovalMinutes,
                Clearance = shown.Clearance,
            };

            void Set(Action<MachineClamps> apply)
            {
                var clamps = Clamps();
                apply(clamps);
                var edges = new ClampSettings();
                edges.SetClamps(editor.Clamps);
                clamps.Centers = edges.Centers.ToList();
                clamps.FarSideCenters = edges.FarSideCenters.ToList();
                clamps.OriginEndCenters = edges.OriginEndCenters.ToList();
                clamps.FarEndCenters = edges.FarEndCenters.ToList();
                MarkDirty();
            }

            var layout = CreateDetailLayout();
            var row = 0;
            var enabledBox = new CheckBox
            {
                Text = "Give new nests these clamps",
                AutoSize = true,
                Checked = shown.Enabled,
            };
            enabledBox.CheckedChanged += (s, e) => Set(c => c.Enabled = enabledBox.Checked);
            AddField(layout, ref row, "New nests:", enabledBox);
            AddField(layout, ref row, "Clamp width:",
                CreateLabeledNumeric(shown.Width, v => Set(c => c.Width = v), 4, LengthUnitSuffix, 1000, 0.125m));
            AddField(layout, ref row, "Clamp depth:",
                CreateLabeledNumeric(shown.Depth, v => Set(c => c.Depth = v), 4, LengthUnitSuffix, 1000, 0.125m));
            AddField(layout, ref row, "Removal time:",
                CreateLabeledNumeric(shown.RemovalMinutes, v => Set(c => c.RemovalMinutes = v), 2, _ => "min per clamp", 1000, 0.5m));
            AddField(layout, ref row, "Clearance:", CreateClampClearance(shown.Clearance, Set));

            var centersGroup = new GroupBox
            {
                Text = $"Clamp centers, measured from the plate origin ({LengthUnitSuffix(null)})",
                Dock = DockStyle.Fill,
                Padding = new Padding(8),
            };
            var centersList = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
            var entry = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, WrapContents = false };
            var edgeBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
            foreach (var edge in ClampEdgeText.All)
                edgeBox.Items.Add(ClampEdgeText.Name(edge));
            edgeBox.SelectedIndex = 0;
            var centerBox = CreateNumericBox(0, _ => { }, 4, 100000, 0.125m);
            var addButton = new Button { Text = "Add", AutoSize = true };
            var removeButton = new Button { Text = "Remove", AutoSize = true, Enabled = false };
            entry.Controls.Add(edgeBox);
            entry.Controls.Add(new Label { Text = "Center:", AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
            entry.Controls.Add(centerBox);
            entry.Controls.Add(addButton);
            entry.Controls.Add(removeButton);
            centersGroup.Controls.Add(centersList);
            centersGroup.Controls.Add(entry);

            void RefreshCenters()
            {
                centersList.BeginUpdate();
                centersList.Items.Clear();
                foreach (var clamp in editor.Clamps)
                    centersList.Items.Add(
                        $"{ClampEdgeText.Name(clamp.Edge)}:  {clamp.Center.ToString("0.####", System.Globalization.CultureInfo.CurrentCulture)}");
                centersList.EndUpdate();
                removeButton.Enabled = centersList.SelectedIndex >= 0;
            }

            addButton.Click += (s, e) =>
            {
                var clamp = new RailClamp(ClampEdgeText.All[edgeBox.SelectedIndex], (double)centerBox.Value);
                if (!editor.TryAddClamp(clamp, out var error))
                {
                    MessageBox.Show(this, error, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                Set(_ => { });
                RefreshCenters();
            };
            removeButton.Click += (s, e) =>
            {
                var index = centersList.SelectedIndex;
                editor.RemoveCenterAt(index);
                Set(_ => { });
                RefreshCenters();
                if (centersList.Items.Count > 0)
                    centersList.SelectedIndex = System.Math.Min(index, centersList.Items.Count - 1);
            };
            centersList.SelectedIndexChanged += (s, e) => removeButton.Enabled = centersList.SelectedIndex >= 0;
            RefreshCenters();

            var note = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                MaximumSize = new Size(560, 0),
                ForeColor = SystemColors.GrayText,
                Padding = new Padding(4, 0, 0, 8),
                Text = "New nests assigned this machine copy these clamps. Changing them here never "
                    + "moves the clamps of existing nests; use Load Machine Defaults in Nest > Clamps for that.",
            };

            var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10) };
            panel.Controls.Add(centersGroup);
            panel.Controls.Add(note);
            panel.Controls.Add(layout);
            return panel;
        }

        // The machine's support bed, which new nests assigned the machine receive. A machine without
        // one shows the legacy shared support-grid.json; the first edit stores the shown values.
        private Control BuildSupportBedTab(MachineConfig machine)
        {
            var shown = MachineSettings.LoadSupportGridSettings(machine)
                .ConvertedTo(MachineClamps.UnitsOf(machine.Units));
            string Suffix(object _) => shown.Units == Units.Millimeters ? "mm" : "in";

            void Set(Action<SupportGridSettings> apply)
            {
                machine.SupportGrid ??= shown;
                apply(machine.SupportGrid);
                MarkDirty();
            }

            var layout = CreateDetailLayout();
            var row = 0;
            var enabledBox = new CheckBox
            {
                Text = "Give new nests this support bed",
                AutoSize = true,
                Checked = shown.Enabled,
            };
            enabledBox.CheckedChanged += (s, e) => Set(g => g.Enabled = enabledBox.Checked);
            AddField(layout, ref row, "New nests:", enabledBox);

            var kindCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = InputWidth };
            kindCombo.Items.AddRange(new object[] { "Grid of points", "Slats" });
            kindCombo.SelectedIndex = shown.UseSlats ? 1 : 0;
            AddField(layout, ref row, "Bed:", kindCombo);

            var gridFields = new List<Control>
            {
                AddSupportField(layout, ref row, "Pitch along X:",
                    CreateLabeledNumeric(shown.PitchX, v => Set(g => g.PitchX = v), 4, Suffix, 100000, 0.125m, 0.0001m)),
                AddSupportField(layout, ref row, "Pitch along Y:",
                    CreateLabeledNumeric(shown.PitchY, v => Set(g => g.PitchY = v), 4, Suffix, 100000, 0.125m, 0.0001m)),
                AddSupportField(layout, ref row, "First point, X from the origin:",
                    CreateLabeledNumeric(shown.OffsetX, v => Set(g => g.OffsetX = v), 4, Suffix, 100000, 0.125m, -100000m)),
                AddSupportField(layout, ref row, "First point, Y from the origin:",
                    CreateLabeledNumeric(shown.OffsetY, v => Set(g => g.OffsetY = v), 4, Suffix, 100000, 0.125m, -100000m)),
            };

            var axisCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = InputWidth };
            axisCombo.Items.AddRange(new object[] { "Along X (the full length)", "Along Y (the full width)" });
            axisCombo.SelectedIndex = shown.SlatAxis == SlatAxis.X ? 0 : 1;
            axisCombo.SelectedIndexChanged += (s, e) =>
                Set(g => g.SlatAxis = axisCombo.SelectedIndex == 0 ? SlatAxis.X : SlatAxis.Y);
            var slatFields = new List<Control>
            {
                AddSupportField(layout, ref row, "Slats run:", axisCombo),
                AddSupportField(layout, ref row, "Pitch between slats:",
                    CreateLabeledNumeric(shown.SlatPitch, v => Set(g => g.SlatPitch = v), 4, Suffix, 100000, 0.125m, 0.0001m)),
                AddSupportField(layout, ref row, "Slat thickness:",
                    CreateLabeledNumeric(shown.SlatThickness, v => Set(g => g.SlatThickness = v), 4, Suffix, 100000, 0.125m)),
                AddSupportField(layout, ref row, "First slat's center from the origin:",
                    CreateLabeledNumeric(shown.SlatOffset, v => Set(g => g.SlatOffset = v), 4, Suffix, 100000, 0.125m, -100000m)),
            };

            AddField(layout, ref row, "Registration tolerance:",
                CreateLabeledNumeric(shown.RegistrationTolerance, v => Set(g => g.RegistrationTolerance = v), 4, Suffix, 100000, 0.125m));
            AddField(layout, ref row, "Stability margin:",
                CreateLabeledNumeric(shown.StabilityMargin, v => Set(g => g.StabilityMargin = v), 4, Suffix, 100000, 0.125m));

            void UpdateEnabled()
            {
                foreach (var field in gridFields)
                    field.Enabled = kindCombo.SelectedIndex == 0;
                foreach (var field in slatFields)
                    field.Enabled = kindCombo.SelectedIndex == 1;
            }

            kindCombo.SelectedIndexChanged += (s, e) =>
            {
                Set(g => g.UseSlats = kindCombo.SelectedIndex == 1);
                UpdateEnabled();
            };
            UpdateEnabled();

            var note = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                MaximumSize = new Size(560, 0),
                ForeColor = SystemColors.GrayText,
                Padding = new Padding(4, 0, 0, 8),
                Text = "What cut parts rest on: a grid of contact points, one every pitch along X and Y, or "
                    + "slats running the full length or width of the table, one every pitch. New nests "
                    + "assigned this machine get this bed. Changing it here never changes the bed of "
                    + "existing nests; use Load Machine Defaults in Nest > Support Bed for that.",
            };

            var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10), AutoScroll = true };
            panel.Controls.Add(layout);
            panel.Controls.Add(note);
            return panel;
        }

        // Adds the row and returns its input, so the caller can enable it with the bed layout.
        private static Control AddSupportField(TableLayoutPanel layout, ref int row, string label, Control control)
        {
            AddField(layout, ref row, label, control);
            return control;
        }

        private GroupBox BuildMotionGroup(MachineConfig machine, ComboBox unitsCombo)
        {
            var group = CreateGroup("Motion (cut time estimates)");
            var layout = CreateDetailLayout();
            var row = 0;
            var shown = machine.GetMotionOrPlaceholder();
            var showingPlaceholder = false;
            var note = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(420, 0),
                ForeColor = SystemColors.GrayText,
            };

            void UpdateNote() =>
                note.Text = (machine.Motion == null
                    ? "The accelerations and corner deviation are placeholders. Enter the controller's own."
                    : "Used by Simulate Cutting, Calculate Cut Time, Cost Estimate and the nest report.")
                    + " A blank rapid speed uses the cut-time settings on each PC."
                    + " Head raise time is added to every rapid made with the head raised; blank adds none.";

            // The first edit stores the placeholder values along with the change.
            void Set(Action<MotionConfig> apply)
            {
                if (showingPlaceholder)
                    return;
                machine.Motion ??= new MotionConfig
                {
                    CutAcceleration = shown.CutAcceleration,
                    RapidAcceleration = shown.RapidAcceleration,
                    CornerDeviation = shown.CornerDeviation,
                };
                apply(machine.Motion);
                UpdateNote();
                MarkDirty();
            }

            string AccelerationSuffix(object _) => LengthUnitSuffix(null) + "/s²";

            // Units are picked on this same page, so the units beside the boxes follow the pick.
            Control WithUnits(Control field, Func<string> suffix)
            {
                var label = field.Controls.OfType<Label>().Single();
                unitsCombo.SelectedIndexChanged += (s, e) => label.Text = suffix();
                return field;
            }

            // Apart from the limits below: setting it does not turn their placeholders into entered values.
            AddField(layout, ref row, "Rapid speed:",
                WithUnits(CreateOptionalNumber(machine.RapidFeedrate, RateUnitSuffix(), RateRange, v =>
                {
                    machine.RapidFeedrate = v;
                    MarkDirty();
                }), RateUnitSuffix));
            AddField(layout, ref row, "Head raise time:",
                CreateOptionalNumber(machine.HeadRaiseSeconds, "s", (0, CutTimeEntry.MaximumHeadRaise), v =>
                {
                    machine.HeadRaiseSeconds = v;
                    MarkDirty();
                }));
            var cut = WithUnits(CreateLabeledNumeric(shown.CutAcceleration, v => Set(m => m.CutAcceleration = v), 0,
                AccelerationSuffix, 100000, 10), () => AccelerationSuffix(null));
            var rapid = WithUnits(CreateLabeledNumeric(shown.RapidAcceleration, v => Set(m => m.RapidAcceleration = v), 0,
                AccelerationSuffix, 100000, 10), () => AccelerationSuffix(null));
            var corner = WithUnits(CreateLabeledNumeric(shown.CornerDeviation, v => Set(m => m.CornerDeviation = v), 4,
                LengthUnitSuffix, 10, 0.0005m), () => LengthUnitSuffix(null));
            AddField(layout, ref row, "Cut acceleration:", cut);
            AddField(layout, ref row, "Rapid acceleration:", rapid);
            AddField(layout, ref row, "Corner deviation:", corner);

            // Entered limits keep their numbers; placeholders are the new units' own.
            unitsCombo.SelectedIndexChanged += (s, e) =>
            {
                if (machine.Motion != null)
                    return;
                shown = machine.GetMotionOrPlaceholder();
                showingPlaceholder = true;
                Number(cut).Value = (decimal)shown.CutAcceleration;
                Number(rapid).Value = (decimal)shown.RapidAcceleration;
                Number(corner).Value = (decimal)shown.CornerDeviation;
                showingPlaceholder = false;
            };
            static NumericUpDown Number(Control field) => field.Controls.OfType<NumericUpDown>().Single();

            UpdateNote();
            layout.RowCount = row + 1;
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(note, 0, row);
            layout.SetColumnSpan(note, 2);

            group.Controls.Add(layout);
            return group;
        }

        private void ShowMaterialGroupDetails(string groupName)
        {
            var label = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                Padding = new Padding(10, 16, 10, 10),
                Text = $"Select a grade of '{groupName}' below, or right-click to add one.",
            };
            _detailPanel.Controls.Add(label);
        }

        private void ShowMaterialDetails(MaterialConfig material, TreeNode node)
        {
            var group = CreateGroup("General");
            var layout = CreateDetailLayout();
            var row = 0;
            // Stored in lb/in³ whatever the machine's units.
            var metric = _currentMachine?.Units == UnitSystem.Millimeters;
            var densityScale = metric ? WeightUnitHelper.KilogramsPerCubicMeterPerPoundPerCubicInch : 1;

            var nameBox = CreateTextBox(
                material.Name,
                v =>
                {
                    material.Name = v;
                    MarkDirty();
                }
            );
            nameBox.Leave += (s, e) => RelocateGradeNode(node, material.Name);
            AddField(layout, ref row, "Name:", nameBox);
            AddField(
                layout,
                ref row,
                "Grade:",
                CreateTextBox(material.Grade, v =>
                {
                    material.Grade = v;
                    node.Text = GradeLabel(material);
                    MarkDirty();
                })
            );
            AddField(
                layout,
                ref row,
                metric ? "Density (kg/m³):" : "Density (lb/in³):",
                CreateNumericBox(material.Density * densityScale, v =>
                {
                    material.Density = v / densityScale;
                    MarkDirty();
                }, metric ? 1 : 4, metric ? 100000 : 1000, metric ? 10m : 0.01m)
            );
            AddField(
                layout,
                ref row,
                "Thermal conductivity (W/m·K):",
                CreateNumericBox(material.ThermalConductivity, v =>
                {
                    material.ThermalConductivity = v;
                    MarkDirty();
                }, 1, 1000, 1m)
            );
            AddField(
                layout,
                ref row,
                "Specific heat (J/kg·K):",
                CreateNumericBox(material.SpecificHeat, v =>
                {
                    material.SpecificHeat = v;
                    MarkDirty();
                }, 0, 10000, 10m)
            );
            var preset = ThermalMaterial.ForName($"{material.Name} {material.Grade}");
            AddField(
                layout,
                ref row,
                "",
                new Label
                {
                    AutoSize = true,
                    ForeColor = SystemColors.GrayText,
                    Text = $"Used for heat estimates. 0 uses the {preset.Name.ToLowerInvariant()} preset "
                        + $"({preset.Conductivity} W/m·K, {preset.SpecificHeat} J/kg·K).",
                    MaximumSize = new Size(320, 0),
                }
            );

            group.Controls.Add(layout);
            _detailPanel.Controls.Add(group);
        }

        private void ShowThicknessDetails(ThicknessConfig thickness, TreeNode node)
        {
            var tabs = new TabControl { Dock = DockStyle.Fill };
            tabs.TabPages.Add(
                ControlFactory.Tab("General", BuildThicknessGeneralTab(thickness, node)));
            tabs.TabPages.Add(ControlFactory.Tab("Outside Cuts", BuildOutsideCutsTab(thickness)));
            tabs.TabPages.Add(ControlFactory.Tab("Inside Cuts", BuildInsideCutsTab(thickness)));
            tabs.TabPages.Add(ControlFactory.Tab("Tabs & Pierce", BuildTabsPierceTab(thickness)));
            tabs.TabPages.Add(ControlFactory.Tab("Process", BuildProcessTab(thickness)));
            tabs.TabPages.Add(ControlFactory.Tab("Profiles", BuildProfilesTab(thickness)));
            tabs.TabPages.Add(ControlFactory.Tab("Cut Off", BuildCutOffTab(thickness.CutOff)));
            tabs.TabPages.Add(ControlFactory.Tab("Spacing", BuildSpacingTab(thickness)));
            tabs.TabPages.Add(ControlFactory.Tab("Plate Sizes", BuildPlateSizesTab(thickness)));
            RememberTab(tabs, _thicknessTab, t => _thicknessTab = t);

            var host = new Panel { Dock = DockStyle.Fill, Height = 420 };
            host.Controls.Add(tabs);
            _detailPanel.Controls.Add(host);
        }

        private Control BuildThicknessGeneralTab(ThicknessConfig thickness, TreeNode node)
        {
            var layout = CreateDetailLayout();
            var row = 0;

            var nameBox = CreateTextBox(
                thickness.Name,
                v =>
                {
                    thickness.Name = v;
                    node.Text = ThicknessLabel(thickness);
                    MarkDirty();
                }
            );
            nameBox.PlaceholderText = "e.g. 16 ga";
            AddField(
                layout,
                ref row,
                "Thickness:",
                CreateLabeledNumeric(
                    thickness.Value,
                    v =>
                    {
                        // A blank name, or one still the standard name of the old value, follows
                        // the value to its standard gauge or fraction; a typed name stays.
                        var name = nameBox.Text.Trim();
                        var follows = name.Length == 0 || name == StandardThicknessName(thickness.Value);
                        thickness.Value = v;
                        if (follows && StandardThicknessName(v) is var standard && standard != name)
                            nameBox.Text = standard;
                        node.Text = ThicknessLabel(thickness);
                        MarkDirty();
                    },
                    4,
                    LengthUnitSuffix,
                    100,
                    0.001m
                )
            );
            AddField(layout, ref row, "Name / Gauge:", nameBox);
            AddField(
                layout,
                ref row,
                "Kerf:",
                CreateLabeledNumeric(
                    thickness.Kerf,
                    v =>
                    {
                        thickness.Kerf = v;
                        MarkDirty();
                    },
                    4,
                    LengthUnitSuffix,
                    10,
                    0.001m
                )
            );
            AddField(
                layout,
                ref row,
                "Assist Gas:",
                CreateDropdown(
                    thickness.AssistGas,
                    AssistGasOptions,
                    v =>
                    {
                        thickness.AssistGas = v;
                        MarkDirty();
                    },
                    allowCustom: true
                )
            );

            var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10) };
            panel.Controls.Add(layout);
            return panel;
        }

        // Unchecked leaves the spacing to the nest defaults, so a thickness need not set both.
        private Control BuildSpacingTab(ThicknessConfig thickness)
        {
            var layout = CreateDetailLayout();
            var row = 0;

            var partBox = new CheckBox
            {
                Text = "Use for this thickness",
                AutoSize = true,
                Checked = thickness.PartSpacing.HasValue,
            };
            var part = CreateNumericBox(thickness.PartSpacing ?? 0, v =>
            {
                thickness.PartSpacing = partBox.Checked ? v : null;
                MarkDirty();
            }, 4, 1000, 0.0625m);
            part.Enabled = partBox.Checked;
            partBox.CheckedChanged += (s, e) =>
            {
                part.Enabled = partBox.Checked;
                thickness.PartSpacing = partBox.Checked ? (double)part.Value : null;
                MarkDirty();
            };
            AddField(layout, ref row, "Part Spacing:", partBox);
            AddField(layout, ref row, $"Spacing ({LengthUnitSuffix(null)}):", part);

            var edge = thickness.EdgeSpacing;
            var edgeBox = new CheckBox
            {
                Text = "Use for this thickness",
                AutoSize = true,
                Checked = edge != null,
            };
            var sides = new NumericUpDown[4];
            void StoreEdge()
            {
                thickness.EdgeSpacing = edgeBox.Checked
                    ? new EdgeSpacingConfig
                    {
                        Left = (double)sides[0].Value,
                        Bottom = (double)sides[1].Value,
                        Right = (double)sides[2].Value,
                        Top = (double)sides[3].Value,
                    }
                    : null;
                MarkDirty();
            }
            AddField(layout, ref row, "Edge Spacing:", edgeBox);
            var values = new[] { edge?.Left ?? 0, edge?.Bottom ?? 0, edge?.Right ?? 0, edge?.Top ?? 0 };
            var labels = new[] { "Left", "Bottom", "Right", "Top" }
                .Select(side => $"{side} ({LengthUnitSuffix(null)}):").ToArray();
            for (var i = 0; i < sides.Length; i++)
            {
                sides[i] = CreateNumericBox(values[i], _ => StoreEdge(), 4, 1000, 0.0625m);
                sides[i].Enabled = edgeBox.Checked;
                AddField(layout, ref row, labels[i], sides[i]);
            }
            edgeBox.CheckedChanged += (s, e) =>
            {
                foreach (var side in sides)
                    side.Enabled = edgeBox.Checked;
                StoreEdge();
            };

            var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10) };
            panel.Controls.Add(layout);
            return panel;
        }

        private Control BuildOutsideCutsTab(ThicknessConfig thickness)
        {
            var editor = CreateLeadsEditor(CNC.CuttingStrategy.ContourType.External);
            // Clean Hole is for holes only, so outside cuts do not offer it.
            editor.AllowCleanHole = false;
            ShowLeads(editor, thickness, thickness.LeadIn, thickness.LeadOut);
            editor.LeadInChanged += (s, e) =>
            {
                thickness.LeadIn = MachineCuttingDefaults.ToConfig(editor.LeadIn, thickness.LeadIn);
                LeadsEdited(editor, thickness);
            };
            editor.LeadOutChanged += (s, e) =>
            {
                thickness.LeadOut = MachineCuttingDefaults.ToConfig(editor.LeadOut, thickness.LeadOut);
                LeadsEdited(editor, thickness);
            };
            editor.VisibleChanged += (s, e) =>
            {
                if (editor.Visible)
                    ShowLeads(editor, thickness, thickness.LeadIn, thickness.LeadOut);
            };

            var page = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
            page.Controls.Add(editor);
            page.Controls.Add(CreateTabNote("Part perimeters. Inside cuts use these too unless given their own."));
            return page;
        }

        // Inside cuts (cutouts and holes) follow the outside cuts until they get leads of their
        // own, which start as a copy of the outside ones.
        private Control BuildInsideCutsTab(ThicknessConfig thickness)
        {
            var editor = CreateLeadsEditor(CNC.CuttingStrategy.ContourType.Internal);
            var sameBox = new CheckBox
            {
                Text = "Same as outside cuts",
                AutoSize = true,
                Dock = DockStyle.Top,
                Padding = new Padding(10, 0, 0, 0),
                Checked = thickness.InsideLeadIn == null && thickness.InsideLeadOut == null,
            };

            void Show()
            {
                ShowLeads(editor, thickness, thickness.InsideLeadIn ?? thickness.LeadIn,
                    thickness.InsideLeadOut ?? thickness.LeadOut);
                editor.FieldsEnabled = !sameBox.Checked;
            }

            sameBox.CheckedChanged += (s, e) =>
            {
                thickness.InsideLeadIn = sameBox.Checked ? null : Copy(thickness.LeadIn);
                thickness.InsideLeadOut = sameBox.Checked ? null : Copy(thickness.LeadOut);
                MarkDirty();
                Show();
            };
            editor.LeadInChanged += (s, e) =>
            {
                thickness.InsideLeadIn = MachineCuttingDefaults.ToConfig(editor.LeadIn, thickness.InsideLeadIn);
                LeadsEdited(editor, thickness);
            };
            editor.LeadOutChanged += (s, e) =>
            {
                thickness.InsideLeadOut = MachineCuttingDefaults.ToConfig(editor.LeadOut, thickness.InsideLeadOut);
                LeadsEdited(editor, thickness);
            };
            // Shown again on each visit, so following the outside cuts shows their current values.
            editor.VisibleChanged += (s, e) =>
            {
                if (editor.Visible)
                    Show();
            };
            Show();

            var page = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
            page.Controls.Add(editor);
            page.Controls.Add(sameBox);
            page.Controls.Add(CreateTabNote("Cutouts and holes, full circles included."));
            return page;
        }

        // Lead-in angle rounding, tabs and pierce for this thickness; unchecked, nests in it take
        // the cutting settings last used on each PC. The Cutting Parameters dialog saves here too.
        private Control BuildTabsPierceTab(ThicknessConfig thickness)
        {
            var useBox = new CheckBox
            {
                Text = "Use for this thickness",
                AutoSize = true,
                Dock = DockStyle.Top,
                Padding = new Padding(10, 4, 0, 0),
                Checked = thickness.Cutting != null,
            };
            var panel = new Controls.CuttingPanel(showLeads: false)
            {
                Dock = DockStyle.Fill,
                Enabled = useBox.Checked,
                LengthUnits = _currentMachine?.Units == UnitSystem.Millimeters ? Units.Millimeters : Units.Inches,
            };
            panel.LoadFromParameters(MachineCuttingDefaults.CuttingOf(thickness.Cutting,
                _currentMachine?.Units ?? UnitSystem.Inches));
            panel.ParametersChanged += (s, e) =>
            {
                if (!useBox.Checked)
                    return;
                thickness.Cutting = MachineCuttingDefaults.ToCuttingConfig(panel.BuildParameters(), thickness.Cutting);
                MarkDirty();
            };
            // Unchecking clears the settings; checking again restores the fields this build does
            // not know (from a newer or older OpenNest), so a toggle alone never erases them.
            var cleared = thickness.Cutting;
            useBox.CheckedChanged += (s, e) =>
            {
                panel.Enabled = useBox.Checked;
                if (useBox.Checked)
                {
                    thickness.Cutting = MachineCuttingDefaults.ToCuttingConfig(
                        panel.BuildParameters(), thickness.Cutting ?? cleared);
                }
                else
                {
                    cleared = thickness.Cutting;
                    thickness.Cutting = null;
                }
                MarkDirty();
            };

            var page = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
            page.Controls.Add(panel);
            page.Controls.Add(useBox);
            page.Controls.Add(CreateTabNote(
                $"Lengths in {LengthUnitSuffix(null)}. Unchecked, nests in this thickness use the cutting settings last used on each PC."));
            return page;
        }

        // Feeds and pierce time for cut-time estimates. A blank box is not set: estimates take
        // that value from each PC's cut-time settings, and clearing every box stores no process.
        private Control BuildProcessTab(ThicknessConfig thickness)
        {
            var layout = CreateDetailLayout();
            var row = 0;
            var rate = RateUnitSuffix();

            void Store(Action<ProcessConfig> set)
            {
                var process = thickness.Process ?? new ProcessConfig();
                set(process);
                thickness.Process = process.IsEmpty ? null : process;
                MarkDirty();
            }

            var process = thickness.Process;
            AddField(layout, ref row, "Feed:",
                CreateOptionalNumber(process?.Feedrate, rate, RateRange, v => Store(p => p.Feedrate = v)));
            AddField(layout, ref row, "Hole feed:",
                CreateOptionalNumber(process?.HoleFeedrate, rate, RateRange, v => Store(p => p.HoleFeedrate = v)));
            AddField(layout, ref row, "Etch feed:",
                CreateOptionalNumber(process?.EtchFeedrate, rate, RateRange, v => Store(p => p.EtchFeedrate = v)));
            AddField(layout, ref row, "Pierce time:",
                CreateOptionalNumber(process?.PierceSeconds, "s", PierceRange, v => Store(p => p.PierceSeconds = v)));

            var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10) };
            panel.Controls.Add(layout);
            panel.Controls.Add(CreateTabNote(
                $"Cut-time estimates for this thickness. Feeds in {rate}, from {CutTimeEntry.MinimumRate} to "
                + $"{CutTimeEntry.MaximumRate}; pierce up to {CutTimeEntry.ProcessMaximumPierce} s. A blank box uses "
                + "the cut-time settings on each PC; a blank hole or etch feed uses the feed."));
            return panel;
        }

        // The lens, nozzle and gas profiles a nest in this thickness picks between (Nest > Edit or
        // the status bar), the first the default. A refused cell keeps its text, marked with the
        // reason, while the profile keeps its last valid value.
        private Control BuildProfilesTab(ThicknessConfig thickness)
        {
            var columns = Enum.GetValues<CutProfileTable.Column>();
            var grid = OpenNest.Controls.GridStyle.Apply(new DataGridView
            {
                Name = "profilesGrid",
                Dock = DockStyle.Fill,
                AllowUserToAddRows = true,
                AllowUserToDeleteRows = true,
                RowHeadersWidth = 28,
            });
            foreach (var column in columns)
            {
                grid.Columns.Add(new DataGridViewTextBoxColumn
                {
                    Name = column.ToString(),
                    HeaderText = CutProfileTable.Header(
                        column, LengthUnitSuffix(null), RateUnitSuffix()),
                    Tag = column,
                    ReadOnly = CutProfileTable.IsReadOnly(column),
                    Width = 80,
                    SortMode = DataGridViewColumnSortMode.NotSortable,
                });
            }
            var problem = new Label
            {
                Name = "profilesProblem",
                Dock = DockStyle.Bottom,
                AutoSize = true,
                ForeColor = Color.DarkRed,
                Padding = new Padding(0, 4, 0, 0),
            };

            List<CutProfileConfig> Rows() => grid.Rows.Cast<DataGridViewRow>()
                .Select(row => row.Tag as CutProfileConfig)
                .Where(profile => profile != null)
                .ToList();

            var loading = false;

            void LoadRows()
            {
                loading = true;
                grid.Rows.Clear();
                foreach (var profile in thickness.Profiles ?? [])
                {
                    var cells = columns.Select(c => (object)CutProfileTable.Text(profile, c)).ToArray();
                    var index = grid.Rows.Add(cells);
                    grid.Rows[index].Tag = profile;
                }
                loading = false;
                problem.Text = CutProfileTable.Problem(Rows()) ?? "";
            }

            void Store()
            {
                var rows = Rows();
                thickness.Profiles = CutProfileTable.ToStore(rows);
                problem.Text = CutProfileTable.Problem(rows) ?? "";
                MarkDirty();
            }

            void Move(int step)
            {
                var rows = Rows();
                var index = grid.CurrentCell?.RowIndex ?? -1;
                var target = index + step;
                if (index < 0 || index >= rows.Count || target < 0 || target >= rows.Count)
                    return;
                var column = grid.CurrentCell.ColumnIndex;
                (rows[index], rows[target]) = (rows[target], rows[index]);
                thickness.Profiles = rows;
                LoadRows();
                grid.CurrentCell = grid.Rows[target].Cells[column];
                Store();
            }

            LoadRows();
            grid.CellValueChanged += (s, e) =>
            {
                if (loading || e.RowIndex < 0 || grid.Rows[e.RowIndex].IsNewRow)
                    return;
                var row = grid.Rows[e.RowIndex];
                var profile = row.Tag as CutProfileConfig ?? new CutProfileConfig();
                row.Tag = profile;
                var cell = row.Cells[e.ColumnIndex];
                var column = (CutProfileTable.Column)grid.Columns[e.ColumnIndex].Tag;
                cell.ErrorText = CutProfileTable.Set(profile, column, cell.Value?.ToString()) ?? "";
                // A refused value leaves the profile as it was, so there is nothing to save.
                if (cell.ErrorText.Length == 0)
                    Store();
            };
            // Deleting a row, or cancelling a new one with Esc, removes its profile too.
            grid.RowsRemoved += (s, e) =>
            {
                if (!loading && (thickness.Profiles?.Count ?? 0) != Rows().Count)
                    Store();
            };

            var buttons = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                AutoSize = true,
                Padding = new Padding(0, 6, 0, 0),
            };
            var up = new Button { Name = "profileUp", Text = "Move Up", AutoSize = true };
            var down = new Button { Name = "profileDown", Text = "Move Down", AutoSize = true };
            var leads = new Button { Name = "profileLeads", Text = "Leads...", AutoSize = true };
            up.Click += (s, e) => Move(-1);
            down.Click += (s, e) => Move(1);
            leads.Click += (s, e) =>
            {
                if (grid.CurrentRow?.Tag is not CutProfileConfig profile || !EditProfileLeads(profile, thickness))
                    return;
                loading = true;
                grid.CurrentRow.Cells[nameof(CutProfileTable.Column.Leads)].Value =
                    CutProfileTable.Text(profile, CutProfileTable.Column.Leads);
                loading = false;
                Store();
            };
            buttons.Controls.Add(up);
            buttons.Controls.Add(down);
            buttons.Controls.Add(leads);

            var page = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10) };
            page.Controls.Add(grid);
            page.Controls.Add(problem);
            page.Controls.Add(buttons);
            page.Controls.Add(CreateTabNote(
                "Ways to cut this thickness on a laser. Nests pick one in Nest > Edit or the status "
                + "bar; the first row is the default. Its gas picks the library and the program "
                + "notes the lens and nozzle to load. A blank number uses this thickness's own value, and "
                + "blank leads use its lead-ins and lead-outs."));
            return page;
        }

        // The leads of one cut profile, edited on a copy; false when cancelled.
        private bool EditProfileLeads(CutProfileConfig profile, ThicknessConfig thickness)
        {
            using var dialog = CreateProfileLeadsDialog(profile, thickness, out var editedLeads);
            var wasDirty = _dirty;
            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                // The lead editors mark the machine changed, but a cancelled copy changed nothing.
                _dirty = wasDirty;
                return false;
            }
            CutProfileTable.SetLeads(profile, editedLeads());
            return true;
        }

        /// <summary>
        /// The dialog for a cut profile's leads. <paramref name="editedLeads"/> gives what it holds:
        /// null while the profile uses the thickness's.
        /// </summary>
        internal Form CreateProfileLeadsDialog(CutProfileConfig profile, ThicknessConfig thickness,
            out Func<ThicknessConfig> editedLeads)
        {
            var edited = CutProfileTable.LeadsForEditing(profile, thickness);
            var dialog = new Form
            {
                Text = $"Leads of {(profile.Key.Length == 0 ? "this profile" : profile.Key)}",
                MinimizeBox = false,
                ShowInTaskbar = false,
                StartPosition = FormStartPosition.CenterParent,
                ClientSize = new Size(760, 560),
                Font = Font,
            };
            var sameBox = new CheckBox
            {
                Name = "profileLeadsSame",
                Text = "Same as this thickness",
                AutoSize = true,
                Dock = DockStyle.Top,
                Padding = new Padding(10, 8, 0, 4),
                Checked = profile.Leads == null,
            };
            var tabs = new TabControl { Dock = DockStyle.Fill, Enabled = !sameBox.Checked };
            var outside = new TabPage("Outside Cuts");
            outside.Controls.Add(BuildOutsideCutsTab(edited));
            var inside = new TabPage("Inside Cuts");
            inside.Controls.Add(BuildInsideCutsTab(edited));
            tabs.TabPages.Add(outside);
            tabs.TabPages.Add(inside);
            sameBox.CheckedChanged += (s, e) => tabs.Enabled = !sameBox.Checked;

            var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Size = new Size(80, 28) };
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Size = new Size(80, 28) };
            var buttons = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true,
                Padding = new Padding(8),
            };
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(ok);
            dialog.Controls.Add(tabs);
            dialog.Controls.Add(sameBox);
            dialog.Controls.Add(buttons);
            dialog.AcceptButton = ok;
            dialog.CancelButton = cancel;
            editedLeads = () => sameBox.Checked ? null : edited;
            return dialog;
        }

        // The values the cut-time boxes take (CutTimeEntry), which CutTimeProcess clamps to as well.
        private static readonly (double Minimum, double Maximum) RateRange =
            ((double)CutTimeEntry.MinimumRate, (double)CutTimeEntry.MaximumRate);
        private static readonly (double Minimum, double Maximum) PierceRange = (0, (double)CutTimeEntry.ProcessMaximumPierce);

        // A number box that may be left blank (null). Text that is not a valid value in range is
        // shown in red and stores nothing, so the last valid value stays until it is fixed.
        private static Control CreateOptionalNumber(double? value, string suffix, (double Minimum, double Maximum) range,
            Action<double?> setter)
        {
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Anchor = AnchorStyles.Left };
            var box = new TextBox
            {
                Width = NumericWidth,
                Text = value?.ToString(CultureInfo.CurrentCulture) ?? "",
                PlaceholderText = "Not set",
            };
            box.TextChanged += (s, e) =>
            {
                var text = box.Text.Trim();
                if (text.Length == 0)
                {
                    box.ForeColor = SystemColors.WindowText;
                    setter(null);
                    return;
                }
                var valid = double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var number)
                    && double.IsFinite(number)
                    && number >= range.Minimum
                    && number <= range.Maximum;
                box.ForeColor = valid ? SystemColors.WindowText : Color.Red;
                if (valid)
                    setter(number);
            };
            row.Controls.Add(box);
            row.Controls.Add(new Label
            {
                AutoSize = true,
                Margin = new Padding(6, 6, 0, 0),
                Text = suffix,
            });
            return row;
        }

        // Copies the selected thickness's tabs and pierce (or their absence) to other thicknesses
        // of this machine, so a rule such as "tabs only up to 0.25 in" takes a few clicks.
        private void CopyCuttingSettings_Click(object sender, EventArgs e)
        {
            if (_tree.SelectedNode?.Tag is not ThicknessConfig source || _currentMachine is null)
                return;

            var targets = _currentMachine.Materials
                .SelectMany(m => m.Thicknesses.Where(t => !ReferenceEquals(t, source)).Select(t => (Material: m, Thickness: t)))
                .OrderBy(x => x.Material.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(x => x.Material.Grade, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(x => x.Thickness.Value)
                .ToList();
            if (targets.Count == 0)
                return;

            using var dialog = new Form
            {
                Text = $"Copy Tabs & Pierce of {ThicknessLabel(source)}",
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false,
                ShowInTaskbar = false,
                StartPosition = FormStartPosition.CenterParent,
                ClientSize = new Size(420, 420),
            };
            var list = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false };
            foreach (var (material, thickness) in targets)
                list.Items.Add($"{GradeLabelOf(material)} · {ThicknessLabel(thickness)}");

            void Select(Func<ThicknessConfig, bool> pick)
            {
                for (var i = 0; i < targets.Count; i++)
                    list.SetItemChecked(i, pick(targets[i].Thickness));
            }

            var pickers = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(4) };
            pickers.Controls.Add(new Label
            {
                Text = $"{(source.Cutting == null ? "No tabs & pierce of its own" : "Its tabs & pierce")} to:",
                AutoSize = true,
                UseMnemonic = false,
                Margin = new Padding(3, 8, 6, 0),
            });
            foreach (var (text, pick) in new (string, Func<ThicknessConfig, bool>)[]
            {
                ("Thinner", t => t.Value < source.Value),
                ("Thicker", t => t.Value > source.Value),
                ("All", _ => true),
                ("None", _ => false),
            })
            {
                var button = new Button { Text = text, AutoSize = true };
                button.Click += (s2, e2) => Select(pick);
                pickers.Controls.Add(button);
            }

            var ok = new Button { Text = "Copy", DialogResult = DialogResult.OK, Size = new Size(80, 28) };
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Size = new Size(80, 28) };
            var buttons = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true,
                Padding = new Padding(8),
            };
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(ok);
            dialog.Controls.Add(list);
            dialog.Controls.Add(pickers);
            dialog.Controls.Add(buttons);
            dialog.AcceptButton = ok;
            dialog.CancelButton = cancel;

            if (dialog.ShowDialog(this) != DialogResult.OK || list.CheckedIndices.Count == 0)
                return;
            foreach (int index in list.CheckedIndices)
                targets[index].Thickness.Cutting = CopyCutting(source.Cutting);
            MarkDirty();
        }

        internal static ThicknessCuttingConfig CopyCutting(ThicknessCuttingConfig cutting)
        {
            if (cutting == null)
                return null;
            var copy = MachineCuttingDefaults.ToCuttingConfig(MachineCuttingDefaults.CuttingOf(cutting), cutting);
            // Unset stays unset: it means 12 in, whatever the machine's units.
            copy.LongRapidRaiseDistance = cutting.LongRapidRaiseDistance;
            return copy;
        }

        // The machine holds no arc sweep (leads are half circles) and takes a clean hole's kerf
        // from the thickness; Line + Line is never applied from it, so it is not offered.
        private Controls.LeadsEditor CreateLeadsEditor(CNC.CuttingStrategy.ContourType emphasis)
        {
            return new Controls.LeadsEditor
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(10, 0, 10, 10),
                Emphasis = emphasis,
                AllowLineLine = false,
                ShowArcSweep = false,
                ShowCleanHoleKerf = false,
                LengthUnit = LengthUnitSuffix(null),
            };
        }

        private static void ShowLeads(Controls.LeadsEditor editor, ThicknessConfig thickness, LeadConfig leadIn, LeadConfig leadOut)
        {
            editor.LeadIn = MachineCuttingDefaults.LeadInOf(leadIn, thickness.Kerf) ?? new CNC.CuttingStrategy.NoLeadIn();
            editor.LeadOut = MachineCuttingDefaults.LeadOutOf(leadOut);
            editor.PreviewParameters = MachineCuttingDefaults.LeadsOf(thickness);
        }

        private void LeadsEdited(Controls.LeadsEditor editor, ThicknessConfig thickness)
        {
            editor.PreviewParameters = MachineCuttingDefaults.LeadsOf(thickness);
            MarkDirty();
        }

        private static LeadConfig Copy(LeadConfig lead) =>
            new()
            {
                Type = lead.Type,
                Length = lead.Length,
                Angle = lead.Angle,
                Radius = lead.Radius,
                FeedPercent = lead.FeedPercent,
            };

        private static Label CreateTabNote(string text) =>
            new()
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                MaximumSize = new Size(560, 0),
                ForeColor = SystemColors.GrayText,
                Padding = new Padding(10, 8, 0, 6),
                Text = text,
            };

        private Control BuildCutOffTab(CutOffConfig cutOff)
        {
            var layout = CreateDetailLayout();
            var row = 0;

            AddField(
                layout,
                ref row,
                "Part Clearance:",
                CreateLabeledNumeric(
                    cutOff.PartClearance,
                    v =>
                    {
                        cutOff.PartClearance = v;
                        MarkDirty();
                    },
                    4,
                    LengthUnitSuffix,
                    10,
                    0.001m
                )
            );
            AddField(
                layout,
                ref row,
                "Overtravel:",
                CreateLabeledNumeric(
                    cutOff.Overtravel,
                    v =>
                    {
                        cutOff.Overtravel = v;
                        MarkDirty();
                    },
                    4,
                    LengthUnitSuffix,
                    10,
                    0.001m
                )
            );
            AddField(
                layout,
                ref row,
                "Min Segment:",
                CreateLabeledNumeric(
                    cutOff.MinSegmentLength,
                    v =>
                    {
                        cutOff.MinSegmentLength = v;
                        MarkDirty();
                    },
                    4,
                    LengthUnitSuffix,
                    50,
                    0.001m
                )
            );
            AddField(
                layout,
                ref row,
                "Direction:",
                CreateDropdown(
                    cutOff.Direction,
                    CutOffDirectionOptions,
                    v =>
                    {
                        cutOff.Direction = v;
                        MarkDirty();
                    }
                )
            );

            var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10) };
            panel.Controls.Add(layout);
            return panel;
        }

        private Control BuildPlateSizesTab(ThicknessConfig thickness)
        {
            var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10) };

            var list = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true };

            void RefreshList()
            {
                list.Items.Clear();
                foreach (var entry in PlateSizes.All)
                    list.Items.Add(entry.Label, thickness.PlateSizes.Contains(entry.Label));
                foreach (var custom in thickness.PlateSizes.Where(s =>
                    !PlateSizes.All.Any(e => string.Equals(e.Label, s, StringComparison.OrdinalIgnoreCase))
                ))
                    list.Items.Add(custom, true);
            }

            RefreshList();

            list.ItemCheck += (s, e) =>
            {
                BeginInvoke(() =>
                {
                    thickness.PlateSizes = list
                        .CheckedItems.Cast<object>()
                        .Select(i => i.ToString())
                        .ToList();
                    MarkDirty();
                });
            };

            var addPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                AutoSize = true,
                Padding = new Padding(0, 6, 0, 0),
            };
            var customBox = new TextBox { Width = 120, PlaceholderText = "e.g. 50x100" };
            var addButton = new Button { Text = "Add Custom Size", AutoSize = true };
            addButton.Click += (s, e) =>
            {
                var label = customBox.Text.Trim();
                if (label.Length == 0)
                    return;
                if (!thickness.PlateSizes.Contains(label, StringComparer.OrdinalIgnoreCase))
                {
                    thickness.PlateSizes.Add(label);
                    MarkDirty();
                    RefreshList();
                }
                customBox.Clear();
            };
            addPanel.Controls.Add(customBox);
            addPanel.Controls.Add(addButton);

            panel.Controls.Add(list);
            panel.Controls.Add(addPanel);
            return panel;
        }

        /// <summary>
        /// The standard gauge or plate fraction <paramref name="value"/> (in the machine's units)
        /// matches, such as "16 ga" or "1/4\"", or empty when it matches none.
        /// </summary>
        private string StandardThicknessName(double value) =>
            StandardThicknessName(value, _currentMachine?.Units ?? UnitSystem.Inches);

        private static string StandardThicknessName(double value, UnitSystem units) =>
            StandardThicknesses.Find(
                value,
                units == UnitSystem.Millimeters ? Units.Millimeters : Units.Inches
            )?.Name ?? "";

        /// <summary>
        /// Names every unnamed thickness of <paramref name="machine"/> that matches a standard
        /// gauge or plate fraction; true when it named any.
        /// </summary>
        internal static bool FillBlankThicknessNames(MachineConfig machine)
        {
            var filled = false;
            foreach (var thickness in machine.Materials.SelectMany(m => m.Thicknesses))
            {
                if (!string.IsNullOrWhiteSpace(thickness.Name))
                    continue;
                var name = StandardThicknessName(thickness.Value, machine.Units);
                if (name.Length == 0)
                    continue;
                thickness.Name = name;
                filled = true;
            }
            return filled;
        }

        private string LengthUnitSuffix(object _) =>
            _currentMachine?.Units == UnitSystem.Millimeters ? "mm" : "in";

        // Feeds follow the units cut-time estimates take them in: inches per minute, or
        // millimeters per second on a metric machine.
        private string RateUnitSuffix() =>
            _currentMachine?.Units == UnitSystem.Millimeters ? "mm/s" : "in/min";

        private static GroupBox CreateGroup(string title) =>
            new()
            {
                Text = title,
                Dock = DockStyle.Top,
                AutoSize = true,
                Padding = new Padding(10, 16, 10, 10),
            };

        private static void RememberTab(TabControl tabs, string lastTab, Action<string> store)
        {
            var page = tabs.TabPages.Cast<TabPage>().FirstOrDefault(p => p.Text == lastTab);
            if (page is not null)
                tabs.SelectedTab = page;
            tabs.SelectedIndexChanged += (s, e) => store(tabs.SelectedTab?.Text);
        }

        private static TableLayoutPanel CreateDetailLayout()
        {
            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                ColumnCount = 2,
                Padding = new Padding(4),
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            return layout;
        }

        private static void AddField(
            TableLayoutPanel layout,
            ref int row,
            string label,
            Control control
        )
        {
            layout.RowCount = row + 1;
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(
                new Label
                {
                    Text = label,
                    AutoSize = true,
                    Anchor = AnchorStyles.Left,
                    Margin = new Padding(0, 8, 10, 0),
                },
                0,
                row
            );
            control.Anchor = AnchorStyles.Left;
            control.Margin = new Padding(0, 4, 0, 4);
            layout.Controls.Add(control, 1, row);
            row++;
        }

        private const int InputWidth = 180;
        private const int NumericWidth = 90;

        private static TextBox CreateTextBox(string value, Action<string> setter)
        {
            var textBox = new TextBox { Text = value, Width = InputWidth };
            textBox.TextChanged += (s, e) => setter(textBox.Text);
            return textBox;
        }

        private static ComboBox CreateDropdown(
            string value,
            IReadOnlyList<string> options,
            Action<string> setter,
            bool allowCustom = false
        )
        {
            var combo = new ComboBox
            {
                DropDownStyle = allowCustom ? ComboBoxStyle.DropDown : ComboBoxStyle.DropDownList,
                Width = InputWidth,
            };
            combo.Items.AddRange(options.Cast<object>().ToArray());
            combo.Text = value;
            if (!allowCustom && !options.Contains(value) && options.Count > 0)
                combo.SelectedItem = options[0];
            combo.SelectedIndexChanged += (s, e) => setter(combo.Text);
            combo.TextChanged += (s, e) => setter(combo.Text);
            return combo;
        }

        private static NumericUpDown CreateNumericBox(
            double value,
            Action<double> setter,
            int decimals,
            decimal max,
            decimal increment,
            decimal min = 0
        )
        {
            var numeric = new NumericUpDown
            {
                DecimalPlaces = decimals,
                Minimum = min,
                Maximum = max,
                Increment = increment,
                Value = System.Math.Clamp((decimal)value, min, max),
                Width = NumericWidth,
            };
            numeric.ValueChanged += (s, e) => setter((double)numeric.Value);
            return numeric;
        }

        // Unchecked keeps each sheet's bottom edge spacing (a null clearance), as before clamps
        // had their own.
        private Control CreateClampClearance(double? clearance, Action<Action<MachineClamps>> set)
        {
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Anchor = AnchorStyles.Left };
            var ownBox = new CheckBox
            {
                Text = "Own clearance from parts",
                AutoSize = true,
                Checked = clearance.HasValue,
                Margin = new Padding(0, 5, 6, 0),
            };
            var numeric = CreateNumericBox(clearance ?? 0, v => set(c => c.Clearance = ownBox.Checked ? v : null),
                4, 1000, 0.0625m);
            numeric.Enabled = ownBox.Checked;
            ownBox.CheckedChanged += (s, e) =>
            {
                numeric.Enabled = ownBox.Checked;
                set(c => c.Clearance = ownBox.Checked ? (double)numeric.Value : null);
            };
            row.Controls.Add(ownBox);
            row.Controls.Add(numeric);
            row.Controls.Add(new Label
            {
                AutoSize = true,
                Margin = new Padding(6, 6, 0, 0),
                Text = LengthUnitSuffix(null),
            });
            return row;
        }

        private Control CreateLabeledNumeric(
            double value,
            Action<double> setter,
            int decimals,
            Func<object, string> suffix,
            decimal max,
            decimal increment,
            decimal min = 0
        )
        {
            var row = new TableLayoutPanel
            {
                AutoSize = true,
                ColumnCount = 2,
                Anchor = AnchorStyles.Left,
            };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var numeric = CreateNumericBox(value, setter, decimals, max, increment, min);

            var suffixLabel = new Label
            {
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(6, 6, 0, 0),
                Text = suffix(null),
            };

            row.Controls.Add(numeric, 0, 0);
            row.Controls.Add(suffixLabel, 1, 0);
            return row;
        }

        private static ComboBox CreateEnumCombo<T>(T currentValue, Action<T> setter)
            where T : struct, Enum
        {
            var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = InputWidth };
            combo.Items.AddRange(Enum.GetNames<T>().Cast<object>().ToArray());
            combo.SelectedItem = currentValue.ToString();
            combo.SelectedIndexChanged += (s, e) =>
            {
                if (Enum.TryParse<T>(combo.SelectedItem?.ToString(), out var val))
                    setter(val);
            };
            return combo;
        }

        private void Save_Click(object sender, EventArgs e) => SaveAll();

        private void SaveAll()
        {
            try
            {
                foreach (var id in _pendingDeletes.ToList())
                {
                    _provider.DeleteMachine(id);
                    _pendingDeletes.Remove(id);
                }

                foreach (TreeNode machineNode in _tree.Nodes)
                {
                    if (machineNode.Tag is MachineConfig machine)
                        _provider.SaveMachine(machine);
                }
            }
            catch (IOException ex)
            {
                // Shared machines: the server is unreachable or someone else saved first.
                // Everything not yet saved stays pending.
                MessageBox.Show(
                    this,
                    "The machine configurations could not all be saved.\n\n" + ex.Message
                        + (ex is SharedSettingSaveConflictException
                            ? "\n\nClose this window without saving and open it again to see their changes."
                            : ""),
                    "Save",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error
                );
                return;
            }

            _dirty = false;
            MessageBox.Show(
                "Machine configurations saved.",
                "Saved",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information
            );
        }

        private void AddMachine_Click(object sender, EventArgs e)
        {
            var machine = new MachineConfig { Name = "New Machine" };
            var node = BuildMachineNode(machine);
            _tree.Nodes.Add(node);
            _tree.SelectedNode = node;
            MarkDirty();
        }

        private void CopyMachine_Click(object sender, EventArgs e) => CopyMachine();

        /// <summary>
        /// Adds a copy of the selected machine (every setting, as edited so far, under a new id and
        /// "(copy)" name) below it and selects it. Like Add Machine, it is saved with the others.
        /// </summary>
        internal TreeNode CopyMachine()
        {
            // A right-click leaves focus in the detail box: commit what is typed there first.
            ValidateChildren();
            if (_tree.SelectedNode?.Tag is not MachineConfig source)
                return null;

            var names = _tree.Nodes.Cast<TreeNode>()
                .Select(n => n.Tag)
                .OfType<MachineConfig>()
                .Select(m => m.Name);
            var copy = source.Copy(MachineConfig.CopyName(source.Name, names));
            var node = BuildMachineNode(copy);
            _tree.Nodes.Insert(_tree.SelectedNode.Index + 1, node);
            node.ExpandAll();
            _tree.SelectedNode = node;
            MarkDirty();
            return node;
        }

        private void RemoveMachine_Click(object sender, EventArgs e)
        {
            if (_tree.SelectedNode?.Tag is not MachineConfig machine)
                return;
            if (
                MessageBox.Show(
                    $"Delete machine '{machine.Name}'?",
                    "Confirm",
                    MessageBoxButtons.YesNo
                ) != DialogResult.Yes
            )
                return;

            _pendingDeletes.Add(machine.Id);
            _tree.Nodes.Remove(_tree.SelectedNode);
            MarkDirty();
        }

        private void AddMaterial_Click(object sender, EventArgs e)
        {
            if (_currentMachine is null || _currentMachineNode is null)
                return;

            var material = new MaterialConfig { Name = "New Material", Grade = "New Grade" };
            _currentMachine.Materials.Add(material);
            var groupNode = new TreeNode(material.Name) { Tag = material.Name };
            var gradeNode = BuildGradeNode(material);
            groupNode.Nodes.Add(gradeNode);
            _currentMachineNode.Nodes.Add(groupNode);
            _currentMachineNode.Expand();
            groupNode.Expand();
            _tree.SelectedNode = gradeNode;
            MarkDirty();
        }

        private void AddGrade_Click(object sender, EventArgs e)
        {
            if (_tree.SelectedNode?.Tag is not string groupName || _currentMachine is null)
                return;

            var groupNode = _tree.SelectedNode;
            var material = new MaterialConfig { Name = groupName, Grade = "New Grade" };
            _currentMachine.Materials.Add(material);
            var gradeNode = BuildGradeNode(material);
            groupNode.Nodes.Add(gradeNode);
            groupNode.Expand();
            _tree.SelectedNode = gradeNode;
            MarkDirty();
        }

        private void RemoveMaterial_Click(object sender, EventArgs e)
        {
            if (_tree.SelectedNode?.Tag is not string groupName || _currentMachine is null)
                return;
            if (
                MessageBox.Show(
                    $"Delete material '{groupName}' and all of its grades?",
                    "Confirm",
                    MessageBoxButtons.YesNo
                ) != DialogResult.Yes
            )
                return;

            var key = SharedListNames.Key(groupName);
            _currentMachine.Materials.RemoveAll(m => SharedListNames.Key(m.Name) == key);
            _tree.Nodes.Remove(_tree.SelectedNode);
            MarkDirty();
        }

        private void RemoveGrade_Click(object sender, EventArgs e)
        {
            if (_tree.SelectedNode?.Tag is not MaterialConfig material || _currentMachine is null)
                return;
            if (
                MessageBox.Show(
                    $"Delete grade '{GradeLabel(material)}'?",
                    "Confirm",
                    MessageBoxButtons.YesNo
                ) != DialogResult.Yes
            )
                return;

            _currentMachine.Materials.Remove(material);
            var gradeNode = _tree.SelectedNode;
            var groupNode = gradeNode.Parent;
            groupNode.Nodes.Remove(gradeNode);
            if (groupNode.Nodes.Count == 0)
                groupNode.Remove();
            MarkDirty();
        }

        private void RelocateGradeNode(TreeNode gradeNode, string newName)
        {
            var groupNode = gradeNode.Parent;
            if (groupNode is null || SharedListNames.Key(groupNode.Text) == SharedListNames.Key(newName))
                return;

            var machineNode = groupNode.Parent;
            if (machineNode is null)
                return;

            groupNode.Nodes.Remove(gradeNode);

            var targetKey = SharedListNames.Key(newName);
            var targetGroup = machineNode
                .Nodes.Cast<TreeNode>()
                .FirstOrDefault(n => SharedListNames.Key(n.Text) == targetKey);
            if (targetGroup is null)
            {
                targetGroup = new TreeNode(newName) { Tag = newName };
                machineNode.Nodes.Add(targetGroup);
            }
            targetGroup.Nodes.Add(gradeNode);
            targetGroup.Expand();

            if (groupNode.Nodes.Count == 0)
                groupNode.Remove();

            _tree.SelectedNode = gradeNode;
        }

        private void AddThickness_Click(object sender, EventArgs e)
        {
            if (_tree.SelectedNode?.Tag is not MaterialConfig material || _currentMachine is null)
                return;

            var materialNode = _tree.SelectedNode;
            var thickness = new ThicknessConfig { Value = 0.250 };
            thickness.Name = StandardThicknessName(thickness.Value);
            material.Thicknesses.Add(thickness);
            var node = BuildThicknessNode(thickness);
            materialNode.Nodes.Add(node);
            materialNode.Expand();
            _tree.SelectedNode = node;
            MarkDirty();
        }

        private void RemoveThickness_Click(object sender, EventArgs e)
        {
            if (_tree.SelectedNode?.Tag is not ThicknessConfig thickness)
                return;
            var material = _tree.SelectedNode.Parent?.Tag as MaterialConfig;
            if (material is null || _currentMachine is null)
                return;
            if (
                MessageBox.Show(
                    $"Delete thickness '{ThicknessLabel(thickness)}'?",
                    "Confirm",
                    MessageBoxButtons.YesNo
                ) != DialogResult.Yes
            )
                return;

            material.Thicknesses.Remove(thickness);
            _tree.Nodes.Remove(_tree.SelectedNode);
            MarkDirty();
        }

        private void Import_Click(object sender, EventArgs e)
        {
            using (
                var dialog = new OpenFileDialog
                {
                    Filter = "JSON files (*.json)|*.json",
                    Title = "Import Machine Configuration",
                }
            )
            {
                if (dialog.ShowDialog() != DialogResult.OK)
                    return;

                try
                {
                    var json = File.ReadAllText(dialog.FileName);
                    var options = new JsonSerializerOptions
                    {
                        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
                    };
                    var machine = JsonSerializer.Deserialize<MachineConfig>(json, options);
                    if (machine is null)
                        return;

                    machine.Id = Guid.NewGuid();
                    var node = BuildMachineNode(machine);
                    _tree.Nodes.Add(node);
                    _tree.SelectedNode = node;
                    MarkDirty();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        $"Failed to import: {ex.Message}",
                        "Error",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error
                    );
                }
            }
        }

        private void Export_Click(object sender, EventArgs e)
        {
            if (_currentMachine is null)
                return;

            using (
                var dialog = new SaveFileDialog
                {
                    Filter = "JSON files (*.json)|*.json",
                    FileName = $"{_currentMachine.Name}.json",
                    Title = "Export Machine Configuration",
                }
            )
            {
                if (dialog.ShowDialog() != DialogResult.OK)
                    return;

                try
                {
                    var options = new JsonSerializerOptions
                    {
                        WriteIndented = true,
                        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
                    };
                    var json = JsonSerializer.Serialize(_currentMachine, options);
                    File.WriteAllText(dialog.FileName, json);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        $"Failed to export: {ex.Message}",
                        "Error",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error
                    );
                }
            }
        }
    }
}
