using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using System.Windows.Forms.VisualStyles;

namespace OpenNest.Controls
{
    /// <summary>
    /// A text column whose cells edit in a drop-down that lists suggestions for their row while
    /// still taking any typed text, unlike <see cref="DataGridViewComboBoxColumn"/>, which only
    /// holds values from its list. A cell that can be edited shows a drop-down button; clicking it
    /// opens the list.
    /// </summary>
    public class EditableComboBoxColumn : DataGridViewColumn
    {
        public EditableComboBoxColumn()
            : base(new EditableComboBoxCell())
        {
        }

        /// <summary>The suggestions for a row (by index), read each time one of its cells starts an edit.</summary>
        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Func<int, IEnumerable<string>> ItemsForRow { get; set; }

        public override object Clone()
        {
            var column = (EditableComboBoxColumn)base.Clone();
            column.ItemsForRow = ItemsForRow;
            return column;
        }
    }

    /// <summary>A text cell edited in an <see cref="EditableComboBoxEditingControl"/>.</summary>
    public class EditableComboBoxCell : DataGridViewTextBoxCell
    {
        public override Type EditType => typeof(EditableComboBoxEditingControl);

        public override Type ValueType => typeof(string);

        public override void InitializeEditingControl(int rowIndex, object initialFormattedValue,
            DataGridViewCellStyle dataGridViewCellStyle)
        {
            base.InitializeEditingControl(rowIndex, initialFormattedValue, dataGridViewCellStyle);
            if (DataGridView?.EditingControl is not EditableComboBoxEditingControl combo)
                return;

            var items = (OwningColumn as EditableComboBoxColumn)?.ItemsForRow?.Invoke(rowIndex) ?? Enumerable.Empty<string>();
            combo.Load(items.Where(i => !string.IsNullOrWhiteSpace(i)).Distinct().ToArray(),
                initialFormattedValue as string ?? "");
        }

        private static int ButtonWidth => SystemInformation.VerticalScrollBarWidth;

        // Room for the text and the drop-down button beside it.
        protected override Size GetPreferredSize(Graphics graphics, DataGridViewCellStyle cellStyle, int rowIndex, Size constraintSize)
        {
            var size = base.GetPreferredSize(graphics, cellStyle, rowIndex, constraintSize);
            return size.Width < 0 ? size : new Size(size.Width + ButtonWidth, size.Height);
        }

        private bool ShowsButton(int rowIndex) =>
            DataGridView != null && rowIndex >= 0 && !DataGridView.Rows[rowIndex].Cells[ColumnIndex].ReadOnly
            && !(DataGridView.IsCurrentCellInEditMode && DataGridView.CurrentCellAddress == new Point(ColumnIndex, rowIndex));

        protected override void Paint(Graphics graphics, Rectangle clipBounds, Rectangle cellBounds, int rowIndex,
            DataGridViewElementStates cellState, object value, object formattedValue, string errorText,
            DataGridViewCellStyle cellStyle, DataGridViewAdvancedBorderStyle advancedBorderStyle,
            DataGridViewPaintParts paintParts)
        {
            var button = ShowsButton(rowIndex);
            if (button)
            {
                // Keep the text clear of the button.
                cellStyle = new DataGridViewCellStyle(cellStyle);
                var padding = cellStyle.Padding;
                cellStyle.Padding = new Padding(padding.Left, padding.Top, padding.Right + ButtonWidth, padding.Bottom);
            }

            base.Paint(graphics, clipBounds, cellBounds, rowIndex, cellState, value, formattedValue, errorText,
                cellStyle, advancedBorderStyle, paintParts);

            if (!button || (paintParts & DataGridViewPaintParts.ContentForeground) == 0)
                return;

            var bounds = ButtonBounds(cellBounds);
            if (ComboBoxRenderer.IsSupported)
                ComboBoxRenderer.DrawDropDownButton(graphics, bounds, ComboBoxState.Normal);
            else
                ControlPaint.DrawComboButton(graphics, bounds, ButtonState.Normal);
        }

        private static Rectangle ButtonBounds(Rectangle cellBounds) =>
            new(cellBounds.Right - ButtonWidth - 1, cellBounds.Top + 1, ButtonWidth, System.Math.Max(cellBounds.Height - 3, 1));

        protected override void OnMouseClick(DataGridViewCellMouseEventArgs e)
        {
            base.OnMouseClick(e);
            var grid = DataGridView;
            if (grid == null || e.Button != MouseButtons.Left || e.RowIndex < 0 || !ShowsButton(e.RowIndex))
                return;

            var cell = grid.GetCellDisplayRectangle(e.ColumnIndex, e.RowIndex, false);
            var button = ButtonBounds(new Rectangle(0, 0, cell.Width, cell.Height));
            if (!button.Contains(e.Location))
                return;

            grid.CurrentCell = grid.Rows[e.RowIndex].Cells[e.ColumnIndex];
            if (grid.CurrentCellAddress == new Point(e.ColumnIndex, e.RowIndex) && grid.BeginEdit(selectAll: true)
                && grid.EditingControl is EditableComboBoxEditingControl combo)
                combo.DroppedDown = true;
        }
    }

    /// <summary>The drop-down an <see cref="EditableComboBoxCell"/> is edited in.</summary>
    public class EditableComboBoxEditingControl : ComboBox, IDataGridViewEditingControl
    {
        private bool loading;

        public EditableComboBoxEditingControl()
        {
            DropDownStyle = ComboBoxStyle.DropDown;
            AutoCompleteSource = AutoCompleteSource.ListItems;
            AutoCompleteMode = AutoCompleteMode.SuggestAppend;
            MaxDropDownItems = 16;
            TabStop = false;
        }

        internal void Load(IReadOnlyList<string> items, string text)
        {
            loading = true;
            try
            {
                BeginUpdate();
                Items.Clear();
                Items.AddRange(items.ToArray<object>());
                EndUpdate();
                Text = text;
            }
            finally
            {
                loading = false;
            }
            EditingControlValueChanged = false;
        }

        public DataGridView EditingControlDataGridView { get; set; }

        public object EditingControlFormattedValue
        {
            get => Text;
            set => Text = value as string ?? "";
        }

        public int EditingControlRowIndex { get; set; }

        public bool EditingControlValueChanged { get; set; }

        public Cursor EditingPanelCursor => Cursors.Default;

        public bool RepositionEditingControlOnValueChange => false;

        public void ApplyCellStyleToEditingControl(DataGridViewCellStyle dataGridViewCellStyle)
        {
            Font = dataGridViewCellStyle.Font;
            ForeColor = dataGridViewCellStyle.ForeColor;
            if (dataGridViewCellStyle.BackColor.A == 255)
                BackColor = dataGridViewCellStyle.BackColor;
        }

        public bool EditingControlWantsInputKey(Keys keyData, bool dataGridViewWantsInputKey)
        {
            switch (keyData & Keys.KeyCode)
            {
                case Keys.Left:
                case Keys.Right:
                case Keys.Home:
                case Keys.End:
                case Keys.Delete:
                case Keys.F4:
                    return true;
                case Keys.Up:
                case Keys.Down:
                    // Alt+Down opens the list; arrows move through it while it is open.
                    return DroppedDown || (keyData & Keys.Alt) == Keys.Alt;
                case Keys.Enter:
                case Keys.Escape:
                    return DroppedDown;
                default:
                    return !dataGridViewWantsInputKey;
            }
        }

        public object GetEditingControlFormattedValue(DataGridViewDataErrorContexts context) => Text;

        public void PrepareEditingControlForEdit(bool selectAll)
        {
            if (selectAll)
                SelectAll();
            else
                Select(Text.Length, 0);
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            if (loading)
                return;
            EditingControlValueChanged = true;
            EditingControlDataGridView?.NotifyCurrentCellDirty(true);
        }

        protected override void OnSelectionChangeCommitted(EventArgs e)
        {
            base.OnSelectionChangeCommitted(e);
            // A value picked from the list is taken at once, as a pick in a combo box column is.
            var grid = EditingControlDataGridView;
            if (grid != null && IsHandleCreated)
                BeginInvoke(() =>
                {
                    if (!grid.IsDisposed && grid.EditingControl == this)
                        grid.EndEdit();
                });
        }
    }
}
