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
            components = new System.ComponentModel.Container();
            toolTip = new System.Windows.Forms.ToolTip(components);
            splitContainer = new System.Windows.Forms.SplitContainer();
            partsTable = new System.Windows.Forms.TableLayoutPanel();
            partsHeading = new System.Windows.Forms.Label();
            loadRequiredButton = new System.Windows.Forms.Button();
            loadRemainingButton = new System.Windows.Forms.Button();
            partsGrid = new System.Windows.Forms.DataGridView();
            stockTable = new System.Windows.Forms.TableLayoutPanel();
            stockHeading = new System.Windows.Forms.Label();
            plateSourceLabel = new System.Windows.Forms.Label();
            plateSourceComboBox = new System.Windows.Forms.ComboBox();
            optimizePlateSizeBox = new System.Windows.Forms.CheckBox();
            stockBody = new System.Windows.Forms.Panel();
            plateGrid = new System.Windows.Forms.DataGridView();
            stockHintLabel = new System.Windows.Forms.Label();
            ledgerTable = new System.Windows.Forms.TableLayoutPanel();
            ledgerButton = new System.Windows.Forms.Button();
            ledgerSummaryLabel = new System.Windows.Forms.Label();
            salvagePanel = new System.Windows.Forms.FlowLayoutPanel();
            salvageRateLabel = new System.Windows.Forms.Label();
            salvageRateBox = new System.Windows.Forms.TextBox();
            salvageRatePercentLabel = new System.Windows.Forms.Label();
            minRemnantLabel = new System.Windows.Forms.Label();
            minRemnantBox = new System.Windows.Forms.TextBox();
            minRemnantUnitsLabel = new System.Windows.Forms.Label();
            runTable = new System.Windows.Forms.TableLayoutPanel();
            engineLabel = new System.Windows.Forms.Label();
            engineComboBox = new System.Windows.Forms.ComboBox();
            commonLineLabel = new System.Windows.Forms.Label();
            commonLineComboBox = new System.Windows.Forms.ComboBox();
            oneWayBox = new System.Windows.Forms.CheckBox();
            nestOnServerBox = new System.Windows.Forms.CheckBox();
            buttonPanel = new System.Windows.Forms.TableLayoutPanel();
            summaryLabel = new System.Windows.Forms.Label();
            acceptButton = new System.Windows.Forms.Button();
            cancelButton = new System.Windows.Forms.Button();
            ((System.ComponentModel.ISupportInitialize)splitContainer).BeginInit();
            ((System.ComponentModel.ISupportInitialize)partsGrid).BeginInit();
            ((System.ComponentModel.ISupportInitialize)plateGrid).BeginInit();
            splitContainer.Panel1.SuspendLayout();
            splitContainer.Panel2.SuspendLayout();
            splitContainer.SuspendLayout();
            partsTable.SuspendLayout();
            stockTable.SuspendLayout();
            stockBody.SuspendLayout();
            ledgerTable.SuspendLayout();
            salvagePanel.SuspendLayout();
            runTable.SuspendLayout();
            buttonPanel.SuspendLayout();
            SuspendLayout();
            //
            // splitContainer
            //
            splitContainer.Dock = System.Windows.Forms.DockStyle.Fill;
            splitContainer.Panel1.Controls.Add(partsTable);
            splitContainer.Panel1MinSize = 420;
            splitContainer.Panel2.Controls.Add(stockTable);
            splitContainer.Panel2MinSize = 400;
            splitContainer.Size = new System.Drawing.Size(960, 474);
            splitContainer.SplitterDistance = 510;
            splitContainer.Name = "splitContainer";
            splitContainer.TabIndex = 0;
            //
            // partsTable
            //
            partsTable.ColumnCount = 3;
            partsTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            partsTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            partsTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            partsTable.Controls.Add(partsHeading, 0, 0);
            partsTable.Controls.Add(loadRequiredButton, 1, 0);
            partsTable.Controls.Add(loadRemainingButton, 2, 0);
            partsTable.Controls.Add(partsGrid, 0, 1);
            partsTable.SetColumnSpan(partsGrid, 3);
            partsTable.RowCount = 2;
            partsTable.RowStyles.Add(new System.Windows.Forms.RowStyle());
            partsTable.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
            partsTable.Dock = System.Windows.Forms.DockStyle.Fill;
            partsTable.Padding = new System.Windows.Forms.Padding(12, 10, 6, 6);
            partsTable.Name = "partsTable";
            partsTable.TabIndex = 0;
            //
            // partsHeading
            //
            partsHeading.Anchor = System.Windows.Forms.AnchorStyles.Left;
            partsHeading.AutoSize = true;
            partsHeading.Margin = new System.Windows.Forms.Padding(0, 0, 6, 0);
            partsHeading.TabIndex = 0;
            partsHeading.Text = "Parts";
            partsHeading.Name = "partsHeading";
            partsHeading.Font = new System.Drawing.Font("Microsoft Sans Serif", 9.75F, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point, 0);
            //
            // loadRequiredButton
            //
            loadRequiredButton.Margin = new System.Windows.Forms.Padding(6, 0, 0, 0);
            loadRequiredButton.Size = new System.Drawing.Size(110, 28);
            loadRequiredButton.TabIndex = 1;
            loadRequiredButton.Text = "All Required";
            loadRequiredButton.UseVisualStyleBackColor = true;
            loadRequiredButton.Name = "loadRequiredButton";
            loadRequiredButton.Click += loadRequiredButton_Click;
            toolTip.SetToolTip(loadRequiredButton, "Set each drawing's Nest quantity to its full required quantity.");
            //
            // loadRemainingButton
            //
            loadRemainingButton.Margin = new System.Windows.Forms.Padding(6, 0, 0, 0);
            loadRemainingButton.Size = new System.Drawing.Size(110, 28);
            loadRemainingButton.TabIndex = 2;
            loadRemainingButton.Text = "Remaining";
            loadRemainingButton.UseVisualStyleBackColor = true;
            loadRemainingButton.Name = "loadRemainingButton";
            loadRemainingButton.Click += loadRemainingButton_Click;
            toolTip.SetToolTip(loadRemainingButton, "Set each drawing's Nest quantity to what is still left to place: required less placed.");
            //
            // partsGrid
            //
            partsGrid.AllowUserToAddRows = false;
            partsGrid.AllowUserToDeleteRows = false;
            partsGrid.AutoGenerateColumns = false;
            partsGrid.Dock = System.Windows.Forms.DockStyle.Fill;
            partsGrid.Margin = new System.Windows.Forms.Padding(0, 6, 0, 0);
            partsGrid.RowHeadersVisible = false;
            partsGrid.Name = "partsGrid";
            partsGrid.TabIndex = 3;
            //
            // stockTable
            //
            stockTable.ColumnCount = 3;
            stockTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            stockTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            stockTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            stockTable.Controls.Add(stockHeading, 0, 0);
            stockTable.Controls.Add(plateSourceLabel, 1, 0);
            stockTable.Controls.Add(plateSourceComboBox, 2, 0);
            stockTable.Controls.Add(optimizePlateSizeBox, 0, 1);
            stockTable.Controls.Add(stockBody, 0, 2);
            stockTable.Controls.Add(ledgerTable, 0, 3);
            stockTable.Controls.Add(salvagePanel, 0, 4);
            stockTable.SetColumnSpan(optimizePlateSizeBox, 3);
            stockTable.SetColumnSpan(stockBody, 3);
            stockTable.SetColumnSpan(ledgerTable, 3);
            stockTable.SetColumnSpan(salvagePanel, 3);
            stockTable.RowCount = 5;
            stockTable.RowStyles.Add(new System.Windows.Forms.RowStyle());
            stockTable.RowStyles.Add(new System.Windows.Forms.RowStyle());
            stockTable.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
            stockTable.RowStyles.Add(new System.Windows.Forms.RowStyle());
            stockTable.RowStyles.Add(new System.Windows.Forms.RowStyle());
            stockTable.Dock = System.Windows.Forms.DockStyle.Fill;
            stockTable.Padding = new System.Windows.Forms.Padding(6, 10, 12, 6);
            stockTable.Name = "stockTable";
            stockTable.TabIndex = 0;
            //
            // stockHeading
            //
            stockHeading.Anchor = System.Windows.Forms.AnchorStyles.Left;
            stockHeading.AutoSize = true;
            stockHeading.Margin = new System.Windows.Forms.Padding(0, 0, 6, 0);
            stockHeading.TabIndex = 0;
            stockHeading.Text = "Stock";
            stockHeading.Name = "stockHeading";
            stockHeading.Font = new System.Drawing.Font("Microsoft Sans Serif", 9.75F, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point, 0);
            //
            // plateSourceLabel
            //
            plateSourceLabel.Anchor = System.Windows.Forms.AnchorStyles.Left;
            plateSourceLabel.AutoSize = true;
            plateSourceLabel.Margin = new System.Windows.Forms.Padding(0, 0, 6, 0);
            plateSourceLabel.TabIndex = 1;
            plateSourceLabel.Name = "plateSourceLabel";
            plateSourceLabel.Text = "Plates:";
            //
            // plateSourceComboBox
            //
            plateSourceComboBox.Anchor = System.Windows.Forms.AnchorStyles.Left;
            plateSourceComboBox.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            plateSourceComboBox.Items.AddRange(new object[] { "New plates", "Current plates only", "Current, then new" });
            plateSourceComboBox.Margin = new System.Windows.Forms.Padding(0, 2, 0, 2);
            plateSourceComboBox.Size = new System.Drawing.Size(160, 24);
            plateSourceComboBox.TabIndex = 2;
            plateSourceComboBox.Name = "plateSourceComboBox";
            plateSourceComboBox.SelectedIndexChanged += plateSourceComboBox_SelectedIndexChanged;
            //
            // optimizePlateSizeBox
            //
            optimizePlateSizeBox.Anchor = System.Windows.Forms.AnchorStyles.Left;
            optimizePlateSizeBox.AutoSize = true;
            optimizePlateSizeBox.Margin = new System.Windows.Forms.Padding(0, 3, 0, 3);
            optimizePlateSizeBox.TabIndex = 3;
            optimizePlateSizeBox.Text = "Choose from these sheet sizes";
            optimizePlateSizeBox.UseVisualStyleBackColor = true;
            optimizePlateSizeBox.Name = "optimizePlateSizeBox";
            optimizePlateSizeBox.CheckedChanged += optimizePlateSizeBox_CheckedChanged;
            //
            // stockBody
            //
            stockBody.Controls.Add(plateGrid);
            stockBody.Controls.Add(stockHintLabel);
            stockBody.Dock = System.Windows.Forms.DockStyle.Fill;
            stockBody.Margin = new System.Windows.Forms.Padding(0, 3, 0, 0);
            stockBody.Name = "stockBody";
            stockBody.TabIndex = 4;
            //
            // plateGrid
            //
            plateGrid.AutoGenerateColumns = false;
            plateGrid.Dock = System.Windows.Forms.DockStyle.Fill;
            plateGrid.RowHeadersVisible = true;
            plateGrid.Name = "plateGrid";
            plateGrid.TabIndex = 0;
            //
            // stockHintLabel
            //
            stockHintLabel.Dock = System.Windows.Forms.DockStyle.Top;
            stockHintLabel.ForeColor = System.Drawing.SystemColors.GrayText;
            stockHintLabel.Size = new System.Drawing.Size(400, 60);
            stockHintLabel.Name = "stockHintLabel";
            stockHintLabel.TabIndex = 1;
            //
            // ledgerTable
            //
            ledgerTable.ColumnCount = 2;
            ledgerTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            ledgerTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            ledgerTable.Controls.Add(ledgerButton, 0, 0);
            ledgerTable.Controls.Add(ledgerSummaryLabel, 1, 0);
            ledgerTable.RowCount = 1;
            ledgerTable.RowStyles.Add(new System.Windows.Forms.RowStyle());
            ledgerTable.AutoSize = true;
            ledgerTable.Dock = System.Windows.Forms.DockStyle.Fill;
            ledgerTable.Margin = new System.Windows.Forms.Padding(0, 6, 0, 0);
            ledgerTable.Name = "ledgerTable";
            ledgerTable.TabIndex = 5;
            //
            // ledgerButton
            //
            ledgerButton.Margin = new System.Windows.Forms.Padding(0, 0, 6, 0);
            ledgerButton.Size = new System.Drawing.Size(130, 28);
            ledgerButton.TabIndex = 0;
            ledgerButton.Text = "Load from ledger";
            ledgerButton.UseVisualStyleBackColor = true;
            ledgerButton.Anchor = System.Windows.Forms.AnchorStyles.Left;
            ledgerButton.Name = "ledgerButton";
            ledgerButton.Click += ledgerButton_Click;
            //
            // ledgerSummaryLabel
            //
            ledgerSummaryLabel.AutoEllipsis = true;
            ledgerSummaryLabel.Dock = System.Windows.Forms.DockStyle.Fill;
            ledgerSummaryLabel.ForeColor = System.Drawing.SystemColors.GrayText;
            ledgerSummaryLabel.Margin = new System.Windows.Forms.Padding(0);
            ledgerSummaryLabel.MinimumSize = new System.Drawing.Size(0, 36);
            ledgerSummaryLabel.TabIndex = 1;
            ledgerSummaryLabel.Name = "ledgerSummaryLabel";
            ledgerSummaryLabel.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            //
            // salvagePanel
            //
            salvagePanel.AutoSize = true;
            salvagePanel.Controls.Add(salvageRateLabel);
            salvagePanel.Controls.Add(salvageRateBox);
            salvagePanel.Controls.Add(salvageRatePercentLabel);
            salvagePanel.Controls.Add(minRemnantLabel);
            salvagePanel.Controls.Add(minRemnantBox);
            salvagePanel.Controls.Add(minRemnantUnitsLabel);
            salvagePanel.Dock = System.Windows.Forms.DockStyle.Fill;
            salvagePanel.Margin = new System.Windows.Forms.Padding(0, 4, 0, 0);
            salvagePanel.Name = "salvagePanel";
            salvagePanel.TabIndex = 6;
            //
            // salvageRateLabel
            //
            salvageRateLabel.Anchor = System.Windows.Forms.AnchorStyles.Left;
            salvageRateLabel.AutoSize = true;
            salvageRateLabel.Margin = new System.Windows.Forms.Padding(0, 0, 6, 0);
            salvageRateLabel.TabIndex = 0;
            salvageRateLabel.Name = "salvageRateLabel";
            salvageRateLabel.Text = "Salvage Rate:";
            //
            // salvageRateBox
            //
            salvageRateBox.Margin = new System.Windows.Forms.Padding(0, 3, 4, 3);
            salvageRateBox.Size = new System.Drawing.Size(45, 22);
            salvageRateBox.TabIndex = 1;
            salvageRateBox.Text = "50";
            salvageRateBox.Name = "salvageRateBox";
            salvageRateBox.TextAlign = System.Windows.Forms.HorizontalAlignment.Right;
            //
            // salvageRatePercentLabel
            //
            salvageRatePercentLabel.Anchor = System.Windows.Forms.AnchorStyles.Left;
            salvageRatePercentLabel.AutoSize = true;
            salvageRatePercentLabel.Margin = new System.Windows.Forms.Padding(0, 0, 16, 0);
            salvageRatePercentLabel.TabIndex = 2;
            salvageRatePercentLabel.Name = "salvageRatePercentLabel";
            salvageRatePercentLabel.Text = "%";
            //
            // minRemnantLabel
            //
            minRemnantLabel.Anchor = System.Windows.Forms.AnchorStyles.Left;
            minRemnantLabel.AutoSize = true;
            minRemnantLabel.Margin = new System.Windows.Forms.Padding(0, 0, 6, 0);
            minRemnantLabel.TabIndex = 3;
            minRemnantLabel.Name = "minRemnantLabel";
            minRemnantLabel.Text = "Min Salvage Size:";
            //
            // minRemnantBox
            //
            minRemnantBox.Margin = new System.Windows.Forms.Padding(0, 3, 4, 3);
            minRemnantBox.Size = new System.Drawing.Size(55, 22);
            minRemnantBox.TabIndex = 4;
            minRemnantBox.Text = "12";
            minRemnantBox.Name = "minRemnantBox";
            minRemnantBox.TextAlign = System.Windows.Forms.HorizontalAlignment.Right;
            //
            // minRemnantUnitsLabel
            //
            minRemnantUnitsLabel.Anchor = System.Windows.Forms.AnchorStyles.Left;
            minRemnantUnitsLabel.AutoSize = true;
            minRemnantUnitsLabel.Margin = new System.Windows.Forms.Padding(0, 0, 6, 0);
            minRemnantUnitsLabel.TabIndex = 5;
            minRemnantUnitsLabel.Name = "minRemnantUnitsLabel";
            minRemnantUnitsLabel.Text = "in";
            //
            // runTable
            //
            runTable.ColumnCount = 6;
            runTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            runTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            runTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            runTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            runTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            runTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            runTable.Controls.Add(engineLabel, 0, 0);
            runTable.Controls.Add(engineComboBox, 1, 0);
            runTable.Controls.Add(commonLineLabel, 2, 0);
            runTable.Controls.Add(commonLineComboBox, 3, 0);
            runTable.Controls.Add(oneWayBox, 4, 0);
            runTable.Controls.Add(nestOnServerBox, 0, 1);
            runTable.SetColumnSpan(nestOnServerBox, 6);
            runTable.RowCount = 2;
            runTable.RowStyles.Add(new System.Windows.Forms.RowStyle());
            runTable.RowStyles.Add(new System.Windows.Forms.RowStyle());
            runTable.AutoSize = true;
            runTable.Dock = System.Windows.Forms.DockStyle.Bottom;
            runTable.Padding = new System.Windows.Forms.Padding(12, 6, 12, 0);
            runTable.Name = "runTable";
            runTable.TabIndex = 1;
            //
            // engineLabel
            //
            engineLabel.Anchor = System.Windows.Forms.AnchorStyles.Left;
            engineLabel.AutoSize = true;
            engineLabel.Margin = new System.Windows.Forms.Padding(0, 0, 6, 0);
            engineLabel.TabIndex = 0;
            engineLabel.Name = "engineLabel";
            engineLabel.Text = "Nest Engine:";
            //
            // engineComboBox
            //
            engineComboBox.Anchor = System.Windows.Forms.AnchorStyles.Left;
            engineComboBox.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            engineComboBox.Margin = new System.Windows.Forms.Padding(0, 3, 16, 3);
            engineComboBox.Size = new System.Drawing.Size(180, 24);
            engineComboBox.TabIndex = 1;
            engineComboBox.Name = "engineComboBox";
            engineComboBox.SelectedIndexChanged += engineComboBox_SelectedIndexChanged;
            //
            // commonLineLabel
            //
            commonLineLabel.Anchor = System.Windows.Forms.AnchorStyles.Left;
            commonLineLabel.AutoSize = true;
            commonLineLabel.Margin = new System.Windows.Forms.Padding(0, 0, 6, 0);
            commonLineLabel.TabIndex = 2;
            commonLineLabel.Name = "commonLineLabel";
            commonLineLabel.Text = "Common Lines:";
            //
            // commonLineComboBox
            //
            commonLineComboBox.Anchor = System.Windows.Forms.AnchorStyles.Left;
            commonLineComboBox.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            commonLineComboBox.Items.AddRange(new object[] { "Off", "When it adds parts", "Whenever available" });
            commonLineComboBox.Margin = new System.Windows.Forms.Padding(0, 3, 16, 3);
            commonLineComboBox.Size = new System.Drawing.Size(170, 24);
            commonLineComboBox.Name = "commonLineComboBox";
            commonLineComboBox.TabIndex = 3;
            //
            // oneWayBox
            //
            oneWayBox.Anchor = System.Windows.Forms.AnchorStyles.Left;
            oneWayBox.AutoSize = true;
            oneWayBox.Margin = new System.Windows.Forms.Padding(0, 3, 0, 3);
            oneWayBox.TabIndex = 4;
            oneWayBox.Text = "Minimize rotations";
            oneWayBox.Name = "oneWayBox";
            oneWayBox.UseVisualStyleBackColor = true;
            //
            // nestOnServerBox
            //
            nestOnServerBox.Anchor = System.Windows.Forms.AnchorStyles.Left;
            nestOnServerBox.AutoSize = true;
            nestOnServerBox.Margin = new System.Windows.Forms.Padding(0, 3, 0, 3);
            nestOnServerBox.TabIndex = 5;
            nestOnServerBox.Text = "Nest on the server (keeps this PC free; may be slower)";
            nestOnServerBox.UseVisualStyleBackColor = true;
            nestOnServerBox.Name = "nestOnServerBox";
            nestOnServerBox.Visible = false;
            //
            // buttonPanel
            //
            buttonPanel.ColumnCount = 3;
            buttonPanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            buttonPanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            buttonPanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            buttonPanel.Controls.Add(summaryLabel, 0, 0);
            buttonPanel.Controls.Add(acceptButton, 1, 0);
            buttonPanel.Controls.Add(cancelButton, 2, 0);
            buttonPanel.RowCount = 1;
            buttonPanel.RowStyles.Add(new System.Windows.Forms.RowStyle());
            buttonPanel.AutoSize = true;
            buttonPanel.Dock = System.Windows.Forms.DockStyle.Bottom;
            buttonPanel.Padding = new System.Windows.Forms.Padding(12, 8, 12, 12);
            buttonPanel.Name = "buttonPanel";
            buttonPanel.TabIndex = 2;
            //
            // summaryLabel
            //
            summaryLabel.AutoEllipsis = true;
            summaryLabel.Dock = System.Windows.Forms.DockStyle.Fill;
            summaryLabel.ForeColor = System.Drawing.SystemColors.GrayText;
            summaryLabel.Margin = new System.Windows.Forms.Padding(0);
            summaryLabel.TabIndex = 0;
            summaryLabel.Name = "summaryLabel";
            summaryLabel.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            //
            // acceptButton
            //
            acceptButton.Margin = new System.Windows.Forms.Padding(6, 0, 0, 0);
            acceptButton.Size = new System.Drawing.Size(120, 28);
            acceptButton.TabIndex = 1;
            acceptButton.Text = "Start Nesting";
            acceptButton.UseVisualStyleBackColor = true;
            acceptButton.Name = "acceptButton";
            acceptButton.DialogResult = System.Windows.Forms.DialogResult.OK;
            //
            // cancelButton
            //
            cancelButton.Margin = new System.Windows.Forms.Padding(6, 0, 0, 0);
            cancelButton.Size = new System.Drawing.Size(90, 28);
            cancelButton.TabIndex = 2;
            cancelButton.Text = "Cancel";
            cancelButton.UseVisualStyleBackColor = true;
            cancelButton.Name = "cancelButton";
            cancelButton.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            //
            // AutoNestForm
            //
            AcceptButton = acceptButton;
            AutoScaleMode = System.Windows.Forms.AutoScaleMode.None;
            CancelButton = cancelButton;
            ClientSize = new System.Drawing.Size(960, 600);
            Controls.Add(splitContainer);
            Controls.Add(runTable);
            Controls.Add(buttonPanel);
            Font = new System.Drawing.Font("Microsoft Sans Serif", 9.75F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, 0);
            MinimizeBox = false;
            MinimumSize = new System.Drawing.Size(880, 460);
            Name = "AutoNestForm";
            ShowIcon = false;
            ShowInTaskbar = false;
            StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            Text = "Auto Nest";
            splitContainer.Panel1.ResumeLayout(false);
            splitContainer.Panel2.ResumeLayout(false);
            ((System.ComponentModel.ISupportInitialize)splitContainer).EndInit();
            ((System.ComponentModel.ISupportInitialize)partsGrid).EndInit();
            ((System.ComponentModel.ISupportInitialize)plateGrid).EndInit();
            splitContainer.ResumeLayout(false);
            partsTable.ResumeLayout(false);
            partsTable.PerformLayout();
            stockTable.ResumeLayout(false);
            stockTable.PerformLayout();
            stockBody.ResumeLayout(false);
            ledgerTable.ResumeLayout(false);
            ledgerTable.PerformLayout();
            salvagePanel.ResumeLayout(false);
            salvagePanel.PerformLayout();
            runTable.ResumeLayout(false);
            runTable.PerformLayout();
            buttonPanel.ResumeLayout(false);
            buttonPanel.PerformLayout();
            ResumeLayout(false);
            PerformLayout();
        }

        #endregion

        private System.Windows.Forms.ToolTip toolTip;
        private System.Windows.Forms.SplitContainer splitContainer;
        private System.Windows.Forms.TableLayoutPanel partsTable;
        private System.Windows.Forms.Label partsHeading;
        private System.Windows.Forms.Button loadRequiredButton;
        private System.Windows.Forms.Button loadRemainingButton;
        private System.Windows.Forms.DataGridView partsGrid;
        private System.Windows.Forms.TableLayoutPanel stockTable;
        private System.Windows.Forms.Label stockHeading;
        private System.Windows.Forms.Label plateSourceLabel;
        private System.Windows.Forms.ComboBox plateSourceComboBox;
        private System.Windows.Forms.CheckBox optimizePlateSizeBox;
        private System.Windows.Forms.Panel stockBody;
        private System.Windows.Forms.DataGridView plateGrid;
        private System.Windows.Forms.Label stockHintLabel;
        private System.Windows.Forms.TableLayoutPanel ledgerTable;
        private System.Windows.Forms.Button ledgerButton;
        private System.Windows.Forms.Label ledgerSummaryLabel;
        private System.Windows.Forms.FlowLayoutPanel salvagePanel;
        private System.Windows.Forms.Label salvageRateLabel;
        private System.Windows.Forms.TextBox salvageRateBox;
        private System.Windows.Forms.Label salvageRatePercentLabel;
        private System.Windows.Forms.Label minRemnantLabel;
        private System.Windows.Forms.TextBox minRemnantBox;
        private System.Windows.Forms.Label minRemnantUnitsLabel;
        private System.Windows.Forms.TableLayoutPanel runTable;
        private System.Windows.Forms.Label engineLabel;
        private System.Windows.Forms.ComboBox engineComboBox;
        private System.Windows.Forms.Label commonLineLabel;
        private System.Windows.Forms.ComboBox commonLineComboBox;
        private System.Windows.Forms.CheckBox oneWayBox;
        private System.Windows.Forms.CheckBox nestOnServerBox;
        private System.Windows.Forms.TableLayoutPanel buttonPanel;
        private System.Windows.Forms.Label summaryLabel;
        private System.Windows.Forms.Button acceptButton;
        private System.Windows.Forms.Button cancelButton;
    }
}
