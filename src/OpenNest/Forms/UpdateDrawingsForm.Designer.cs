namespace OpenNest.Forms
{
    partial class UpdateDrawingsForm
    {
        private System.ComponentModel.IContainer components = null;

        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        private void InitializeComponent()
        {
            layoutTable = new System.Windows.Forms.TableLayoutPanel();
            noteLabel = new System.Windows.Forms.Label();
            drawingGrid = new System.Windows.Forms.DataGridView();
            checkColumn = new System.Windows.Forms.DataGridViewCheckBoxColumn();
            nameColumn = new System.Windows.Forms.DataGridViewTextBoxColumn();
            nestRevisionColumn = new System.Windows.Forms.DataGridViewTextBoxColumn();
            latestRevisionColumn = new System.Windows.Forms.DataGridViewTextBoxColumn();
            placedColumn = new System.Windows.Forms.DataGridViewTextBoxColumn();
            reasonColumn = new System.Windows.Forms.DataGridViewTextBoxColumn();
            statusLabel = new System.Windows.Forms.Label();
            buttonTable = new System.Windows.Forms.TableLayoutPanel();
            checkAllButton = new System.Windows.Forms.Button();
            updateButton = new System.Windows.Forms.Button();
            cancelButton = new System.Windows.Forms.Button();
            layoutTable.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)drawingGrid).BeginInit();
            buttonTable.SuspendLayout();
            SuspendLayout();
            //
            // layoutTable
            //
            layoutTable.ColumnCount = 1;
            layoutTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            layoutTable.Controls.Add(noteLabel, 0, 0);
            layoutTable.Controls.Add(drawingGrid, 0, 1);
            layoutTable.Controls.Add(statusLabel, 0, 2);
            layoutTable.Controls.Add(buttonTable, 0, 3);
            layoutTable.Dock = System.Windows.Forms.DockStyle.Fill;
            layoutTable.Location = new System.Drawing.Point(0, 0);
            layoutTable.Name = "layoutTable";
            layoutTable.Padding = new System.Windows.Forms.Padding(8);
            layoutTable.RowCount = 4;
            layoutTable.RowStyles.Add(new System.Windows.Forms.RowStyle());
            layoutTable.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
            layoutTable.RowStyles.Add(new System.Windows.Forms.RowStyle());
            layoutTable.RowStyles.Add(new System.Windows.Forms.RowStyle());
            layoutTable.Size = new System.Drawing.Size(824, 441);
            layoutTable.TabIndex = 0;
            //
            // noteLabel
            //
            noteLabel.AutoSize = true;
            noteLabel.Dock = System.Windows.Forms.DockStyle.Fill;
            noteLabel.Margin = new System.Windows.Forms.Padding(3, 3, 3, 6);
            noteLabel.Name = "noteLabel";
            noteLabel.TabIndex = 0;
            noteLabel.Text = "Updates the checked drawings to their latest library revision. Placed parts keep their position "
                + "and rotation, and quantities stay the same. Edits made to these drawings in this nest are replaced.";
            //
            // drawingGrid
            //
            drawingGrid.AllowUserToAddRows = false;
            drawingGrid.AllowUserToDeleteRows = false;
            drawingGrid.AllowUserToResizeRows = false;
            drawingGrid.AutoSizeColumnsMode = System.Windows.Forms.DataGridViewAutoSizeColumnsMode.Fill;
            drawingGrid.Columns.AddRange(new System.Windows.Forms.DataGridViewColumn[] { checkColumn, nameColumn, nestRevisionColumn, latestRevisionColumn, placedColumn, reasonColumn });
            drawingGrid.Dock = System.Windows.Forms.DockStyle.Fill;
            drawingGrid.MultiSelect = false;
            drawingGrid.Name = "drawingGrid";
            drawingGrid.RowHeadersVisible = false;
            drawingGrid.SelectionMode = System.Windows.Forms.DataGridViewSelectionMode.FullRowSelect;
            drawingGrid.TabIndex = 1;
            drawingGrid.CellValueChanged += DrawingGrid_CellValueChanged;
            drawingGrid.CurrentCellDirtyStateChanged += DrawingGrid_CurrentCellDirtyStateChanged;
            //
            // checkColumn
            //
            checkColumn.FillWeight = 30F;
            checkColumn.HeaderText = "Update";
            checkColumn.Name = "checkColumn";
            //
            // nameColumn
            //
            nameColumn.FillWeight = 120F;
            nameColumn.HeaderText = "Drawing";
            nameColumn.Name = "nameColumn";
            nameColumn.ReadOnly = true;
            //
            // nestRevisionColumn
            //
            nestRevisionColumn.FillWeight = 35F;
            nestRevisionColumn.HeaderText = "In Nest";
            nestRevisionColumn.Name = "nestRevisionColumn";
            nestRevisionColumn.ReadOnly = true;
            //
            // latestRevisionColumn
            //
            latestRevisionColumn.FillWeight = 35F;
            latestRevisionColumn.HeaderText = "Latest";
            latestRevisionColumn.Name = "latestRevisionColumn";
            latestRevisionColumn.ReadOnly = true;
            //
            // placedColumn
            //
            placedColumn.FillWeight = 35F;
            placedColumn.HeaderText = "Placed";
            placedColumn.Name = "placedColumn";
            placedColumn.ReadOnly = true;
            //
            // reasonColumn
            //
            reasonColumn.FillWeight = 150F;
            reasonColumn.HeaderText = "Status";
            reasonColumn.Name = "reasonColumn";
            reasonColumn.ReadOnly = true;
            //
            // statusLabel
            //
            statusLabel.AutoSize = true;
            statusLabel.Dock = System.Windows.Forms.DockStyle.Fill;
            statusLabel.Margin = new System.Windows.Forms.Padding(3, 6, 3, 3);
            statusLabel.Name = "statusLabel";
            statusLabel.TabIndex = 2;
            //
            // buttonTable
            //
            buttonTable.AutoSize = true;
            buttonTable.ColumnCount = 4;
            buttonTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            buttonTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            buttonTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            buttonTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            buttonTable.Controls.Add(checkAllButton, 0, 0);
            buttonTable.Controls.Add(updateButton, 2, 0);
            buttonTable.Controls.Add(cancelButton, 3, 0);
            buttonTable.Dock = System.Windows.Forms.DockStyle.Fill;
            buttonTable.Name = "buttonTable";
            buttonTable.RowCount = 1;
            buttonTable.RowStyles.Add(new System.Windows.Forms.RowStyle());
            buttonTable.TabIndex = 3;
            //
            // checkAllButton
            //
            checkAllButton.AutoSize = true;
            checkAllButton.Enabled = false;
            checkAllButton.Name = "checkAllButton";
            checkAllButton.TabIndex = 0;
            checkAllButton.Text = "Check All";
            checkAllButton.UseVisualStyleBackColor = true;
            checkAllButton.Click += CheckAllButton_Click;
            //
            // updateButton
            //
            updateButton.AutoSize = true;
            updateButton.Enabled = false;
            updateButton.Name = "updateButton";
            updateButton.TabIndex = 1;
            updateButton.Text = "Update";
            updateButton.UseVisualStyleBackColor = true;
            updateButton.Click += UpdateButton_Click;
            //
            // cancelButton
            //
            cancelButton.AutoSize = true;
            cancelButton.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            cancelButton.Name = "cancelButton";
            cancelButton.TabIndex = 2;
            cancelButton.Text = "Cancel";
            cancelButton.UseVisualStyleBackColor = true;
            //
            // UpdateDrawingsForm
            //
            AcceptButton = updateButton;
            AutoScaleMode = System.Windows.Forms.AutoScaleMode.None;
            CancelButton = cancelButton;
            ClientSize = new System.Drawing.Size(824, 441);
            Controls.Add(layoutTable);
            Font = new System.Drawing.Font("Segoe UI", 9.75F);
            MinimizeBox = false;
            MinimumSize = new System.Drawing.Size(560, 320);
            Name = "UpdateDrawingsForm";
            ShowIcon = false;
            ShowInTaskbar = false;
            StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            Text = "Update Drawings";
            Shown += UpdateDrawingsForm_Shown;
            layoutTable.ResumeLayout(false);
            layoutTable.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)drawingGrid).EndInit();
            buttonTable.ResumeLayout(false);
            buttonTable.PerformLayout();
            ResumeLayout(false);
        }

        #endregion

        private System.Windows.Forms.TableLayoutPanel layoutTable;
        private System.Windows.Forms.Label noteLabel;
        private System.Windows.Forms.DataGridView drawingGrid;
        private System.Windows.Forms.DataGridViewCheckBoxColumn checkColumn;
        private System.Windows.Forms.DataGridViewTextBoxColumn nameColumn;
        private System.Windows.Forms.DataGridViewTextBoxColumn nestRevisionColumn;
        private System.Windows.Forms.DataGridViewTextBoxColumn latestRevisionColumn;
        private System.Windows.Forms.DataGridViewTextBoxColumn placedColumn;
        private System.Windows.Forms.DataGridViewTextBoxColumn reasonColumn;
        private System.Windows.Forms.Label statusLabel;
        private System.Windows.Forms.TableLayoutPanel buttonTable;
        private System.Windows.Forms.Button checkAllButton;
        private System.Windows.Forms.Button updateButton;
        private System.Windows.Forms.Button cancelButton;
    }
}
