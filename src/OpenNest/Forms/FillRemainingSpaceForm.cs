using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenNest.Controls;
using OpenNest.Engine;

namespace OpenNest.Forms
{
    /// <summary>
    /// Picks the parts that fill the space left on the nest's plates and their ratio. The
    /// choices go straight into the <see cref="FillRemainingSpace"/> it is given. While it is open
    /// it counts how many of each part would fit, several parts at once off the UI thread.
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
        private readonly DataGridViewColumn roomColumn;

        // Captured here: outside a message loop there is no current context to post back to.
        private readonly SynchronizationContext uiContext;

        /// <summary>The counts not finished yet, stopped ones included.</summary>
        private readonly List<RunningCount> counting = new();
        private bool countingEnded;

        /// <summary>A count off the UI thread and what stops it.</summary>
        private sealed record RunningCount(FillerRoomCount Count, CancellationTokenSource Stop,
            Task<int> Result);

        public FillRemainingSpaceForm(FillRemainingSpace fill)
        {
            this.fill = fill ?? throw new ArgumentNullException(nameof(fill));
            uiContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
            Text = FillRemainingSpace.Title;
            Font = new Font("Microsoft Sans Serif", 9.75F);
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterParent;
            ShowIcon = false;
            ShowInTaskbar = false;
            MinimizeBox = false;
            ClientSize = new Size(600, 420);
            MinimumSize = new Size(460, 360);

            Grid = NewGrid();
            (roomColumn, ratioColumn) = AddColumns();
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
                RestartCounting();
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

        /// <summary>True while a <b>Room for</b> count runs.</summary>
        internal bool IsCounting => counting.Count > 0;

        /// <summary>The most counts to run at once; the form's tests replace it.</summary>
        internal int CountsAtOnce { get; set; } =
            FillRemainingSpace.CountsAtOnce(Environment.ProcessorCount);

        /// <summary>Runs one count; the form's tests replace it.</summary>
        internal Func<FillerRoomCount, CancellationToken, int> RunCount { get; set; } =
            (count, token) => count.Run(token);

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            StartCounts();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            EndCounting();
            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                EndCounting();
            base.Dispose(disposing);
        }

        /// <summary>Starts counts until as many run as may or none is left.</summary>
        private void StartCounts()
        {
            while (!countingEnded && counting.Count < CountsAtOnce
                && fill.NextRoomCount(EngineSelection.FillStrategy,
                    counting.Select(running => running.Count.Row)) is { } count)
                Start(count);
        }

        private void Start(FillerRoomCount count)
        {
            var stop = new CancellationTokenSource();
            var token = stop.Token;
            var run = RunCount;
            var running = new RunningCount(count, stop, Task.Run(() => run(count, token)));
            counting.Add(running);
            running.Result.ContinueWith(
                _ => uiContext.Post(_ => Finish(running), null),
                CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }

        private void Finish(RunningCount running)
        {
            // Observes a failure even when the window has closed since.
            var failed = running.Result.Exception != null;
            if (countingEnded)
                return;
            counting.Remove(running);
            if (!running.Stop.IsCancellationRequested)
            {
                fill.SetRoom(running.Count, failed ? null : running.Result.Result);
                Grid.InvalidateColumn(roomColumn.Index);
            }
            running.Stop.Dispose();
            StartCounts();
        }

        /// <summary>Counts for the plates now chosen; counts for the others are dropped.</summary>
        private void RestartCounting()
        {
            Grid.InvalidateColumn(roomColumn.Index);
            StopCounts();
            StartCounts();
        }

        private void StopCounts()
        {
            foreach (var running in counting)
                running.Stop.Cancel();
        }

        /// <summary>Stops counting and waits for it: the nest may change once the window is
        /// closed. The counts never wait for the UI thread.</summary>
        private void EndCounting()
        {
            if (countingEnded)
                return;
            countingEnded = true;
            StopCounts();
            foreach (var running in counting)
            {
                ((IAsyncResult)running.Result).AsyncWaitHandle.WaitOne();
                running.Stop.Dispose();
            }
            counting.Clear();
        }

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

        /// <summary>Adds the grid's columns and returns the two the form works with.</summary>
        private (DataGridViewColumn Room, DataGridViewColumn Ratio) AddColumns()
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
            var room = AddNumberColumn(null, "Room for",
                "How many would fit if this were the only part ticked. "
                + "\"...\" is still being counted.");
            room.ReadOnly = true;
            var ratio = AddNumberColumn(nameof(FillerRow.Ratio), "Ratio",
                "Copies in each set: 1 and 1 fills with equal counts, 1 and 2 with twice as "
                + "many of the second part.");
            return (room, ratio);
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
            Grid.CellFormatting += (_, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex != roomColumn.Index)
                    return;
                e.Value = fill.RoomText((FillerRow)Grid.Rows[e.RowIndex].DataBoundItem);
                e.FormattingApplied = true;
            };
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
