using System;
using Avalonia.Threading;

namespace OpenNest.Avalonia.Controls
{
    /// <summary>
    /// Plan Cutting's preview, as the WinForms plate view's proposal display: the proposed
    /// plate's parts (numbered in the proposed order), lead-ins, rapids and cut-offs are drawn
    /// over the live sheet in place of the plate's own, while the plan still matches the plate.
    /// </summary>
    public sealed partial class PlateCanvas
    {
        private Plate proposal;
        private Func<bool> proposalIsCurrent;

        /// <summary>
        /// Raised (after the frame) when a drawn proposal no longer matches the plate, so the
        /// owner can invalidate its plan; the proposal is no longer drawn.
        /// </summary>
        public event EventHandler ProposalStale;

        /// <summary>True while a proposal is drawn in place of the plate.</summary>
        public bool HasProposal => proposal != null;

        /// <summary>
        /// Draws <paramref name="value"/> in place of the plate's parts while
        /// <paramref name="isCurrent"/> (checked at every frame) holds. Only while edits are
        /// locked: the plate under a proposal must not change.
        /// </summary>
        public void ShowProposal(Plate value, Func<bool> isCurrent)
        {
            if (!EditsLocked)
                throw new InvalidOperationException(
                    "A proposal is shown only while edits are locked.");
            ArgumentNullException.ThrowIfNull(isCurrent);
            proposal = value;
            proposalIsCurrent = value == null ? null : isCurrent;
            InvalidateVisual();
        }

        /// <summary>Draws the plate's own parts again.</summary>
        public void ClearProposal()
        {
            if (proposal == null)
                return;
            proposal = null;
            proposalIsCurrent = null;
            TrimCache();
            InvalidateVisual();
        }

        // A stale proposal is not drawn; nothing may change during a render, so the owner hears
        // of it once the frame is done.
        private Plate ProposalToDraw()
        {
            if (proposal == null)
                return null;
            if (proposalIsCurrent?.Invoke() == true)
                return proposal;
            var stale = proposal;
            Dispatcher.UIThread.Post(() =>
            {
                if (!ReferenceEquals(proposal, stale))
                    return;
                ClearProposal();
                ProposalStale?.Invoke(this, EventArgs.Empty);
            });
            return null;
        }
    }
}
