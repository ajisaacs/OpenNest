using System.Windows.Forms;

namespace OpenNest.Controls
{
    public static class DataGridViewExtensions
    {
        /// <summary>
        /// Opens a combo box cell's list on the first click, instead of the click that selects the
        /// cell, the one that starts the edit and the one that opens the list. Read-only cells stay shut.
        /// </summary>
        public static void SingleClickDropDown(this DataGridView grid)
        {
            grid.CellClick += (sender, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex < 0)
                    return;

                if (grid.Columns[e.ColumnIndex] is not DataGridViewComboBoxColumn)
                    return;

                if (grid.Rows[e.RowIndex].Cells[e.ColumnIndex].ReadOnly)
                    return;

                if (grid.BeginEdit(true) && grid.EditingControl is ComboBox combo && !combo.DroppedDown)
                    combo.DroppedDown = true;
            };
        }
    }
}
