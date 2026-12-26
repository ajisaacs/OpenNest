using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using OpenNest.Controls;
using OpenNest.Dimensions;

namespace OpenNest.Forms
{
    // The Dimension Check: the dimensions each file carries, compared with its geometry when it
    // was imported. See docs/dimension-check.md.
    public partial class CadConverterForm
    {
        private DimensionCheckForm dimensionCheck;
        private ToolTip dimensionCheckTips;

        private void OnDimensionCheckClick(object sender, EventArgs e)
        {
            if (dimensionCheck == null || dimensionCheck.IsDisposed)
            {
                dimensionCheck = new DimensionCheckForm();
                var corner = entityView1.PointToScreen(new Point(entityView1.Width, 0));
                dimensionCheck.Location =
                    new Point(corner.X - dimensionCheck.Width - 12, corner.Y + 12);
                dimensionCheck.FindingSelected += (_, finding) =>
                    entityView1.CheckedSpan = SpanOf(finding);
                dimensionCheck.FormClosed += (_, _) =>
                {
                    dimensionCheck = null;
                    entityView1.CheckedSpan = null;
                };
                dimensionCheck.Show(this);
            }
            else
            {
                dimensionCheck.Activate();
            }

            RefreshDimensionCheck();
        }

        // Shows the current file's findings in the open window and flags the button when any
        // dimension differs.
        private void RefreshDimensionCheck()
        {
            var item = CurrentItem;
            var result = item?.DimensionFindings ?? DimensionCheckResult.None;
            entityView1.CheckedSpan = null;
            FlagDifferingDimensions(result);

            if (dimensionCheck != null && !dimensionCheck.IsDisposed)
                dimensionCheck.ShowResult(result, item?.Name);
        }

        // Red with the count, kept short so the bottom bar still fits; the tooltip says why.
        private void FlagDifferingDimensions(DimensionCheckResult result)
        {
            components ??= new System.ComponentModel.Container();
            dimensionCheckTips ??= new ToolTip(components);
            if (result.Differing > 0)
            {
                btnDimensionCheck.Text = $"Check Dims ({result.Differing})";
                btnDimensionCheck.BackColor = Color.FromArgb(200, 60, 40);
                btnDimensionCheck.ForeColor = Color.White;
                dimensionCheckTips.SetToolTip(btnDimensionCheck,
                    $"{DimensionCheckText.Differing(result)} from the geometry: "
                        + "the part would not be cut as dimensioned");
            }
            else
            {
                btnDimensionCheck.Text = "Check Dims...";
                btnDimensionCheck.BackColor = SystemColors.Control;
                btnDimensionCheck.ForeColor = SystemColors.ControlText;
                dimensionCheckTips.SetToolTip(btnDimensionCheck,
                    "Compare the dimensions on the drawing with what its geometry measures");
            }
        }

        // The points a finding measured between; null when nothing was measured on this geometry.
        private static (Geometry.Vector, Geometry.Vector)? SpanOf(DimensionFinding finding) =>
            finding is { Measured: not null }
                ? (finding.Dimension.First, finding.Dimension.Second)
                : null;

        // Accepting drawings whose dimensions differ from their geometry is asked about every
        // time: the parts are cut as drawn.
        private void OnAcceptingDrawings(object sender, FormClosingEventArgs e)
        {
            if (DialogResult != DialogResult.OK)
                return;

            var question = DimensionCheckText.AcceptQuestion(
                fileList.Items.Select(item => (item.Name, item.DimensionFindings)));
            if (question != null && !ConfirmDifferingDimensions(question))
                e.Cancel = true;
        }

        internal virtual bool ConfirmDifferingDimensions(string question) =>
            MessageBox.Show(this, question, "Dimensions differ", MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }
}
