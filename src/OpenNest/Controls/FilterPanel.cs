using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using OpenNest.Bending;
using OpenNest.Geometry;

namespace OpenNest.Controls
{
    public class FilterPanel : Panel
    {
        private readonly CollapsiblePanel layersPanel;
        private readonly CollapsiblePanel colorsPanel;
        private readonly CollapsiblePanel lineTypesPanel;
        private readonly CollapsiblePanel bendLinesPanel;

        private readonly CheckedListBox layersList;
        private readonly ListBox colorsList;
        private readonly CheckedListBox lineTypesList;
        private readonly ListBox bendLinesList;
        private readonly Button bendAddButton;
        private readonly ListActionBar bendActions;
        private readonly ComboBox bendFinderBox;
        private readonly CollapsiblePanel breakoffsPanel;
        private readonly ListBox breakoffsList;
        private readonly Button breakoffAddButton;
        private readonly ListActionBar breakoffActions;
        private bool loadingBreakoffs;
        private readonly CollapsiblePanel cutoutsPanel;
        private readonly ListBox cutoutsList;
        private readonly Button cutoutAddButton;
        private readonly ListActionBar cutoutActions;
        private bool loadingCutouts;
        private readonly CollapsiblePanel dimensionsPanel;
        private readonly ListBox dimensionsList;
        private readonly ListActionBar dimensionActions;
        private readonly ToolTip tips = new();
        private bool loadingDimensions;

        private List<Entity> currentEntities;
        private List<Bend> currentBends;

        public event EventHandler FilterChanged;
        public event EventHandler<int> BendLineSelected;
        public event EventHandler<int> BendLineRemoved;
        public event EventHandler<int> BendLineEdited;
        public event EventHandler AddBendLineClicked;
        public event EventHandler<int> BreakoffSelected;
        public event EventHandler<int> BreakoffEdited;
        public event EventHandler<int> BreakoffRemoved;
        public event EventHandler<int> BreakoffFlipped;
        public event EventHandler AddBreakoffClicked;
        public event EventHandler<int> TabbedCutoutSelected;
        public event EventHandler<int> TabbedCutoutEdited;
        public event EventHandler<int> TabbedCutoutRemoved;
        public event EventHandler AddTabbedCutoutClicked;
        public event EventHandler<int> DimensionSelected;
        public event EventHandler<int> DimensionRemoved;
        public event EventHandler AddDimensionsClicked;

        public FilterPanel()
        {
            AutoScroll = true;
            BackColor = Color.White;

            // Breakoffs
            breakoffsPanel = new CollapsiblePanel
            {
                HeaderText = "Breakoffs (0)",
                Dock = DockStyle.Top,
                ExpandedHeight = 118,
                IsExpanded = false,
            };
            breakoffsList = new ListBox
            {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                Font = new Font("Segoe UI", 9f),
            };
            breakoffsList.SelectedIndexChanged += (s, e) =>
            {
                if (!loadingBreakoffs)
                    BreakoffSelected?.Invoke(this, breakoffsList.SelectedIndex);
            };
            breakoffsList.DoubleClick += (s, e) =>
            {
                if (breakoffsList.SelectedIndex >= 0)
                    BreakoffEdited?.Invoke(this, breakoffsList.SelectedIndex);
            };

            breakoffAddButton = AddHeaderButton(breakoffsPanel, "btnAddBreakoff", "Add Breakoff",
                "Click the line that joins the part to its scrap");
            breakoffAddButton.Click += (s, e) => AddBreakoffClicked?.Invoke(this, EventArgs.Empty);
            breakoffActions = new ListActionBar(breakoffsList);
            breakoffActions.AddRowAction("Edit", "btnEditBreakoff",
                i => BreakoffEdited?.Invoke(this, i));
            breakoffActions.AddRowAction("Flip", "btnFlipBreakoff",
                i => BreakoffFlipped?.Invoke(this, i));
            breakoffActions.AddRowAction("Remove", "btnRemoveBreakoff",
                i => BreakoffRemoved?.Invoke(this, i));

            breakoffsPanel.ContentPanel.Controls.Add(breakoffsList);
            breakoffsPanel.ContentPanel.Controls.Add(breakoffActions);

            // Tabbed cutouts
            cutoutsPanel = new CollapsiblePanel
            {
                HeaderText = "Tabbed Cutouts (0)",
                Dock = DockStyle.Top,
                ExpandedHeight = 118,
                IsExpanded = false,
            };
            cutoutsList = new ListBox
            {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                Font = new Font("Segoe UI", 9f),
            };
            cutoutsList.SelectedIndexChanged += (s, e) =>
            {
                if (!loadingCutouts)
                    TabbedCutoutSelected?.Invoke(this, cutoutsList.SelectedIndex);
            };
            cutoutsList.DoubleClick += (s, e) =>
            {
                if (cutoutsList.SelectedIndex >= 0)
                    TabbedCutoutEdited?.Invoke(this, cutoutsList.SelectedIndex);
            };

            cutoutAddButton = AddHeaderButton(cutoutsPanel, "btnAddTabbedCutout",
                "Add Tabbed Cutout", "Click a circle or an outline inside the part");
            cutoutAddButton.Click += (s, e) =>
                AddTabbedCutoutClicked?.Invoke(this, EventArgs.Empty);
            cutoutActions = new ListActionBar(cutoutsList);
            cutoutActions.AddRowAction("Edit", "btnEditTabbedCutout",
                i => TabbedCutoutEdited?.Invoke(this, i));
            cutoutActions.AddRowAction("Remove", "btnRemoveTabbedCutout",
                i => TabbedCutoutRemoved?.Invoke(this, i));

            cutoutsPanel.ContentPanel.Controls.Add(cutoutsList);
            cutoutsPanel.ContentPanel.Controls.Add(cutoutActions);

            // Dimensions
            dimensionsPanel = new CollapsiblePanel
            {
                HeaderText = "Dimensions (0)",
                Dock = DockStyle.Top,
                ExpandedHeight = DimensionsMinimumHeight,
                IsExpanded = false,
            };
            dimensionsList = new ListBox
            {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                Font = new Font("Segoe UI", 9f),
            };
            dimensionsList.SelectedIndexChanged += (s, e) =>
            {
                if (!loadingDimensions)
                    DimensionSelected?.Invoke(this, dimensionsList.SelectedIndex);
            };

            var overallButton = AddHeaderButton(dimensionsPanel, "btnAddOverallDimensions",
                "Add Overall Dimensions", "Add the part's overall width and height");
            overallButton.Text = "+ Overall";
            overallButton.Click += (s, e) => AddDimensionsClicked?.Invoke(this, EventArgs.Empty);
            dimensionActions = new ListActionBar(dimensionsList);
            dimensionActions.AddRowAction("Remove", "btnRemoveDimension",
                i => DimensionRemoved?.Invoke(this, i));

            dimensionsPanel.ContentPanel.Controls.Add(dimensionsList);
            dimensionsPanel.ContentPanel.Controls.Add(dimensionActions);

            // Bend Lines
            bendLinesPanel = new CollapsiblePanel
            {
                HeaderText = "Bend Lines (0)",
                Dock = DockStyle.Top,
                ExpandedHeight = 156,
                IsExpanded = false,
            };
            bendLinesList = new ListBox
            {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                Font = new Font("Segoe UI", 9f),
            };
            bendLinesList.SelectedIndexChanged += (s, e) =>
                BendLineSelected?.Invoke(this, bendLinesList.SelectedIndex);

            bendLinesList.DoubleClick += (s, e) =>
            {
                if (bendLinesList.SelectedIndex >= 0)
                    BendLineEdited?.Invoke(this, bendLinesList.SelectedIndex);
            };

            bendAddButton = AddHeaderButton(bendLinesPanel, "btnAddBendLine", "Add Bend Line",
                "Click a line of the drawing to make it a bend line");
            bendAddButton.Click += (s, e) => AddBendLineClicked?.Invoke(this, EventArgs.Empty);
            bendActions = new ListActionBar(bendLinesList);
            bendActions.AddRowAction("Edit", "btnEditBendLine",
                i => BendLineEdited?.Invoke(this, i));
            bendActions.AddRowAction("Remove", "btnRemoveBendLine",
                i => BendLineRemoved?.Invoke(this, i));
            bendFinderBox = new ComboBox
            {
                Dock = DockStyle.Fill,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = new Font("Segoe UI", 8f),
                Name = "cboBendDetector",
            };
            tips.SetToolTip(bendFinderBox, "How bend lines are found in files you add from now on");

            bendLinesPanel.ContentPanel.Controls.Add(bendLinesList);
            bendLinesPanel.ContentPanel.Controls.Add(bendActions);
            bendLinesPanel.ContentPanel.Controls.Add(BendFinderRow());

            // Line Types
            lineTypesPanel = new CollapsiblePanel
            {
                HeaderText = "Line Types (0)",
                Dock = DockStyle.Top,
                ExpandedHeight = 100,
                IsExpanded = true,
            };
            lineTypesList = CreateCheckedList();
            lineTypesPanel.ContentPanel.Controls.Add(lineTypesList);

            // Colors
            colorsPanel = new CollapsiblePanel
            {
                HeaderText = "Colors (0)",
                Dock = DockStyle.Top,
                ExpandedHeight = 100,
                IsExpanded = true,
            };
            colorsList = new ListBox
            {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                Font = new Font("Segoe UI", 9f),
                DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = 20,
                SelectionMode = SelectionMode.None,
            };
            colorsList.DrawItem += ColorsList_DrawItem;
            colorsList.MouseClick += ColorsList_MouseClick;
            colorsPanel.ContentPanel.Controls.Add(colorsList);

            // Layers (always expanded)
            layersPanel = new CollapsiblePanel
            {
                HeaderText = "Layers",
                Dock = DockStyle.Top,
                ExpandedHeight = 160,
                IsExpanded = true,
            };

            layersList = CreateCheckedList();
            var layerActions = new ListActionBar(layersList);
            layerActions.AddListAction("All", "btnAllLayers",
                () => SetAllChecked(layersList, true));
            layerActions.AddListAction("None", "btnNoLayers",
                () => SetAllChecked(layersList, false));
            layersPanel.ContentPanel.Controls.Add(layersList);
            layersPanel.ContentPanel.Controls.Add(layerActions);

            // Add panels in reverse order (Dock.Top stacks top-down)
            Controls.Add(dimensionsPanel);
            Controls.Add(cutoutsPanel);
            Controls.Add(breakoffsPanel);
            Controls.Add(bendLinesPanel);
            Controls.Add(lineTypesPanel);
            Controls.Add(colorsPanel);
            Controls.Add(layersPanel);
        }

        // Every section's Add reads the same, so the tooltip and the name read aloud say what it
        // adds.
        private Button AddHeaderButton(CollapsiblePanel panel, string name, string adds, string how)
        {
            var button = panel.AddHeaderButton(AddText, name);
            button.AccessibleName = adds;
            tips.SetToolTip(button, $"{adds}: {char.ToLowerInvariant(how[0])}{how[1..]}");
            return button;
        }

        private const string AddText = "+ Add";

        private Panel BendFinderRow()
        {
            var label = new Label
            {
                AutoSize = true,
                Dock = DockStyle.Left,
                Font = new Font("Segoe UI", 8f),
                Padding = new Padding(0, 4, 4, 0),
                Text = "Find in new files:",
            };
            var row = new Panel { Dock = DockStyle.Bottom, Height = 28, Padding = new Padding(3) };
            row.Controls.Add(bendFinderBox);
            row.Controls.Add(label);
            return row;
        }

        /// <summary>Lists the ways of finding bend lines, after <c>Auto</c>.</summary>
        public void LoadBendFinders(IEnumerable<string> names)
        {
            bendFinderBox.Items.Clear();
            bendFinderBox.Items.Add("Auto");
            bendFinderBox.Items.AddRange(names.ToArray<object>());
            bendFinderBox.SelectedIndex = 0;
        }

        /// <summary>How to find bend lines in files added from now on; null for Auto.</summary>
        public string SelectedBendFinder =>
            bendFinderBox.SelectedIndex > 0 ? bendFinderBox.SelectedItem.ToString() : null;

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                tips.Dispose();
            base.Dispose(disposing);
        }

        /// <summary>The expanded Dimensions section never shrinks below this; when there is room it fills the panel to the bottom.</summary>
        internal const int DimensionsMinimumHeight = 148;

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            FillDimensionsToBottom();
        }

        // Dimensions is the bottom section: stretch it over the empty space below it so its list
        // shows every dimension instead of scrolling inside a short box.
        private void FillDimensionsToBottom()
        {
            // Layout already runs inside the constructor (AutoScroll), before the sections exist.
            if (dimensionsPanel is not { IsExpanded: true })
                return;

            var above = 0;
            foreach (Control control in Controls)
            {
                if (control != dimensionsPanel && control.Visible)
                    above += control.Height;
            }

            var height = System.Math.Max(DimensionsMinimumHeight, ClientSize.Height - above);
            if (dimensionsPanel.Height != height)
                dimensionsPanel.Height = height;
        }

        private CheckedListBox CreateCheckedList()
        {
            var list = new CheckedListBox
            {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                CheckOnClick = true,
                Font = new Font("Segoe UI", 9f),
            };
            list.ItemCheck += (s, e) =>
            {
                if (IsHandleCreated)
                    BeginInvoke((Action)(() => FilterChanged?.Invoke(this, EventArgs.Empty)));
            };
            return list;
        }

        public void LoadItem(List<Entity> entities, List<Bend> bends)
        {
            currentEntities = entities;
            currentBends = bends;

            // Layers
            layersList.Items.Clear();
            var layers = entities
                .Where(e => e.Layer != null)
                .Select(e => e.Layer)
                .GroupBy(l => l.Name)
                .Select(g => g.First());
            foreach (var layer in layers)
                layersList.Items.Add(layer.Name, layer.IsVisible);

            layersPanel.HeaderText = $"Layers ({layersList.Items.Count})";

            // Colors
            colorsList.Items.Clear();
            var colors = entities
                .Select(e => e.Color.ToArgb())
                .Distinct()
                .Select(argb => new ColorItem(Color.FromArgb(argb)));
            foreach (var color in colors)
                colorsList.Items.Add(color);

            colorsPanel.HeaderText = $"Colors ({colorsList.Items.Count})";

            // Line Types
            lineTypesList.Items.Clear();
            var lineTypes = entities
                .GroupBy(e => e.LineTypeName ?? "Continuous")
                .Select(g => new { Name = g.Key, Visible = g.Any(e => e.IsVisible) });
            foreach (var lt in lineTypes)
                lineTypesList.Items.Add(lt.Name, lt.Visible);

            lineTypesPanel.HeaderText = $"Line Types ({lineTypesList.Items.Count})";

            // Bend Lines
            bendLinesList.Items.Clear();
            if (bends != null)
            {
                foreach (var bend in bends)
                    bendLinesList.Items.Add(bend.ToString());
            }

            bendActions.RefreshEnabled();
            var bendCount = bends?.Count ?? 0;
            bendLinesPanel.HeaderText = $"Bend Lines ({bendCount})";
            bendLinesPanel.IsExpanded = bendCount > 0;
        }

        public void ApplyFilters(List<Entity> entities)
        {
            var hiddenLayers = new HashSet<string>();
            for (var i = 0; i < layersList.Items.Count; i++)
            {
                if (!layersList.GetItemChecked(i))
                    hiddenLayers.Add(layersList.Items[i].ToString());
            }

            var hiddenColors = new HashSet<int>();
            for (var i = 0; i < colorsList.Items.Count; i++)
            {
                var item = (ColorItem)colorsList.Items[i];
                if (!item.IsChecked)
                    hiddenColors.Add(item.Argb);
            }

            var hiddenLineTypes = new HashSet<string>();
            for (var i = 0; i < lineTypesList.Items.Count; i++)
            {
                if (!lineTypesList.GetItemChecked(i))
                    hiddenLineTypes.Add(lineTypesList.Items[i].ToString());
            }

            foreach (var entity in entities)
            {
                var layerVisible =
                    entity.Layer?.Name == null || !hiddenLayers.Contains(entity.Layer.Name);
                var colorVisible = !hiddenColors.Contains(entity.Color.ToArgb());
                var ltVisible = !hiddenLineTypes.Contains(entity.LineTypeName ?? "Continuous");

                entity.IsVisible = layerVisible && colorVisible && ltVisible;
                if (entity.Layer != null)
                    entity.Layer.IsVisible = !hiddenLayers.Contains(entity.Layer.Name);
            }
        }

        private void SetAllChecked(CheckedListBox list, bool isChecked)
        {
            for (var i = 0; i < list.Items.Count; i++)
                list.SetItemChecked(i, isChecked);
        }

        private void ColorsList_MouseClick(object sender, MouseEventArgs e)
        {
            var index = colorsList.IndexFromPoint(e.Location);
            if (index < 0)
                return;
            var item = (ColorItem)colorsList.Items[index];
            item.IsChecked = !item.IsChecked;
            colorsList.Invalidate(colorsList.GetItemRectangle(index));
            FilterChanged?.Invoke(this, EventArgs.Empty);
        }

        private void ColorsList_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0)
                return;

            e.Graphics.FillRectangle(Brushes.White, e.Bounds);

            var colorItem = (ColorItem)colorsList.Items[e.Index];
            var checkSize = CheckBoxRenderer.GetGlyphSize(
                e.Graphics,
                System.Windows.Forms.VisualStyles.CheckBoxState.CheckedNormal
            );
            var checkY = e.Bounds.Top + (e.Bounds.Height - checkSize.Height) / 2;
            var checkState = colorItem.IsChecked
                ? System.Windows.Forms.VisualStyles.CheckBoxState.CheckedNormal
                : System.Windows.Forms.VisualStyles.CheckBoxState.UncheckedNormal;
            CheckBoxRenderer.DrawCheckBox(
                e.Graphics,
                new Point(e.Bounds.Left + 2, checkY),
                checkState
            );

            var swatchX = e.Bounds.Left + checkSize.Width + 6;
            var swatchRect = new Rectangle(swatchX, e.Bounds.Top + 2, 16, e.Bounds.Height - 4);
            using (var brush = new SolidBrush(colorItem.Color))
                e.Graphics.FillRectangle(brush, swatchRect);
            e.Graphics.DrawRectangle(Pens.Gray, swatchRect);

            TextRenderer.DrawText(
                e.Graphics,
                colorItem.ToString(),
                e.Font,
                new Point(swatchRect.Right + 4, e.Bounds.Top + 1),
                SystemColors.WindowText
            );
        }

        private static void ShowPicking(Button button, bool active)
        {
            button.Text = active ? "Cancel (Esc)" : AddText;
            if (active)
                FlatButtonStyle.Picking(button);
            else
                FlatButtonStyle.Plain(button);
        }

        public void SetPickMode(bool active) =>
            ShowPicking(bendAddButton, active);

        public void SetBreakoffPickMode(bool active) =>
            ShowPicking(breakoffAddButton, active);

        /// <summary>Shows one line per breakoff with <paramref name="selected"/> selected, without raising selection events.</summary>
        public void LoadBreakoffs(IReadOnlyList<string> labels, int selected) =>
            LoadList(breakoffsList, breakoffActions, breakoffsPanel, "Breakoffs",
                ref loadingBreakoffs, labels, selected);

        public void SetTabbedCutoutPickMode(bool active) =>
            ShowPicking(cutoutAddButton, active);

        /// <summary>Shows one line per tabbed cutout with <paramref name="selected"/> selected, without raising selection events.</summary>
        public void LoadTabbedCutouts(IReadOnlyList<string> labels, int selected) =>
            LoadList(cutoutsList, cutoutActions, cutoutsPanel, "Tabbed Cutouts",
                ref loadingCutouts, labels, selected);

        /// <summary>Shows one line per dimension with <paramref name="selected"/> selected, without raising selection events.</summary>
        public void LoadDimensions(IReadOnlyList<string> labels, int selected) =>
            LoadList(dimensionsList, dimensionActions, dimensionsPanel, "Dimensions",
                ref loadingDimensions, labels, selected);

        private static void LoadList(ListBox list, ListActionBar actions, CollapsiblePanel panel,
            string title, ref bool loading, IReadOnlyList<string> labels, int selected)
        {
            var added = labels.Count > list.Items.Count;
            loading = true;
            try
            {
                list.BeginUpdate();
                list.Items.Clear();
                foreach (var label in labels)
                    list.Items.Add(label);
                list.SelectedIndex = selected >= 0 && selected < labels.Count ? selected : -1;
                list.EndUpdate();
            }
            finally
            {
                loading = false;
            }
            actions.RefreshEnabled();
            panel.HeaderText = $"{title} ({labels.Count})";
            if (added)
                panel.IsExpanded = true;
        }
    }

    public class ColorItem
    {
        public int Argb { get; }
        public Color Color { get; }
        public bool IsChecked { get; set; } = true;

        public ColorItem(Color color)
        {
            Color = color;
            Argb = color.ToArgb();
        }

        public override string ToString() => $"#{Color.R:X2}{Color.G:X2}{Color.B:X2}";

        public override bool Equals(object obj) => obj is ColorItem other && Argb == other.Argb;

        public override int GetHashCode() => Argb;
    }
}
