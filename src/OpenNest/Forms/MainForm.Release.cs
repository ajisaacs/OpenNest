using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenNest.Controls;
using OpenNest.Data;
using OpenNest.Data.MaterialLedger;
using OpenNest.Desktop;
using OpenNest.Engine.Jobs;
using OpenNest.Forms.Commands;

namespace OpenNest.Forms
{
    /// <summary>
    /// Make Nests with Nest after release ticked nests here, where the operator can watch: each
    /// built nest opens in its own tab before it is saved and Auto Nest runs on it with the
    /// usual progress window and plan strip, one nest at a time in plan order. Use This Layout
    /// stops a search on the card picked; a search that finishes with several layouts waits
    /// <see cref="ReleaseChoiceTimeout"/> for a pick (a pick stops the countdown), then goes on
    /// with the engine's result. The release keeps only a valid layout, as headless
    /// (<see cref="NestRenest"/>), without the Keep or validation review. Stop in the progress window, or switching tabs, stops the release.
    /// Once saved, a tab is bound to its server record; a tab whose nest was not saved
    /// (refused, failed or stopped before upload) is closed.
    /// </summary>
    public partial class MainForm : IReleaseNestingHost
    {
        /// <summary>How long a released nest's finished search waits for a layout pick.</summary>
        internal static readonly TimeSpan ReleaseChoiceTimeout = TimeSpan.FromSeconds(5);

        // Tabs Make Nests opened for nests it has not saved yet.
        private readonly List<EditNestForm> releaseTabs = new();

        /// <summary>
        /// Solves a released nest's Auto Nest behind the progress window; replaced by tests,
        /// which cannot wait on its modal loop.
        /// </summary>
        internal Func<EditNestForm, NestPipelineRequest, CancellationTokenSource, Task<NestPipelineResult>> SolveReleasedNest { get; set; }

        void IReleaseNestingHost.Begin()
        {
            releaseTabs.Clear();
            // The nests being released are not edited until they are saved.
            SetNestingLockout(true);
            BringForward();
        }

        async Task<SetReleaseRenest> IReleaseNestingHost.RenestAsync(Nest nest,
            ReleaseLedgerStock ledger, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(nest);
            token.ThrowIfCancellationRequested();
            LoadNest(nest, ActiveMdiChild?.WindowState ?? FormWindowState.Maximized);
            var tab = MdiChildren.OfType<EditNestForm>().Last(f => ReferenceEquals(f.Nest, nest));
            releaseTabs.Add(tab);
            tab.Activate();

            // A merged draft's sheets are already gone; whatever the new nest started with goes too.
            if (tab.PlateManager.CanClearAll)
                tab.ClearNest();
            nest.UpdateDrawingQuantities();

            var renested = await NestInTabAsync(tab, ledger, token);
            return new SetReleaseRenest(renested.Nested, renested.Note);
        }

        /// <summary>
        /// Auto Nest without its dialog on <paramref name="tab"/>'s nest, which has no parts
        /// placed: the progress window and plan strip, a layout pick that waits
        /// <see cref="ReleaseChoiceTimeout"/>, and only a valid layout kept, as one undo step per
        /// stage. Shared by Make Nests and File-mode Import BOM. Throws
        /// <see cref="OperationCanceledException"/> when it is stopped; the caller owns the
        /// nesting lockout.
        /// </summary>
        private async Task<ReleaseRenestResult> NestInTabAsync(EditNestForm tab, ReleaseLedgerStock ledger,
            CancellationToken token)
        {
            var nest = tab.Nest;
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
            // As for Auto Nest, switching tabs while it runs (or reads the ledger) stops it.
            nestingCts = cts;
            ReleaseRenestResult renested;
            try
            {
                // Ledger stock first, then the plate defaults: each stage is its own Auto Nest
                // run and undo step, with its ledger codes recorded in that step.
                var solve = SolveReleasedNest
                    ?? ((t, r, c) => AutoNestCommand.SolveAsync(this, t, r, c,
                        chooseLayout: true, choiceTimeout: ReleaseChoiceTimeout));
                renested = await ReleaseRenest.RunAsync(nest, ledger, EngineSelection.EngineName,
                    AutoNestForm.DefaultMinRemnantSize,
                    request => solve(tab, request, cts),
                    (r, finish) =>
                    {
                        using var change = tab.BeginChange("Auto Nest");
                        change.MarkChanged();
                        var applied = NestPipelineCommit.ApplyToEmptyPlates(r, tab.PlateManager,
                            token: cts.Token);
                        finish(applied);
                        change.Complete();
                        return applied;
                    }, cts.Token);
            }
            finally
            {
                nestingCts = null;
            }

            foreach (var (code, location) in renested.LedgerLocations)
                tab.LedgerLocations[code] = location;
            if (renested.Nested)
            {
                tab.UpdatePlateList();
                tab.PlateManager.LoadFirst();
            }
            tab.PlateView.ZoomToFit();
            return renested;
        }

        void IReleaseNestingHost.End(SetReleaseResult result)
        {
            // Saved nests were bound to their records and left the list; the rest were never
            // saved and go without asking: Save would be refused while they are listed, and
            // saving one now would make a nest outside the release.
            var unsaved = releaseTabs.ToList();
            releaseTabs.Clear();
            foreach (var tab in unsaved)
            {
                if (!tab.IsDisposed)
                    tab.CloseDiscardingChanges();
            }
            SetNestingLockout(false);

            var first = result?.Created.FirstOrDefault()?.Nest;
            MdiChildren.OfType<EditNestForm>().FirstOrDefault(f => first != null && ReferenceEquals(f.Nest, first))?.Activate();
            BringForward();
        }

        // A nest Make Nests is releasing is saved by the release; a Save now would make a second nest.
        private bool RefuseSaveDuringRelease(EditNestForm form)
        {
            if (!releaseTabs.Contains(form))
                return false;
            MessageBox.Show(this, $"'{form.Nest.Name}' is being released. Make Nests saves it when it finishes.",
                "Save", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return true;
        }

        private void BringForward()
        {
            if (WindowState == FormWindowState.Minimized)
                WindowState = FormWindowState.Normal;
            Activate();
        }
    }
}
