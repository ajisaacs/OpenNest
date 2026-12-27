using System;
using System.Windows.Forms;

namespace OpenNest.Forms
{
    // A nest marked Has Been Cut is read-only (EditNestForm.IsReadOnly): every command that only
    // edits it is disabled while it is the active nest. Commands whose enabling also depends on
    // something else (Clear Nest, Fill Remaining Space, Paste, the cut-off and planning
    // buttons, the Drawing Library) fold the read-only state into their own checks.
    public partial class MainForm
    {
        private ToolStripItem[] nestEditCommands;

        /// <summary>True while the active nest has been cut and must not be edited.</summary>
        private bool ActiveIsReadOnly => activeForm?.IsReadOnly == true;

        private ToolStripItem[] NestEditCommands => nestEditCommands ??= new ToolStripItem[]
        {
            mnuEditCut,
            mnuNestClamps,
            mnuNestSupportGrid,
            mnuNestImportDrawing,
            mnuNestShapeLibrary,
            runAutoNestToolStripMenuItem,
            mnuNestRemoveEmptyPlates,
            mnuNestAutomaticCutOff,
            mnuNestPlanCutting,
            mnuNestRemoveLeadIns,
            mnuNestRemoveImportedLeadIns,
            mnuPlateEdit,
            mnuPlateSetAsDefault,
            mnuPlateCutOff,
            mnuPlateAutomaticCutOff,
            mnuPlateGrainMark,
            mnuPlateEditClamps,
            mnuPlateRotate,
            mnuResizeToFitParts,
            mnuPlateArrange,
            mnuSequenceParts,
            mnuPlatePlanCutting,
            mnuPlatePlaceLeadIn,
            mnuPlateRemoveLeadIns,
        };

        /// <summary>True when Clear Nest has parts to clear on an editable active nest.</summary>
        private bool CanClearActive => activeForm?.PlateManager.CanClearAll == true && !ActiveIsReadOnly;

        /// <summary>True when the active nest is editable and has a plate to fill.</summary>
        private bool CanFillActive =>
            activeForm != null && !ActiveIsReadOnly && FillRemainingSpace.CanFill(activeForm.Nest);

        private void ReadOnlyEnableCheck()
        {
            var editable = !ActiveIsReadOnly;
            foreach (var item in NestEditCommands)
                item.Enabled = editable;
        }

        private void EditForm_ReadOnlyChanged(object sender, EventArgs e)
        {
            if (!ReferenceEquals(sender, activeForm))
                return;
            EnableCheck();
            UpdateUndoMenu();
            statusBar.UpdateAll();
        }
    }
}
