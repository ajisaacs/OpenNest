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
            this.tabs = new System.Windows.Forms.TabControl();
            this.sheetTab = new System.Windows.Forms.TabPage();
            this.partsTab = new System.Windows.Forms.TabPage();
            this.platesGroup = new System.Windows.Forms.GroupBox();
            this.allPlatesRadio = new System.Windows.Forms.RadioButton();
            this.chosenPlatesRadio = new System.Windows.Forms.RadioButton();
            this.platesList = new System.Windows.Forms.CheckedListBox();
            this.barcodeBox = new System.Windows.Forms.CheckBox();
            this.labelCopies = new System.Windows.Forms.Label();
            this.copiesBox = new System.Windows.Forms.NumericUpDown();
            this.startGroup = new System.Windows.Forms.GroupBox();
            this.offsetGroup = new System.Windows.Forms.GroupBox();
            this.labelOffsetX = new System.Windows.Forms.Label();
            this.offsetXBox = new System.Windows.Forms.NumericUpDown();
            this.labelOffsetY = new System.Windows.Forms.Label();
            this.offsetYBox = new System.Windows.Forms.NumericUpDown();
            this.offsetNote = new System.Windows.Forms.Label();
            this.startNote = new System.Windows.Forms.Label();
            this.sheetPicker = new OpenNest.Controls.LabelSheetPicker();
            this.drawingsGrid = new System.Windows.Forms.DataGridView();
            this.drawingColumn = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.quantityColumn = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.choiceColumn = new System.Windows.Forms.DataGridViewComboBoxColumn();
            this.printsColumn = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.splitColumn = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.boxesPerPlateBox = new System.Windows.Forms.CheckBox();
            this.labelBoxWeight = new System.Windows.Forms.Label();
            this.boxWeightBox = new System.Windows.Forms.NumericUpDown();
            this.labelBoxWeightUnits = new System.Windows.Forms.Label();
            this.summaryLabel = new System.Windows.Forms.Label();
            this.bottomPanel1 = new OpenNest.Controls.BottomPanel();
            this.alignmentButton = new System.Windows.Forms.Button();
            this.okButton = new System.Windows.Forms.Button();
            this.cancelButton = new System.Windows.Forms.Button();
            this.tabs.SuspendLayout();
            this.sheetTab.SuspendLayout();
            this.partsTab.SuspendLayout();
            this.platesGroup.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.copiesBox)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.boxWeightBox)).BeginInit();
            this.offsetGroup.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.offsetXBox)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.offsetYBox)).BeginInit();
            this.startGroup.SuspendLayout();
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
            this.layoutCombo.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left) | System.Windows.Forms.AnchorStyles.Right)));
            this.layoutCombo.Location = new System.Drawing.Point(96, 12);
            this.layoutCombo.Name = "layoutCombo";
            this.layoutCombo.Size = new System.Drawing.Size(576, 23);
            this.layoutCombo.TabIndex = 1;
            this.layoutCombo.SelectedIndexChanged += new System.EventHandler(this.layoutCombo_SelectedIndexChanged);
            //
            // tabs
            //
            this.tabs.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom) | System.Windows.Forms.AnchorStyles.Left) | System.Windows.Forms.AnchorStyles.Right));
            this.tabs.Controls.Add(this.sheetTab);
            this.tabs.Controls.Add(this.partsTab);
            this.tabs.Location = new System.Drawing.Point(12, 46);
            this.tabs.Name = "tabs";
            this.tabs.SelectedIndex = 0;
            this.tabs.Size = new System.Drawing.Size(660, 430);
            this.tabs.TabIndex = 2;
            //
            // sheetTab
            //
            this.sheetTab.Controls.Add(this.platesGroup);
            this.sheetTab.Controls.Add(this.barcodeBox);
            this.sheetTab.Controls.Add(this.labelCopies);
            this.sheetTab.Controls.Add(this.copiesBox);
            this.sheetTab.Controls.Add(this.startGroup);
            this.sheetTab.Controls.Add(this.offsetGroup);
            this.sheetTab.Location = new System.Drawing.Point(4, 24);
            this.sheetTab.Name = "sheetTab";
            this.sheetTab.Padding = new System.Windows.Forms.Padding(3);
            this.sheetTab.Size = new System.Drawing.Size(652, 402);
            this.sheetTab.TabIndex = 0;
            this.sheetTab.Text = "Sheet";
            this.sheetTab.UseVisualStyleBackColor = true;
            //
            // partsTab
            //
            this.partsTab.Controls.Add(this.drawingsGrid);
            this.partsTab.Controls.Add(this.boxesPerPlateBox);
            this.partsTab.Controls.Add(this.labelBoxWeight);
            this.partsTab.Controls.Add(this.boxWeightBox);
            this.partsTab.Controls.Add(this.labelBoxWeightUnits);
            this.partsTab.Location = new System.Drawing.Point(4, 24);
            this.partsTab.Name = "partsTab";
            this.partsTab.Padding = new System.Windows.Forms.Padding(3);
            this.partsTab.Size = new System.Drawing.Size(652, 402);
            this.partsTab.TabIndex = 1;
            this.partsTab.Text = "Parts";
            this.partsTab.UseVisualStyleBackColor = true;
            //
            // platesGroup
            //
            this.platesGroup.Controls.Add(this.allPlatesRadio);
            this.platesGroup.Controls.Add(this.chosenPlatesRadio);
            this.platesGroup.Controls.Add(this.platesList);
            this.platesGroup.Location = new System.Drawing.Point(6, 6);
            this.platesGroup.Name = "platesGroup";
            this.platesGroup.Size = new System.Drawing.Size(446, 196);
            this.platesGroup.TabIndex = 0;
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
            this.platesList.Size = new System.Drawing.Size(404, 114);
            this.platesList.TabIndex = 2;
            this.platesList.ItemCheck += new System.Windows.Forms.ItemCheckEventHandler(this.platesList_ItemCheck);
            //
            // barcodeBox
            //
            this.barcodeBox.AutoSize = true;
            this.barcodeBox.Location = new System.Drawing.Point(12, 214);
            this.barcodeBox.Name = "barcodeBox";
            this.barcodeBox.Size = new System.Drawing.Size(238, 19);
            this.barcodeBox.TabIndex = 1;
            this.barcodeBox.Text = "Barcode of the part name (Code 128)";
            this.barcodeBox.UseVisualStyleBackColor = true;
            this.barcodeBox.CheckedChanged += new System.EventHandler(this.Option_Changed);
            //
            // labelCopies
            //
            this.labelCopies.AutoSize = true;
            this.labelCopies.Location = new System.Drawing.Point(9, 246);
            this.labelCopies.Name = "labelCopies";
            this.labelCopies.Size = new System.Drawing.Size(91, 15);
            this.labelCopies.TabIndex = 2;
            this.labelCopies.Text = "Labels per part:";
            //
            // copiesBox
            //
            this.copiesBox.Location = new System.Drawing.Point(114, 243);
            this.copiesBox.Maximum = new decimal(new int[] { 20, 0, 0, 0 });
            this.copiesBox.Minimum = new decimal(new int[] { 1, 0, 0, 0 });
            this.copiesBox.Name = "copiesBox";
            this.copiesBox.Size = new System.Drawing.Size(60, 23);
            this.copiesBox.TabIndex = 3;
            this.copiesBox.Value = new decimal(new int[] { 1, 0, 0, 0 });
            this.copiesBox.ValueChanged += new System.EventHandler(this.Option_Changed);
            //
            // offsetGroup
            //
            this.offsetGroup.Controls.Add(this.labelOffsetX);
            this.offsetGroup.Controls.Add(this.offsetXBox);
            this.offsetGroup.Controls.Add(this.labelOffsetY);
            this.offsetGroup.Controls.Add(this.offsetYBox);
            this.offsetGroup.Controls.Add(this.offsetNote);
            this.offsetGroup.Location = new System.Drawing.Point(6, 278);
            this.offsetGroup.Name = "offsetGroup";
            this.offsetGroup.Size = new System.Drawing.Size(446, 84);
            this.offsetGroup.TabIndex = 5;
            this.offsetGroup.TabStop = false;
            this.offsetGroup.Text = "Printer offset (inches)";
            //
            // labelOffsetX
            //
            this.labelOffsetX.AutoSize = true;
            this.labelOffsetX.Location = new System.Drawing.Point(12, 27);
            this.labelOffsetX.Name = "labelOffsetX";
            this.labelOffsetX.Size = new System.Drawing.Size(70, 15);
            this.labelOffsetX.TabIndex = 0;
            this.labelOffsetX.Text = "Move right:";
            //
            // offsetXBox
            //
            this.offsetXBox.DecimalPlaces = 3;
            this.offsetXBox.Increment = new decimal(new int[] { 5, 0, 0, 196608 });
            this.offsetXBox.Location = new System.Drawing.Point(92, 24);
            this.offsetXBox.Maximum = new decimal(new int[] { 5, 0, 0, 65536 });
            this.offsetXBox.Minimum = new decimal(new int[] { 5, 0, 0, -2147418112 });
            this.offsetXBox.Name = "offsetXBox";
            this.offsetXBox.Size = new System.Drawing.Size(70, 23);
            this.offsetXBox.TabIndex = 1;
            //
            // labelOffsetY
            //
            this.labelOffsetY.AutoSize = true;
            this.labelOffsetY.Location = new System.Drawing.Point(190, 27);
            this.labelOffsetY.Name = "labelOffsetY";
            this.labelOffsetY.Size = new System.Drawing.Size(70, 15);
            this.labelOffsetY.TabIndex = 2;
            this.labelOffsetY.Text = "Move down:";
            //
            // offsetYBox
            //
            this.offsetYBox.DecimalPlaces = 3;
            this.offsetYBox.Increment = new decimal(new int[] { 5, 0, 0, 196608 });
            this.offsetYBox.Location = new System.Drawing.Point(270, 24);
            this.offsetYBox.Maximum = new decimal(new int[] { 5, 0, 0, 65536 });
            this.offsetYBox.Minimum = new decimal(new int[] { 5, 0, 0, -2147418112 });
            this.offsetYBox.Name = "offsetYBox";
            this.offsetYBox.Size = new System.Drawing.Size(70, 23);
            this.offsetYBox.TabIndex = 3;
            //
            // offsetNote
            //
            this.offsetNote.Location = new System.Drawing.Point(12, 54);
            this.offsetNote.Name = "offsetNote";
            this.offsetNote.Size = new System.Drawing.Size(424, 22);
            this.offsetNote.TabIndex = 4;
            this.offsetNote.Text = "Negative moves left or up. The alignment page moves with the labels.";
            //
            // startGroup
            //
            this.startGroup.Controls.Add(this.startNote);
            this.startGroup.Controls.Add(this.sheetPicker);
            this.startGroup.Location = new System.Drawing.Point(458, 6);
            this.startGroup.Name = "startGroup";
            this.startGroup.Size = new System.Drawing.Size(188, 258);
            this.startGroup.TabIndex = 4;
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
            // drawingsGrid
            //
            this.drawingsGrid.AllowUserToAddRows = false;
            this.drawingsGrid.AllowUserToDeleteRows = false;
            this.drawingsGrid.AllowUserToResizeRows = false;
            this.drawingsGrid.BackgroundColor = System.Drawing.SystemColors.Window;
            this.drawingsGrid.ColumnHeadersHeightSizeMode = System.Windows.Forms.DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            this.drawingsGrid.Columns.AddRange(new System.Windows.Forms.DataGridViewColumn[] {
            this.drawingColumn,
            this.quantityColumn,
            this.choiceColumn,
            this.printsColumn,
            this.splitColumn});
            this.drawingsGrid.EditMode = System.Windows.Forms.DataGridViewEditMode.EditOnEnter;
            this.drawingsGrid.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom) | System.Windows.Forms.AnchorStyles.Left) | System.Windows.Forms.AnchorStyles.Right));
            this.drawingsGrid.Location = new System.Drawing.Point(6, 6);
            this.drawingsGrid.MultiSelect = false;
            this.drawingsGrid.Name = "drawingsGrid";
            this.drawingsGrid.RowHeadersVisible = false;
            this.drawingsGrid.Size = new System.Drawing.Size(640, 358);
            this.drawingsGrid.TabIndex = 0;
            this.drawingsGrid.CellValueChanged += new System.Windows.Forms.DataGridViewCellEventHandler(this.drawingsGrid_CellValueChanged);
            this.drawingsGrid.CurrentCellDirtyStateChanged += new System.EventHandler(this.drawingsGrid_CurrentCellDirtyStateChanged);
            //
            // drawingColumn
            //
            this.drawingColumn.Width = 200;
            this.drawingColumn.HeaderText = "Drawing";
            this.drawingColumn.Name = "drawingColumn";
            this.drawingColumn.ReadOnly = true;
            //
            // quantityColumn
            //
            this.quantityColumn.Width = 50;
            this.quantityColumn.HeaderText = "Qty";
            this.quantityColumn.Name = "quantityColumn";
            this.quantityColumn.ReadOnly = true;
            //
            // choiceColumn
            //
            this.choiceColumn.DisplayStyle = System.Windows.Forms.DataGridViewComboBoxDisplayStyle.DropDownButton;
            this.choiceColumn.Width = 100;
            this.choiceColumn.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.choiceColumn.HeaderText = "Label";
            this.choiceColumn.Name = "choiceColumn";
            //
            // printsColumn
            //
            this.printsColumn.Width = 110;
            this.printsColumn.HeaderText = "Prints";
            this.printsColumn.Name = "printsColumn";
            this.printsColumn.ReadOnly = true;
            //
            // splitColumn
            //
            this.splitColumn.Width = 170;
            this.splitColumn.HeaderText = "Box labels";
            this.splitColumn.Name = "splitColumn";
            this.splitColumn.ReadOnly = true;
            //
            // boxesPerPlateBox
            //
            this.boxesPerPlateBox.AutoSize = true;
            this.boxesPerPlateBox.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
            this.boxesPerPlateBox.Location = new System.Drawing.Point(6, 374);
            this.boxesPerPlateBox.Name = "boxesPerPlateBox";
            this.boxesPerPlateBox.Size = new System.Drawing.Size(330, 19);
            this.boxesPerPlateBox.TabIndex = 1;
            this.boxesPerPlateBox.Text = "Box labels per plate, before each plate's part labels";
            this.boxesPerPlateBox.UseVisualStyleBackColor = true;
            this.boxesPerPlateBox.CheckedChanged += new System.EventHandler(this.Option_Changed);
            //
            // labelBoxWeight
            //
            this.labelBoxWeight.AutoSize = true;
            this.labelBoxWeight.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right)));
            this.labelBoxWeight.Location = new System.Drawing.Point(362, 375);
            this.labelBoxWeight.Name = "labelBoxWeight";
            this.labelBoxWeight.Size = new System.Drawing.Size(113, 15);
            this.labelBoxWeight.TabIndex = 2;
            this.labelBoxWeight.Text = "Most per box label:";
            //
            // boxWeightBox
            //
            this.boxWeightBox.DecimalPlaces = 2;
            this.boxWeightBox.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right)));
            this.boxWeightBox.Location = new System.Drawing.Point(480, 372);
            this.boxWeightBox.Maximum = new decimal(new int[] { 10000, 0, 0, 0 });
            this.boxWeightBox.Name = "boxWeightBox";
            this.boxWeightBox.Size = new System.Drawing.Size(64, 23);
            this.boxWeightBox.TabIndex = 3;
            this.boxWeightBox.ValueChanged += new System.EventHandler(this.boxWeightBox_ValueChanged);
            //
            // labelBoxWeightUnits
            //
            this.labelBoxWeightUnits.AutoSize = true;
            this.labelBoxWeightUnits.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right)));
            this.labelBoxWeightUnits.Location = new System.Drawing.Point(548, 375);
            this.labelBoxWeightUnits.Name = "labelBoxWeightUnits";
            this.labelBoxWeightUnits.Size = new System.Drawing.Size(95, 15);
            this.labelBoxWeightUnits.TabIndex = 4;
            this.labelBoxWeightUnits.Text = "lb (0: no split)";
            //
            // summaryLabel
            //
            this.summaryLabel.Font = new System.Drawing.Font("Segoe UI", 9F, System.Drawing.FontStyle.Bold);
            this.summaryLabel.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left) | System.Windows.Forms.AnchorStyles.Right)));
            this.summaryLabel.Location = new System.Drawing.Point(12, 484);
            this.summaryLabel.Name = "summaryLabel";
            this.summaryLabel.Size = new System.Drawing.Size(660, 20);
            this.summaryLabel.TabIndex = 3;
            this.summaryLabel.Text = "No parts to label.";
            //
            // bottomPanel1
            //
            this.bottomPanel1.Controls.Add(this.alignmentButton);
            this.bottomPanel1.Controls.Add(this.okButton);
            this.bottomPanel1.Controls.Add(this.cancelButton);
            this.bottomPanel1.Dock = System.Windows.Forms.DockStyle.Bottom;
            this.bottomPanel1.Location = new System.Drawing.Point(0, 514);
            this.bottomPanel1.Name = "bottomPanel1";
            this.bottomPanel1.Size = new System.Drawing.Size(684, 50);
            this.bottomPanel1.TabIndex = 4;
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
            this.okButton.Location = new System.Drawing.Point(486, 11);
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
            this.cancelButton.Location = new System.Drawing.Point(582, 11);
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
            this.ClientSize = new System.Drawing.Size(684, 564);
            this.Controls.Add(this.labelLayout);
            this.Controls.Add(this.layoutCombo);
            this.Controls.Add(this.tabs);
            this.Controls.Add(this.summaryLabel);
            this.Controls.Add(this.bottomPanel1);
            this.Font = new System.Drawing.Font("Segoe UI", 9F);
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.Sizable;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.MinimumSize = new System.Drawing.Size(700, 603);
            this.Name = "PartLabelsForm";
            this.ShowIcon = false;
            this.ShowInTaskbar = false;
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "Part Labels";
            this.HelpRequested += new System.Windows.Forms.HelpEventHandler(this.PartLabelsForm_HelpRequested);
            this.platesGroup.ResumeLayout(false);
            this.platesGroup.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this.copiesBox)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.boxWeightBox)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.offsetXBox)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.offsetYBox)).EndInit();
            this.offsetGroup.ResumeLayout(false);
            this.offsetGroup.PerformLayout();
            this.startGroup.ResumeLayout(false);
            ((System.ComponentModel.ISupportInitialize)(this.drawingsGrid)).EndInit();
            this.sheetTab.ResumeLayout(false);
            this.sheetTab.PerformLayout();
            this.partsTab.ResumeLayout(false);
            this.partsTab.PerformLayout();
            this.tabs.ResumeLayout(false);
            this.bottomPanel1.ResumeLayout(false);
            this.ResumeLayout(false);
            this.PerformLayout();
        }

        #endregion

        private System.Windows.Forms.Label labelLayout;
        private System.Windows.Forms.ComboBox layoutCombo;
        private System.Windows.Forms.TabControl tabs;
        private System.Windows.Forms.TabPage sheetTab;
        private System.Windows.Forms.TabPage partsTab;
        private System.Windows.Forms.GroupBox platesGroup;
        private System.Windows.Forms.RadioButton allPlatesRadio;
        private System.Windows.Forms.RadioButton chosenPlatesRadio;
        private System.Windows.Forms.CheckedListBox platesList;
        private System.Windows.Forms.CheckBox barcodeBox;
        private System.Windows.Forms.Label labelCopies;
        private System.Windows.Forms.NumericUpDown copiesBox;
        private System.Windows.Forms.GroupBox startGroup;
        private System.Windows.Forms.GroupBox offsetGroup;
        private System.Windows.Forms.Label labelOffsetX;
        private System.Windows.Forms.NumericUpDown offsetXBox;
        private System.Windows.Forms.Label labelOffsetY;
        private System.Windows.Forms.NumericUpDown offsetYBox;
        private System.Windows.Forms.Label offsetNote;
        private System.Windows.Forms.Label startNote;
        private OpenNest.Controls.LabelSheetPicker sheetPicker;
        private System.Windows.Forms.DataGridView drawingsGrid;
        private System.Windows.Forms.DataGridViewTextBoxColumn drawingColumn;
        private System.Windows.Forms.DataGridViewTextBoxColumn quantityColumn;
        private System.Windows.Forms.DataGridViewComboBoxColumn choiceColumn;
        private System.Windows.Forms.DataGridViewTextBoxColumn printsColumn;
        private System.Windows.Forms.DataGridViewTextBoxColumn splitColumn;
        private System.Windows.Forms.CheckBox boxesPerPlateBox;
        private System.Windows.Forms.Label labelBoxWeight;
        private System.Windows.Forms.NumericUpDown boxWeightBox;
        private System.Windows.Forms.Label labelBoxWeightUnits;
        private System.Windows.Forms.Label summaryLabel;
        private OpenNest.Controls.BottomPanel bottomPanel1;
        private System.Windows.Forms.Button alignmentButton;
        private System.Windows.Forms.Button okButton;
        private System.Windows.Forms.Button cancelButton;
    }
}
