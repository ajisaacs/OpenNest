namespace OpenNest.Forms
{
    partial class CostEstimateForm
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
            this.statusLabel = new System.Windows.Forms.Label();
            this.ratesLabel = new System.Windows.Forms.Label();
            this.progressBar = new System.Windows.Forms.ProgressBar();
            this.stopButton = new System.Windows.Forms.Button();
            this.totalsGroup = new System.Windows.Forms.GroupBox();
            this.totalsGrid = new System.Windows.Forms.DataGridView();
            this.tabControl = new System.Windows.Forms.TabControl();
            this.drawingsPage = new System.Windows.Forms.TabPage();
            this.drawingsGrid = new System.Windows.Forms.DataGridView();
            this.platesPage = new System.Windows.Forms.TabPage();
            this.platesGrid = new System.Windows.Forms.DataGridView();
            this.warningsPage = new System.Windows.Forms.TabPage();
            this.warningsBox = new System.Windows.Forms.TextBox();
            this.bottomPanel1 = new OpenNest.Controls.BottomPanel();
            this.helpLink = new System.Windows.Forms.LinkLabel();
            this.shopRatesButton = new System.Windows.Forms.Button();
            this.copyButton = new System.Windows.Forms.Button();
            this.closeButton = new System.Windows.Forms.Button();
            this.totalsGroup.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.totalsGrid)).BeginInit();
            this.tabControl.SuspendLayout();
            this.drawingsPage.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.drawingsGrid)).BeginInit();
            this.platesPage.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.platesGrid)).BeginInit();
            this.warningsPage.SuspendLayout();
            this.bottomPanel1.SuspendLayout();
            this.SuspendLayout();
            //
            // statusLabel
            //
            this.statusLabel.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.statusLabel.AutoEllipsis = true;
            this.statusLabel.Font = new System.Drawing.Font("Microsoft Sans Serif", 9.75F, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.statusLabel.Location = new System.Drawing.Point(12, 10);
            this.statusLabel.Name = "statusLabel";
            this.statusLabel.Size = new System.Drawing.Size(876, 20);
            this.statusLabel.TabIndex = 0;
            this.statusLabel.Text = "Estimating...";
            //
            // ratesLabel
            //
            this.ratesLabel.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.ratesLabel.AutoEllipsis = true;
            this.ratesLabel.ForeColor = System.Drawing.SystemColors.GrayText;
            this.ratesLabel.Location = new System.Drawing.Point(12, 34);
            this.ratesLabel.Name = "ratesLabel";
            this.ratesLabel.Size = new System.Drawing.Size(876, 18);
            this.ratesLabel.TabIndex = 1;
            //
            // progressBar
            //
            this.progressBar.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.progressBar.Location = new System.Drawing.Point(12, 58);
            this.progressBar.MarqueeAnimationSpeed = 30;
            this.progressBar.Name = "progressBar";
            this.progressBar.Size = new System.Drawing.Size(780, 22);
            this.progressBar.Style = System.Windows.Forms.ProgressBarStyle.Marquee;
            this.progressBar.TabIndex = 2;
            //
            // stopButton
            //
            this.stopButton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.stopButton.Location = new System.Drawing.Point(798, 55);
            this.stopButton.Name = "stopButton";
            this.stopButton.Size = new System.Drawing.Size(90, 28);
            this.stopButton.TabIndex = 3;
            this.stopButton.Text = "Cancel";
            this.stopButton.UseVisualStyleBackColor = true;
            this.stopButton.Click += new System.EventHandler(this.stopButton_Click);
            //
            // totalsGroup
            //
            this.totalsGroup.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom)
            | System.Windows.Forms.AnchorStyles.Left)));
            this.totalsGroup.Controls.Add(this.totalsGrid);
            this.totalsGroup.Location = new System.Drawing.Point(12, 90);
            this.totalsGroup.Name = "totalsGroup";
            this.totalsGroup.Padding = new System.Windows.Forms.Padding(8, 4, 8, 8);
            this.totalsGroup.Size = new System.Drawing.Size(260, 410);
            this.totalsGroup.TabIndex = 4;
            this.totalsGroup.TabStop = false;
            this.totalsGroup.Text = "Totals";
            //
            // totalsGrid
            //
            this.totalsGrid.AllowUserToAddRows = false;
            this.totalsGrid.AllowUserToDeleteRows = false;
            this.totalsGrid.AllowUserToResizeRows = false;
            this.totalsGrid.BackgroundColor = System.Drawing.SystemColors.Window;
            this.totalsGrid.BorderStyle = System.Windows.Forms.BorderStyle.None;
            this.totalsGrid.ColumnHeadersVisible = false;
            this.totalsGrid.Dock = System.Windows.Forms.DockStyle.Fill;
            this.totalsGrid.Name = "totalsGrid";
            this.totalsGrid.ReadOnly = true;
            this.totalsGrid.RowHeadersVisible = false;
            this.totalsGrid.SelectionMode = System.Windows.Forms.DataGridViewSelectionMode.FullRowSelect;
            this.totalsGrid.StandardTab = true;
            this.totalsGrid.TabIndex = 0;
            //
            // tabControl
            //
            this.tabControl.Anchor = ((System.Windows.Forms.AnchorStyles)((((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom)
            | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.tabControl.Controls.Add(this.drawingsPage);
            this.tabControl.Controls.Add(this.platesPage);
            this.tabControl.Controls.Add(this.warningsPage);
            this.tabControl.Location = new System.Drawing.Point(282, 94);
            this.tabControl.Name = "tabControl";
            this.tabControl.SelectedIndex = 0;
            this.tabControl.Size = new System.Drawing.Size(606, 406);
            this.tabControl.TabIndex = 5;
            //
            // drawingsPage
            //
            this.drawingsPage.Controls.Add(this.drawingsGrid);
            this.drawingsPage.Name = "drawingsPage";
            this.drawingsPage.Padding = new System.Windows.Forms.Padding(3);
            this.drawingsPage.TabIndex = 0;
            this.drawingsPage.Text = "Drawings";
            this.drawingsPage.UseVisualStyleBackColor = true;
            //
            // drawingsGrid
            //
            this.drawingsGrid.AllowUserToAddRows = false;
            this.drawingsGrid.AllowUserToDeleteRows = false;
            this.drawingsGrid.AllowUserToResizeRows = false;
            this.drawingsGrid.BackgroundColor = System.Drawing.SystemColors.Window;
            this.drawingsGrid.ColumnHeadersHeightSizeMode = System.Windows.Forms.DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            this.drawingsGrid.Dock = System.Windows.Forms.DockStyle.Fill;
            this.drawingsGrid.Name = "drawingsGrid";
            this.drawingsGrid.ReadOnly = true;
            this.drawingsGrid.RowHeadersVisible = false;
            this.drawingsGrid.SelectionMode = System.Windows.Forms.DataGridViewSelectionMode.FullRowSelect;
            this.drawingsGrid.StandardTab = true;
            this.drawingsGrid.TabIndex = 0;
            //
            // platesPage
            //
            this.platesPage.Controls.Add(this.platesGrid);
            this.platesPage.Name = "platesPage";
            this.platesPage.Padding = new System.Windows.Forms.Padding(3);
            this.platesPage.TabIndex = 1;
            this.platesPage.Text = "Plates";
            this.platesPage.UseVisualStyleBackColor = true;
            //
            // platesGrid
            //
            this.platesGrid.AllowUserToAddRows = false;
            this.platesGrid.AllowUserToDeleteRows = false;
            this.platesGrid.AllowUserToResizeRows = false;
            this.platesGrid.BackgroundColor = System.Drawing.SystemColors.Window;
            this.platesGrid.ColumnHeadersHeightSizeMode = System.Windows.Forms.DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            this.platesGrid.Dock = System.Windows.Forms.DockStyle.Fill;
            this.platesGrid.Name = "platesGrid";
            this.platesGrid.ReadOnly = true;
            this.platesGrid.RowHeadersVisible = false;
            this.platesGrid.SelectionMode = System.Windows.Forms.DataGridViewSelectionMode.FullRowSelect;
            this.platesGrid.StandardTab = true;
            this.platesGrid.TabIndex = 0;
            //
            // warningsPage
            //
            this.warningsPage.Controls.Add(this.warningsBox);
            this.warningsPage.Name = "warningsPage";
            this.warningsPage.Padding = new System.Windows.Forms.Padding(3);
            this.warningsPage.TabIndex = 2;
            this.warningsPage.Text = "Warnings";
            this.warningsPage.UseVisualStyleBackColor = true;
            //
            // warningsBox
            //
            this.warningsBox.BackColor = System.Drawing.SystemColors.Window;
            this.warningsBox.Dock = System.Windows.Forms.DockStyle.Fill;
            this.warningsBox.Multiline = true;
            this.warningsBox.Name = "warningsBox";
            this.warningsBox.ReadOnly = true;
            this.warningsBox.ScrollBars = System.Windows.Forms.ScrollBars.Vertical;
            this.warningsBox.TabIndex = 0;
            //
            // bottomPanel1
            //
            this.bottomPanel1.Controls.Add(this.helpLink);
            this.bottomPanel1.Controls.Add(this.shopRatesButton);
            this.bottomPanel1.Controls.Add(this.copyButton);
            this.bottomPanel1.Controls.Add(this.closeButton);
            this.bottomPanel1.Dock = System.Windows.Forms.DockStyle.Bottom;
            this.bottomPanel1.Location = new System.Drawing.Point(0, 510);
            this.bottomPanel1.Name = "bottomPanel1";
            this.bottomPanel1.Size = new System.Drawing.Size(900, 50);
            this.bottomPanel1.TabIndex = 6;
            //
            // helpLink
            //
            this.helpLink.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
            this.helpLink.AutoSize = true;
            this.helpLink.Location = new System.Drawing.Point(12, 18);
            this.helpLink.Name = "helpLink";
            this.helpLink.TabIndex = 3;
            this.helpLink.TabStop = true;
            this.helpLink.Text = "How the estimate is figured";
            this.helpLink.LinkClicked += new System.Windows.Forms.LinkLabelLinkClickedEventHandler(this.helpLink_LinkClicked);
            //
            // shopRatesButton
            //
            this.shopRatesButton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right)));
            this.shopRatesButton.Location = new System.Drawing.Point(582, 11);
            this.shopRatesButton.Name = "shopRatesButton";
            this.shopRatesButton.Size = new System.Drawing.Size(114, 28);
            this.shopRatesButton.TabIndex = 0;
            this.shopRatesButton.Text = "Shop Rates...";
            this.shopRatesButton.UseVisualStyleBackColor = true;
            this.shopRatesButton.Click += new System.EventHandler(this.shopRatesButton_Click);
            //
            // copyButton
            //
            this.copyButton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right)));
            this.copyButton.Enabled = false;
            this.copyButton.Location = new System.Drawing.Point(702, 11);
            this.copyButton.Name = "copyButton";
            this.copyButton.Size = new System.Drawing.Size(90, 28);
            this.copyButton.TabIndex = 1;
            this.copyButton.Text = "Copy";
            this.copyButton.UseVisualStyleBackColor = true;
            this.copyButton.Click += new System.EventHandler(this.copyButton_Click);
            //
            // closeButton
            //
            this.closeButton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right)));
            this.closeButton.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            this.closeButton.Location = new System.Drawing.Point(798, 11);
            this.closeButton.Name = "closeButton";
            this.closeButton.Size = new System.Drawing.Size(90, 28);
            this.closeButton.TabIndex = 2;
            this.closeButton.Text = "Close";
            this.closeButton.UseVisualStyleBackColor = true;
            //
            // CostEstimateForm
            //
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.None;
            this.CancelButton = this.closeButton;
            this.ClientSize = new System.Drawing.Size(900, 560);
            this.Controls.Add(this.statusLabel);
            this.Controls.Add(this.ratesLabel);
            this.Controls.Add(this.progressBar);
            this.Controls.Add(this.stopButton);
            this.Controls.Add(this.totalsGroup);
            this.Controls.Add(this.tabControl);
            this.Controls.Add(this.bottomPanel1);
            this.Font = new System.Drawing.Font("Microsoft Sans Serif", 9.75F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.MinimizeBox = false;
            this.MinimumSize = new System.Drawing.Size(720, 420);
            this.Name = "CostEstimateForm";
            this.ShowIcon = false;
            this.ShowInTaskbar = false;
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "Cost Estimate";
            this.totalsGroup.ResumeLayout(false);
            this.totalsGroup.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this.totalsGrid)).EndInit();
            this.tabControl.ResumeLayout(false);
            this.drawingsPage.ResumeLayout(false);
            this.drawingsPage.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this.drawingsGrid)).EndInit();
            this.platesPage.ResumeLayout(false);
            this.platesPage.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this.platesGrid)).EndInit();
            this.warningsPage.ResumeLayout(false);
            this.warningsPage.PerformLayout();
            this.bottomPanel1.ResumeLayout(false);
            this.bottomPanel1.PerformLayout();
            this.ResumeLayout(false);

        }

        #endregion

        private System.Windows.Forms.Label statusLabel;
        private System.Windows.Forms.Label ratesLabel;
        private System.Windows.Forms.ProgressBar progressBar;
        private System.Windows.Forms.Button stopButton;
        private System.Windows.Forms.GroupBox totalsGroup;
        private System.Windows.Forms.DataGridView totalsGrid;
        private System.Windows.Forms.TabControl tabControl;
        private System.Windows.Forms.TabPage drawingsPage;
        private System.Windows.Forms.DataGridView drawingsGrid;
        private System.Windows.Forms.TabPage platesPage;
        private System.Windows.Forms.DataGridView platesGrid;
        private System.Windows.Forms.TabPage warningsPage;
        private System.Windows.Forms.TextBox warningsBox;
        private OpenNest.Controls.BottomPanel bottomPanel1;
        private System.Windows.Forms.LinkLabel helpLink;
        private System.Windows.Forms.Button shopRatesButton;
        private System.Windows.Forms.Button copyButton;
        private System.Windows.Forms.Button closeButton;
    }
}
