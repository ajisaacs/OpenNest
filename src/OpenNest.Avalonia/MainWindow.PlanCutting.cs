using System;
using System.Threading.Tasks;
using Avalonia.Interactivity;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.CNC.Thermal;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Forms;

namespace OpenNest.Avalonia
{
    /// <summary>
    /// Plate &gt; Plan Cutting, as the WinForms main window for the plate on screen: the nest is
    /// view-only while the side panel is open (only the plate view, its header and the panel
    /// stay live; Escape closes it), the plan is drawn on the plate, and Apply records it as
    /// one "Plan Cutting" step.
    /// </summary>
    public partial class MainWindow
    {
        // The nest view whose side panel shows Plan Cutting, or null.
        private NestView planCuttingView;

        private void UpdatePlanCuttingCommands() =>
            PlanCuttingMenuItem.IsEnabled = ActiveView?.PlateView.Plate != null;

        private async void OnPlanCutting(object sender, RoutedEventArgs e)
        {
            var view = ActiveView;
            if (view?.PlateView.Plate == null || inspection != null
                || IsNesting(view.Tab, "planning its cutting"))
                return;
            var nest = view.Tab.Document.Nest;
            if (view.Tab.Undo.IsReadOnly)
            {
                // As WinForms: a cut nest can be validated, never planned.
                await ConfirmDialog.ShowAsync(this, "Plan Cutting",
                    $"{nest.Name} has been cut, so it cannot be changed.\n\nTo edit it, open "
                    + "Nest > Edit and set its status to something other than Has Been Cut.");
                return;
            }
            // As WinForms: the plate tool ends and the nest is view-only until the panel closes.
            // The lock is taken before the settings are read, so nothing can change the plate
            // while they load.
            view.PlateView.Tools.EndTool();
            view.CancelPickup();
            var opening = new InspectionLock(this, view.PlateView, view.InspectionControls);
            inspection = opening;
            var plate = view.PlateView.Plate;
            PlanInputs inputs;
            try
            {
                inputs = await Task.Run(() => ReadPlanInputs(nest, plate));
            }
            catch (Exception ex)
            {
                ReleasePlanCuttingLock(opening);
                if (!closed)
                    await ConfirmDialog.ShowAsync(this, "Plan Cutting",
                        "The cutting settings could not be read, so nothing was planned.\n\n"
                        + ex.Message);
                return;
            }
            // The window may have closed, or the user switched tabs, while the settings were read.
            if (closed || ActiveView != view || !ReferenceEquals(view.PlateView.Plate, plate))
            {
                ReleasePlanCuttingLock(opening);
                return;
            }
            var session = new PlanCuttingSession(view, plate, nest.Plates.IndexOf(plate) + 1,
                inputs.Parameters, nest.Units, inputs.Effort, inputs.CutTimes,
                inputs.ThermalMaterial);
            planCuttingView = view;
            planCuttingLock = opening;
            view.PlanCuttingClosed += OnPlanCuttingClosed;
            view.OpenPlanCutting(session);
            session.Start();
        }

        // The lock Plan Cutting holds while its panel is open.
        private InspectionLock planCuttingLock;

        private async void OnPlanCuttingClosed(object sender, PlanCuttingSession session)
        {
            var view = (NestView)sender;
            view.PlanCuttingClosed -= OnPlanCuttingClosed;
            planCuttingView = null;
            ReleasePlanCuttingLock(planCuttingLock);
            planCuttingLock = null;
            view.PlateView.Focus();
            // As WinForms: an applied plan whose display did not fully refresh says so.
            var commit = session.CommitResult;
            if (commit is { Status: CuttingCommitStatus.Applied, RefreshErrors.Count: > 0 }
                && !closed)
                await ConfirmDialog.ShowAsync(this, "Plan Cutting",
                    "The cutting plan was applied, but part of the display did not refresh: "
                    + commit.RefreshErrors[0].Message);
        }

        private void ReleasePlanCuttingLock(InspectionLock opening)
        {
            opening.Dispose();
            if (ReferenceEquals(inspection, opening))
                inspection = null;
        }

        private sealed record PlanInputs(CuttingParameters Parameters, double Effort,
            CutParameters CutTimes, ThermalMaterial ThermalMaterial);

        // As WinForms reads them when the panel opens: the nest's cutting settings for the plate,
        // the planning effort, the cut-time feeds a heat-aware order times with, and the
        // material's thermal properties. Off the UI thread: the machines may come from the server.
        private static PlanInputs ReadPlanInputs(Nest nest, Plate plate)
        {
            var machines = DesktopSettings.Machines;
            var machine = machines.FindMachine(nest.Machine);
            var settings = UserSettingsFile.Read(UserSettingsFile.DefaultPath);
            return new PlanInputs(
                machines.CuttingParametersFor(plate, nest),
                DesktopOptions.Read(settings).CuttingPlanEffort,
                SavedCutTimeSettings.Read(settings).ToCutParameters(nest, machine),
                machines.ThermalMaterialFor(nest));
        }
    }
}
