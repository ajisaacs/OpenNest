namespace OpenNest.Forms
{
    partial class AutoNestForm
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
            this.tabControl = new System.Windows.Forms.TabControl();
            this.partsTab = new System.Windows.Forms.TabPage();
            this.platesTab = new System.Windows.Forms.TabPage();
            this.partsGrid = new System.Windows.Forms.DataGridView();
            this.summaryLabel = new System.Windows.Forms.Label();
            this.loadRequiredButton = new System.Windows.Forms.Button();
            this.loadRemainingButton = new System.Windows.Forms.Button();
            this.engineLabel = new System.Windows.Forms.Label();
            this.engineComboBox = new System.Windows.Forms.ComboBox();
            this.nestOnServerBox = new System.Windows.Forms.CheckBox();
            this.commonLineLabel = new System.Windows.Forms.Label();
            this.commonLineComboBox = new System.Windows.Forms.ComboBox();
            this.oneWayBox = new System.Windows.Forms.CheckBox();
            this.plateSourceLabel = new System.Windows.Forms.Label();
            this.plateSourceComboBox = new System.Windows.Forms.ComboBox();
            this.minRemnantLabel = new System.Windows.Forms.Label();
            this.minRemnantBox = new System.Windows.Forms.TextBox();
            this.plateOptimizerGroup = new System.Windows.Forms.GroupBox();
            this.optimizePlateSizeBox = new System.Windows.Forms.CheckBox();
            this.plateGrid = new System.Windows.Forms.DataGridView();
            this.ledgerButton = new System.Windows.Forms.Button();
            this.ledgerSummaryLabel = new System.Windows.Forms.Label();
            this.components = new System.ComponentModel.Container();
            this.ledgerToolTip = new System.Windows.Forms.ToolTip(this.components);
            this.salvageRateLabel = new System.Windows.Forms.Label();
            this.salvageRateBox = new System.Windows.Forms.TextBox();
            this.salvageRatePercentLabel = new System.Windows.Forms.Label();
            this.buttonPanel = new System.Windows.Forms.Panel();
            this.acceptButton = new System.Windows.Forms.Button();
            this.cancelButton = new System.Windows.Forms.Button();
            this.tabControl.SuspendLayout();
            this.partsTab.SuspendLayout();
            this.platesTab.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.partsGrid)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.plateGrid)).BeginInit();
            this.plateOptimizerGroup.SuspendLayout();
            this.buttonPanel.SuspendLayout();
            this.SuspendLayout();
            //
            // tabControl
            //
            this.tabControl.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left) | System.Windows.Forms.AnchorStyles.Right)));
            this.tabControl.Controls.Add(this.partsTab);
            this.tabControl.Controls.Add(this.platesTab);
            this.tabControl.Location = new System.Drawing.Point(12, 12);
            this.tabControl.Name = "tabControl";
            this.tabControl.SelectedIndex = 0;
            this.tabControl.Size = new System.Drawing.Size(556, 490);
            this.tabControl.TabIndex = 0;
            //
            // partsTab
            //
            this.partsTab.Controls.Add(this.partsGrid);
            this.partsTab.Controls.Add(this.summaryLabel);
            this.partsTab.Controls.Add(this.loadRequiredButton);
            this.partsTab.Controls.Add(this.loadRemainingButton);
            this.partsTab.Location = new System.Drawing.Point(4, 25);
            this.partsTab.Name = "partsTab";
            this.partsTab.Padding = new System.Windows.Forms.Padding(6);
            this.partsTab.Size = new System.Drawing.Size(548, 461);
            this.partsTab.TabIndex = 0;
            this.partsTab.Text = "Parts";
            this.partsTab.UseVisualStyleBackColor = true;
            //
            // platesTab
            //
            this.platesTab.Controls.Add(this.engineLabel);
            this.platesTab.Controls.Add(this.engineComboBox);
            this.platesTab.Controls.Add(this.plateOptimizerGroup);
            this.platesTab.Controls.Add(this.nestOnServerBox);
            this.platesTab.Controls.Add(this.commonLineLabel);
            this.platesTab.Controls.Add(this.commonLineComboBox);
            this.platesTab.Controls.Add(this.oneWayBox);
            this.platesTab.Controls.Add(this.plateSourceLabel);
            this.platesTab.Controls.Add(this.plateSourceComboBox);
            this.platesTab.Location = new System.Drawing.Point(4, 25);
            this.platesTab.Name = "platesTab";
            this.platesTab.Padding = new System.Windows.Forms.Padding(6);
            this.platesTab.Size = new System.Drawing.Size(548, 461);
            this.platesTab.TabIndex = 1;
            this.platesTab.Text = "Plates";
            this.platesTab.UseVisualStyleBackColor = true;
            //
            // partsGrid
            //
            this.partsGrid.AllowUserToAddRows = false;
            this.partsGrid.AllowUserToDeleteRows = false;
            this.partsGrid.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left) | System.Windows.Forms.AnchorStyles.Right)));
            this.partsGrid.Location = new System.Drawing.Point(10, 10);
            this.partsGrid.Name = "partsGrid";
            this.partsGrid.RowHeadersVisible = false;
            this.partsGrid.AutoGenerateColumns = false;
            this.partsGrid.Size = new System.Drawing.Size(528, 406);
            this.partsGrid.TabIndex = 0;
            //
            // summaryLabel
            //
            this.summaryLabel.AutoSize = true;
            this.summaryLabel.ForeColor = System.Drawing.SystemColors.GrayText;
            this.summaryLabel.Location = new System.Drawing.Point(10, 429);
            this.summaryLabel.Name = "summaryLabel";
            this.summaryLabel.Size = new System.Drawing.Size(0, 16);
            this.summaryLabel.TabIndex = 1;
            //
            // loadRequiredButton
            //
            this.loadRequiredButton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.loadRequiredButton.Location = new System.Drawing.Point(290, 423);
            this.loadRequiredButton.Name = "loadRequiredButton";
            this.loadRequiredButton.Size = new System.Drawing.Size(120, 28);
            this.loadRequiredButton.TabIndex = 2;
            this.loadRequiredButton.Text = "Load Required";
            this.ledgerToolTip.SetToolTip(this.loadRequiredButton, "Set each drawing's Qty to its required quantity.");
            this.loadRequiredButton.UseVisualStyleBackColor = true;
            this.loadRequiredButton.Click += new System.EventHandler(this.loadRequiredButton_Click);
            //
            // loadRemainingButton
            //
            this.loadRemainingButton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.loadRemainingButton.Location = new System.Drawing.Point(418, 423);
            this.loadRemainingButton.Name = "loadRemainingButton";
            this.loadRemainingButton.Size = new System.Drawing.Size(120, 28);
            this.loadRemainingButton.TabIndex = 3;
            this.loadRemainingButton.Text = "Load Remaining";
            this.ledgerToolTip.SetToolTip(this.loadRemainingButton, "Set each drawing's Qty to what is still left to place: required less placed.");
            this.loadRemainingButton.UseVisualStyleBackColor = true;
            this.loadRemainingButton.Click += new System.EventHandler(this.loadRemainingButton_Click);
            //
            // engineLabel
            //
            this.engineLabel.AutoSize = true;
            this.engineLabel.Location = new System.Drawing.Point(10, 15);
            this.engineLabel.Name = "engineLabel";
            this.engineLabel.Size = new System.Drawing.Size(82, 16);
            this.engineLabel.TabIndex = 0;
            this.engineLabel.Text = "Nest Engine:";
            //
            // engineComboBox
            //
            this.engineComboBox.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.engineComboBox.Location = new System.Drawing.Point(98, 12);
            this.engineComboBox.Name = "engineComboBox";
            this.engineComboBox.Size = new System.Drawing.Size(200, 24);
            this.engineComboBox.TabIndex = 1;
            this.engineComboBox.SelectedIndexChanged += new System.EventHandler(this.engineComboBox_SelectedIndexChanged);
            //
            // plateSourceLabel
            //
            this.plateSourceLabel.AutoSize = true;
            this.plateSourceLabel.Location = new System.Drawing.Point(316, 15);
            this.plateSourceLabel.Name = "plateSourceLabel";
            this.plateSourceLabel.Size = new System.Drawing.Size(48, 16);
            this.plateSourceLabel.TabIndex = 7;
            this.plateSourceLabel.Text = "Plates:";
            //
            // plateSourceComboBox
            //
            this.plateSourceComboBox.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.plateSourceComboBox.Items.AddRange(new object[] {
            "New plates",
            "Current plates only",
            "Current, then new"});
            this.plateSourceComboBox.Location = new System.Drawing.Point(370, 12);
            this.plateSourceComboBox.Name = "plateSourceComboBox";
            this.plateSourceComboBox.Size = new System.Drawing.Size(168, 24);
            this.plateSourceComboBox.TabIndex = 8;
            this.plateSourceComboBox.SelectedIndexChanged += new System.EventHandler(this.plateSourceComboBox_SelectedIndexChanged);
            //
            // nestOnServerBox
            //
            this.nestOnServerBox.AutoSize = true;
            this.nestOnServerBox.Location = new System.Drawing.Point(10, 396);
            this.nestOnServerBox.Name = "nestOnServerBox";
            this.nestOnServerBox.Size = new System.Drawing.Size(330, 20);
            this.nestOnServerBox.TabIndex = 3;
            this.nestOnServerBox.Text = "Nest on the server (keeps this PC free; may be slower)";
            this.nestOnServerBox.UseVisualStyleBackColor = true;
            this.nestOnServerBox.Visible = false;
            //
            // commonLineLabel
            //
            this.commonLineLabel.AutoSize = true;
            this.commonLineLabel.Location = new System.Drawing.Point(10, 427);
            this.commonLineLabel.Name = "commonLineLabel";
            this.commonLineLabel.Size = new System.Drawing.Size(92, 16);
            this.commonLineLabel.TabIndex = 5;
            this.commonLineLabel.Text = "Common Lines:";
            //
            // commonLineComboBox
            //
            this.commonLineComboBox.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.commonLineComboBox.Items.AddRange(new object[] {
            "Off",
            "When it adds parts",
            "Whenever available"});
            this.commonLineComboBox.Location = new System.Drawing.Point(110, 424);
            this.commonLineComboBox.Name = "commonLineComboBox";
            this.commonLineComboBox.Size = new System.Drawing.Size(188, 24);
            this.commonLineComboBox.TabIndex = 6;
            //
            // oneWayBox
            //
            this.oneWayBox.AutoSize = true;
            this.oneWayBox.Location = new System.Drawing.Point(316, 426);
            this.oneWayBox.Name = "oneWayBox";
            this.oneWayBox.Size = new System.Drawing.Size(139, 20);
            this.oneWayBox.TabIndex = 7;
            this.oneWayBox.Text = "Minimize rotations";
            this.oneWayBox.UseVisualStyleBackColor = true;
            //
            // minRemnantLabel
            //
            this.minRemnantLabel.AutoSize = true;
            this.minRemnantLabel.Location = new System.Drawing.Point(10, 303);
            this.minRemnantLabel.Name = "minRemnantLabel";
            this.minRemnantLabel.Size = new System.Drawing.Size(117, 16);
            this.minRemnantLabel.TabIndex = 3;
            this.minRemnantLabel.Text = "Min Salvage Size:";
            //
            // minRemnantBox
            //
            this.minRemnantBox.Location = new System.Drawing.Point(155, 300);
            this.minRemnantBox.Name = "minRemnantBox";
            this.minRemnantBox.Size = new System.Drawing.Size(60, 22);
            this.minRemnantBox.TabIndex = 4;
            this.minRemnantBox.Text = "12";
            //
            // plateOptimizerGroup
            //
            this.plateOptimizerGroup.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left) | System.Windows.Forms.AnchorStyles.Right)));
            this.plateOptimizerGroup.Controls.Add(this.minRemnantLabel);
            this.plateOptimizerGroup.Controls.Add(this.minRemnantBox);
            this.plateOptimizerGroup.Controls.Add(this.optimizePlateSizeBox);
            this.plateOptimizerGroup.Controls.Add(this.ledgerButton);
            this.plateOptimizerGroup.Controls.Add(this.plateGrid);
            this.plateOptimizerGroup.Controls.Add(this.ledgerSummaryLabel);
            this.plateOptimizerGroup.Controls.Add(this.salvageRateLabel);
            this.plateOptimizerGroup.Controls.Add(this.salvageRateBox);
            this.plateOptimizerGroup.Controls.Add(this.salvageRatePercentLabel);
            this.plateOptimizerGroup.Location = new System.Drawing.Point(10, 52);
            this.plateOptimizerGroup.Name = "plateOptimizerGroup";
            this.plateOptimizerGroup.Size = new System.Drawing.Size(528, 334);
            this.plateOptimizerGroup.TabIndex = 4;
            this.plateOptimizerGroup.TabStop = false;
            this.plateOptimizerGroup.Text = "      Stock Options";
            //
            // optimizePlateSizeBox
            //
            this.optimizePlateSizeBox.AutoSize = true;
            this.optimizePlateSizeBox.Location = new System.Drawing.Point(10, 0);
            this.optimizePlateSizeBox.Name = "optimizePlateSizeBox";
            this.optimizePlateSizeBox.Size = new System.Drawing.Size(15, 14);
            this.optimizePlateSizeBox.TabIndex = 0;
            this.optimizePlateSizeBox.UseVisualStyleBackColor = true;
            this.optimizePlateSizeBox.CheckedChanged += new System.EventHandler(this.optimizePlateSizeBox_CheckedChanged);
            //
            // plateGrid
            //
            this.plateGrid.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left) | System.Windows.Forms.AnchorStyles.Right)));
            this.plateGrid.Location = new System.Drawing.Point(10, 54);
            this.plateGrid.Name = "plateGrid";
            this.plateGrid.RowHeadersVisible = true;
            this.plateGrid.AutoGenerateColumns = false;
            this.plateGrid.Size = new System.Drawing.Size(508, 190);
            this.plateGrid.TabIndex = 1;
            //
            // ledgerButton
            //
            this.ledgerButton.Location = new System.Drawing.Point(10, 22);
            this.ledgerButton.Name = "ledgerButton";
            this.ledgerButton.Size = new System.Drawing.Size(150, 26);
            this.ledgerButton.TabIndex = 5;
            this.ledgerButton.Text = "Load from ledger";
            this.ledgerButton.UseVisualStyleBackColor = true;
            this.ledgerButton.Click += new System.EventHandler(this.ledgerButton_Click);
            //
            // ledgerSummaryLabel
            //
            this.ledgerSummaryLabel.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left) | System.Windows.Forms.AnchorStyles.Right)));
            this.ledgerSummaryLabel.AutoEllipsis = true;
            this.ledgerSummaryLabel.ForeColor = System.Drawing.SystemColors.GrayText;
            this.ledgerSummaryLabel.Location = new System.Drawing.Point(10, 248);
            this.ledgerSummaryLabel.Name = "ledgerSummaryLabel";
            this.ledgerSummaryLabel.Size = new System.Drawing.Size(508, 18);
            this.ledgerSummaryLabel.TabIndex = 6;
            //
            // salvageRateLabel
            //
            this.salvageRateLabel.AutoSize = true;
            this.salvageRateLabel.Location = new System.Drawing.Point(10, 272);
            this.salvageRateLabel.Name = "salvageRateLabel";
            this.salvageRateLabel.Size = new System.Drawing.Size(96, 16);
            this.salvageRateLabel.TabIndex = 2;
            this.salvageRateLabel.Text = "Salvage Rate:";
            //
            // salvageRateBox
            //
            this.salvageRateBox.Location = new System.Drawing.Point(108, 269);
            this.salvageRateBox.Name = "salvageRateBox";
            this.salvageRateBox.Size = new System.Drawing.Size(50, 22);
            this.salvageRateBox.TabIndex = 3;
            this.salvageRateBox.Text = "50";
            //
            // salvageRatePercentLabel
            //
            this.salvageRatePercentLabel.AutoSize = true;
            this.salvageRatePercentLabel.Location = new System.Drawing.Point(160, 272);
            this.salvageRatePercentLabel.Name = "salvageRatePercentLabel";
            this.salvageRatePercentLabel.Size = new System.Drawing.Size(21, 16);
            this.salvageRatePercentLabel.TabIndex = 4;
            this.salvageRatePercentLabel.Text = "%";
            //
            // buttonPanel
            //
            this.buttonPanel.Controls.Add(this.acceptButton);
            this.buttonPanel.Controls.Add(this.cancelButton);
            this.buttonPanel.Dock = System.Windows.Forms.DockStyle.Bottom;
            this.buttonPanel.Location = new System.Drawing.Point(0, 506);
            this.buttonPanel.Name = "buttonPanel";
            this.buttonPanel.Size = new System.Drawing.Size(580, 50);
            this.buttonPanel.TabIndex = 1;
            //
            // acceptButton
            //
            this.acceptButton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right)));
            this.acceptButton.DialogResult = System.Windows.Forms.DialogResult.OK;
            this.acceptButton.Location = new System.Drawing.Point(376, 12);
            this.acceptButton.Name = "acceptButton";
            this.acceptButton.Size = new System.Drawing.Size(90, 28);
            this.acceptButton.TabIndex = 0;
            this.acceptButton.Text = "Accept";
            this.acceptButton.UseVisualStyleBackColor = true;
            //
            // cancelButton
            //
            this.cancelButton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right)));
            this.cancelButton.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            this.cancelButton.Location = new System.Drawing.Point(474, 12);
            this.cancelButton.Name = "cancelButton";
            this.cancelButton.Size = new System.Drawing.Size(90, 28);
            this.cancelButton.TabIndex = 1;
            this.cancelButton.Text = "Cancel";
            this.cancelButton.UseVisualStyleBackColor = true;
            //
            // AutoNestForm
            //
            this.AcceptButton = this.acceptButton;
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.None;
            this.CancelButton = this.cancelButton;
            this.ClientSize = new System.Drawing.Size(580, 556);
            this.Controls.Add(this.tabControl);
            this.Controls.Add(this.buttonPanel);
            this.Font = new System.Drawing.Font("Microsoft Sans Serif", 9.75F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.Name = "AutoNestForm";
            this.ShowIcon = false;
            this.ShowInTaskbar = false;
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "AutoNest";
            this.tabControl.ResumeLayout(false);
            this.partsTab.ResumeLayout(false);
            this.partsTab.PerformLayout();
            this.platesTab.ResumeLayout(false);
            this.platesTab.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this.partsGrid)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.plateGrid)).EndInit();
            this.plateOptimizerGroup.ResumeLayout(false);
            this.plateOptimizerGroup.PerformLayout();
            this.buttonPanel.ResumeLayout(false);
            this.ResumeLayout(false);
        }

        #endregion

        private System.Windows.Forms.TabControl tabControl;
        private System.Windows.Forms.TabPage partsTab;
        private System.Windows.Forms.TabPage platesTab;
        private System.Windows.Forms.DataGridView partsGrid;
        private System.Windows.Forms.Label summaryLabel;
        private System.Windows.Forms.Button loadRequiredButton;
        private System.Windows.Forms.Button loadRemainingButton;
        private System.Windows.Forms.Label engineLabel;
        private System.Windows.Forms.ComboBox engineComboBox;
        private System.Windows.Forms.CheckBox nestOnServerBox;
        private System.Windows.Forms.Label minRemnantLabel;
        private System.Windows.Forms.TextBox minRemnantBox;
        private System.Windows.Forms.GroupBox plateOptimizerGroup;
        private System.Windows.Forms.CheckBox optimizePlateSizeBox;
        private System.Windows.Forms.DataGridView plateGrid;
        private System.Windows.Forms.Button ledgerButton;
        private System.Windows.Forms.Label ledgerSummaryLabel;
        private System.Windows.Forms.ToolTip ledgerToolTip;
        private System.Windows.Forms.Label commonLineLabel;
        private System.Windows.Forms.ComboBox commonLineComboBox;
        private System.Windows.Forms.CheckBox oneWayBox;
        private System.Windows.Forms.Label plateSourceLabel;
        private System.Windows.Forms.ComboBox plateSourceComboBox;
        private System.Windows.Forms.Label salvageRateLabel;
        private System.Windows.Forms.TextBox salvageRateBox;
        private System.Windows.Forms.Label salvageRatePercentLabel;
        private System.Windows.Forms.Panel buttonPanel;
        private System.Windows.Forms.Button acceptButton;
        private System.Windows.Forms.Button cancelButton;
    }
}
