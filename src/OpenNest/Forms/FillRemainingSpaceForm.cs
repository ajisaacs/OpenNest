using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using OpenNest.Controls;

namespace OpenNest.Forms
{
    /// <summary>
    /// Picks the parts that fill the space left on the nest's plates and their ratio. The
    /// choices go straight into the <see cref="FillRemainingSpace"/> it is given.
    /// </summary>
    internal sealed class FillRemainingSpaceForm : Form
    {
        /// <summary>The most height the notes take before they scroll.</summary>
        private const int MaxNotesHeight = 72;

        private readonly FillRemainingSpace fill;
        private readonly Label statusLabel = new()
        {
            Name = "statusLabel",
            AutoEllipsis = true,
            Dock = DockStyle.Fill,
            ForeColor = SystemColors.GrayText,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        private readonly Button fillButton = NewButton("fillButton", "Fill");
        private readonly DataGridViewColumn ratioColumn;

        public FillRemainingSpaceForm(FillRemainingSpace fill)
        {
            this.fill = fill ?? throw new ArgumentNullException(nameof(fill));
            Text = FillRemainingSpace.Title;
            Font = new Font("Microsoft Sans Serif", 9.75F);
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterParent;
            ShowIcon = false;
            ShowInTaskbar = false;
            MinimizeBox = false;
            ClientSize = new Size(560, 420);
            MinimumSize = new Size(460, 360);

            Grid = NewGrid();
            ratioColumn = AddColumns();
            Grid.DataSource = fill.Rows.ToList();
            HookGrid();

            ThisPlateBox = new CheckBox
            {
                Name = "thisPlateBox",
                Text = "This plate only",
                AutoSize = true,
                Enabled = fill.CanFillThisPlate,
                Margin = new Padding(0, 8, 0, 0),
            };
            ThisPlateBox.CheckedChanged += (_, _) =>
            {
                fill.ThisPlateOnly = ThisPlateBox.Checked;
                UpdateNotes();
            };
            Controls.Add(NewBody());
            Controls.Add(NewButtonBar());
            UpdateNotes();
            UpdateStatus();
        }

        internal DataGridView Grid { get; }

        internal CheckBox ThisPlateBox { get; }

        /// <summary>The drawings and plates left out, and why; hidden without any.</summary>
        internal Label NotesLabel { get; } = new()
        {
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Margin = Padding.Empty,
            // A drawing name may hold an ampersand.
            UseMnemonic = false,
        };

        /// <summary>Holds the notes; many of them scroll instead of squeezing the grid.</summary>
        internal Panel NotesPanel { get; } = new()
        {
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            AutoScroll = true,
            Margin = new Padding(0, 6, 0, 0),
        };

        /// <summary>Asks whether to fill although the order is not all placed; the form's tests
        /// replace it.</summary>
        internal Func<string, bool> ConfirmUnfinishedOrder { get; set; }

        private static Button NewButton(string name, string text) => new()
        {
            Name = name,
            Text = text,
            Size = new Size(90, 28),
            Margin = new Padding(6, 0, 0, 0),
            UseVisualStyleBackColor = true,
        };

        private static DataGridView NewGrid() => GridStyle.Apply(new DataGridView
        {
            Name = "partsGrid",
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AutoGenerateColumns = false,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 6, 0, 0),
            RowHeadersVisible = false,
        });

        /// <summary>Adds the grid's columns and returns the ratio's.</summary>
        private DataGridViewColumn AddColumns()
        {
            Grid.Columns.Add(new DataGridViewCheckBoxColumn
            {
                DataPropertyName = nameof(FillerRow.Picked),
                HeaderText = "Fill",
                ToolTipText = "Tick the parts to fill the remaining space with.",
                Width = 40,
            });
            Grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = nameof(FillerRow.DrawingName),
                HeaderText = "Drawing",
                ReadOnly = true,
                SortMode = DataGridViewColumnSortMode.NotSortable,
                Width = 200,
            });
            AddNumberColumn(nameof(FillerRow.Required), "Required",
                "The drawing's required quantity.").ReadOnly = true;
            AddNumberColumn(nameof(FillerRow.Nested), "Nested",
                "Parts of the drawing already on the nest's plates.").ReadOnly = true;
            return AddNumberColumn(nameof(FillerRow.Ratio), "Ratio",
                "Copies in each set: 1 and 1 fills with equal counts, 1 and 2 with twice as "
                + "many of the second part.");
        }

        private DataGridViewColumn AddNumberColumn(string property, string header, string toolTip)
        {
            var column = new DataGridViewTextBoxColumn
            {
                DataPropertyName = property,
                HeaderText = header,
                ToolTipText = toolTip,
                SortMode = DataGridViewColumnSortMode.NotSortable,
                Width = 70,
            };
            column.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight;
            column.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            Grid.Columns.Add(column);
            return column;
        }

        private void HookGrid()
        {
            // Commit a tick at once so the Fill button follows it.
            Grid.CurrentCellDirtyStateChanged += (_, _) =>
            {
                if (Grid.IsCurrentCellDirty && Grid.CurrentCell is DataGridViewCheckBoxCell)
                    Grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            Grid.CellValueChanged += (_, _) => UpdateStatus();
            Grid.CellValidating += Grid_CellValidating;
            Grid.CellEndEdit += (_, _) => UpdateStatus();
            // A ratio that slips past the check keeps the row's value.
            Grid.DataError += (_, e) => e.ThrowException = false;
        }

        private void Grid_CellValidating(object sender, DataGridViewCellValidatingEventArgs e)
        {
            if (e.ColumnIndex != ratioColumn.Index
                || FillerRow.TryParseRatio(e.FormattedValue?.ToString(), out _))
                return;
            e.Cancel = true;
            statusLabel.Text = FillerRow.RatioError;
            statusLabel.ForeColor = Color.Firebrick;
        }

        private TableLayoutPanel NewBody()
        {
            var body = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                Padding = new Padding(12, 10, 12, 0),
            };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            body.RowStyles.Add(new RowStyle());
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            body.RowStyles.Add(new RowStyle());
            body.RowStyles.Add(new RowStyle());
            body.Controls.Add(new Label
            {
                AutoSize = true,
                Margin = Padding.Empty,
                Text = "Fill the space left beside the parts already placed. No placed part moves.",
            }, 0, 0);
            body.Controls.Add(Grid, 0, 1);
            body.Controls.Add(ThisPlateBox, 0, 2);
            NotesPanel.Controls.Add(NotesLabel);
            body.Controls.Add(NotesPanel, 0, 3);
            NotesPanel.SizeChanged += (_, _) => FitNotes();
            return body;
        }

        /// <summary>Wraps the notes at the dialog's width, beside a scroll bar, and gives them
        /// the height they need up to <see cref="MaxNotesHeight"/>.</summary>
        private void FitNotes()
        {
            var width = NotesPanel.Width - SystemInformation.VerticalScrollBarWidth;
            NotesLabel.MaximumSize = new Size(System.Math.Max(1, width), 0);
            NotesPanel.Height = System.Math.Min(NotesLabel.PreferredHeight, MaxNotesHeight);
        }

        private TableLayoutPanel NewButtonBar()
        {
            var cancelButton = NewButton("cancelButton", "Cancel");
            cancelButton.CausesValidation = false;
            cancelButton.DialogResult = DialogResult.Cancel;
            fillButton.Click += FillButton_Click;
            AcceptButton = fillButton;
            CancelButton = cancelButton;

            var bar = new TableLayoutPanel
            {
                Dock = DockStyle.Bottom,
                AutoSize = true,
                ColumnCount = 3,
                RowCount = 1,
                Padding = new Padding(12, 8, 12, 12),
            };
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bar.ColumnStyles.Add(new ColumnStyle());
            bar.ColumnStyles.Add(new ColumnStyle());
            bar.Controls.Add(statusLabel, 0, 0);
            bar.Controls.Add(fillButton, 1, 0);
            bar.Controls.Add(cancelButton, 2, 0);
            return bar;
        }

        private void FillButton_Click(object sender, EventArgs e)
        {
            var warning = fill.UnfinishedOrderWarning();
            if (warning == null || (ConfirmUnfinishedOrder ?? AskToFillAnyway)(warning))
                DialogResult = DialogResult.OK;
        }

        private bool AskToFillAnyway(string warning) =>
            MessageBox.Show(this, warning, FillRemainingSpace.Title, MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

        private void UpdateStatus()
        {
            var count = fill.Rows.Count(row => row.Picked);
            fillButton.Enabled = count > 0;
            statusLabel.ForeColor = SystemColors.GrayText;
            statusLabel.Text = count switch
            {
                0 => "Tick the parts to fill with.",
                1 => "1 part ticked",
                _ => $"{count} parts ticked",
            };
        }

        private void UpdateNotes()
        {
            NotesLabel.Text = string.Join("\n", fill.SkippedPlates.Concat(fill.SkippedDrawings));
            NotesPanel.Visible = NotesLabel.Text.Length > 0;
            FitNotes();
        }
    }
}
