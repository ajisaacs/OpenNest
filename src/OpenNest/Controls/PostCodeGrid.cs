using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using OpenNest.PostSettings;

namespace OpenNest.Controls;

/// <summary>
/// The codes a post writes, one row each under group headings, in the order a program uses them.
/// Only the code can be edited, and rows can be neither added nor removed. The grid is as tall as
/// its rows, so the page around it does the scrolling.
/// </summary>
public sealed class PostCodeGrid : DataGridView
{
    private const int CodeColumn = 1;
    private static readonly Color HeadingBackColor = Color.FromArgb(235, 240, 246);
    private static readonly Color ReadOnlyBackColor = Color.FromArgb(240, 240, 240);

    private Font headingFont;

    public PostCodeGrid(object config, IReadOnlyList<PostSettingsField> codes)
    {
        AllowUserToAddRows = false;
        AllowUserToDeleteRows = false;
        AllowUserToOrderColumns = false;
        RowHeadersVisible = false;
        MultiSelect = false;
        SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        EditMode = DataGridViewEditMode.EditOnEnter;
        // Tab leaves the table; the arrow keys and Enter move through the codes.
        StandardTab = true;
        ScrollBars = ScrollBars.Horizontal;
        AccessibleName = "Codes";
        GridStyle.Apply(this);

        AddColumn("When", minimumWidth: 60, readOnly: true);
        AddColumn("Code", minimumWidth: 170, readOnly: false);
        AddColumn("What it does", minimumWidth: 60, readOnly: true);
        AddRows(config, codes);
        SetHeadingFont();
    }

    /// <summary>The setting of the selected row; null on a group heading or with nothing selected.</summary>
    public PostSettingsField SelectedField =>
        SelectedRows.Count > 0 ? SelectedRows[0].Tag as PostSettingsField : null;

    /// <summary>The text now in <paramref name="field"/>'s Code cell, including an edit in progress.</summary>
    public string CodeOf(PostSettingsField field)
    {
        EndEdit();
        return RowOf(field).Cells[CodeColumn].Value as string ?? "";
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        FitHeight();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        FitHeight();
    }

    protected override void OnColumnWidthChanged(DataGridViewColumnEventArgs e)
    {
        base.OnColumnWidthChanged(e);
        FitHeight();
    }

    /// <summary>A blank code reads "not set"; the words are only painted, never part of the value.</summary>
    protected override void OnCellPainting(DataGridViewCellPaintingEventArgs e)
    {
        base.OnCellPainting(e);
        if (e.RowIndex < 0 || e.ColumnIndex != CodeColumn || Rows[e.RowIndex].Tag == null
            || !string.IsNullOrEmpty(e.FormattedValue as string))
            return;
        e.Paint(e.CellBounds, DataGridViewPaintParts.All);
        TextRenderer.DrawText(e.Graphics, "not set", e.CellStyle.Font, e.CellBounds, SystemColors.GrayText,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
        e.Handled = true;
    }

    // The columns that cannot be edited are shaded, which leaves the codes looking like boxes.
    private void AddColumn(string header, int minimumWidth, bool readOnly)
    {
        var column = new DataGridViewTextBoxColumn
        {
            HeaderText = header,
            MinimumWidth = minimumWidth,
            ReadOnly = readOnly,
            SortMode = DataGridViewColumnSortMode.NotSortable,
        };
        if (readOnly)
            column.DefaultCellStyle.BackColor = ReadOnlyBackColor;
        Columns.Add(column);
    }

    private void AddRows(object config, IReadOnlyList<PostSettingsField> codes)
    {
        string group = null;
        foreach (var field in codes)
        {
            if (field.Code.Group != group)
                AddHeading(group = field.Code.Group);
            var row = Rows[Rows.Add(field.Code.When, field.GetValue(config) as string ?? "", field.Code.Summary)];
            row.Tag = field;
            row.Cells[0].Style.Padding = new Padding(12, 0, 0, 0);
        }
    }

    private void AddHeading(string group)
    {
        var row = Rows[Rows.Add(group, "", "")];
        row.ReadOnly = true;
        row.DefaultCellStyle.BackColor = HeadingBackColor;
        row.DefaultCellStyle.SelectionBackColor = HeadingBackColor;
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        SetHeadingFont();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
            headingFont?.Dispose();
    }

    private void SetHeadingFont()
    {
        var old = headingFont;
        headingFont = new Font(Font, FontStyle.Bold);
        foreach (var heading in Rows.Cast<DataGridViewRow>().Where(row => row.Tag == null))
            heading.DefaultCellStyle.Font = headingFont;
        old?.Dispose();
    }

    private DataGridViewRow RowOf(PostSettingsField field) =>
        Rows.Cast<DataGridViewRow>().First(row => ReferenceEquals(row.Tag, field));

    private void FitHeight()
    {
        var height = ColumnHeadersHeight + Rows.GetRowsHeight(DataGridViewElementStates.Visible) + 2;
        if (Columns.GetColumnsWidth(DataGridViewElementStates.Visible) > ClientSize.Width)
            height += SystemInformation.HorizontalScrollBarHeight;
        if (Height != height)
            Height = height;
    }
}
