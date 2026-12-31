using System;
using System.ComponentModel;
using System.Windows.Forms;
using OpenNest.Controls;

namespace OpenNest.Forms
{
    // The bar under the preview: fixes the shown drawing could use, the checks, and the Tools
    // and View menus.
    public partial class CadConverterForm
    {
        private void StyleToolbar()
        {
            FlatButtonStyle.Fix(btnSeparate);
            FlatButtonStyle.Confirm(btnMakeDrawings);
            FlatButtonStyle.Plain(btnCancelSeparate);
            FlatButtonStyle.Fix(btnSimplify);
            FlatButtonStyle.Plain(btnDimension);
            FlatButtonStyle.Plain(btnHoleTable);
            FlatButtonStyle.Plain(btnTools);
            FlatButtonStyle.Plain(btnView);
        }

        // Each fix shows only when the drawing needs it, and a preview hides the others so
        // there is one decision to make.
        private void ShowFixes()
        {
            var separate = IsSeparating || SeparableCount > 0;
            var simplify = !IsSeparating && simplifiableCount > 0;

            btnSimplify.Text = $"Simplify ({simplifiableCount})";
            detailBar.SuspendLayout();
            separateGroup.Visible = separate;
            btnSimplify.Visible = simplify;
            fixDivider.Visible = separate || simplify;
            KeepFixesInOrder();
            detailBar.ResumeLayout();
        }

        // Windows creates a hidden control only when it is first shown, and WinForms then moves
        // it among its neighbors.
        private void KeepFixesInOrder()
        {
            Control[] fixes = [separateGroup, btnSimplify, fixDivider];
            for (var i = 0; i < fixes.Length; i++)
                detailBar.Controls.SetChildIndex(fixes[i], i);
        }

        // Escape ends what is under way in the view first: a pick, then a selection.
        private bool CancelPreview()
        {
            if (!IsSeparating || entityView1.UsesEscape)
                return false;
            CancelSeparate();
            return true;
        }

        private void OnToolsClicked(object sender, EventArgs e) => ShowMenu(toolsMenu, btnTools);

        private void OnViewClicked(object sender, EventArgs e) => ShowMenu(viewMenu, btnView);

        // The bar is at the bottom of the window, so its menus open upward.
        private static void ShowMenu(ContextMenuStrip menu, Control button) =>
            menu.Show(button, System.Drawing.Point.Empty, ToolStripDropDownDirection.AboveRight);

        private void OnToolsMenuOpening(object sender, CancelEventArgs e)
        {
            var item = CurrentItem;
            mnuSplit.Enabled = item != null;
            mnuScale.Enabled = item != null;
            mnuFlip.Enabled = item != null;
            mnuFlip.Checked = item is { IsFlipped: true };
            mnuTreadSide.Enabled = item != null;
            mnuTreadUp.Checked = item?.TreadSide == TreadSide.Up;
            mnuTreadDown.Checked = item?.TreadSide == TreadSide.Down;
            mnuTreadNotSet.Checked = item?.TreadSide == TreadSide.NotSet;
            mnuSimplify.Enabled = item != null;
            mnuLabelBox.Enabled = item != null;
            mnuExport.Enabled = item != null;

            var hasBox = item?.LabelBox != null;
            mnuTurnLabelBox.Enabled = hasBox;
            mnuLevelLabelBox.Enabled = hasBox;
            mnuRemoveLabelBox.Enabled = hasBox;
        }
    }
}
