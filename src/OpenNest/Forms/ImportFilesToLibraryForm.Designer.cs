namespace OpenNest.Forms
{
    partial class ImportFilesToLibraryForm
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
            components = new System.ComponentModel.Container();
            layoutTable = new System.Windows.Forms.TableLayoutPanel();
            batchGroup = new System.Windows.Forms.GroupBox();
            batchTable = new System.Windows.Forms.TableLayoutPanel();
            customerLabel = new System.Windows.Forms.Label();
            customerBox = new System.Windows.Forms.ComboBox();
            materialLabel = new System.Windows.Forms.Label();
            materialBox = new System.Windows.Forms.ComboBox();
            gradeLabel = new System.Windows.Forms.Label();
            gradeBox = new System.Windows.Forms.ComboBox();
            thicknessLabel = new System.Windows.Forms.Label();
            thicknessBox = new OpenNest.Controls.ThicknessComboBox();
            applyPanel = new System.Windows.Forms.FlowLayoutPanel();
            applyAllButton = new System.Windows.Forms.Button();
            applySelectedButton = new System.Windows.Forms.Button();
            drawingGrid = new System.Windows.Forms.DataGridView();
            fileColumn = new System.Windows.Forms.DataGridViewTextBoxColumn();
            nameColumn = new System.Windows.Forms.DataGridViewTextBoxColumn();
            customerColumn = new System.Windows.Forms.DataGridViewTextBoxColumn();
            materialColumn = new OpenNest.Controls.EditableComboBoxColumn();
            gradeColumn = new OpenNest.Controls.EditableComboBoxColumn();
            thicknessColumn = new OpenNest.Controls.EditableComboBoxColumn();
            sizeColumn = new System.Windows.Forms.DataGridViewTextBoxColumn();
            actionColumn = new System.Windows.Forms.DataGridViewComboBoxColumn();
            statusColumn = new System.Windows.Forms.DataGridViewTextBoxColumn();
            rowsMenu = new System.Windows.Forms.ContextMenuStrip(components);
            mnuSetMaterial = new System.Windows.Forms.ToolStripMenuItem();
            mnuSetGrade = new System.Windows.Forms.ToolStripMenuItem();
            mnuSetThickness = new System.Windows.Forms.ToolStripMenuItem();
            summaryLabel = new System.Windows.Forms.Label();
            buttonTable = new System.Windows.Forms.TableLayoutPanel();
            addFilesButton = new System.Windows.Forms.Button();
            removeButton = new System.Windows.Forms.Button();
            importButton = new System.Windows.Forms.Button();
            closeButton = new System.Windows.Forms.Button();
            layoutTable.SuspendLayout();
            batchGroup.SuspendLayout();
            batchTable.SuspendLayout();
            applyPanel.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)drawingGrid).BeginInit();
            rowsMenu.SuspendLayout();
            buttonTable.SuspendLayout();
            SuspendLayout();
            //
            // layoutTable
            //
            layoutTable.ColumnCount = 1;
            layoutTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            layoutTable.Controls.Add(batchGroup, 0, 0);
            layoutTable.Controls.Add(drawingGrid, 0, 1);
            layoutTable.Controls.Add(summaryLabel, 0, 2);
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
            layoutTable.Size = new System.Drawing.Size(1004, 561);
            layoutTable.TabIndex = 0;
            //
            // batchGroup
            //
            batchGroup.AutoSize = true;
            batchGroup.Controls.Add(batchTable);
            batchGroup.Dock = System.Windows.Forms.DockStyle.Fill;
            batchGroup.Name = "batchGroup";
            batchGroup.Padding = new System.Windows.Forms.Padding(6);
            batchGroup.TabIndex = 0;
            batchGroup.TabStop = false;
            batchGroup.Text = "Details for every file";
            //
            // batchTable
            //
            batchTable.AutoSize = true;
            batchTable.ColumnCount = 9;
            batchTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            batchTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 30F));
            batchTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            batchTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 30F));
            batchTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            batchTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 20F));
            batchTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            batchTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 20F));
            batchTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            batchTable.Controls.Add(customerLabel, 0, 0);
            batchTable.Controls.Add(customerBox, 1, 0);
            batchTable.Controls.Add(materialLabel, 2, 0);
            batchTable.Controls.Add(materialBox, 3, 0);
            batchTable.Controls.Add(gradeLabel, 4, 0);
            batchTable.Controls.Add(gradeBox, 5, 0);
            batchTable.Controls.Add(thicknessLabel, 6, 0);
            batchTable.Controls.Add(thicknessBox, 7, 0);
            batchTable.Controls.Add(applyPanel, 8, 0);
            batchTable.Dock = System.Windows.Forms.DockStyle.Fill;
            batchTable.Name = "batchTable";
            batchTable.RowCount = 1;
            batchTable.RowStyles.Add(new System.Windows.Forms.RowStyle());
            batchTable.TabIndex = 0;
            //
            // customerLabel
            //
            customerLabel.Anchor = System.Windows.Forms.AnchorStyles.Left;
            customerLabel.AutoSize = true;
            customerLabel.Name = "customerLabel";
            customerLabel.TabIndex = 0;
            customerLabel.Text = "Customer:";
            //
            // customerBox
            //
            customerBox.Dock = System.Windows.Forms.DockStyle.Fill;
            customerBox.Name = "customerBox";
            customerBox.TabIndex = 1;
            //
            // materialLabel
            //
            materialLabel.Anchor = System.Windows.Forms.AnchorStyles.Left;
            materialLabel.AutoSize = true;
            materialLabel.Margin = new System.Windows.Forms.Padding(9, 0, 3, 0);
            materialLabel.Name = "materialLabel";
            materialLabel.TabIndex = 2;
            materialLabel.Text = "Material:";
            //
            // materialBox
            //
            materialBox.Dock = System.Windows.Forms.DockStyle.Fill;
            materialBox.Name = "materialBox";
            materialBox.TabIndex = 3;
            materialBox.TextChanged += MaterialBox_TextChanged;
            //
            // gradeLabel
            //
            gradeLabel.Anchor = System.Windows.Forms.AnchorStyles.Left;
            gradeLabel.AutoSize = true;
            gradeLabel.Margin = new System.Windows.Forms.Padding(9, 0, 3, 0);
            gradeLabel.Name = "gradeLabel";
            gradeLabel.TabIndex = 4;
            gradeLabel.Text = "Grade:";
            //
            // gradeBox
            //
            gradeBox.Dock = System.Windows.Forms.DockStyle.Fill;
            gradeBox.Name = "gradeBox";
            gradeBox.TabIndex = 5;
            gradeBox.TextChanged += GradeBox_TextChanged;
            //
            // thicknessLabel
            //
            thicknessLabel.Anchor = System.Windows.Forms.AnchorStyles.Left;
            thicknessLabel.AutoSize = true;
            thicknessLabel.Margin = new System.Windows.Forms.Padding(9, 0, 3, 0);
            thicknessLabel.Name = "thicknessLabel";
            thicknessLabel.TabIndex = 6;
            thicknessLabel.Text = "Thickness (in):";
            //
            // thicknessBox
            //
            thicknessBox.Dock = System.Windows.Forms.DockStyle.Fill;
            thicknessBox.Name = "thicknessBox";
            thicknessBox.TabIndex = 7;
            //
            // applyPanel
            //
            applyPanel.AutoSize = true;
            applyPanel.Controls.Add(applyAllButton);
            applyPanel.Controls.Add(applySelectedButton);
            applyPanel.Margin = new System.Windows.Forms.Padding(9, 0, 0, 0);
            applyPanel.Name = "applyPanel";
            applyPanel.TabIndex = 8;
            applyPanel.WrapContents = false;
            //
            // applyAllButton
            //
            applyAllButton.AutoSize = true;
            applyAllButton.Name = "applyAllButton";
            applyAllButton.TabIndex = 0;
            applyAllButton.Text = "Apply to All";
            applyAllButton.UseVisualStyleBackColor = true;
            applyAllButton.Click += ApplyAllButton_Click;
            //
            // applySelectedButton
            //
            applySelectedButton.AutoSize = true;
            applySelectedButton.Name = "applySelectedButton";
            applySelectedButton.TabIndex = 1;
            applySelectedButton.Text = "Apply to Selected";
            applySelectedButton.UseVisualStyleBackColor = true;
            applySelectedButton.Click += ApplySelectedButton_Click;
            //
            // drawingGrid
            //
            drawingGrid.AllowUserToAddRows = false;
            drawingGrid.AllowUserToDeleteRows = false;
            drawingGrid.AllowUserToResizeRows = false;
            drawingGrid.Columns.AddRange(new System.Windows.Forms.DataGridViewColumn[] { fileColumn, nameColumn, customerColumn, materialColumn, gradeColumn, thicknessColumn, sizeColumn, actionColumn, statusColumn });
            drawingGrid.ContextMenuStrip = rowsMenu;
            drawingGrid.Dock = System.Windows.Forms.DockStyle.Fill;
            drawingGrid.EditMode = System.Windows.Forms.DataGridViewEditMode.EditOnKeystrokeOrF2;
            drawingGrid.Name = "drawingGrid";
            drawingGrid.RowHeadersVisible = false;
            drawingGrid.SelectionMode = System.Windows.Forms.DataGridViewSelectionMode.FullRowSelect;
            drawingGrid.TabIndex = 1;
            drawingGrid.CellEndEdit += DrawingGrid_CellEndEdit;
            drawingGrid.CellMouseDown += DrawingGrid_CellMouseDown;
            drawingGrid.CellValidating += DrawingGrid_CellValidating;
            drawingGrid.CurrentCellDirtyStateChanged += DrawingGrid_CurrentCellDirtyStateChanged;
            drawingGrid.SelectionChanged += DrawingGrid_SelectionChanged;
            //
            // rowsMenu
            //
            rowsMenu.Items.AddRange(new System.Windows.Forms.ToolStripItem[] { mnuSetMaterial, mnuSetGrade, mnuSetThickness });
            rowsMenu.Name = "rowsMenu";
            rowsMenu.ShowItemToolTips = true;
            rowsMenu.Opening += RowsMenu_Opening;
            //
            // mnuSetMaterial
            //
            mnuSetMaterial.Name = "mnuSetMaterial";
            mnuSetMaterial.Text = "Material";
            //
            // mnuSetGrade
            //
            mnuSetGrade.Name = "mnuSetGrade";
            mnuSetGrade.Text = "Grade";
            //
            // mnuSetThickness
            //
            mnuSetThickness.Name = "mnuSetThickness";
            mnuSetThickness.Text = "Thickness";
            //
            // fileColumn
            //
            fileColumn.Width = 130;
            fileColumn.HeaderText = "File";
            fileColumn.Name = "fileColumn";
            fileColumn.ReadOnly = true;
            //
            // nameColumn
            //
            nameColumn.Width = 130;
            nameColumn.HeaderText = "Name";
            nameColumn.Name = "nameColumn";
            //
            // customerColumn
            //
            customerColumn.Width = 90;
            customerColumn.HeaderText = "Customer";
            customerColumn.Name = "customerColumn";
            //
            // materialColumn
            //
            materialColumn.Width = 110;
            materialColumn.HeaderText = "Material";
            materialColumn.Name = "materialColumn";
            //
            // gradeColumn
            //
            gradeColumn.Width = 60;
            gradeColumn.HeaderText = "Grade";
            gradeColumn.Name = "gradeColumn";
            //
            // thicknessColumn
            //
            thicknessColumn.Width = 75;
            thicknessColumn.HeaderText = "Thickness";
            thicknessColumn.Name = "thicknessColumn";
            //
            // sizeColumn
            //
            sizeColumn.Width = 75;
            sizeColumn.HeaderText = "Size";
            sizeColumn.Name = "sizeColumn";
            sizeColumn.ReadOnly = true;
            //
            // actionColumn
            //
            actionColumn.DisplayStyle = System.Windows.Forms.DataGridViewComboBoxDisplayStyle.ComboBox;
            actionColumn.Width = 95;
            actionColumn.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            actionColumn.HeaderText = "Save As";
            actionColumn.Name = "actionColumn";
            //
            // statusColumn
            //
            statusColumn.Width = 210;
            statusColumn.HeaderText = "Library";
            statusColumn.Name = "statusColumn";
            statusColumn.ReadOnly = true;
            //
            // summaryLabel
            //
            summaryLabel.AutoSize = true;
            summaryLabel.Dock = System.Windows.Forms.DockStyle.Fill;
            summaryLabel.Margin = new System.Windows.Forms.Padding(3, 6, 3, 3);
            summaryLabel.Name = "summaryLabel";
            summaryLabel.TabIndex = 2;
            summaryLabel.Text = "Add DXF, DWG or SVG files, or drop them here.";
            //
            // buttonTable
            //
            buttonTable.AutoSize = true;
            buttonTable.ColumnCount = 5;
            buttonTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            buttonTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            buttonTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            buttonTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            buttonTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            buttonTable.Controls.Add(addFilesButton, 0, 0);
            buttonTable.Controls.Add(removeButton, 1, 0);
            buttonTable.Controls.Add(importButton, 3, 0);
            buttonTable.Controls.Add(closeButton, 4, 0);
            buttonTable.Dock = System.Windows.Forms.DockStyle.Fill;
            buttonTable.Name = "buttonTable";
            buttonTable.RowCount = 1;
            buttonTable.RowStyles.Add(new System.Windows.Forms.RowStyle());
            buttonTable.TabIndex = 3;
            //
            // addFilesButton
            //
            addFilesButton.AutoSize = true;
            addFilesButton.Name = "addFilesButton";
            addFilesButton.TabIndex = 0;
            addFilesButton.Text = "Add Files...";
            addFilesButton.UseVisualStyleBackColor = true;
            addFilesButton.Click += AddFilesButton_Click;
            //
            // removeButton
            //
            removeButton.AutoSize = true;
            removeButton.Enabled = false;
            removeButton.Name = "removeButton";
            removeButton.TabIndex = 1;
            removeButton.Text = "Remove";
            removeButton.UseVisualStyleBackColor = true;
            removeButton.Click += RemoveButton_Click;
            //
            // importButton
            //
            importButton.AutoSize = true;
            importButton.Enabled = false;
            importButton.Font = new System.Drawing.Font("Segoe UI", 9F, System.Drawing.FontStyle.Bold);
            importButton.MinimumSize = new System.Drawing.Size(110, 0);
            importButton.Name = "importButton";
            importButton.TabIndex = 2;
            importButton.Text = "Import";
            importButton.UseVisualStyleBackColor = true;
            importButton.Click += ImportButton_Click;
            //
            // closeButton
            //
            closeButton.AutoSize = true;
            closeButton.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            closeButton.MinimumSize = new System.Drawing.Size(80, 0);
            closeButton.Name = "closeButton";
            closeButton.TabIndex = 3;
            closeButton.Text = "Close";
            closeButton.UseVisualStyleBackColor = true;
            //
            // ImportFilesToLibraryForm
            //
            AllowDrop = true;
            AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            CancelButton = closeButton;
            ClientSize = new System.Drawing.Size(1004, 561);
            Controls.Add(layoutTable);
            MinimizeBox = false;
            MinimumSize = new System.Drawing.Size(760, 360);
            Name = "ImportFilesToLibraryForm";
            ShowIcon = false;
            ShowInTaskbar = false;
            StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            Text = "Import Files to Drawing Library";
            FormClosing += ImportFilesToLibraryForm_FormClosing;
            Shown += ImportFilesToLibraryForm_Shown;
            DragDrop += ImportFilesToLibraryForm_DragDrop;
            DragEnter += ImportFilesToLibraryForm_DragEnter;
            layoutTable.ResumeLayout(false);
            layoutTable.PerformLayout();
            batchGroup.ResumeLayout(false);
            batchGroup.PerformLayout();
            batchTable.ResumeLayout(false);
            batchTable.PerformLayout();
            applyPanel.ResumeLayout(false);
            applyPanel.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)drawingGrid).EndInit();
            rowsMenu.ResumeLayout(false);
            buttonTable.ResumeLayout(false);
            buttonTable.PerformLayout();
            ResumeLayout(false);
        }

        #endregion

        private System.Windows.Forms.TableLayoutPanel layoutTable;
        private System.Windows.Forms.GroupBox batchGroup;
        private System.Windows.Forms.TableLayoutPanel batchTable;
        private System.Windows.Forms.Label customerLabel;
        private System.Windows.Forms.ComboBox customerBox;
        private System.Windows.Forms.Label materialLabel;
        private System.Windows.Forms.ComboBox materialBox;
        private System.Windows.Forms.Label gradeLabel;
        private System.Windows.Forms.ComboBox gradeBox;
        private System.Windows.Forms.Label thicknessLabel;
        private OpenNest.Controls.ThicknessComboBox thicknessBox;
        private System.Windows.Forms.FlowLayoutPanel applyPanel;
        private System.Windows.Forms.Button applyAllButton;
        private System.Windows.Forms.Button applySelectedButton;
        private System.Windows.Forms.DataGridView drawingGrid;
        private System.Windows.Forms.DataGridViewTextBoxColumn fileColumn;
        private System.Windows.Forms.DataGridViewTextBoxColumn nameColumn;
        private System.Windows.Forms.DataGridViewTextBoxColumn customerColumn;
        private OpenNest.Controls.EditableComboBoxColumn materialColumn;
        private OpenNest.Controls.EditableComboBoxColumn gradeColumn;
        private OpenNest.Controls.EditableComboBoxColumn thicknessColumn;
        private System.Windows.Forms.DataGridViewTextBoxColumn sizeColumn;
        private System.Windows.Forms.DataGridViewComboBoxColumn actionColumn;
        private System.Windows.Forms.DataGridViewTextBoxColumn statusColumn;
        private System.Windows.Forms.ContextMenuStrip rowsMenu;
        private System.Windows.Forms.ToolStripMenuItem mnuSetMaterial;
        private System.Windows.Forms.ToolStripMenuItem mnuSetGrade;
        private System.Windows.Forms.ToolStripMenuItem mnuSetThickness;
        private System.Windows.Forms.Label summaryLabel;
        private System.Windows.Forms.TableLayoutPanel buttonTable;
        private System.Windows.Forms.Button addFilesButton;
        private System.Windows.Forms.Button removeButton;
        private System.Windows.Forms.Button importButton;
        private System.Windows.Forms.Button closeButton;
    }
}
