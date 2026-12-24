using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Forms;
using OpenNest.Undo;

namespace OpenNest.Avalonia
{
    public partial class NestView : IPlanCuttingHost
    {
        /// <summary>
        /// What stays live while the nest is inspected, as the WinForms nest window's plate
        /// buttons and zoom buttons: the plate view, the header above it and the side panel.
        /// </summary>
        internal IReadOnlyCollection<Control> InspectionControls =>
            new Control[] { Canvas, PlateHeader, SidePanel };

        private (double Scale, double OriginX, double OriginY) inspectionViewport;
        // The proposal drawn on the canvas, to tell a new plate's plan from the one shown.
        private Plate drawnPreview;

        /// <summary>The Plan Cutting session shown in the side panel, or null.</summary>
        internal PlanCuttingSession PlanCutting { get; private set; }

        /// <summary>
        /// Raised with the session once the Plan Cutting panel closed and the view was put back.
        /// </summary>
        internal event EventHandler<PlanCuttingSession> PlanCuttingClosed;

        /// <summary>
        /// Shows <paramref name="session"/> in the side panel, as the WinForms nest window: the
        /// panel opens beside the plate view, the plan is drawn on the plate while it still
        /// matches, and closing puts the planned plate and its zoom back. The caller holds the
        /// inspection lock and starts the session.
        /// </summary>
        internal void OpenPlanCutting(PlanCuttingSession session)
        {
            PlanCutting = session;
            inspectionViewport = Canvas.CaptureViewport();
            ShowSidePanel(CreatePlanCuttingPanel(session), PlanCuttingSession.Title);
            Canvas.ProposalStale += OnProposalStale;
            session.Changed += OnPlanCuttingChanged;
            session.Closed += OnPlanCuttingClosed;
        }

        /// <summary>
        /// Raised with the session when its panel's Leads &amp; Tabs is clicked; the window shows
        /// the cutting settings dialog.
        /// </summary>
        internal event EventHandler<PlanCuttingSession> PlanCuttingSettingsRequested;

        private PlanCuttingPanel CreatePlanCuttingPanel(PlanCuttingSession session)
        {
            var panel = new PlanCuttingPanel(session);
            panel.SettingsRequested += (_, _) =>
                PlanCuttingSettingsRequested?.Invoke(this, session);
            panel.FixRequested += async (_, _) => await FixPlannedDrawingsAsync(session);
            return panel;
        }

        // Plan Cutting's Fix Drawing: asks, closes the gaps, redraws the parts and replans.
        private async Task FixPlannedDrawingsAsync(PlanCuttingSession session)
        {
            if (TopLevel.GetTopLevel(this) is not Window owner)
                return;
            var drawings = session.FixableDrawings;
            if (!await ConfirmDialog.AskAsync(owner, OutlineGapText.FixCommand, session.FixDrawingsQuestion,
                    OutlineGapText.FixCommand))
                return;
            // The plan may have been restarted or closed while the question was open.
            if (!ReferenceEquals(PlanCutting, session) || !ReferenceEquals(drawings, session.FixableDrawings))
                return;
            session.FixDrawings();
        }

        // Draws the plan on the plate while it matches, fitted as WinForms shows a plate's plan.
        // After ◀ or ▶ the plate on screen changed, so its own plan replaces the one drawn.
        private void OnPlanCuttingChanged(object sender, EventArgs e)
        {
            var session = (PlanCuttingSession)sender;
            var preview = session.CurrentPreview();
            if (preview == null)
            {
                Canvas.ClearProposal();
                drawnPreview = null;
                return;
            }
            if (Canvas.HasProposal && ReferenceEquals(drawnPreview, preview))
                return;
            Canvas.ClearProposal();
            drawnPreview = preview;
            // Drawn only while the session still offers this very proposal.
            Canvas.ShowProposal(preview, () => ReferenceEquals(session.CurrentPreview(), preview));
            Canvas.ZoomToFit();
        }

        // The plate changed under a drawn plan: the session says so and drops it.
        private void OnProposalStale(object sender, EventArgs e) => PlanCutting?.IsPreviewCurrent();

        private void OnPlanCuttingClosed(object sender, EventArgs e)
        {
            var session = (PlanCuttingSession)sender;
            session.Changed -= OnPlanCuttingChanged;
            session.Closed -= OnPlanCuttingClosed;
            Canvas.ProposalStale -= OnProposalStale;
            PlanCutting = null;
            drawnPreview = null;
            Canvas.ClearProposal();
            HideSidePanel();
            // As WinForms: the plate on screen when the panel opened, and its zoom, come back,
            // whichever plate ◀/▶ showed last.
            var opened = session.OpenedPlate;
            var index = Tab.Document.Nest.Plates.IndexOf(opened);
            if (index >= 0 && !ReferenceEquals(Canvas.Plate, opened))
                ShowPlate(index);
            if (ReferenceEquals(Canvas.Plate, opened))
            {
                ViewArea.UpdateLayout();
                Canvas.RestoreViewport(inspectionViewport);
            }
            PlanCuttingClosed?.Invoke(this, session);
        }

        private void ShowSidePanel(Control content, string title)
        {
            SidePanelContent.Content = content;
            SidePanelTitle.Text = title;
            SidePanel.IsVisible = SidePanelSplitter.IsVisible = true;
        }

        private void HideSidePanel()
        {
            SidePanel.IsVisible = SidePanelSplitter.IsVisible = false;
            SidePanelContent.Content = null;
            SidePanelTitle.Text = string.Empty;
        }

        /// <summary>The side panel's ×, as Escape: closes Plan Cutting without applying.</summary>
        private void OnSidePanelClose(object sender, RoutedEventArgs e) =>
            PlanCutting?.RequestClose();

        Plate IPlanCuttingHost.ShownPlate => Canvas.Plate;

        bool IPlanCuttingHost.ShowPlate(Plate plate)
        {
            var index = Tab.Document.Nest.Plates.IndexOf(plate);
            if (index < 0)
                return false;
            ShowPlate(index);
            return ReferenceEquals(Canvas.Plate, plate);
        }

        ChangeScope IPlanCuttingHost.BeginChange(string label) => Tab.Undo.BeginChange(label);

        void IPlanCuttingHost.Post(Action action) => Dispatcher.UIThread.Post(action);

        IReadOnlyList<Plate> IPlanCuttingHost.NestPlates => Tab.Document.Nest.Plates.ToList();

        // The key WinForms' CuttingPlanAllPlates setting is stored under. Saved on the UI thread,
        // as WinForms saves its settings.
        void IPlanCuttingHost.RememberScope(bool allPlates) =>
            UserSettingsFile.Update(UserSettingsFile.DefaultPath,
                settings => settings[PlanCuttingSession.AllPlatesSetting] =
                    UserSettingText.Format(allPlates));

        /// <summary>
        /// Raised with the reason when edited cutting settings could not reach the nest's
        /// machine and were kept on this PC instead; the window shows it.
        /// </summary>
        internal event EventHandler<string> CuttingSettingsWarning;

        // On the UI thread, as WinForms: this PC's copy lives in user-settings.json.
        void IPlanCuttingHost.SaveCuttingParameters(
            OpenNest.CNC.CuttingStrategy.CuttingParameters parameters) =>
            DesktopSettings.Machines.SaveCuttingParameters(Tab.Document.Nest, parameters,
                message => CuttingSettingsWarning?.Invoke(this, message));
    }
}
