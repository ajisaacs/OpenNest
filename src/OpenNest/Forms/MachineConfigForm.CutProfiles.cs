using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using OpenNest.Data;
using OpenNest.Desktop;
using ControlFactory = OpenNest.Controls.ControlFactory;

namespace OpenNest.Forms
{
    // The cut profiles of a thickness: the ways nests in it can be cut, each with its own gas, kerf,
    // feeds and leads. What the profiles share is on the thickness's other tabs.
    public partial class MachineConfigForm
    {
        private const string CutProfilesTab = "Cut Profiles";

        // The thickness of the nest the window was opened for, and the profile that nest stores.
        private ThicknessConfig _nestThickness;
        private string _nestProfile;

        // The tab last shown inside Cut Profiles, kept while moving between thicknesses.
        private string _profileTab;

        // Each machine as it was read or last saved, to tell which profiles a save would take away.
        private readonly Dictionary<Guid, MachineConfig> _savedMachines = new();

        /// <summary>Asks whether to save although nests may have picked the profiles listed; a test's stand-in.</summary>
        internal Func<string, bool> ConfirmLostProfiles { get; set; }

        /// <summary>
        /// The tabs of what a nest picks a profile for: one Cut Profiles tab, or the tabs
        /// themselves on a plasma machine, whose post holds its amperages.
        /// </summary>
        private IEnumerable<TabPage> BuildProfileTabs(ThicknessConfig thickness)
        {
            CutProfileBar bar = null;
            var editor = new CutProfileEditor(
                thickness,
                CutProfileEditor.UsesProfiles(_currentMachine?.Type ?? MachineType.Laser),
                () =>
                {
                    MarkDirty();
                    bar?.ShowProfiles();
                });
            if (ReferenceEquals(thickness, _nestThickness))
                editor.SelectFor(_nestProfile);
            var pages = new[] { new TabPage("Cutting"), new TabPage("Outside Cuts"), new TabPage("Inside Cuts") };
            FillProfilePages(pages, editor);
            if (!editor.HasProfileList)
                return pages;

            bar = new CutProfileBar(editor);
            bar.SelectionChanged += (s, e) => FillProfilePages(pages, editor);
            var tabs = new TabControl { Name = "profileTabs", Dock = DockStyle.Fill };
            tabs.TabPages.AddRange(pages);
            RememberTab(tabs, _profileTab, t => _profileTab = t);
            var content = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(6) };
            content.Controls.Add(tabs);
            content.Controls.Add(bar);
            return [ControlFactory.Tab(CutProfilesTab, content)];
        }

        private void FillProfilePages(TabPage[] pages, CutProfileEditor editor)
        {
            var contents = new[] { BuildCuttingTab(editor), BuildOutsideCutsTab(editor), BuildInsideCutsTab(editor) };
            for (var i = 0; i < pages.Length; i++)
            {
                foreach (var old in pages[i].Controls.Cast<Control>().ToList())
                    old.Dispose();
                pages[i].Controls.Add(contents[i]);
            }
        }

        // What the selected profile cuts with. A blank feed or pierce time is not set: estimates take
        // it from each PC's cut-time settings, and a blank hole or etch feed from the feed.
        private Control BuildCuttingTab(CutProfileEditor editor)
        {
            var layout = CreateDetailLayout();
            var row = 0;
            AddField(layout, ref row, "Assist gas:",
                CreateDropdown(editor.Gas, AssistGasOptions, v => editor.Gas = v.Trim(), allowCustom: true));
            if (editor.HasProfileList)
            {
                AddField(layout, ref row, "Lens:", CreateTextBox(editor.Lens, v => editor.Lens = v.Trim()));
                AddField(layout, ref row, "Nozzle:", CreateTextBox(editor.Nozzle, v => editor.Nozzle = v.Trim()));
                var library = CreateTextBox(editor.Library, v => editor.Library = v.Trim());
                library.PlaceholderText = "Found by gas";
                AddField(layout, ref row, "Library:", library);
            }
            AddField(layout, ref row, "Kerf:",
                CreateLabeledNumeric(editor.Kerf, v => editor.Kerf = v, 4, LengthUnitSuffix, 10, 0.001m));
            AddRateFields(layout, ref row, editor);

            var rate = RateUnitSuffix();
            var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10), BackColor = Color.White, AutoScroll = true };
            panel.Controls.Add(layout);
            panel.Controls.Add(CreateTabNote(
                $"Feeds in {rate}, from {CutTimeEntry.MinimumRate} to {CutTimeEntry.MaximumRate}; pierce up to "
                + $"{CutTimeEntry.ProcessMaximumPierce} s. A blank box uses the cut-time settings on each PC; a "
                + "blank hole or etch feed uses the feed."));
            return panel;
        }

        private void AddRateFields(TableLayoutPanel layout, ref int row, CutProfileEditor editor)
        {
            var rate = RateUnitSuffix();
            AddField(layout, ref row, "Feed:",
                CreateOptionalNumber(editor.Feedrate, rate, RateRange, v => editor.Feedrate = v));
            AddField(layout, ref row, "Hole feed:",
                CreateOptionalNumber(editor.HoleFeedrate, rate, RateRange, v => editor.HoleFeedrate = v));
            AddField(layout, ref row, "Etch feed:",
                CreateOptionalNumber(editor.EtchFeedrate, rate, RateRange, v => editor.EtchFeedrate = v));
            AddField(layout, ref row, "Pierce time:",
                CreateOptionalNumber(editor.PierceSeconds, "s", PierceRange, v => editor.PierceSeconds = v));
        }

        // Nests store a profile by its gas, lens and nozzle, so renaming or removing one leaves the
        // nests that picked it without a process until they pick another.
        private bool ConfirmProfilesLostBySaving()
        {
            var lost = EditedMachines()
                .SelectMany(machine => CutProfileEditor.LostProfiles(_savedMachines.GetValueOrDefault(machine.Id), machine)
                    .Select(profile => $"{machine.Name}, {profile}"))
                .ToList();
            if (lost.Count == 0)
                return true;

            const int shown = 10;
            var list = string.Join("\n", lost.Take(shown)) + (lost.Count > shown ? $"\nand {lost.Count - shown} more" : "");
            var message = "These cut profiles were renamed or removed:\n\n" + list
                + "\n\nA nest that picked one cannot be posted until you pick another for it. Save anyway?";
            return ConfirmLostProfiles?.Invoke(message)
                ?? MessageBox.Show(this, message, "Save", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
        }

        private IEnumerable<MachineConfig> EditedMachines() =>
            _tree.Nodes.Cast<TreeNode>().Select(node => node.Tag).OfType<MachineConfig>();

        private void RememberSaved(MachineConfig machine) => _savedMachines[machine.Id] = machine.Copy(machine.Name);

        /// <summary>The profile list with its buttons, and what is wrong with the selected one.</summary>
        private sealed class CutProfileBar : FlowLayoutPanel
        {
            private readonly CutProfileEditor editor;
            private readonly ToolTip toolTip = new();
            private readonly ComboBox list = new()
            {
                Name = "profileList",
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 270,
                Margin = new Padding(3, 4, 8, 3),
            };
            private readonly Button add;
            private readonly Button copy;
            private readonly Button remove;
            private readonly Button makeDefault;
            private readonly Label problem = new()
            {
                Name = "profileProblem",
                AutoSize = true,
                ForeColor = Color.DarkRed,
                Margin = new Padding(4, 2, 0, 0),
            };
            private bool showing;

            /// <summary>Another profile's values are to be shown.</summary>
            public event EventHandler SelectionChanged;

            public CutProfileBar(CutProfileEditor editor)
            {
                this.editor = editor;
                Dock = DockStyle.Top;
                AutoSize = true;
                WrapContents = false;
                FlowDirection = FlowDirection.TopDown;
                Padding = new Padding(0, 0, 0, 6);

                var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
                row.Controls.Add(new Label { Text = "Profile:", AutoSize = true, Margin = new Padding(4, 8, 4, 0) });
                row.Controls.Add(list);
                add = AddButton(row, "profileAdd", "Add", "Add an empty profile.", editor.Add);
                copy = AddButton(row, "profileCopy", "Copy", "Add a profile that starts with this one's values.", editor.Copy);
                remove = AddButton(row, "profileRemove", "Remove", "Remove this profile.", editor.Remove);
                makeDefault = AddButton(row, "profileDefault", "Make Default",
                    "Cut every nest that has not picked a profile with this one.", editor.MakeDefault);
                Controls.Add(row);
                Controls.Add(new Label
                {
                    Text = "Nests pick a profile in Nest > Edit or the status bar. The other tabs apply to every profile.",
                    AutoSize = true,
                    ForeColor = SystemColors.GrayText,
                    Margin = new Padding(4, 2, 0, 0),
                });
                Controls.Add(problem);

                list.SelectedIndexChanged += List_SelectedIndexChanged;
                ShowProfiles();
            }

            /// <summary>Shows the profiles as they are named now, with the selected one's problem.</summary>
            public void ShowProfiles()
            {
                var names = editor.Names;
                showing = true;
                if (!names.SequenceEqual(list.Items.Cast<string>()))
                {
                    list.Items.Clear();
                    list.Items.AddRange(names.Cast<object>().ToArray());
                }
                list.SelectedIndex = editor.SelectedIndex;
                showing = false;
                add.Enabled = copy.Enabled = editor.CanAdd;
                remove.Enabled = editor.CanRemove;
                makeDefault.Enabled = editor.CanMakeDefault;
                problem.Text = editor.Problem ?? "";
                problem.Visible = problem.Text.Length > 0;
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                    toolTip.Dispose();
                base.Dispose(disposing);
            }

            private Button AddButton(Control row, string name, string text, string tip, Action action)
            {
                var button = new Button { Name = name, Text = text, AutoSize = true };
                toolTip.SetToolTip(button, tip);
                button.Click += (s, e) =>
                {
                    action();
                    ShowSelected();
                };
                row.Controls.Add(button);
                return button;
            }

            private void List_SelectedIndexChanged(object sender, EventArgs e)
            {
                if (showing)
                    return;
                editor.Select(list.SelectedIndex);
                ShowSelected();
            }

            private void ShowSelected()
            {
                ShowProfiles();
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }
}
