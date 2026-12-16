using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace OpenNest.Controls;

/// <summary>
/// Right-click row menus shared by the editable import grids: the clicked row becomes the
/// selection, and "Set" menus list the values to put on the selected rows.
/// </summary>
public static class GridRowMenus
{
    /// <summary>
    /// A right-click on a row outside the selection selects that row alone, so the menu acts on it.
    /// A cell whose text it refuses keeps the selection as it was.
    /// </summary>
    public static void SelectRowUnderRightClick(DataGridView grid, DataGridViewCellMouseEventArgs e)
    {
        if (e.Button != MouseButtons.Right || e.RowIndex < 0 || grid.Rows[e.RowIndex].Selected)
            return;
        if (!grid.EndEdit())
            return;

        grid.ClearSelection();
        grid.CurrentCell = grid.Rows[e.RowIndex].Cells[System.Math.Max(e.ColumnIndex, 0)];
    }

    /// <summary>
    /// Replaces <paramref name="menu"/>'s items with one per value, each calling
    /// <paramref name="onClick"/> with its value. An empty list leaves the menu disabled,
    /// with <paramref name="whyEmpty"/> as its tooltip.
    /// </summary>
    public static void FillSetMenu<T>(
        ToolStripMenuItem menu,
        IReadOnlyList<T> values,
        Func<T, string> text,
        Action<T> onClick,
        string whyEmpty
    )
    {
        var old = menu.DropDownItems.Cast<ToolStripItem>().ToList();
        menu.DropDownItems.Clear();
        foreach (var item in old)
            item.Dispose();

        foreach (var value in values)
        {
            // An ampersand in a name is not a shortcut mark.
            var item = new ToolStripMenuItem(text(value).Replace("&", "&&"));
            item.Click += (_, _) => onClick(value);
            menu.DropDownItems.Add(item);
        }

        menu.Enabled = values.Count > 0;
        menu.ToolTipText = values.Count > 0 ? "" : whyEmpty;
    }
}
