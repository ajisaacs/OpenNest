using System;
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
    /// progress, a Keep/Discard review with the counts, then one undo record. The caller owns
    /// the busy guard, the nesting lockout and the cancellation source.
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
                    ReviewAndKeep(result);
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
            using var progressForm = new NestProgressForm(cts)
            {
                Text = FillRemainingSpace.Title,
                AllowAccept = false,
                HoldOpenUntilCompleted = true,
            };
            var progress = new Progress<NestProgress>(report =>
            {
                if (!target.IsDisposed && !cts.IsCancellationRequested)
                    progressForm.UpdateProgress(report);
            });
            var search = SearchThenCloseAsync(progressForm, progress, cts.Token);
            // Owned modal progress holds the drawings and plates still until the search ends.
            if (!search.IsCompleted)
                progressForm.ShowDialog(owner);
            return await search;
        }

        private async Task<FillerFillResult> SearchThenCloseAsync(NestProgressForm progressForm,
            IProgress<NestProgress> progress, CancellationToken token)
        {
            var strategy = EngineSelection.FillStrategy;
            try
            {
                return await Task.Run(() => fill.Run(strategy, progress, token));
            }
            finally
            {
                progressForm.ShowCompleted();
                progressForm.Close();
            }
        }

        private void ReviewAndKeep(FillerFillResult result)
        {
            var proposal = fill.Propose(result);
            var note = string.Join("\r\n", fill.SkippedPlates.Prepend(fill.Describe(result)));
            using (var review = new NestReviewForm($"Review {FillRemainingSpace.Title}",
                proposal.Sheets, acceptedViolations: 0, proposal.Unplaced,
                target.PlateView.ColorScheme, note))
            {
                if (review.ShowDialog(owner) != DialogResult.OK)
                    return;
            }
            if (target.IsDisposed || target.RefuseIfReadOnly(FillRemainingSpace.Title))
                return;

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
