namespace OpenNest.Forms
{
    partial class EditPlateForm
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
            this.labelQty = new System.Windows.Forms.Label();
            this.numericUpDownQty = new OpenNest.Controls.NumericUpDown();
            this.labelOutline = new System.Windows.Forms.Label();
            this.buttonImportOutline = new System.Windows.Forms.Button();
            this.buttonClearOutline = new System.Windows.Forms.Button();
            this.plateSettings = new OpenNest.Controls.PlateSettingsEditor();
            this.costGroup = new System.Windows.Forms.GroupBox();
            this.labelCost = new System.Windows.Forms.Label();
            this.costBox = new System.Windows.Forms.TextBox();
            this.costHint = new System.Windows.Forms.Label();
            this.labelChargeFullSheet = new System.Windows.Forms.Label();
            this.chargeFullSheetBox = new System.Windows.Forms.ComboBox();
            this.bottomPanel1 = new OpenNest.Controls.BottomPanel();
            this.applyButton = new System.Windows.Forms.Button();
            this.cancelButton = new System.Windows.Forms.Button();
            ((System.ComponentModel.ISupportInitialize)(this.numericUpDownQty)).BeginInit();
            this.costGroup.SuspendLayout();
            this.bottomPanel1.SuspendLayout();
            this.SuspendLayout();
            //
            // labelQty
            //
            this.labelQty.AutoSize = true;
            this.labelQty.Location = new System.Drawing.Point(15, 19);
            this.labelQty.Name = "labelQty";
            this.labelQty.TabIndex = 0;
            this.labelQty.Text = "Quantity :";
            //
            // numericUpDownQty
            //
            this.numericUpDownQty.Location = new System.Drawing.Point(119, 16);
            this.numericUpDownQty.Name = "numericUpDownQty";
            this.numericUpDownQty.Size = new System.Drawing.Size(154, 22);
            this.numericUpDownQty.Suffix = "";
            this.numericUpDownQty.TabIndex = 1;
            //
            // labelOutline
            //
            this.labelOutline.AutoEllipsis = true;
            this.labelOutline.Location = new System.Drawing.Point(294, 19);
            this.labelOutline.Name = "labelOutline";
            this.labelOutline.Size = new System.Drawing.Size(132, 18);
            this.labelOutline.TabIndex = 2;
            this.labelOutline.Text = "Rectangular sheet";
            //
            // buttonImportOutline
            //
            this.buttonImportOutline.Location = new System.Drawing.Point(430, 13);
            this.buttonImportOutline.Name = "buttonImportOutline";
            this.buttonImportOutline.Size = new System.Drawing.Size(72, 28);
            this.buttonImportOutline.TabIndex = 3;
            this.buttonImportOutline.Text = "Outline...";
            this.buttonImportOutline.UseVisualStyleBackColor = true;
            this.buttonImportOutline.Click += new System.EventHandler(this.buttonImportOutline_Click);
            //
            // buttonClearOutline
            //
            this.buttonClearOutline.Enabled = false;
            this.buttonClearOutline.Location = new System.Drawing.Point(506, 13);
            this.buttonClearOutline.Name = "buttonClearOutline";
            this.buttonClearOutline.Size = new System.Drawing.Size(56, 28);
            this.buttonClearOutline.TabIndex = 4;
            this.buttonClearOutline.Text = "Clear";
            this.buttonClearOutline.UseVisualStyleBackColor = true;
            this.buttonClearOutline.Click += new System.EventHandler(this.buttonClearOutline_Click);
            //
            // plateSettings
            //
            this.plateSettings.Location = new System.Drawing.Point(12, 50);
            this.plateSettings.Name = "plateSettings";
            this.plateSettings.Size = new System.Drawing.Size(550, 236);
            this.plateSettings.TabIndex = 5;
            this.plateSettings.SizeTextChanged += new System.EventHandler(this.plateSettings_SizeTextChanged);
            this.plateSettings.SpacingChanged += new System.EventHandler(this.spacing_ValueChanged);
            //
            // costGroup
            //
            this.costGroup.Controls.Add(this.labelCost);
            this.costGroup.Controls.Add(this.costBox);
            this.costGroup.Controls.Add(this.costHint);
            this.costGroup.Controls.Add(this.labelChargeFullSheet);
            this.costGroup.Controls.Add(this.chargeFullSheetBox);
            this.costGroup.Location = new System.Drawing.Point(12, 292);
            this.costGroup.Name = "costGroup";
            this.costGroup.Size = new System.Drawing.Size(550, 90);
            this.costGroup.TabIndex = 6;
            this.costGroup.TabStop = false;
            this.costGroup.Text = "Cost";
            //
            // labelCost
            //
            this.labelCost.AutoSize = true;
            this.labelCost.Location = new System.Drawing.Point(10, 27);
            this.labelCost.Name = "labelCost";
            this.labelCost.TabIndex = 0;
            this.labelCost.Text = "Sheet cost :";
            //
            // costBox
            //
            this.costBox.Location = new System.Drawing.Point(140, 24);
            this.costBox.Name = "costBox";
            this.costBox.Size = new System.Drawing.Size(120, 22);
            this.costBox.TabIndex = 1;
            this.costBox.TextChanged += new System.EventHandler(this.costBox_TextChanged);
            //
            // costHint
            //
            this.costHint.AutoEllipsis = true;
            this.costHint.ForeColor = System.Drawing.SystemColors.GrayText;
            this.costHint.Location = new System.Drawing.Point(266, 27);
            this.costHint.Name = "costHint";
            this.costHint.Size = new System.Drawing.Size(278, 18);
            this.costHint.TabIndex = 2;
            this.costHint.Text = "Blank is automatic";
            //
            // labelChargeFullSheet
            //
            this.labelChargeFullSheet.AutoSize = true;
            this.labelChargeFullSheet.Location = new System.Drawing.Point(10, 59);
            this.labelChargeFullSheet.Name = "labelChargeFullSheet";
            this.labelChargeFullSheet.TabIndex = 3;
            this.labelChargeFullSheet.Text = "Charge full sheet :";
            //
            // chargeFullSheetBox
            //
            this.chargeFullSheetBox.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.chargeFullSheetBox.Location = new System.Drawing.Point(140, 55);
            this.chargeFullSheetBox.Name = "chargeFullSheetBox";
            this.chargeFullSheetBox.Size = new System.Drawing.Size(404, 24);
            this.chargeFullSheetBox.TabIndex = 4;
            //
            // bottomPanel1
            //
            this.bottomPanel1.Controls.Add(this.applyButton);
            this.bottomPanel1.Controls.Add(this.cancelButton);
            this.bottomPanel1.Dock = System.Windows.Forms.DockStyle.Bottom;
            this.bottomPanel1.Location = new System.Drawing.Point(0, 390);
            this.bottomPanel1.Name = "bottomPanel1";
            this.bottomPanel1.Size = new System.Drawing.Size(574, 50);
            this.bottomPanel1.TabIndex = 7;
            //
            // applyButton
            //
            this.applyButton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right)));
            this.applyButton.DialogResult = System.Windows.Forms.DialogResult.OK;
            this.applyButton.Enabled = false;
            this.applyButton.Location = new System.Drawing.Point(376, 11);
            this.applyButton.Name = "applyButton";
            this.applyButton.Size = new System.Drawing.Size(90, 28);
            this.applyButton.TabIndex = 0;
            this.applyButton.Text = "Done";
            this.applyButton.UseVisualStyleBackColor = true;
            this.applyButton.Click += new System.EventHandler(this.button1_Click);
            //
            // cancelButton
            //
            this.cancelButton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right)));
            this.cancelButton.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            this.cancelButton.Location = new System.Drawing.Point(472, 11);
            this.cancelButton.Name = "cancelButton";
            this.cancelButton.Size = new System.Drawing.Size(90, 28);
            this.cancelButton.TabIndex = 1;
            this.cancelButton.Text = "Cancel";
            this.cancelButton.UseVisualStyleBackColor = true;
            //
            // EditPlateForm
            //
            this.AcceptButton = this.applyButton;
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.None;
            this.CancelButton = this.cancelButton;
            this.ClientSize = new System.Drawing.Size(574, 440);
            this.Controls.Add(this.labelQty);
            this.Controls.Add(this.numericUpDownQty);
            this.Controls.Add(this.labelOutline);
            this.Controls.Add(this.buttonImportOutline);
            this.Controls.Add(this.buttonClearOutline);
            this.Controls.Add(this.plateSettings);
            this.Controls.Add(this.costGroup);
            this.Controls.Add(this.bottomPanel1);
            this.Font = new System.Drawing.Font("Microsoft Sans Serif", 9.75F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedSingle;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.Name = "EditPlateForm";
            this.ShowIcon = false;
            this.ShowInTaskbar = false;
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "Edit Plate";
            ((System.ComponentModel.ISupportInitialize)(this.numericUpDownQty)).EndInit();
            this.costGroup.ResumeLayout(false);
            this.costGroup.PerformLayout();
            this.bottomPanel1.ResumeLayout(false);
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion

        private System.Windows.Forms.Label labelQty;
        private OpenNest.Controls.NumericUpDown numericUpDownQty;
        private System.Windows.Forms.Label labelOutline;
        private System.Windows.Forms.Button buttonImportOutline;
        private System.Windows.Forms.Button buttonClearOutline;
        private OpenNest.Controls.PlateSettingsEditor plateSettings;
        private System.Windows.Forms.GroupBox costGroup;
        private System.Windows.Forms.Label labelCost;
        private System.Windows.Forms.TextBox costBox;
        private System.Windows.Forms.Label costHint;
        private System.Windows.Forms.Label labelChargeFullSheet;
        private System.Windows.Forms.ComboBox chargeFullSheetBox;
        private OpenNest.Controls.BottomPanel bottomPanel1;
        private System.Windows.Forms.Button applyButton;
        private System.Windows.Forms.Button cancelButton;
    }
}
