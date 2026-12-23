using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using OpenNest.Avalonia.Controls;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Forms;
using OpenNest.Geometry;

namespace OpenNest.Avalonia
{
    /// <summary>
    /// The toolbar's engine list and the status bar, as the WinForms main window has them: the
    /// message (the active tool's name and hint, then the last notice), the cursor location (a
    /// click switches between following the mouse and showing the last left click, kept in the
    /// user settings both apps share), the selection, the nest's machine (a click or right-click
    /// lists the machines to assign, as Nest &gt; Machine does), its material, the plate's
    /// utilization and the version. Commands that need a plate, or no running Auto Nest on the
    /// nest, are enabled accordingly.
    /// </summary>
    public partial class MainWindow
    {
        private static readonly IBrush LocationFollowing = Brushes.Black;
        private static readonly IBrush LocationOnClick = Brushes.Gray;

        // Each plate view's last shown location, kept while the cursor is elsewhere, as WinForms
        // keeps each view's current point.
        private readonly ConditionalWeakTable<PlateCanvas, StrongBox<Vector>> locations = new();
        private bool locationFollowsMouse = true;
        private bool loadingEngines;
        // Utilization changes only when parts are added or removed or the plate's area changes
        // (Resize to Fit, Edit Plate): computed once per plate, count and area.
        private (Plate Plate, int Parts, double Area, string Text) utilization;

        private void InitializeStatusBar()
        {
            locationFollowsMouse = MainStatusText.ReadLocationFollowsMouse(
                UserSettingsFile.Read(UserSettingsFile.DefaultPath));
            LocationStatusText.Foreground = locationFollowsMouse ? LocationFollowing : LocationOnClick;
            ToolTip.SetTip(MachineStatus, MainStatusText.MachineToolTip);
            VersionStatusText.Text = MainStatusText.Version(MainStatusText.DisplayVersion(typeof(MainWindow).Assembly));
            ToolTip.SetTip(VersionStatusText, MainStatusText.VersionToolTip);
            InitializeEngineCombo();
        }

        /// <summary>
        /// Every registered engine, with its description beside its name in the open list (the
        /// closed box shows the name alone), selecting the saved engine.
        /// </summary>
        private void InitializeEngineCombo()
        {
            var names = EngineSelection.UiEngineNames.ToList();
            EngineComboBox.ItemTemplate = new FuncDataTemplate<string>((name, _) => EngineRow(name));
            EngineComboBox.SelectionBoxItemTemplate = new FuncDataTemplate<string>((name, _) =>
                new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
            loadingEngines = true;
            try
            {
                EngineComboBox.ItemsSource = names;
                EngineComboBox.SelectedItem = names.FirstOrDefault(n => n == EngineSelection.EngineName)
                    ?? names.FirstOrDefault(n => string.Equals(n, EngineSelection.EngineName, StringComparison.OrdinalIgnoreCase));
            }
            finally
            {
                loadingEngines = false;
            }
            SetEngineToolTip(EngineSelection.EngineName);
        }

        private static Control EngineRow(string name)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("140,Auto") };
            row.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
            var description = new TextBlock
            {
                Text = EngineSelection.Description(name),
                Foreground = Brushes.Gray,
                MaxWidth = 480,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(description, 1);
            row.Children.Add(description);
            var tip = EngineSelection.ToolTip(name);
            if (!string.IsNullOrEmpty(tip))
                ToolTip.SetTip(row, tip);
            return row;
        }

        private void SetEngineToolTip(string name)
        {
            var tip = EngineSelection.ToolTip(name);
            ToolTip.SetTip(EngineComboBox, string.IsNullOrEmpty(tip) ? null : tip);
        }

        // A user's choice is saved for the next launch (engine-selection.json, both apps).
        private void OnEngineSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (loadingEngines || EngineComboBox.SelectedItem is not string name)
                return;
            EngineSelection.EngineName = name;
            SetEngineToolTip(name);
        }

        private void WatchLocationClicks(NestView view)
        {
            var canvas = view.PlateView;
            canvas.AddHandler(PointerPressedEvent, (_, e) =>
            {
                if (locationFollowsMouse || !e.GetCurrentPoint(canvas).Properties.IsLeftButtonPressed)
                    return;
                if (canvas.CursorWorld is { } at)
                    Location(canvas).Value = at;
                if (view == ActiveView)
                    UpdateStatus();
            }, RoutingStrategies.Bubble, handledEventsToo: true);
        }

        private StrongBox<Vector> Location(PlateCanvas canvas) =>
            locations.GetValue(canvas, _ => new StrongBox<Vector>(new Vector(0, 0)));

        // A left click switches the location between following the mouse and showing clicks.
        private void OnLocationStatusReleased(object sender, PointerReleasedEventArgs e)
        {
            if (e.InitialPressMouseButton != MouseButton.Left)
                return;
            locationFollowsMouse = !locationFollowsMouse;
            UserSettingsFile.Update(UserSettingsFile.DefaultPath,
                settings => MainStatusText.WriteLocationFollowsMouse(settings, locationFollowsMouse));
            LocationStatusText.Foreground = locationFollowsMouse ? LocationFollowing : LocationOnClick;
            UpdateStatus();
        }

        private void UpdateStatus()
        {
            var view = ActiveView;
            var canvas = view?.PlateView;
            UpdateCommandState(view);
            if (view == null)
            {
                Show(Status, notice ?? "Create a new nest or open a .nest file to begin.");
                ToolTip.SetTip(Status, null);
                Show(LocationStatusText, "");
                Show(SelectionStatusText, "");
                Show(MachineStatusText, "");
                Show(MaterialStatusText, "");
                Show(ProcessStatusText, "");
                Show(UtilizationStatusText, "");
                return;
            }

            // The active tool's name and hint first, as the WinForms status label shows them.
            var message = canvas.Tools.Status;
            if (notice != null)
                message += "   |   " + notice;
            Show(Status, message);
            ToolTip.SetTip(Status, message);

            var location = Location(canvas);
            if (locationFollowsMouse && canvas.CursorWorld is { } at)
                location.Value = at;
            Show(LocationStatusText, MainStatusText.Location(location.Value));

            var plate = canvas.Plate;
            var selected = plate == null
                ? new List<Part>()
                : canvas.Selection.Parts.Where(plate.Parts.Contains).ToList();
            Show(SelectionStatusText, Desktop.Interaction.SelectionStatus.Text(selected));

            var nest = view.Tab.Document.Nest;
            Show(MachineStatusText, MainStatusText.Machine(nest.Machine));
            Show(MaterialStatusText, MainStatusText.Material(nest));
            ShowSetting(MachineStatus, MachineStatusText, MainStatusText.IsMachineSet(nest.Machine),
                MainStatusText.MachineToolTip, MainStatusText.MachineNotSetToolTip);
            ShowSetting(MaterialStatus, MaterialStatusText, MainStatusText.IsMaterialSet(nest),
                MainStatusText.MaterialToolTip, MainStatusText.MaterialNotSetToolTip);
            ShowProcess(ProcessStatusOf(nest));
            Show(UtilizationStatusText, UtilizationText(plate));
        }

        private static readonly IBrush ProcessWarning = new SolidColorBrush(Color.FromRgb(176, 96, 0));

        // Looking the process up reads the machine and the post's settings, so while the mouse moves
        // the last answer stands for a second unless the nest's own choice changed.
        private (Nest Nest, string Key, long At, CutProcessStatus Status) lastProcess;

        private CutProcessStatus ProcessStatusOf(Nest nest)
        {
            var key = $"{nest.Machine?.Id}|{nest.Material?.Name}|{nest.Thickness}|{nest.Units}|{nest.CutProcess}";
            var now = Environment.TickCount64;
            if (!ReferenceEquals(lastProcess.Nest, nest) || lastProcess.Key != key || now - lastProcess.At > 1000)
                lastProcess = (nest, key, now, DesktopSettings.Machines.ProcessStatusFor(nest));
            return lastProcess.Status;
        }

        private void ShowProcess(CutProcessStatus shown)
        {
            Show(ProcessStatusText, shown.Text);
            ToolTip.SetTip(ProcessStatus, shown.ToolTip);
            if (shown.NeedsAttention)
                ProcessStatusText.Foreground = ProcessWarning;
            else
                ProcessStatusText.ClearValue(TextBlock.ForegroundProperty);
        }

        // Either button lists the processes (amperages) of the nest's post above the label.
        private void OnProcessStatusReleased(object sender, PointerReleasedEventArgs e)
        {
            var view = ActiveView;
            if (view == null || view.Tab == nestingTab
                || e.InitialPressMouseButton is not (MouseButton.Left or MouseButton.Right))
                return;
            var items = DesktopSettings.Machines.ProcessStatusFor(view.Tab.Document.Nest).Items;
            if (items.Count == 0)
                return;
            e.Handled = true;
            var flyout = new MenuFlyout { Placement = PlacementMode.TopEdgeAlignedLeft };
            foreach (var entry in items)
            {
                var item = new MenuItem
                {
                    Header = entry.Text,
                    ToggleType = MenuItemToggleType.CheckBox,
                    IsChecked = entry.Checked,
                };
                item.Click += (_, _) => ChangeProcess(view, entry.Key);
                flyout.Items.Add(item);
            }
            flyout.ShowAt(ProcessStatus);
        }

        // The parts, lead-ins and plan stay: the control applies the process's kerf. What no
        // longer fits it is said here and again by the post.
        private async void ChangeProcess(NestView view, string key)
        {
            var tab = view.Tab;
            if (!tabs.Tabs.Contains(tab))
                return;
            if (PlateWorkGuard.IsBusy(tab == nestingTab, new[] { view.PlateView.Tools.Current }))
            {
                await ConfirmDialog.ShowAsync(this, CutProcessSwitch.ChangeName, PlateWorkGuard.BusyMessage);
                return;
            }
            var nest = tab.Document.Nest;
            if (!CutProcessSwitch.Apply(nest, key, label => tab.Undo.BeginChange(label)))
                return;
            UpdateStatus();
            if (await Task.Run(() => DesktopSettings.Machines.ProcessProblem(nest)) is { } problem)
                await ConfirmDialog.ShowAsync(this, CutProcessSwitch.ChangeName, problem);
        }

        // A missing machine or material shows in red, its tooltip saying what is missing.
        private static void ShowSetting(Border status, TextBlock label, bool isSet, string toolTip, string notSetToolTip)
        {
            if (isSet)
                label.ClearValue(TextBlock.ForegroundProperty);
            else
                label.Foreground = Brushes.Red;
            ToolTip.SetTip(status, isSet ? toolTip : notSetToolTip);
        }

        private string UtilizationText(Plate plate)
        {
            if (plate == null)
                return "";
            var area = plate.Area();
            if (!ReferenceEquals(utilization.Plate, plate) || utilization.Parts != plate.Parts.Count
                || utilization.Area != area)
                utilization = (plate, plate.Parts.Count, area, MainStatusText.Utilization(plate.Utilization()));
            return utilization.Text;
        }

        // Sets a label's text; a label with none is hidden with its border.
        private static void Show(TextBlock label, string text)
        {
            if (label.Text != text)
                label.Text = text;
            if (label.Parent is Border border && border.Classes.Contains("status"))
                border.IsVisible = !string.IsNullOrEmpty(text);
        }

        /// <summary>The status bar's labels, for --snapshot's text file.</summary>
        private string StatusBarText() =>
            string.Join("   ", new[]
                {
                    Status, LocationStatusText, SelectionStatusText, MachineStatusText,
                    MaterialStatusText, ProcessStatusText, UtilizationStatusText, VersionStatusText,
                }
                .Select(label => label.Text)
                .Where(text => !string.IsNullOrEmpty(text)));

        /// <summary>
        /// As the WinForms toolbar: Auto Nest needs a plate (while it runs it is the Stop
        /// command), and the machine cannot change while Auto Nest works on the nest.
        /// </summary>
        private void UpdateCommandState(NestView view)
        {
            var canNest = nesting != null || view?.PlateView.Plate != null;
            AutoNestButton.IsEnabled = canNest;
            AutoNestMenuItem.IsEnabled = canNest;
            var canAssign = view != null && view.Tab != nestingTab;
            NestMachineMenuItem.IsEnabled = canAssign;
            MachineStatus.IsEnabled = canAssign;
            ProcessStatus.IsEnabled = canAssign;
        }

        // Nest > Machine lists the machines each time it opens.
        private async void OnNestMachineMenuOpened(object sender, RoutedEventArgs e)
        {
            if (!ReferenceEquals(e.Source, NestMachineMenuItem))
                return;
            var view = ActiveView;
            FillMachineItems(NestMachineMenuItem.Items, view, DesktopSettings.MachineConfigs);
            // Read again, as the WinForms menu reads them, and shown if the menu is still open.
            var machines = await DesktopSettings.RefreshMachinesAsync();
            if (NestMachineMenuItem.IsSubMenuOpen && view == ActiveView)
                FillMachineItems(NestMachineMenuItem.Items, view, machines);
        }

        // Either button lists the machines above the label, as Nest > Machine does.
        private async void OnMachineStatusReleased(object sender, PointerReleasedEventArgs e)
        {
            var view = ActiveView;
            if (view == null || view.Tab == nestingTab
                || e.InitialPressMouseButton is not (MouseButton.Left or MouseButton.Right))
                return;
            e.Handled = true;
            var flyout = new MenuFlyout { Placement = PlacementMode.TopEdgeAlignedLeft };
            FillMachineItems(flyout.Items, view, DesktopSettings.MachineConfigs);
            flyout.ShowAt(MachineStatus);
            var machines = await DesktopSettings.RefreshMachinesAsync();
            if (flyout.IsOpen && view == ActiveView)
                FillMachineItems(flyout.Items, view, machines);
        }

        private void FillMachineItems(ItemCollection items, NestView view, IEnumerable<MachineConfig> machines)
        {
            items.Clear();
            var nest = view?.Tab.Document.Nest;
            foreach (var entry in MachineMenu.Items(nest, nest == null ? null : machines))
            {
                var item = new MenuItem
                {
                    // A name's underscores are shown as typed, not taken as access keys.
                    Header = entry.Text.Replace("_", "__"),
                    ToggleType = MenuItemToggleType.CheckBox,
                    IsChecked = entry.Checked,
                    IsEnabled = entry.Enabled,
                };
                if (entry.Machine is { } machine)
                    item.Click += (_, _) => AssignMachine(view, machine);
                items.Add(item);
            }
        }

        /// <summary>
        /// Assigns <paramref name="machine"/> to the view's nest as one "Machine" step, as the
        /// WinForms Nest &gt; Machine does: its support grid on every sheet, its cut-off settings
        /// for the view and its spacing for the nest's defaults and untouched trailing sheet.
        /// Refused while Auto Nest works on the nest or the plate's tool is busy.
        /// </summary>
        private async void AssignMachine(NestView view, MachineConfig machine)
        {
            var tab = view.Tab;
            if (!tabs.Tabs.Contains(tab) || MachineMenu.IsAssigned(tab.Document.Nest, machine))
                return;
            if (PlateWorkGuard.IsBusy(tab == nestingTab, new[] { view.PlateView.Tools.Current }))
            {
                await ConfirmDialog.ShowAsync(this, "Machine", PlateWorkGuard.BusyMessage);
                return;
            }

            var nest = tab.Document.Nest;
            try
            {
                using var change = tab.Undo.BeginChange("Machine");
                change.MarkChanged();
                DesktopSettings.Machines.ApplyMachine(nest, machine, view.Plates, new[] { view.PlateView.CutOffSettings });
                change.Complete();
            }
            catch (Exception ex)
            {
                // The step rolled the nest back to its last recorded state.
                ShowNotice($"Could not assign the machine {machine.Name}: {ex.Message}");
            }
            // The sheets' support grid and spacing may have changed.
            view.RefreshInPlace();
            UpdateStatus();
        }
    }
}
