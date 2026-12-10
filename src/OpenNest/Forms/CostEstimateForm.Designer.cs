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
            this.statusPanel = new System.Windows.Forms.Panel();
            this.statusIcon = new System.Windows.Forms.PictureBox();
            this.statusLabel = new System.Windows.Forms.Label();
            this.warningsLink = new System.Windows.Forms.LinkLabel();
            this.ratesLabel = new System.Windows.Forms.Label();
            this.progressBar = new System.Windows.Forms.ProgressBar();
            this.stopButton = new System.Windows.Forms.Button();
            this.bodyLayout = new System.Windows.Forms.TableLayoutPanel();
            this.summaryPanel = new System.Windows.Forms.Panel();
            this.summaryTable = new System.Windows.Forms.TableLayoutPanel();
            this.summaryCaption = new System.Windows.Forms.Label();
            this.tabControl = new System.Windows.Forms.TabControl();
            this.drawingsPage = new System.Windows.Forms.TabPage();
            this.drawingsGrid = new System.Windows.Forms.DataGridView();
            this.platesPage = new System.Windows.Forms.TabPage();
            this.platesGrid = new System.Windows.Forms.DataGridView();
            this.timePage = new System.Windows.Forms.TabPage();
            this.timeGrid = new System.Windows.Forms.DataGridView();
            this.warningsPage = new System.Windows.Forms.TabPage();
            this.warningsBox = new System.Windows.Forms.TextBox();
            this.bottomPanel1 = new OpenNest.Controls.BottomPanel();
            this.helpLink = new System.Windows.Forms.LinkLabel();
            this.shopRatesButton = new System.Windows.Forms.Button();
            this.copyButton = new System.Windows.Forms.Button();
            this.closeButton = new System.Windows.Forms.Button();
            this.statusPanel.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.statusIcon)).BeginInit();
            this.bodyLayout.SuspendLayout();
            this.summaryPanel.SuspendLayout();
            this.tabControl.SuspendLayout();
            this.drawingsPage.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.drawingsGrid)).BeginInit();
            this.platesPage.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.platesGrid)).BeginInit();
            this.timePage.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.timeGrid)).BeginInit();
            this.warningsPage.SuspendLayout();
            this.bottomPanel1.SuspendLayout();
            this.SuspendLayout();
            //
            // statusPanel
            //
            this.statusPanel.Controls.Add(this.statusIcon);
            this.statusPanel.Controls.Add(this.statusLabel);
            this.statusPanel.Controls.Add(this.warningsLink);
            this.statusPanel.Controls.Add(this.ratesLabel);
            this.statusPanel.Controls.Add(this.progressBar);
            this.statusPanel.Controls.Add(this.stopButton);
            this.statusPanel.Dock = System.Windows.Forms.DockStyle.Top;
            this.statusPanel.Location = new System.Drawing.Point(0, 0);
            this.statusPanel.Name = "statusPanel";
            this.statusPanel.Size = new System.Drawing.Size(900, 66);
            this.statusPanel.TabIndex = 0;
            //
            // statusIcon
            //
            this.statusIcon.Location = new System.Drawing.Point(14, 11);
            this.statusIcon.Name = "statusIcon";
            this.statusIcon.Size = new System.Drawing.Size(24, 24);
            this.statusIcon.SizeMode = System.Windows.Forms.PictureBoxSizeMode.Zoom;
            this.statusIcon.TabStop = false;
            //
            // statusLabel
            //
            this.statusLabel.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.statusLabel.AutoEllipsis = true;
            this.statusLabel.Font = new System.Drawing.Font("Microsoft Sans Serif", 9.75F, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.statusLabel.Location = new System.Drawing.Point(46, 13);
            this.statusLabel.Name = "statusLabel";
            this.statusLabel.Size = new System.Drawing.Size(682, 20);
            this.statusLabel.TabIndex = 0;
            this.statusLabel.Text = "Estimating...";
            //
            // warningsLink
            //
            this.warningsLink.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.warningsLink.Location = new System.Drawing.Point(734, 13);
            this.warningsLink.Name = "warningsLink";
            this.warningsLink.Size = new System.Drawing.Size(154, 20);
            this.warningsLink.TabIndex = 1;
            this.warningsLink.TabStop = true;
            this.warningsLink.Text = "Show warnings";
            this.warningsLink.TextAlign = System.Drawing.ContentAlignment.TopRight;
            this.warningsLink.Visible = false;
            this.warningsLink.LinkClicked += new System.Windows.Forms.LinkLabelLinkClickedEventHandler(this.warningsLink_LinkClicked);
            //
            // ratesLabel
            //
            this.ratesLabel.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.ratesLabel.AutoEllipsis = true;
            this.ratesLabel.ForeColor = System.Drawing.SystemColors.GrayText;
            this.ratesLabel.Location = new System.Drawing.Point(46, 37);
            this.ratesLabel.Name = "ratesLabel";
            this.ratesLabel.Size = new System.Drawing.Size(842, 18);
            this.ratesLabel.TabIndex = 2;
            //
            // progressBar
            //
            this.progressBar.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.progressBar.Location = new System.Drawing.Point(46, 39);
            this.progressBar.MarqueeAnimationSpeed = 30;
            this.progressBar.Name = "progressBar";
            this.progressBar.Size = new System.Drawing.Size(746, 14);
            this.progressBar.Style = System.Windows.Forms.ProgressBarStyle.Marquee;
            this.progressBar.TabIndex = 3;
            //
            // stopButton
            //
            this.stopButton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.stopButton.Location = new System.Drawing.Point(798, 32);
            this.stopButton.Name = "stopButton";
            this.stopButton.Size = new System.Drawing.Size(90, 28);
            this.stopButton.TabIndex = 4;
            this.stopButton.Text = "Cancel";
            this.stopButton.UseVisualStyleBackColor = true;
            this.stopButton.Click += new System.EventHandler(this.stopButton_Click);
            //
            // bodyLayout
            //
            this.bodyLayout.ColumnCount = 2;
            this.bodyLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 290F));
            this.bodyLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this.bodyLayout.Controls.Add(this.summaryPanel, 0, 0);
            this.bodyLayout.Controls.Add(this.tabControl, 1, 0);
            this.bodyLayout.Dock = System.Windows.Forms.DockStyle.Fill;
            this.bodyLayout.Location = new System.Drawing.Point(0, 66);
            this.bodyLayout.Name = "bodyLayout";
            this.bodyLayout.Padding = new System.Windows.Forms.Padding(9, 9, 9, 6);
            this.bodyLayout.RowCount = 1;
            this.bodyLayout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this.bodyLayout.Size = new System.Drawing.Size(900, 444);
            this.bodyLayout.TabIndex = 1;
            //
            // summaryPanel
            //
            this.summaryPanel.BackColor = System.Drawing.SystemColors.Window;
            this.summaryPanel.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this.summaryPanel.Controls.Add(this.summaryTable);
            this.summaryPanel.Controls.Add(this.summaryCaption);
            this.summaryPanel.Dock = System.Windows.Forms.DockStyle.Fill;
            this.summaryPanel.Margin = new System.Windows.Forms.Padding(3, 3, 9, 3);
            this.summaryPanel.Name = "summaryPanel";
            this.summaryPanel.Padding = new System.Windows.Forms.Padding(14, 12, 14, 12);
            this.summaryPanel.TabIndex = 0;
            //
            // summaryTable
            //
            this.summaryTable.AutoSize = true;
            this.summaryTable.AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowAndShrink;
            this.summaryTable.ColumnCount = 2;
            this.summaryTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this.summaryTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            this.summaryTable.Dock = System.Windows.Forms.DockStyle.Top;
            this.summaryTable.Name = "summaryTable";
            this.summaryTable.TabIndex = 1;
            //
            // summaryCaption
            //
            this.summaryCaption.Dock = System.Windows.Forms.DockStyle.Top;
            this.summaryCaption.Font = new System.Drawing.Font("Microsoft Sans Serif", 9.75F, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.summaryCaption.ForeColor = System.Drawing.SystemColors.GrayText;
            this.summaryCaption.Name = "summaryCaption";
            this.summaryCaption.Size = new System.Drawing.Size(230, 28);
            this.summaryCaption.TabIndex = 0;
            this.summaryCaption.Text = "Nest totals";
            //
            // tabControl
            //
            this.tabControl.Controls.Add(this.drawingsPage);
            this.tabControl.Controls.Add(this.platesPage);
            this.tabControl.Controls.Add(this.timePage);
            this.tabControl.Controls.Add(this.warningsPage);
            this.tabControl.Dock = System.Windows.Forms.DockStyle.Fill;
            this.tabControl.Name = "tabControl";
            this.tabControl.Padding = new System.Drawing.Point(12, 4);
            this.tabControl.SelectedIndex = 0;
            this.tabControl.TabIndex = 1;
            //
            // drawingsPage
            //
            this.drawingsPage.Controls.Add(this.drawingsGrid);
            this.drawingsPage.Name = "drawingsPage";
            this.drawingsPage.TabIndex = 0;
            this.drawingsPage.Text = "Drawings";
            this.drawingsPage.UseVisualStyleBackColor = true;
            //
            // drawingsGrid
            //
            this.drawingsGrid.Dock = System.Windows.Forms.DockStyle.Fill;
            this.drawingsGrid.Name = "drawingsGrid";
            this.drawingsGrid.TabIndex = 0;
            //
            // platesPage
            //
            this.platesPage.Controls.Add(this.platesGrid);
            this.platesPage.Name = "platesPage";
            this.platesPage.TabIndex = 1;
            this.platesPage.Text = "Plates";
            this.platesPage.UseVisualStyleBackColor = true;
            //
            // platesGrid
            //
            this.platesGrid.Dock = System.Windows.Forms.DockStyle.Fill;
            this.platesGrid.Name = "platesGrid";
            this.platesGrid.TabIndex = 0;
            //
            // timePage
            //
            this.timePage.Controls.Add(this.timeGrid);
            this.timePage.Name = "timePage";
            this.timePage.TabIndex = 2;
            this.timePage.Text = "Time";
            this.timePage.UseVisualStyleBackColor = true;
            //
            // timeGrid
            //
            this.timeGrid.Dock = System.Windows.Forms.DockStyle.Fill;
            this.timeGrid.Name = "timeGrid";
            this.timeGrid.TabIndex = 0;
            //
            // warningsPage
            //
            this.warningsPage.Controls.Add(this.warningsBox);
            this.warningsPage.Name = "warningsPage";
            this.warningsPage.Padding = new System.Windows.Forms.Padding(8);
            this.warningsPage.TabIndex = 3;
            this.warningsPage.Text = "Warnings";
            this.warningsPage.UseVisualStyleBackColor = true;
            //
            // warningsBox
            //
            this.warningsBox.BackColor = System.Drawing.SystemColors.Window;
            this.warningsBox.BorderStyle = System.Windows.Forms.BorderStyle.None;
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
            this.bottomPanel1.TabIndex = 2;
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
            this.ClientSize = new System.Drawing.Size(1028, 580);
            this.Controls.Add(this.bodyLayout);
            this.Controls.Add(this.statusPanel);
            this.Controls.Add(this.bottomPanel1);
            this.Font = new System.Drawing.Font("Microsoft Sans Serif", 9.75F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.MinimizeBox = false;
            this.MinimumSize = new System.Drawing.Size(720, 420);
            this.Name = "CostEstimateForm";
            this.ShowIcon = false;
            this.ShowInTaskbar = false;
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "Cost Estimate";
            this.statusPanel.ResumeLayout(false);
            ((System.ComponentModel.ISupportInitialize)(this.statusIcon)).EndInit();
            this.bodyLayout.ResumeLayout(false);
            this.summaryPanel.ResumeLayout(false);
            this.summaryPanel.PerformLayout();
            this.tabControl.ResumeLayout(false);
            this.drawingsPage.ResumeLayout(false);
            ((System.ComponentModel.ISupportInitialize)(this.drawingsGrid)).EndInit();
            this.platesPage.ResumeLayout(false);
            ((System.ComponentModel.ISupportInitialize)(this.platesGrid)).EndInit();
            this.timePage.ResumeLayout(false);
            ((System.ComponentModel.ISupportInitialize)(this.timeGrid)).EndInit();
            this.warningsPage.ResumeLayout(false);
            this.warningsPage.PerformLayout();
            this.bottomPanel1.ResumeLayout(false);
            this.bottomPanel1.PerformLayout();
            this.ResumeLayout(false);

        }

        #endregion

        private System.Windows.Forms.Panel statusPanel;
        private System.Windows.Forms.PictureBox statusIcon;
        private System.Windows.Forms.Label statusLabel;
        private System.Windows.Forms.LinkLabel warningsLink;
        private System.Windows.Forms.Label ratesLabel;
        private System.Windows.Forms.ProgressBar progressBar;
        private System.Windows.Forms.Button stopButton;
        private System.Windows.Forms.TableLayoutPanel bodyLayout;
        private System.Windows.Forms.Panel summaryPanel;
        private System.Windows.Forms.TableLayoutPanel summaryTable;
        private System.Windows.Forms.Label summaryCaption;
        private System.Windows.Forms.TabControl tabControl;
        private System.Windows.Forms.TabPage drawingsPage;
        private System.Windows.Forms.DataGridView drawingsGrid;
        private System.Windows.Forms.TabPage platesPage;
        private System.Windows.Forms.DataGridView platesGrid;
        private System.Windows.Forms.TabPage timePage;
        private System.Windows.Forms.DataGridView timeGrid;
        private System.Windows.Forms.TabPage warningsPage;
        private System.Windows.Forms.TextBox warningsBox;
        private OpenNest.Controls.BottomPanel bottomPanel1;
        private System.Windows.Forms.LinkLabel helpLink;
        private System.Windows.Forms.Button shopRatesButton;
        private System.Windows.Forms.Button copyButton;
        private System.Windows.Forms.Button closeButton;
    }
}
