using System.Linq;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace OpenNest.Avalonia
{
    /// <summary>
    /// Nest &gt; Calculate Cut Time and Plate &gt; Simulate Cutting (also
    /// on the toolbar), as the WinForms main window. Calculate Cut Time shows the timing
    /// with the nest's machine's values, which its boxes override. The simulator holds the nest
    /// view-only while it is open: only the plate view, its header's plate and zoom buttons and
    /// the zoom keys stay live, and Escape closes it.
    /// </summary>
    public partial class MainWindow
    {
        private CutSimulatorWindow simulator;
        private InspectionLock inspection;

        private void UpdateCutTimeCommands()
        {
            var hasPlate = ActiveView?.PlateView.Plate != null;
            SimulateCuttingMenuItem.IsEnabled = hasPlate;
            SimulateCuttingButton.IsEnabled = hasPlate;
            NestCutTimeMenuItem.IsEnabled = ActiveView != null;
        }

        private async void OnCalculateNestCutTime(object sender, RoutedEventArgs e)
        {
            var view = ActiveView;
            if (view == null || simulator != null || IsNesting(view.Tab, "calculating its cut time"))
                return;
            // As the WinForms app, the machines are read each time it opens.
            var machines = await DesktopSettings.RefreshMachinesAsync();
            if (closed || ActiveView != view)
                return;
            var nest = view.Tab.Document.Nest;
            var machine = nest.Machine == null ? null : machines.FirstOrDefault(m => m.Id == nest.Machine.Id);
            await TimingDialog.ShowAsync(this, nest, machine, saveSettings: !snapshotMode);
        }

        private async void OnSimulateCutting(object sender, RoutedEventArgs e)
        {
            if (simulator != null)
            {
                simulator.Activate();
                return;
            }
            var view = ActiveView;
            if (view?.PlateView.Plate == null || IsNesting(view.Tab, "simulating its cutting"))
                return;
            // As WinForms: the plate tool ends and the nest is view-only until the simulator closes.
            // The lock is taken before the machines are read, so Auto Nest, Nest > Edit or
            // another edit cannot start while they load and then run under the simulator.
            view.PlateView.Tools.EndTool();
            view.CancelPickup();
            var opening = new InspectionLock(this, view.PlateView, view.InspectionControls);
            inspection = opening;
            var machines = await DesktopSettings.RefreshMachinesAsync();
            // The window may have closed, or the user switched tabs, while the machines were read.
            if (closed || ActiveView != view || view.PlateView.Plate == null)
            {
                opening.Dispose();
                if (ReferenceEquals(inspection, opening))
                    inspection = null;
                return;
            }
            var nestMachine = view.Tab.Document.Nest.Machine;
            var machine = nestMachine == null ? null : machines.FirstOrDefault(m => m.Id == nestMachine.Id);
            simulator = new CutSimulatorWindow(view, machine);
            simulator.Closed += (_, _) =>
            {
                inspection?.Dispose();
                inspection = null;
                simulator = null;
            };
            simulator.Show(this);
        }

        /// <summary>
        /// While the simulator or Plan Cutting is open (or opening), as the WinForms main window
        /// while inspecting: Escape closes it, the zoom keys zoom, and other Ctrl, Alt and command
        /// shortcuts (which could change the nest) are swallowed. True when the key was taken.
        /// </summary>
        private bool ProcessInspectionKeys(KeyEventArgs e)
        {
            // Also while either is opening: the lock is already held then.
            if (inspection == null)
                return false;
            var modifiers = e.KeyModifiers;
            if (e.Key == Key.Escape && modifiers == KeyModifiers.None)
            {
                simulator?.Close();
                planCuttingView?.PlanCutting?.RequestClose();
                return true;
            }
            if (modifiers == KeyModifiers.Control && e.Key is Key.OemPlus or Key.Add)
            {
                OnZoomIn(null, null);
                return true;
            }
            if (modifiers == KeyModifiers.Control && e.Key is Key.OemMinus or Key.Subtract)
            {
                OnZoomOut(null, null);
                return true;
            }
            // F5 and F6 open the increment dialogs, whose menu items are locked.
            return (modifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) != 0
                || e.Key is Key.F5 or Key.F6;
        }
    }
}
