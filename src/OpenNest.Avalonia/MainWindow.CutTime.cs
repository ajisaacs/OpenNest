using System.Linq;
using System.Threading.Tasks;
using Avalonia.Input;
using Avalonia.Interactivity;
using OpenNest.Data;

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

        // The nest's machine, read again, with the rates of the process the nest is cut with. The
        // post's settings may come from the server too, so they are read off the UI thread.
        private static async Task<MachineConfig> LinkedMachineAsync(Nest nest)
        {
            var machines = await DesktopSettings.RefreshMachinesAsync();
            var machine = nest.Machine == null ? null : machines.FirstOrDefault(m => m.Id == nest.Machine.Id);
            return await Task.Run(() => DesktopSettings.Machines.LinkedMachine(machine, nest));
        }

        private async void OnCalculateNestCutTime(object sender, RoutedEventArgs e)
        {
            var view = ActiveView;
            if (view == null || simulator != null || IsNesting(view.Tab, "calculating its cut time"))
                return;
            // As the WinForms app, the machines are read each time it opens.
            var nest = view.Tab.Document.Nest;
            var machine = await LinkedMachineAsync(nest);
            if (closed || ActiveView != view)
                return;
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
            var machine = await LinkedMachineAsync(view.Tab.Document.Nest);
            // The window may have closed, or the user switched tabs, while the machines were read.
            if (closed || ActiveView != view || view.PlateView.Plate == null)
            {
                opening.Dispose();
                if (ReferenceEquals(inspection, opening))
                    inspection = null;
                return;
            }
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
