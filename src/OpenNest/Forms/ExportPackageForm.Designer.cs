namespace OpenNest.Forms
{
    partial class ExportPackageForm
    {
        /// <summary>
        /// Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        /// Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        /// <summary>
        /// Required method for Designer support - do not modify
        /// the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            this.labelName = new System.Windows.Forms.Label();
            this.nameBox = new System.Windows.Forms.TextBox();
            this.labelFolder = new System.Windows.Forms.Label();
            this.folderBox = new System.Windows.Forms.TextBox();
            this.browseButton = new System.Windows.Forms.Button();
            this.includeGroup = new System.Windows.Forms.GroupBox();
            this.reportsBox = new System.Windows.Forms.CheckBox();
            this.notesBox = new System.Windows.Forms.CheckBox();
            this.marksBox = new System.Windows.Forms.CheckBox();
            this.namesGroup = new System.Windows.Forms.GroupBox();
            this.genericBox = new System.Windows.Forms.CheckBox();
            this.customerCheck = new System.Windows.Forms.CheckBox();
            this.customerBox = new System.Windows.Forms.TextBox();
            this.namesNote = new System.Windows.Forms.Label();
            this.partsGrid = new System.Windows.Forms.DataGridView();
            this.labelWarnings = new System.Windows.Forms.Label();
            this.warningsBox = new System.Windows.Forms.TextBox();
            this.bottomPanel1 = new OpenNest.Controls.BottomPanel();
            this.problemLabel = new System.Windows.Forms.Label();
            this.exportButton = new System.Windows.Forms.Button();
            this.cancelButton = new System.Windows.Forms.Button();
            this.includeColumn = new System.Windows.Forms.DataGridViewCheckBoxColumn();
            this.partColumn = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.packageNameColumn = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.quantityColumn = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.holesColumn = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.includeGroup.SuspendLayout();
            this.namesGroup.SuspendLayout();
            this.bottomPanel1.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.partsGrid)).BeginInit();
            this.SuspendLayout();
            //
            // labelName
            //
            this.labelName.AutoSize = true;
            this.labelName.Location = new System.Drawing.Point(12, 15);
            this.labelName.Name = "labelName";
            this.labelName.Size = new System.Drawing.Size(90, 15);
            this.labelName.TabIndex = 0;
            this.labelName.Text = "Package name:";
            //
            // nameBox
            //
            this.nameBox.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.nameBox.Location = new System.Drawing.Point(110, 12);
            this.nameBox.Name = "nameBox";
            this.nameBox.Size = new System.Drawing.Size(578, 23);
            this.nameBox.TabIndex = 1;
            this.nameBox.TextChanged += new System.EventHandler(this.nameBox_TextChanged);
            //
            // labelFolder
            //
            this.labelFolder.AutoSize = true;
            this.labelFolder.Location = new System.Drawing.Point(12, 45);
            this.labelFolder.Name = "labelFolder";
            this.labelFolder.Size = new System.Drawing.Size(90, 15);
            this.labelFolder.TabIndex = 2;
            this.labelFolder.Text = "Save in:";
            //
            // folderBox
            //
            this.folderBox.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.folderBox.Location = new System.Drawing.Point(110, 42);
            this.folderBox.Name = "folderBox";
            this.folderBox.Size = new System.Drawing.Size(492, 23);
            this.folderBox.TabIndex = 3;
            this.folderBox.TextChanged += new System.EventHandler(this.Option_Changed);
            //
            // browseButton
            //
            this.browseButton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.browseButton.UseVisualStyleBackColor = true;
            this.browseButton.Location = new System.Drawing.Point(608, 41);
            this.browseButton.Name = "browseButton";
            this.browseButton.Size = new System.Drawing.Size(80, 25);
            this.browseButton.TabIndex = 4;
            this.browseButton.Text = "Browse...";
            this.browseButton.Click += new System.EventHandler(this.browseButton_Click);
            //
            // includeGroup
            //
            this.includeGroup.Controls.Add(this.reportsBox);
            this.includeGroup.Controls.Add(this.notesBox);
            this.includeGroup.Controls.Add(this.marksBox);
            this.includeGroup.TabStop = false;
            this.includeGroup.Location = new System.Drawing.Point(12, 76);
            this.includeGroup.Name = "includeGroup";
            this.includeGroup.Size = new System.Drawing.Size(330, 132);
            this.includeGroup.TabIndex = 5;
            this.includeGroup.Text = "Include";
            //
            // reportsBox
            //
            this.reportsBox.AutoSize = true;
            this.reportsBox.Checked = true;
            this.reportsBox.CheckState = System.Windows.Forms.CheckState.Checked;
            this.reportsBox.UseVisualStyleBackColor = true;
            this.reportsBox.Location = new System.Drawing.Point(12, 24);
            this.reportsBox.Name = "reportsBox";
            this.reportsBox.Size = new System.Drawing.Size(100, 19);
            this.reportsBox.TabIndex = 0;
            this.reportsBox.Text = "Nest reports";
            this.reportsBox.CheckedChanged += new System.EventHandler(this.Option_Changed);
            //
            // notesBox
            //
            this.notesBox.AutoSize = true;
            this.notesBox.UseVisualStyleBackColor = true;
            this.notesBox.Location = new System.Drawing.Point(30, 49);
            this.notesBox.Name = "notesBox";
            this.notesBox.Size = new System.Drawing.Size(100, 19);
            this.notesBox.TabIndex = 1;
            this.notesBox.Text = "Print the nest's notes on them";
            this.notesBox.CheckedChanged += new System.EventHandler(this.Option_Changed);
            //
            // marksBox
            //
            this.marksBox.AutoSize = true;
            this.marksBox.Checked = true;
            this.marksBox.CheckState = System.Windows.Forms.CheckState.Checked;
            this.marksBox.UseVisualStyleBackColor = true;
            this.marksBox.Location = new System.Drawing.Point(12, 74);
            this.marksBox.Name = "marksBox";
            this.marksBox.Size = new System.Drawing.Size(100, 19);
            this.marksBox.TabIndex = 2;
            this.marksBox.Text = "Etch marks in the part files and reports";
            this.marksBox.CheckedChanged += new System.EventHandler(this.marksBox_CheckedChanged);
            //
            // namesGroup
            //
            this.namesGroup.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.namesGroup.Controls.Add(this.genericBox);
            this.namesGroup.Controls.Add(this.customerCheck);
            this.namesGroup.Controls.Add(this.customerBox);
            this.namesGroup.Controls.Add(this.namesNote);
            this.namesGroup.TabStop = false;
            this.namesGroup.Location = new System.Drawing.Point(354, 76);
            this.namesGroup.Name = "namesGroup";
            this.namesGroup.Size = new System.Drawing.Size(334, 132);
            this.namesGroup.TabIndex = 6;
            this.namesGroup.Text = "Hide names";
            //
            // genericBox
            //
            this.genericBox.AutoSize = true;
            this.genericBox.UseVisualStyleBackColor = true;
            this.genericBox.Location = new System.Drawing.Point(12, 24);
            this.genericBox.Name = "genericBox";
            this.genericBox.Size = new System.Drawing.Size(100, 19);
            this.genericBox.TabIndex = 0;
            this.genericBox.Text = "Replace part numbers with generic ones";
            this.genericBox.CheckedChanged += new System.EventHandler(this.Hide_Changed);
            //
            // customerCheck
            //
            this.customerCheck.AutoSize = true;
            this.customerCheck.UseVisualStyleBackColor = true;
            this.customerCheck.Location = new System.Drawing.Point(12, 49);
            this.customerCheck.Name = "customerCheck";
            this.customerCheck.Size = new System.Drawing.Size(100, 19);
            this.customerCheck.TabIndex = 1;
            this.customerCheck.Text = "Replace the customer with:";
            this.customerCheck.CheckedChanged += new System.EventHandler(this.Hide_Changed);
            //
            // customerBox
            //
            this.customerBox.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.customerBox.Enabled = false;
            this.customerBox.PlaceholderText = "Blank: no customer is shown";
            this.customerBox.Location = new System.Drawing.Point(30, 72);
            this.customerBox.Name = "customerBox";
            this.customerBox.Size = new System.Drawing.Size(290, 23);
            this.customerBox.TabIndex = 2;
            this.customerBox.TextChanged += new System.EventHandler(this.Option_Changed);
            //
            // namesNote
            //
            this.namesNote.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.namesNote.AutoEllipsis = true;
            this.namesNote.ForeColor = System.Drawing.SystemColors.GrayText;
            this.namesNote.Location = new System.Drawing.Point(12, 102);
            this.namesNote.Name = "namesNote";
            this.namesNote.Size = new System.Drawing.Size(310, 26);
            this.namesNote.TabIndex = 3;
            this.namesNote.Text = "Also hides the nest name and job number.";
            //
            // partsGrid
            //
            this.partsGrid.Anchor = ((System.Windows.Forms.AnchorStyles)((((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom)
            | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.partsGrid.AllowUserToAddRows = false;
            this.partsGrid.AllowUserToDeleteRows = false;
            this.partsGrid.AllowUserToResizeRows = false;
            this.partsGrid.BackgroundColor = System.Drawing.SystemColors.Window;
            this.partsGrid.ColumnHeadersHeightSizeMode = System.Windows.Forms.DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            this.partsGrid.Columns.AddRange(new System.Windows.Forms.DataGridViewColumn[] { this.includeColumn, this.partColumn, this.packageNameColumn, this.quantityColumn, this.holesColumn });
            this.partsGrid.RowHeadersVisible = false;
            this.partsGrid.SelectionMode = System.Windows.Forms.DataGridViewSelectionMode.FullRowSelect;
            this.partsGrid.StandardTab = true;
            this.partsGrid.Location = new System.Drawing.Point(12, 218);
            this.partsGrid.Name = "partsGrid";
            this.partsGrid.Size = new System.Drawing.Size(676, 196);
            this.partsGrid.TabIndex = 7;
            this.partsGrid.CellValueChanged += new System.Windows.Forms.DataGridViewCellEventHandler(this.partsGrid_CellValueChanged);
            this.partsGrid.CurrentCellDirtyStateChanged += new System.EventHandler(this.partsGrid_CurrentCellDirtyStateChanged);
            //
            // includeColumn
            //
            this.includeColumn.HeaderText = "Include";
            this.includeColumn.Name = "includeColumn";
            this.includeColumn.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            this.includeColumn.Width = 60;
            //
            // partColumn
            //
            this.partColumn.HeaderText = "Part";
            this.partColumn.Name = "partColumn";
            this.partColumn.ReadOnly = true;
            this.partColumn.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            this.partColumn.Width = 230;
            //
            // packageNameColumn
            //
            this.packageNameColumn.HeaderText = "Name in package";
            this.packageNameColumn.Name = "packageNameColumn";
            this.packageNameColumn.ReadOnly = true;
            this.packageNameColumn.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            this.packageNameColumn.Width = 190;
            //
            // quantityColumn
            //
            this.quantityColumn.HeaderText = "Qty";
            this.quantityColumn.Name = "quantityColumn";
            this.quantityColumn.ReadOnly = true;
            this.quantityColumn.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            this.quantityColumn.Width = 60;
            //
            // holesColumn
            //
            this.holesColumn.HeaderText = "Small holes";
            this.holesColumn.Name = "holesColumn";
            this.holesColumn.ReadOnly = true;
            this.holesColumn.ToolTipText = "Holes smaller than the material is thick, which a laser may not cut";
            this.holesColumn.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            this.holesColumn.Width = 110;
            //
            // labelWarnings
            //
            this.labelWarnings.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
            this.labelWarnings.AutoSize = true;
            this.labelWarnings.Location = new System.Drawing.Point(12, 422);
            this.labelWarnings.Name = "labelWarnings";
            this.labelWarnings.Size = new System.Drawing.Size(120, 15);
            this.labelWarnings.TabIndex = 8;
            this.labelWarnings.Text = "Check before sending:";
            //
            // warningsBox
            //
            this.warningsBox.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.warningsBox.BackColor = System.Drawing.SystemColors.Window;
            this.warningsBox.Multiline = true;
            this.warningsBox.ReadOnly = true;
            this.warningsBox.ScrollBars = System.Windows.Forms.ScrollBars.Vertical;
            this.warningsBox.Location = new System.Drawing.Point(12, 440);
            this.warningsBox.Name = "warningsBox";
            this.warningsBox.Size = new System.Drawing.Size(676, 84);
            this.warningsBox.TabIndex = 9;
            //
            // bottomPanel1
            //
            this.bottomPanel1.Controls.Add(this.problemLabel);
            this.bottomPanel1.Controls.Add(this.exportButton);
            this.bottomPanel1.Controls.Add(this.cancelButton);
            this.bottomPanel1.Dock = System.Windows.Forms.DockStyle.Bottom;
            this.bottomPanel1.Location = new System.Drawing.Point(0, 534);
            this.bottomPanel1.Name = "bottomPanel1";
            this.bottomPanel1.Size = new System.Drawing.Size(700, 50);
            this.bottomPanel1.TabIndex = 10;
            //
            // problemLabel
            //
            this.problemLabel.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.problemLabel.AutoEllipsis = true;
            this.problemLabel.ForeColor = System.Drawing.Color.Firebrick;
            this.problemLabel.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            this.problemLabel.Location = new System.Drawing.Point(12, 10);
            this.problemLabel.Name = "problemLabel";
            this.problemLabel.Size = new System.Drawing.Size(480, 30);
            this.problemLabel.TabIndex = 2;
            //
            // exportButton
            //
            this.exportButton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right)));
            this.exportButton.UseVisualStyleBackColor = true;
            this.exportButton.Location = new System.Drawing.Point(502, 11);
            this.exportButton.Name = "exportButton";
            this.exportButton.Size = new System.Drawing.Size(90, 28);
            this.exportButton.TabIndex = 0;
            this.exportButton.Text = "Export";
            this.exportButton.Click += new System.EventHandler(this.exportButton_Click);
            //
            // cancelButton
            //
            this.cancelButton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right)));
            this.cancelButton.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            this.cancelButton.UseVisualStyleBackColor = true;
            this.cancelButton.Location = new System.Drawing.Point(598, 11);
            this.cancelButton.Name = "cancelButton";
            this.cancelButton.Size = new System.Drawing.Size(90, 28);
            this.cancelButton.TabIndex = 1;
            this.cancelButton.Text = "Cancel";
            //
            // ExportPackageForm
            //
            this.AcceptButton = this.exportButton;
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.CancelButton = this.cancelButton;
            this.ClientSize = new System.Drawing.Size(700, 584);
            this.Controls.Add(this.labelName);
            this.Controls.Add(this.nameBox);
            this.Controls.Add(this.labelFolder);
            this.Controls.Add(this.folderBox);
            this.Controls.Add(this.browseButton);
            this.Controls.Add(this.includeGroup);
            this.Controls.Add(this.namesGroup);
            this.Controls.Add(this.partsGrid);
            this.Controls.Add(this.labelWarnings);
            this.Controls.Add(this.warningsBox);
            this.Controls.Add(this.bottomPanel1);
            this.Font = new System.Drawing.Font("Segoe UI", 9F);
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.MinimumSize = new System.Drawing.Size(640, 520);
            this.Name = "ExportPackageForm";
            this.ShowIcon = false;
            this.ShowInTaskbar = false;
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "Export Package";
            this.includeGroup.ResumeLayout(false);
            this.includeGroup.PerformLayout();
            this.namesGroup.ResumeLayout(false);
            this.namesGroup.PerformLayout();
            this.bottomPanel1.ResumeLayout(false);
            this.bottomPanel1.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this.partsGrid)).EndInit();
            this.ResumeLayout(false);
            this.PerformLayout();
        }

        #endregion

        private System.Windows.Forms.Label labelName;
        private System.Windows.Forms.TextBox nameBox;
        private System.Windows.Forms.Label labelFolder;
        private System.Windows.Forms.TextBox folderBox;
        private System.Windows.Forms.Button browseButton;
        private System.Windows.Forms.GroupBox includeGroup;
        private System.Windows.Forms.CheckBox reportsBox;
        private System.Windows.Forms.CheckBox notesBox;
        private System.Windows.Forms.CheckBox marksBox;
        private System.Windows.Forms.GroupBox namesGroup;
        private System.Windows.Forms.CheckBox genericBox;
        private System.Windows.Forms.CheckBox customerCheck;
        private System.Windows.Forms.TextBox customerBox;
        private System.Windows.Forms.Label namesNote;
        private System.Windows.Forms.DataGridView partsGrid;
        private System.Windows.Forms.Label labelWarnings;
        private System.Windows.Forms.TextBox warningsBox;
        private OpenNest.Controls.BottomPanel bottomPanel1;
        private System.Windows.Forms.Label problemLabel;
        private System.Windows.Forms.Button exportButton;
        private System.Windows.Forms.Button cancelButton;
        private System.Windows.Forms.DataGridViewCheckBoxColumn includeColumn;
        private System.Windows.Forms.DataGridViewTextBoxColumn partColumn;
        private System.Windows.Forms.DataGridViewTextBoxColumn packageNameColumn;
        private System.Windows.Forms.DataGridViewTextBoxColumn quantityColumn;
        private System.Windows.Forms.DataGridViewTextBoxColumn holesColumn;
    }
}
