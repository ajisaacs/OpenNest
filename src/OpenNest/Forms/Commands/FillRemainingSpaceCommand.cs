using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenNest.Engine;
using OpenNest.Engine.Jobs;
using OpenNest.Engine.Jobs.Placement;

namespace OpenNest.Forms.Commands
{
    /// <summary>
    /// Nest > Fill Remaining Space from the confirmed dialog to the filled plates: owned modal
    /// progress, a Keep/Discard review with the counts, then one undo record. The review offers
    /// Renest with Fillers, which has a review of its own and falls back on the fill. The caller
    /// owns the busy guard, the nesting lockout and the cancellation source.
    /// </summary>
    internal sealed class FillRemainingSpaceCommand
    {
        private readonly IWin32Window owner;
        private readonly EditNestForm target;
        private readonly FillRemainingSpace fill;

        internal FillRemainingSpaceCommand(IWin32Window owner, EditNestForm target,
            FillRemainingSpace fill)
        {
            this.owner = owner;
            this.target = target;
            this.fill = fill;
        }

        /// <summary>Shows a message instead of a message box; tests set it.</summary>
        internal Action<string> Notice { get; init; }

        /// <summary>Nests one sheet of a renest instead of the selected engine; tests set
        /// it.</summary>
        internal FillerRenest.Solver Solve { get; init; }

        /// <summary>Shows the dialog for <paramref name="target"/>; null when canceled.</summary>
        public static FillRemainingSpaceCommand Prompt(IWin32Window owner, EditNestForm target,
            Action<string> notice = null)
        {
            var fill = new FillRemainingSpace(target.Nest, target.PlateView.Plate);
            using var form = new FillRemainingSpaceForm(fill);
            return form.ShowDialog(owner) == DialogResult.OK && fill.HasFillers
                ? new FillRemainingSpaceCommand(owner, target, fill) { Notice = notice }
                : null;
        }

        /// <summary>
        /// Searches, shows the result and commits it when kept. Canceling <paramref name="cts"/>
        /// discards it all; failures are reported to the user rather than thrown.
        /// </summary>
        public async Task RunAsync(CancellationTokenSource cts)
        {
            try
            {
                var result = await SearchAsync(cts);
                cts.Token.ThrowIfCancellationRequested();
                if (result.Layout.Plates.Count == 0)
                    Tell(fill.NothingFitsMessage(), MessageBoxIcon.Information);
                else
                    await ReviewFillAsync(result, cts);
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested)
            {
                // Stop discards the layout found so far.
            }
            catch (Exception ex)
            {
                Tell($"The space was not filled: {ex.Message}", MessageBoxIcon.Error);
            }
        }

        /// <summary>
        /// Runs the search off the UI thread behind the progress window. It offers no layouts to
        /// pick from: those are ranked by part area, which can favor one with fewer sets.
        /// </summary>
        private async Task<FillerFillResult> SearchAsync(CancellationTokenSource cts)
        {
            using var progressForm = NewProgressForm(cts, FillRemainingSpace.Title);
            var progress = new Progress<NestProgress>(report =>
            {
                if (!target.IsDisposed && !cts.IsCancellationRequested)
                    progressForm.UpdateProgress(report);
            });
            var strategy = EngineSelection.FillStrategy;
            var search = RunThenCloseAsync(progressForm,
                () => fill.Run(strategy, progress, cts.Token));
            // Owned modal progress holds the drawings and plates still until the search ends.
            if (!search.IsCompleted)
                progressForm.ShowDialog(owner);
            return await search;
        }

        /// <summary>
        /// Runs the renest behind the progress window, whose Stop keeps the best so far;
        /// canceling <paramref name="cts"/> itself discards everything.
        /// </summary>
        private async Task<FillerRenestResult> RenestAsync(FillerFillResult quick,
            CancellationTokenSource cts)
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
            using var progressForm = NewProgressForm(stop, FillRemainingSpace.RenestTitle);
            var progress = new Progress<NestProgress>(report =>
            {
                if (!target.IsDisposed && !stop.IsCancellationRequested)
                    progressForm.UpdateProgress(report);
            });
            var engine = EngineSelection.EngineName;
            var options = fill.RenestOptions;
            var solve = Solve ?? ((items, stock) => NestPipeline.Run(
                new NestPipelineRequest(engine, items, new[] { stock }, options),
                JobEngineNest.CreateProgress(engine, progress), stop.Token));
            var search = RunThenCloseAsync(progressForm,
                () => fill.Renest(quick, solve, stop.Token));
            if (!search.IsCompleted)
                progressForm.ShowDialog(owner);
            var result = await search;
            cts.Token.ThrowIfCancellationRequested();
            return result;
        }

        private static NestProgressForm NewProgressForm(CancellationTokenSource stop,
            string title) => new(stop)
            {
                Text = title,
                AllowAccept = false,
                HoldOpenUntilCompleted = true,
            };

        private static async Task<T> RunThenCloseAsync<T>(NestProgressForm progressForm,
            Func<T> run)
        {
            try
            {
                return await Task.Run(run);
            }
            finally
            {
                progressForm.ShowCompleted();
                progressForm.Close();
            }
        }

        /// <summary>Reviews the fill, again after a renest that found nothing better or was
        /// discarded, until it is kept or discarded.</summary>
        private async Task ReviewFillAsync(FillerFillResult result, CancellationTokenSource cts)
        {
            var offerRenest = fill.CanRenest;
            while (true)
            {
                var lines = new List<string> { fill.Describe(result) };
                lines.AddRange(fill.SkippedPlates);
                if (offerRenest)
                    lines.Add($"{FillRemainingSpace.RenestTitle} may fit more. It moves the parts "
                        + "already placed and can take several minutes.");
                if (offerRenest || !fill.CanRenest)
                    lines.AddRange(fill.PlatesNotRenested);
                var answer = Review(FillRemainingSpace.Title, fill.Propose(result), lines,
                    offerRenest);
                if (answer != DialogResult.Retry)
                    return;

                offerRenest = false;
                var renest = await RenestAsync(result, cts);
                if (renest.Plates.Count == 0)
                    Tell("No more would fit. The fill you just reviewed is still there to keep.",
                        MessageBoxIcon.Information);
                else if (Review(FillRemainingSpace.RenestTitle, fill.Propose(renest), new[]
                    {
                        fill.Describe(renest),
                        $"The fill without moving parts: {fill.Describe(result)}",
                        "The parts already placed have moved. Discard goes back to that fill.",
                    }, offerRenest: false) == DialogResult.OK)
                    return;
            }
        }

        /// <summary>Shows a proposal and commits it when kept.</summary>
        private DialogResult Review(string title, CurrentPlatesProposal proposal,
            IEnumerable<string> lines, bool offerRenest)
        {
            using (var review = new NestReviewForm($"Review {title}", proposal.Sheets,
                acceptedViolations: 0, proposal.Unplaced, target.PlateView.ColorScheme,
                string.Join("\r\n", lines)))
            {
                if (offerRenest)
                    review.OfferRetry(FillRemainingSpace.RenestTitle);
                var answer = review.ShowDialog(owner);
                if (answer != DialogResult.OK)
                    return answer;
            }
            if (!target.IsDisposed && !target.RefuseIfReadOnly(FillRemainingSpace.Title))
                Keep(proposal);
            return DialogResult.OK;
        }

        private void Keep(CurrentPlatesProposal proposal)
        {
            fill.Keep(proposal, target.PlateManager, label => target.BeginChange(label));
            target.PlateView.Invalidate();
            target.UpdatePlateList();
            target.UpdateDrawingList();
        }

        private void Tell(string message, MessageBoxIcon icon)
        {
            if (Notice != null)
                Notice(message);
            else
                MessageBox.Show(owner, message, FillRemainingSpace.Title,
                    MessageBoxButtons.OK, icon);
        }
    }
}
