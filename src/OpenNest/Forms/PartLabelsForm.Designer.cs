namespace OpenNest.Forms
{
    partial class PartLabelsForm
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
            this.labelLayout = new System.Windows.Forms.Label();
            this.layoutCombo = new System.Windows.Forms.ComboBox();
            this.platesGroup = new System.Windows.Forms.GroupBox();
            this.allPlatesRadio = new System.Windows.Forms.RadioButton();
            this.chosenPlatesRadio = new System.Windows.Forms.RadioButton();
            this.platesList = new System.Windows.Forms.CheckedListBox();
            this.barcodeBox = new System.Windows.Forms.CheckBox();
            this.labelCopies = new System.Windows.Forms.Label();
            this.copiesBox = new System.Windows.Forms.NumericUpDown();
            this.startGroup = new System.Windows.Forms.GroupBox();
            this.startNote = new System.Windows.Forms.Label();
            this.sheetPicker = new OpenNest.Controls.LabelSheetPicker();
            this.drawingsGroup = new System.Windows.Forms.GroupBox();
            this.drawingsGrid = new System.Windows.Forms.DataGridView();
            this.drawingColumn = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.quantityColumn = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.choiceColumn = new System.Windows.Forms.DataGridViewComboBoxColumn();
            this.printsColumn = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.boxesPerPlateBox = new System.Windows.Forms.CheckBox();
            this.summaryLabel = new System.Windows.Forms.Label();
            this.bottomPanel1 = new OpenNest.Controls.BottomPanel();
            this.alignmentButton = new System.Windows.Forms.Button();
            this.okButton = new System.Windows.Forms.Button();
            this.cancelButton = new System.Windows.Forms.Button();
            this.platesGroup.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.copiesBox)).BeginInit();
            this.startGroup.SuspendLayout();
            this.drawingsGroup.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.drawingsGrid)).BeginInit();
            this.bottomPanel1.SuspendLayout();
            this.SuspendLayout();
            //
            // labelLayout
            //
            this.labelLayout.AutoSize = true;
            this.labelLayout.Location = new System.Drawing.Point(12, 15);
            this.labelLayout.Name = "labelLayout";
            this.labelLayout.Size = new System.Drawing.Size(68, 15);
            this.labelLayout.TabIndex = 0;
            this.labelLayout.Text = "Label sheet:";
            //
            // layoutCombo
            //
            this.layoutCombo.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.layoutCombo.FormattingEnabled = true;
            this.layoutCombo.Location = new System.Drawing.Point(96, 12);
            this.layoutCombo.Name = "layoutCombo";
            this.layoutCombo.Size = new System.Drawing.Size(416, 23);
            this.layoutCombo.TabIndex = 1;
            this.layoutCombo.SelectedIndexChanged += new System.EventHandler(this.layoutCombo_SelectedIndexChanged);
            //
            // platesGroup
            //
            this.platesGroup.Controls.Add(this.allPlatesRadio);
            this.platesGroup.Controls.Add(this.chosenPlatesRadio);
            this.platesGroup.Controls.Add(this.platesList);
            this.platesGroup.Location = new System.Drawing.Point(12, 46);
            this.platesGroup.Name = "platesGroup";
            this.platesGroup.Size = new System.Drawing.Size(300, 196);
            this.platesGroup.TabIndex = 2;
            this.platesGroup.TabStop = false;
            this.platesGroup.Text = "Plates";
            //
            // allPlatesRadio
            //
            this.allPlatesRadio.AutoSize = true;
            this.allPlatesRadio.Checked = true;
            this.allPlatesRadio.Location = new System.Drawing.Point(12, 22);
            this.allPlatesRadio.Name = "allPlatesRadio";
            this.allPlatesRadio.Size = new System.Drawing.Size(76, 19);
            this.allPlatesRadio.TabIndex = 0;
            this.allPlatesRadio.TabStop = true;
            this.allPlatesRadio.Text = "All plates";
            this.allPlatesRadio.UseVisualStyleBackColor = true;
            this.allPlatesRadio.CheckedChanged += new System.EventHandler(this.Option_Changed);
            //
            // chosenPlatesRadio
            //
            this.chosenPlatesRadio.AutoSize = true;
            this.chosenPlatesRadio.Location = new System.Drawing.Point(12, 46);
            this.chosenPlatesRadio.Name = "chosenPlatesRadio";
            this.chosenPlatesRadio.Size = new System.Drawing.Size(105, 19);
            this.chosenPlatesRadio.TabIndex = 1;
            this.chosenPlatesRadio.Text = "These plates:";
            this.chosenPlatesRadio.UseVisualStyleBackColor = true;
            this.chosenPlatesRadio.CheckedChanged += new System.EventHandler(this.Option_Changed);
            //
            // platesList
            //
            this.platesList.CheckOnClick = true;
            this.platesList.FormattingEnabled = true;
            this.platesList.IntegralHeight = false;
            this.platesList.Location = new System.Drawing.Point(30, 70);
            this.platesList.Name = "platesList";
            this.platesList.Size = new System.Drawing.Size(258, 114);
            this.platesList.TabIndex = 2;
            this.platesList.ItemCheck += new System.Windows.Forms.ItemCheckEventHandler(this.platesList_ItemCheck);
            //
            // barcodeBox
            //
            this.barcodeBox.AutoSize = true;
            this.barcodeBox.Location = new System.Drawing.Point(18, 252);
            this.barcodeBox.Name = "barcodeBox";
            this.barcodeBox.Size = new System.Drawing.Size(238, 19);
            this.barcodeBox.TabIndex = 3;
            this.barcodeBox.Text = "Barcode of the part name (Code 128)";
            this.barcodeBox.UseVisualStyleBackColor = true;
            this.barcodeBox.CheckedChanged += new System.EventHandler(this.Option_Changed);
            //
            // labelCopies
            //
            this.labelCopies.AutoSize = true;
            this.labelCopies.Location = new System.Drawing.Point(15, 284);
            this.labelCopies.Name = "labelCopies";
            this.labelCopies.Size = new System.Drawing.Size(91, 15);
            this.labelCopies.TabIndex = 4;
            this.labelCopies.Text = "Labels per part:";
            //
            // copiesBox
            //
            this.copiesBox.Location = new System.Drawing.Point(120, 281);
            this.copiesBox.Maximum = new decimal(new int[] { 20, 0, 0, 0 });
            this.copiesBox.Minimum = new decimal(new int[] { 1, 0, 0, 0 });
            this.copiesBox.Name = "copiesBox";
            this.copiesBox.Size = new System.Drawing.Size(60, 23);
            this.copiesBox.TabIndex = 5;
            this.copiesBox.Value = new decimal(new int[] { 1, 0, 0, 0 });
            this.copiesBox.ValueChanged += new System.EventHandler(this.Option_Changed);
            //
            // startGroup
            //
            this.startGroup.Controls.Add(this.startNote);
            this.startGroup.Controls.Add(this.sheetPicker);
            this.startGroup.Location = new System.Drawing.Point(324, 46);
            this.startGroup.Name = "startGroup";
            this.startGroup.Size = new System.Drawing.Size(188, 258);
            this.startGroup.TabIndex = 6;
            this.startGroup.TabStop = false;
            this.startGroup.Text = "Start at";
            //
            // startNote
            //
            this.startNote.Location = new System.Drawing.Point(10, 20);
            this.startNote.Name = "startNote";
            this.startNote.Size = new System.Drawing.Size(170, 32);
            this.startNote.TabIndex = 0;
            this.startNote.Text = "Click the first unused label on the sheet.";
            //
            // sheetPicker
            //
            this.sheetPicker.Location = new System.Drawing.Point(10, 54);
            this.sheetPicker.Name = "sheetPicker";
            this.sheetPicker.Size = new System.Drawing.Size(168, 196);
            this.sheetPicker.TabIndex = 1;
            this.sheetPicker.StartChanged += new System.EventHandler(this.Option_Changed);
            //
            // drawingsGroup
            //
            this.drawingsGroup.Controls.Add(this.drawingsGrid);
            this.drawingsGroup.Controls.Add(this.boxesPerPlateBox);
            this.drawingsGroup.Location = new System.Drawing.Point(12, 312);
            this.drawingsGroup.Name = "drawingsGroup";
            this.drawingsGroup.Size = new System.Drawing.Size(500, 190);
            this.drawingsGroup.TabIndex = 7;
            this.drawingsGroup.TabStop = false;
            this.drawingsGroup.Text = "Part or box labels";
            //
            // drawingsGrid
            //
            this.drawingsGrid.AllowUserToAddRows = false;
            this.drawingsGrid.AllowUserToDeleteRows = false;
            this.drawingsGrid.AllowUserToResizeRows = false;
            this.drawingsGrid.AutoSizeColumnsMode = System.Windows.Forms.DataGridViewAutoSizeColumnsMode.Fill;
            this.drawingsGrid.BackgroundColor = System.Drawing.SystemColors.Window;
            this.drawingsGrid.ColumnHeadersHeightSizeMode = System.Windows.Forms.DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            this.drawingsGrid.Columns.AddRange(new System.Windows.Forms.DataGridViewColumn[] {
            this.drawingColumn,
            this.quantityColumn,
            this.choiceColumn,
            this.printsColumn});
            this.drawingsGrid.EditMode = System.Windows.Forms.DataGridViewEditMode.EditOnEnter;
            this.drawingsGrid.Location = new System.Drawing.Point(10, 22);
            this.drawingsGrid.MultiSelect = false;
            this.drawingsGrid.Name = "drawingsGrid";
            this.drawingsGrid.RowHeadersVisible = false;
            this.drawingsGrid.Size = new System.Drawing.Size(480, 132);
            this.drawingsGrid.TabIndex = 0;
            this.drawingsGrid.CellValueChanged += new System.Windows.Forms.DataGridViewCellEventHandler(this.drawingsGrid_CellValueChanged);
            this.drawingsGrid.CurrentCellDirtyStateChanged += new System.EventHandler(this.drawingsGrid_CurrentCellDirtyStateChanged);
            //
            // drawingColumn
            //
            this.drawingColumn.FillWeight = 46F;
            this.drawingColumn.HeaderText = "Drawing";
            this.drawingColumn.Name = "drawingColumn";
            this.drawingColumn.ReadOnly = true;
            //
            // quantityColumn
            //
            this.quantityColumn.FillWeight = 12F;
            this.quantityColumn.HeaderText = "Qty";
            this.quantityColumn.Name = "quantityColumn";
            this.quantityColumn.ReadOnly = true;
            //
            // choiceColumn
            //
            this.choiceColumn.DisplayStyle = System.Windows.Forms.DataGridViewComboBoxDisplayStyle.DropDownButton;
            this.choiceColumn.FillWeight = 20F;
            this.choiceColumn.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.choiceColumn.HeaderText = "Label";
            this.choiceColumn.Name = "choiceColumn";
            //
            // printsColumn
            //
            this.printsColumn.FillWeight = 22F;
            this.printsColumn.HeaderText = "Prints";
            this.printsColumn.Name = "printsColumn";
            this.printsColumn.ReadOnly = true;
            //
            // boxesPerPlateBox
            //
            this.boxesPerPlateBox.AutoSize = true;
            this.boxesPerPlateBox.Location = new System.Drawing.Point(12, 162);
            this.boxesPerPlateBox.Name = "boxesPerPlateBox";
            this.boxesPerPlateBox.Size = new System.Drawing.Size(330, 19);
            this.boxesPerPlateBox.TabIndex = 1;
            this.boxesPerPlateBox.Text = "Box labels per plate, before each plate's part labels";
            this.boxesPerPlateBox.UseVisualStyleBackColor = true;
            this.boxesPerPlateBox.CheckedChanged += new System.EventHandler(this.Option_Changed);
            //
            // summaryLabel
            //
            this.summaryLabel.Font = new System.Drawing.Font("Segoe UI", 9F, System.Drawing.FontStyle.Bold);
            this.summaryLabel.Location = new System.Drawing.Point(12, 512);
            this.summaryLabel.Name = "summaryLabel";
            this.summaryLabel.Size = new System.Drawing.Size(500, 20);
            this.summaryLabel.TabIndex = 8;
            this.summaryLabel.Text = "No parts to label.";
            //
            // bottomPanel1
            //
            this.bottomPanel1.Controls.Add(this.alignmentButton);
            this.bottomPanel1.Controls.Add(this.okButton);
            this.bottomPanel1.Controls.Add(this.cancelButton);
            this.bottomPanel1.Dock = System.Windows.Forms.DockStyle.Bottom;
            this.bottomPanel1.Location = new System.Drawing.Point(0, 542);
            this.bottomPanel1.Name = "bottomPanel1";
            this.bottomPanel1.Size = new System.Drawing.Size(524, 50);
            this.bottomPanel1.TabIndex = 9;
            //
            // alignmentButton
            //
            this.alignmentButton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
            this.alignmentButton.Location = new System.Drawing.Point(12, 11);
            this.alignmentButton.Name = "alignmentButton";
            this.alignmentButton.Size = new System.Drawing.Size(140, 28);
            this.alignmentButton.TabIndex = 2;
            this.alignmentButton.Text = "Alignment Page...";
            this.alignmentButton.UseVisualStyleBackColor = true;
            this.alignmentButton.Click += new System.EventHandler(this.alignmentButton_Click);
            //
            // okButton
            //
            this.okButton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right)));
            this.okButton.DialogResult = System.Windows.Forms.DialogResult.OK;
            this.okButton.Location = new System.Drawing.Point(326, 11);
            this.okButton.Name = "okButton";
            this.okButton.Size = new System.Drawing.Size(90, 28);
            this.okButton.TabIndex = 0;
            this.okButton.Text = "View Labels";
            this.okButton.UseVisualStyleBackColor = true;
            //
            // cancelButton
            //
            this.cancelButton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right)));
            this.cancelButton.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            this.cancelButton.Location = new System.Drawing.Point(422, 11);
            this.cancelButton.Name = "cancelButton";
            this.cancelButton.Size = new System.Drawing.Size(90, 28);
            this.cancelButton.TabIndex = 1;
            this.cancelButton.Text = "Cancel";
            this.cancelButton.UseVisualStyleBackColor = true;
            //
            // PartLabelsForm
            //
            this.AcceptButton = this.okButton;
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.CancelButton = this.cancelButton;
            this.ClientSize = new System.Drawing.Size(524, 592);
            this.Controls.Add(this.labelLayout);
            this.Controls.Add(this.layoutCombo);
            this.Controls.Add(this.platesGroup);
            this.Controls.Add(this.barcodeBox);
            this.Controls.Add(this.labelCopies);
            this.Controls.Add(this.copiesBox);
            this.Controls.Add(this.startGroup);
            this.Controls.Add(this.drawingsGroup);
            this.Controls.Add(this.summaryLabel);
            this.Controls.Add(this.bottomPanel1);
            this.Font = new System.Drawing.Font("Segoe UI", 9F);
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.Name = "PartLabelsForm";
            this.ShowIcon = false;
            this.ShowInTaskbar = false;
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "Part Labels";
            this.HelpRequested += new System.Windows.Forms.HelpEventHandler(this.PartLabelsForm_HelpRequested);
            this.platesGroup.ResumeLayout(false);
            this.platesGroup.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this.copiesBox)).EndInit();
            this.startGroup.ResumeLayout(false);
            ((System.ComponentModel.ISupportInitialize)(this.drawingsGrid)).EndInit();
            this.drawingsGroup.ResumeLayout(false);
            this.drawingsGroup.PerformLayout();
            this.bottomPanel1.ResumeLayout(false);
            this.ResumeLayout(false);
            this.PerformLayout();
        }

        #endregion

        private System.Windows.Forms.Label labelLayout;
        private System.Windows.Forms.ComboBox layoutCombo;
        private System.Windows.Forms.GroupBox platesGroup;
        private System.Windows.Forms.RadioButton allPlatesRadio;
        private System.Windows.Forms.RadioButton chosenPlatesRadio;
        private System.Windows.Forms.CheckedListBox platesList;
        private System.Windows.Forms.CheckBox barcodeBox;
        private System.Windows.Forms.Label labelCopies;
        private System.Windows.Forms.NumericUpDown copiesBox;
        private System.Windows.Forms.GroupBox startGroup;
        private System.Windows.Forms.Label startNote;
        private OpenNest.Controls.LabelSheetPicker sheetPicker;
        private System.Windows.Forms.GroupBox drawingsGroup;
        private System.Windows.Forms.DataGridView drawingsGrid;
        private System.Windows.Forms.DataGridViewTextBoxColumn drawingColumn;
        private System.Windows.Forms.DataGridViewTextBoxColumn quantityColumn;
        private System.Windows.Forms.DataGridViewComboBoxColumn choiceColumn;
        private System.Windows.Forms.DataGridViewTextBoxColumn printsColumn;
        private System.Windows.Forms.CheckBox boxesPerPlateBox;
        private System.Windows.Forms.Label summaryLabel;
        private OpenNest.Controls.BottomPanel bottomPanel1;
        private System.Windows.Forms.Button alignmentButton;
        private System.Windows.Forms.Button okButton;
        private System.Windows.Forms.Button cancelButton;
    }
}
