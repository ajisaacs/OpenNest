namespace OpenNest.Forms
{
    partial class ShopRatesForm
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
            System.Windows.Forms.DataGridViewCellStyle rightAligned = new System.Windows.Forms.DataGridViewCellStyle();
            this.sourceLabel = new System.Windows.Forms.Label();
            this.machinesGroup = new System.Windows.Forms.GroupBox();
            this.machinesGrid = new System.Windows.Forms.DataGridView();
            this.machineColumn = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.hourlyRateColumn = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.efficiencyColumn = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.materialsGroup = new System.Windows.Forms.GroupBox();
            this.materialsGrid = new System.Windows.Forms.DataGridView();
            this.materialNameColumn = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.gradeColumn = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.priceColumn = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.otherGroup = new System.Windows.Forms.GroupBox();
            this.labelMarkup = new System.Windows.Forms.Label();
            this.markupBox = new OpenNest.Controls.NumericUpDown();
            this.labelSetup = new System.Windows.Forms.Label();
            this.setupBox = new OpenNest.Controls.NumericUpDown();
            this.labelLabor = new System.Windows.Forms.Label();
            this.laborBox = new OpenNest.Controls.NumericUpDown();
            this.laborNote = new System.Windows.Forms.Label();
            this.remnantGroup = new System.Windows.Forms.GroupBox();
            this.remnantEnabledBox = new System.Windows.Forms.CheckBox();
            this.labelSalvage = new System.Windows.Forms.Label();
            this.salvageBox = new OpenNest.Controls.NumericUpDown();
            this.labelMinimum = new System.Windows.Forms.Label();
            this.minimumBox = new OpenNest.Controls.NumericUpDown();
            this.bottomPanel1 = new OpenNest.Controls.BottomPanel();
            this.helpLink = new System.Windows.Forms.LinkLabel();
            this.saveButton = new System.Windows.Forms.Button();
            this.cancelButton = new System.Windows.Forms.Button();
            this.machinesGroup.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.machinesGrid)).BeginInit();
            this.materialsGroup.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.materialsGrid)).BeginInit();
            this.otherGroup.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.markupBox)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.setupBox)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.laborBox)).BeginInit();
            this.remnantGroup.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.salvageBox)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.minimumBox)).BeginInit();
            this.bottomPanel1.SuspendLayout();
            this.SuspendLayout();
            //
            // sourceLabel
            //
            this.sourceLabel.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.sourceLabel.AutoEllipsis = true;
            this.sourceLabel.ForeColor = System.Drawing.SystemColors.GrayText;
            this.sourceLabel.Location = new System.Drawing.Point(12, 10);
            this.sourceLabel.Name = "sourceLabel";
            this.sourceLabel.Size = new System.Drawing.Size(616, 18);
            this.sourceLabel.TabIndex = 0;
            //
            // machinesGroup
            //
            this.machinesGroup.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.machinesGroup.Controls.Add(this.machinesGrid);
            this.machinesGroup.Location = new System.Drawing.Point(12, 34);
            this.machinesGroup.Name = "machinesGroup";
            this.machinesGroup.Padding = new System.Windows.Forms.Padding(8, 4, 8, 8);
            this.machinesGroup.Size = new System.Drawing.Size(616, 160);
            this.machinesGroup.TabIndex = 1;
            this.machinesGroup.TabStop = false;
            this.machinesGroup.Text = "Machines";
            //
            // machinesGrid
            //
            this.machinesGrid.AllowUserToAddRows = false;
            this.machinesGrid.AllowUserToDeleteRows = true;
            this.machinesGrid.AllowUserToResizeRows = false;
            this.machinesGrid.BackgroundColor = System.Drawing.SystemColors.Window;
            this.machinesGrid.ColumnHeadersHeightSizeMode = System.Windows.Forms.DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            this.machinesGrid.Columns.AddRange(new System.Windows.Forms.DataGridViewColumn[] { this.machineColumn, this.hourlyRateColumn, this.efficiencyColumn });
            this.machinesGrid.Dock = System.Windows.Forms.DockStyle.Fill;
            this.machinesGrid.Name = "machinesGrid";
            this.machinesGrid.RowHeadersWidth = 24;
            this.machinesGrid.StandardTab = true;
            this.machinesGrid.TabIndex = 0;
            //
            // machineColumn
            //
            this.machineColumn.HeaderText = "Machine";
            this.machineColumn.Name = "machineColumn";
            this.machineColumn.ReadOnly = true;
            this.machineColumn.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            this.machineColumn.Width = 250;
            //
            // hourlyRateColumn
            //
            rightAligned.Alignment = System.Windows.Forms.DataGridViewContentAlignment.MiddleRight;
            this.hourlyRateColumn.DefaultCellStyle = rightAligned;
            this.hourlyRateColumn.HeaderText = "Hourly rate";
            this.hourlyRateColumn.Name = "hourlyRateColumn";
            this.hourlyRateColumn.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            this.hourlyRateColumn.ToolTipText = "Money per machine hour, also charged for setup. Blank: none.";
            this.hourlyRateColumn.Width = 130;
            //
            // efficiencyColumn
            //
            this.efficiencyColumn.DefaultCellStyle = rightAligned;
            this.efficiencyColumn.HeaderText = "Efficiency";
            this.efficiencyColumn.Name = "efficiencyColumn";
            this.efficiencyColumn.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            this.efficiencyColumn.ToolTipText = "The share of the estimated time the machine achieves: 0.8 charges the time as 1/0.8 of the estimate.";
            this.efficiencyColumn.Width = 130;
            //
            // materialsGroup
            //
            this.materialsGroup.Anchor = ((System.Windows.Forms.AnchorStyles)((((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom)
            | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.materialsGroup.Controls.Add(this.materialsGrid);
            this.materialsGroup.Location = new System.Drawing.Point(12, 202);
            this.materialsGroup.Name = "materialsGroup";
            this.materialsGroup.Padding = new System.Windows.Forms.Padding(8, 4, 8, 8);
            this.materialsGroup.Size = new System.Drawing.Size(616, 190);
            this.materialsGroup.TabIndex = 2;
            this.materialsGroup.TabStop = false;
            this.materialsGroup.Text = "Material prices";
            //
            // materialsGrid
            //
            this.materialsGrid.AllowUserToResizeRows = false;
            this.materialsGrid.BackgroundColor = System.Drawing.SystemColors.Window;
            this.materialsGrid.ColumnHeadersHeightSizeMode = System.Windows.Forms.DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            this.materialsGrid.Columns.AddRange(new System.Windows.Forms.DataGridViewColumn[] { this.materialNameColumn, this.gradeColumn, this.priceColumn });
            this.materialsGrid.Dock = System.Windows.Forms.DockStyle.Fill;
            this.materialsGrid.Name = "materialsGrid";
            this.materialsGrid.RowHeadersWidth = 24;
            this.materialsGrid.StandardTab = true;
            this.materialsGrid.TabIndex = 0;
            this.materialsGrid.EditingControlShowing += new System.Windows.Forms.DataGridViewEditingControlShowingEventHandler(this.materialsGrid_EditingControlShowing);
            //
            // materialNameColumn
            //
            this.materialNameColumn.HeaderText = "Material";
            this.materialNameColumn.Name = "materialNameColumn";
            this.materialNameColumn.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            this.materialNameColumn.Width = 220;
            //
            // gradeColumn
            //
            this.gradeColumn.HeaderText = "Grade (blank: any)";
            this.gradeColumn.Name = "gradeColumn";
            this.gradeColumn.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            this.gradeColumn.ToolTipText = "Leave blank to price every grade of the material that has no price of its own.";
            this.gradeColumn.Width = 160;
            //
            // priceColumn
            //
            this.priceColumn.DefaultCellStyle = rightAligned;
            this.priceColumn.HeaderText = "Price per lb";
            this.priceColumn.Name = "priceColumn";
            this.priceColumn.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            this.priceColumn.Width = 130;
            //
            // otherGroup
            //
            this.otherGroup.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
            this.otherGroup.Controls.Add(this.labelMarkup);
            this.otherGroup.Controls.Add(this.markupBox);
            this.otherGroup.Controls.Add(this.labelSetup);
            this.otherGroup.Controls.Add(this.setupBox);
            this.otherGroup.Controls.Add(this.labelLabor);
            this.otherGroup.Controls.Add(this.laborBox);
            this.otherGroup.Controls.Add(this.laborNote);
            this.otherGroup.Location = new System.Drawing.Point(12, 400);
            this.otherGroup.Name = "otherGroup";
            this.otherGroup.Size = new System.Drawing.Size(300, 140);
            this.otherGroup.TabIndex = 3;
            this.otherGroup.TabStop = false;
            this.otherGroup.Text = "Markup and setup";
            //
            // labelMarkup
            //
            this.labelMarkup.AutoSize = true;
            this.labelMarkup.Location = new System.Drawing.Point(10, 29);
            this.labelMarkup.Name = "labelMarkup";
            this.labelMarkup.TabIndex = 0;
            this.labelMarkup.Text = "Material markup :";
            //
            // markupBox
            //
            this.markupBox.DecimalPlaces = 3;
            this.markupBox.Increment = new decimal(new int[] { 5, 0, 0, 131072 });
            this.markupBox.Location = new System.Drawing.Point(150, 26);
            this.markupBox.Maximum = new decimal(new int[] { 100, 0, 0, 0 });
            this.markupBox.Minimum = new decimal(new int[] { 1, 0, 0, 196608 });
            this.markupBox.Name = "markupBox";
            this.markupBox.Size = new System.Drawing.Size(130, 22);
            this.markupBox.Suffix = "";
            this.markupBox.TabIndex = 1;
            this.markupBox.Value = new decimal(new int[] { 1, 0, 0, 0 });
            //
            // labelSetup
            //
            this.labelSetup.AutoSize = true;
            this.labelSetup.Location = new System.Drawing.Point(10, 61);
            this.labelSetup.Name = "labelSetup";
            this.labelSetup.TabIndex = 2;
            this.labelSetup.Text = "Setup per program :";
            //
            // setupBox
            //
            this.setupBox.DecimalPlaces = 1;
            this.setupBox.Location = new System.Drawing.Point(150, 58);
            this.setupBox.Maximum = new decimal(new int[] { 1440, 0, 0, 0 });
            this.setupBox.Name = "setupBox";
            this.setupBox.Size = new System.Drawing.Size(130, 22);
            this.setupBox.Suffix = "min";
            this.setupBox.TabIndex = 3;
            //
            // labelLabor
            //
            this.labelLabor.AutoSize = true;
            this.labelLabor.Location = new System.Drawing.Point(10, 93);
            this.labelLabor.Name = "labelLabor";
            this.labelLabor.TabIndex = 4;
            this.labelLabor.Text = "Labor rate :";
            //
            // laborBox
            //
            this.laborBox.DecimalPlaces = 2;
            this.laborBox.Location = new System.Drawing.Point(150, 90);
            this.laborBox.Maximum = new decimal(new int[] { 100000, 0, 0, 0 });
            this.laborBox.Name = "laborBox";
            this.laborBox.Size = new System.Drawing.Size(130, 22);
            this.laborBox.Suffix = "/h";
            this.laborBox.TabIndex = 5;
            //
            // laborNote
            //
            this.laborNote.AutoSize = true;
            this.laborNote.ForeColor = System.Drawing.SystemColors.GrayText;
            this.laborNote.Location = new System.Drawing.Point(150, 116);
            this.laborNote.Name = "laborNote";
            this.laborNote.TabIndex = 6;
            this.laborNote.Text = "Not used yet";
            //
            // remnantGroup
            //
            this.remnantGroup.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.remnantGroup.Controls.Add(this.remnantEnabledBox);
            this.remnantGroup.Controls.Add(this.labelSalvage);
            this.remnantGroup.Controls.Add(this.salvageBox);
            this.remnantGroup.Controls.Add(this.labelMinimum);
            this.remnantGroup.Controls.Add(this.minimumBox);
            this.remnantGroup.Location = new System.Drawing.Point(322, 400);
            this.remnantGroup.Name = "remnantGroup";
            this.remnantGroup.Size = new System.Drawing.Size(306, 140);
            this.remnantGroup.TabIndex = 4;
            this.remnantGroup.TabStop = false;
            this.remnantGroup.Text = "Remnant credit";
            //
            // remnantEnabledBox
            //
            this.remnantEnabledBox.AutoSize = true;
            this.remnantEnabledBox.Location = new System.Drawing.Point(12, 27);
            this.remnantEnabledBox.Name = "remnantEnabledBox";
            this.remnantEnabledBox.TabIndex = 0;
            this.remnantEnabledBox.Text = "Credit the drop a sheet leaves";
            this.remnantEnabledBox.UseVisualStyleBackColor = true;
            this.remnantEnabledBox.CheckedChanged += new System.EventHandler(this.remnantEnabledBox_CheckedChanged);
            //
            // labelSalvage
            //
            this.labelSalvage.AutoSize = true;
            this.labelSalvage.Location = new System.Drawing.Point(10, 61);
            this.labelSalvage.Name = "labelSalvage";
            this.labelSalvage.TabIndex = 1;
            this.labelSalvage.Text = "Salvage rate :";
            //
            // salvageBox
            //
            this.salvageBox.DecimalPlaces = 2;
            this.salvageBox.Increment = new decimal(new int[] { 5, 0, 0, 131072 });
            this.salvageBox.Location = new System.Drawing.Point(160, 58);
            this.salvageBox.Maximum = new decimal(new int[] { 1, 0, 0, 0 });
            this.salvageBox.Name = "salvageBox";
            this.salvageBox.Size = new System.Drawing.Size(130, 22);
            this.salvageBox.Suffix = "";
            this.salvageBox.TabIndex = 2;
            //
            // labelMinimum
            //
            this.labelMinimum.AutoSize = true;
            this.labelMinimum.Location = new System.Drawing.Point(10, 93);
            this.labelMinimum.Name = "labelMinimum";
            this.labelMinimum.TabIndex = 3;
            this.labelMinimum.Text = "Smallest side kept :";
            //
            // minimumBox
            //
            this.minimumBox.DecimalPlaces = 2;
            this.minimumBox.Location = new System.Drawing.Point(160, 90);
            this.minimumBox.Maximum = new decimal(new int[] { 10000, 0, 0, 0 });
            this.minimumBox.Name = "minimumBox";
            this.minimumBox.Size = new System.Drawing.Size(130, 22);
            this.minimumBox.Suffix = "in";
            this.minimumBox.TabIndex = 4;
            //
            // bottomPanel1
            //
            this.bottomPanel1.Controls.Add(this.helpLink);
            this.bottomPanel1.Controls.Add(this.saveButton);
            this.bottomPanel1.Controls.Add(this.cancelButton);
            this.bottomPanel1.Dock = System.Windows.Forms.DockStyle.Bottom;
            this.bottomPanel1.Location = new System.Drawing.Point(0, 550);
            this.bottomPanel1.Name = "bottomPanel1";
            this.bottomPanel1.Size = new System.Drawing.Size(640, 50);
            this.bottomPanel1.TabIndex = 5;
            //
            // helpLink
            //
            this.helpLink.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
            this.helpLink.AutoSize = true;
            this.helpLink.Location = new System.Drawing.Point(12, 18);
            this.helpLink.Name = "helpLink";
            this.helpLink.TabIndex = 2;
            this.helpLink.TabStop = true;
            this.helpLink.Text = "How estimates use these rates";
            this.helpLink.LinkClicked += new System.Windows.Forms.LinkLabelLinkClickedEventHandler(this.helpLink_LinkClicked);
            //
            // saveButton
            //
            this.saveButton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right)));
            this.saveButton.Location = new System.Drawing.Point(442, 11);
            this.saveButton.Name = "saveButton";
            this.saveButton.Size = new System.Drawing.Size(90, 28);
            this.saveButton.TabIndex = 0;
            this.saveButton.Text = "Save";
            this.saveButton.UseVisualStyleBackColor = true;
            this.saveButton.Click += new System.EventHandler(this.saveButton_Click);
            //
            // cancelButton
            //
            this.cancelButton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right)));
            this.cancelButton.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            this.cancelButton.Location = new System.Drawing.Point(538, 11);
            this.cancelButton.Name = "cancelButton";
            this.cancelButton.Size = new System.Drawing.Size(90, 28);
            this.cancelButton.TabIndex = 1;
            this.cancelButton.Text = "Cancel";
            this.cancelButton.UseVisualStyleBackColor = true;
            //
            // ShopRatesForm
            //
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.None;
            this.CancelButton = this.cancelButton;
            this.ClientSize = new System.Drawing.Size(640, 600);
            this.Controls.Add(this.sourceLabel);
            this.Controls.Add(this.machinesGroup);
            this.Controls.Add(this.materialsGroup);
            this.Controls.Add(this.otherGroup);
            this.Controls.Add(this.remnantGroup);
            this.Controls.Add(this.bottomPanel1);
            this.Font = new System.Drawing.Font("Microsoft Sans Serif", 9.75F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.MinimumSize = new System.Drawing.Size(656, 560);
            this.Name = "ShopRatesForm";
            this.ShowIcon = false;
            this.ShowInTaskbar = false;
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "Shop Rates";
            this.machinesGroup.ResumeLayout(false);
            this.machinesGroup.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this.machinesGrid)).EndInit();
            this.materialsGroup.ResumeLayout(false);
            this.materialsGroup.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this.materialsGrid)).EndInit();
            this.otherGroup.ResumeLayout(false);
            this.otherGroup.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this.markupBox)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.setupBox)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.laborBox)).EndInit();
            this.remnantGroup.ResumeLayout(false);
            this.remnantGroup.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this.salvageBox)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.minimumBox)).EndInit();
            this.bottomPanel1.ResumeLayout(false);
            this.bottomPanel1.PerformLayout();
            this.ResumeLayout(false);

        }

        #endregion

        private System.Windows.Forms.Label sourceLabel;
        private System.Windows.Forms.GroupBox machinesGroup;
        private System.Windows.Forms.DataGridView machinesGrid;
        private System.Windows.Forms.DataGridViewTextBoxColumn machineColumn;
        private System.Windows.Forms.DataGridViewTextBoxColumn hourlyRateColumn;
        private System.Windows.Forms.DataGridViewTextBoxColumn efficiencyColumn;
        private System.Windows.Forms.GroupBox materialsGroup;
        private System.Windows.Forms.DataGridView materialsGrid;
        private System.Windows.Forms.DataGridViewTextBoxColumn materialNameColumn;
        private System.Windows.Forms.DataGridViewTextBoxColumn gradeColumn;
        private System.Windows.Forms.DataGridViewTextBoxColumn priceColumn;
        private System.Windows.Forms.GroupBox otherGroup;
        private System.Windows.Forms.Label labelMarkup;
        private OpenNest.Controls.NumericUpDown markupBox;
        private System.Windows.Forms.Label labelSetup;
        private OpenNest.Controls.NumericUpDown setupBox;
        private System.Windows.Forms.Label labelLabor;
        private OpenNest.Controls.NumericUpDown laborBox;
        private System.Windows.Forms.Label laborNote;
        private System.Windows.Forms.GroupBox remnantGroup;
        private System.Windows.Forms.CheckBox remnantEnabledBox;
        private System.Windows.Forms.Label labelSalvage;
        private OpenNest.Controls.NumericUpDown salvageBox;
        private System.Windows.Forms.Label labelMinimum;
        private OpenNest.Controls.NumericUpDown minimumBox;
        private OpenNest.Controls.BottomPanel bottomPanel1;
        private System.Windows.Forms.LinkLabel helpLink;
        private System.Windows.Forms.Button saveButton;
        private System.Windows.Forms.Button cancelButton;
    }
}
