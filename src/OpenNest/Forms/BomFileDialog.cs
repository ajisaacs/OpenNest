using System.Windows.Forms;

namespace OpenNest.Forms
{
    /// <summary>The BOM workbook picker shared by the BOM import forms.</summary>
    internal static class BomFileDialog
    {
        /// <summary>Asks for a BOM file; null when the operator cancels.</summary>
        public static string Show(IWin32Window owner)
        {
            using var dialog = new OpenFileDialog
            {
                Title = "Select BOM File",
                Filter = "Excel Workbooks|*.xlsx;*.xlsm|All Files|*.*",
                FilterIndex = 1,
            };
            return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.FileName : null;
        }
    }
}
