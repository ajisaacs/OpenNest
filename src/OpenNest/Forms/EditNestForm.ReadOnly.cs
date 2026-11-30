using System;
using System.Windows.Forms;
using OpenNest.Actions;

namespace OpenNest.Forms
{
    // A nest marked Has Been Cut is a record of what ran, so it is read-only: the view still
    // selects, measures, simulates, posts, reports and saves, but nothing changes the nest until
    // Nest > Edit sets another status. The shared recorder refuses any edit that gets through.
    public partial class EditNestForm
    {
        private bool shownReadOnly;

        /// <summary>True while the nest has been cut (<see cref="NestStatuses.IsReadOnly"/>).</summary>
        public bool IsReadOnly => NestStatuses.IsReadOnly(Nest.Status);

        /// <summary>True while edits are off: the nest is read-only or under inspection.</summary>
        internal bool IsEditBlocked => IsInspecting || IsReadOnly;

        /// <summary>Raised after the nest became read-only or editable again.</summary>
        public event EventHandler ReadOnlyChanged;

        /// <summary>Replaces the refusal message box; tests capture the edit's label.</summary>
        internal Action<string> EditRefusedNotice { get; set; }

        /// <summary>
        /// Applies the nest's read-only state to this window: ends any tool but selection,
        /// enables or disables the drawing and plate buttons, retitles the window and raises
        /// <see cref="ReadOnlyChanged"/> when the state changed.
        /// </summary>
        internal void UpdateReadOnly()
        {
            var readOnly = IsReadOnly;
            if (readOnly)
            {
                if (PlateView.Actions.CurrentAction is not ActionSelect)
                    PlateView.SetAction(typeof(ActionSelect));
                addPart = false;
                drawingListBox1.CancelPickup();
            }

            toolStripButton2.Enabled = !readOnly;
            shapeLibraryButton.Enabled = !readOnly;
            editDrawingsButton.Enabled = !readOnly;
            UpdateDrawingLibraryCommand();
            UpdateRemovePlateButton();
            UpdateTitle();

            if (readOnly == shownReadOnly)
                return;
            shownReadOnly = readOnly;
            ReadOnlyChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Tells the user a read-only nest cannot be changed and returns true; false, saying
        /// nothing, while it is editable.
        /// </summary>
        internal bool RefuseIfReadOnly(string label)
        {
            if (!IsReadOnly)
                return false;
            ShowEditRefused(label);
            return true;
        }

        private void ShowEditRefused(string label)
        {
            if (IsDisposed)
                return;
            if (EditRefusedNotice != null)
            {
                EditRefusedNotice(label);
                return;
            }

            MessageBox.Show(DialogOwner,
                $"{Nest.Name} has been cut, so it cannot be changed.\n\n"
                + "To edit it, open Nest > Edit and set its status to something other than Has Been Cut.",
                label, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }
}
