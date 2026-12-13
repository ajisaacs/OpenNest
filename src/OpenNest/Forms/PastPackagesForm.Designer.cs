namespace OpenNest.Forms
{
    partial class PastPackagesForm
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
            searchTimer = new System.Windows.Forms.Timer(components);
            layoutTable = new System.Windows.Forms.TableLayoutPanel();
            findTable = new System.Windows.Forms.TableLayoutPanel();
            findLabel = new System.Windows.Forms.Label();
            findBox = new System.Windows.Forms.TextBox();
            split = new System.Windows.Forms.SplitContainer();
            packagesListView = new System.Windows.Forms.ListView();
            partsListView = new System.Windows.Forms.ListView();
            exportedColumn = new System.Windows.Forms.ColumnHeader();
            packageColumn = new System.Windows.Forms.ColumnHeader();
            partCountColumn = new System.Windows.Forms.ColumnHeader();
            shownColumn = new System.Windows.Forms.ColumnHeader();
            exportedByColumn = new System.Windows.Forms.ColumnHeader();
            partNameColumn = new System.Windows.Forms.ColumnHeader();
            originalNameColumn = new System.Windows.Forms.ColumnHeader();
            customerColumn = new System.Windows.Forms.ColumnHeader();
            nestsColumn = new System.Windows.Forms.ColumnHeader();
            materialColumn = new System.Windows.Forms.ColumnHeader();
            thicknessColumn = new System.Windows.Forms.ColumnHeader();
            quantityColumn = new System.Windows.Forms.ColumnHeader();
            bottomTable = new System.Windows.Forms.TableLayoutPanel();
            statusLabel = new System.Windows.Forms.Label();
            saveButton = new System.Windows.Forms.Button();
            closeButton = new System.Windows.Forms.Button();
            ((System.ComponentModel.ISupportInitialize)split).BeginInit();
            split.Panel1.SuspendLayout();
            split.Panel2.SuspendLayout();
            split.SuspendLayout();
            layoutTable.SuspendLayout();
            findTable.SuspendLayout();
            bottomTable.SuspendLayout();
            SuspendLayout();
            //
            // searchTimer
            //
            searchTimer.Interval = 300;
            searchTimer.Tick += SearchTimer_Tick;
            //
            // layoutTable
            //
            layoutTable.ColumnCount = 1;
            layoutTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            layoutTable.Controls.Add(findTable, 0, 0);
            layoutTable.Controls.Add(split, 0, 1);
            layoutTable.Controls.Add(bottomTable, 0, 2);
            layoutTable.Dock = System.Windows.Forms.DockStyle.Fill;
            layoutTable.Name = "layoutTable";
            layoutTable.Padding = new System.Windows.Forms.Padding(8);
            layoutTable.RowCount = 3;
            layoutTable.RowStyles.Add(new System.Windows.Forms.RowStyle());
            layoutTable.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
            layoutTable.RowStyles.Add(new System.Windows.Forms.RowStyle());
            layoutTable.Size = new System.Drawing.Size(944, 541);
            layoutTable.TabIndex = 0;
            //
            // findTable
            //
            findTable.AutoSize = true;
            findTable.ColumnCount = 2;
            findTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            findTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            findTable.Controls.Add(findLabel, 0, 0);
            findTable.Controls.Add(findBox, 1, 0);
            findTable.Dock = System.Windows.Forms.DockStyle.Fill;
            findTable.Margin = new System.Windows.Forms.Padding(0, 0, 0, 6);
            findTable.Name = "findTable";
            findTable.RowCount = 1;
            findTable.RowStyles.Add(new System.Windows.Forms.RowStyle());
            findTable.TabIndex = 0;
            //
            // findLabel
            //
            findLabel.Anchor = System.Windows.Forms.AnchorStyles.Left;
            findLabel.AutoSize = true;
            findLabel.Margin = new System.Windows.Forms.Padding(0, 0, 6, 0);
            findLabel.Name = "findLabel";
            findLabel.TabIndex = 0;
            findLabel.Text = "&Find:";
            //
            // findBox
            //
            findBox.Dock = System.Windows.Forms.DockStyle.Fill;
            findBox.Margin = new System.Windows.Forms.Padding(0);
            findBox.MaxLength = 200;
            findBox.Name = "findBox";
            findBox.PlaceholderText = "Package or original part name, customer or nest";
            findBox.TabIndex = 1;
            findBox.TextChanged += FindBox_TextChanged;
            //
            // split
            //
            split.Dock = System.Windows.Forms.DockStyle.Fill;
            split.Margin = new System.Windows.Forms.Padding(0);
            split.Name = "split";
            split.Orientation = System.Windows.Forms.Orientation.Horizontal;
            split.Panel1.Controls.Add(packagesListView);
            split.Panel2.Controls.Add(partsListView);
            split.Size = new System.Drawing.Size(928, 440);
            split.SplitterDistance = 170;
            split.SplitterWidth = 6;
            split.TabIndex = 1;
            //
            // packagesListView
            //
            packagesListView.Columns.AddRange(new System.Windows.Forms.ColumnHeader[] { exportedColumn, packageColumn, partCountColumn, shownColumn, exportedByColumn });
            packagesListView.Dock = System.Windows.Forms.DockStyle.Fill;
            packagesListView.FullRowSelect = true;
            packagesListView.HideSelection = false;
            packagesListView.MultiSelect = false;
            packagesListView.Name = "packagesListView";
            packagesListView.ShowItemToolTips = true;
            packagesListView.TabIndex = 0;
            packagesListView.UseCompatibleStateImageBehavior = false;
            packagesListView.View = System.Windows.Forms.View.Details;
            packagesListView.SelectedIndexChanged += PackagesListView_SelectedIndexChanged;
            //
            // exportedColumn
            //
            exportedColumn.Text = "Exported";
            exportedColumn.Width = 140;
            //
            // packageColumn
            //
            packageColumn.Text = "Package";
            packageColumn.Width = 170;
            //
            // partCountColumn
            //
            partCountColumn.Text = "Parts";
            partCountColumn.Width = 60;
            //
            // shownColumn
            //
            shownColumn.Text = "Customer shown";
            shownColumn.Width = 160;
            //
            // exportedByColumn
            //
            exportedByColumn.Text = "Exported by";
            exportedByColumn.Width = 140;
            //
            // partsListView
            //
            partsListView.Columns.AddRange(new System.Windows.Forms.ColumnHeader[] { partNameColumn, originalNameColumn, customerColumn, nestsColumn, materialColumn, thicknessColumn, quantityColumn });
            partsListView.Dock = System.Windows.Forms.DockStyle.Fill;
            partsListView.FullRowSelect = true;
            partsListView.HideSelection = false;
            partsListView.MultiSelect = true;
            partsListView.Name = "partsListView";
            partsListView.ShowItemToolTips = true;
            partsListView.TabIndex = 0;
            partsListView.UseCompatibleStateImageBehavior = false;
            partsListView.View = System.Windows.Forms.View.Details;
            partsListView.KeyDown += PartsListView_KeyDown;
            //
            // partNameColumn
            //
            partNameColumn.Text = "Package name";
            partNameColumn.Width = 120;
            //
            // originalNameColumn
            //
            originalNameColumn.Text = "Original name";
            originalNameColumn.Width = 210;
            //
            // customerColumn
            //
            customerColumn.Text = "Customer";
            customerColumn.Width = 130;
            //
            // nestsColumn
            //
            nestsColumn.Text = "Nests";
            nestsColumn.Width = 130;
            //
            // materialColumn
            //
            materialColumn.Text = "Material";
            materialColumn.Width = 130;
            //
            // thicknessColumn
            //
            thicknessColumn.Text = "Thickness";
            thicknessColumn.Width = 110;
            //
            // quantityColumn
            //
            quantityColumn.Text = "Qty";
            quantityColumn.Width = 50;
            //
            // bottomTable
            //
            bottomTable.AutoSize = true;
            bottomTable.ColumnCount = 3;
            bottomTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            bottomTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            bottomTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            bottomTable.Controls.Add(statusLabel, 0, 0);
            bottomTable.Controls.Add(saveButton, 1, 0);
            bottomTable.Controls.Add(closeButton, 2, 0);
            bottomTable.Dock = System.Windows.Forms.DockStyle.Fill;
            bottomTable.Margin = new System.Windows.Forms.Padding(0, 8, 0, 0);
            bottomTable.Name = "bottomTable";
            bottomTable.RowCount = 1;
            bottomTable.RowStyles.Add(new System.Windows.Forms.RowStyle());
            bottomTable.TabIndex = 2;
            //
            // statusLabel
            //
            statusLabel.AutoEllipsis = true;
            statusLabel.Dock = System.Windows.Forms.DockStyle.Fill;
            statusLabel.ForeColor = System.Drawing.SystemColors.GrayText;
            statusLabel.Name = "statusLabel";
            statusLabel.TabIndex = 0;
            statusLabel.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            //
            // saveButton
            //
            saveButton.AutoSize = true;
            saveButton.Enabled = false;
            saveButton.MinimumSize = new System.Drawing.Size(93, 29);
            saveButton.Name = "saveButton";
            saveButton.TabIndex = 1;
            saveButton.Text = "&Save Name List...";
            saveButton.UseVisualStyleBackColor = true;
            saveButton.Click += SaveButton_Click;
            //
            // closeButton
            //
            closeButton.AutoSize = true;
            closeButton.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            closeButton.MinimumSize = new System.Drawing.Size(93, 29);
            closeButton.Name = "closeButton";
            closeButton.TabIndex = 2;
            closeButton.Text = "Close";
            closeButton.UseVisualStyleBackColor = true;
            closeButton.Click += CloseButton_Click;
            //
            // PastPackagesForm
            //
            AutoScaleDimensions = new System.Drawing.SizeF(7F, 17F);
            AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            CancelButton = closeButton;
            ClientSize = new System.Drawing.Size(944, 541);
            Controls.Add(layoutTable);
            Font = new System.Drawing.Font("Segoe UI", 9.75F);
            MinimizeBox = false;
            MinimumSize = new System.Drawing.Size(640, 400);
            Name = "PastPackagesForm";
            ShowIcon = false;
            ShowInTaskbar = false;
            StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            Text = "Past Packages";
            bottomTable.ResumeLayout(false);
            bottomTable.PerformLayout();
            findTable.ResumeLayout(false);
            findTable.PerformLayout();
            split.Panel1.ResumeLayout(false);
            split.Panel2.ResumeLayout(false);
            ((System.ComponentModel.ISupportInitialize)split).EndInit();
            split.ResumeLayout(false);
            layoutTable.ResumeLayout(false);
            layoutTable.PerformLayout();
            ResumeLayout(false);
        }

        #endregion

        private System.Windows.Forms.ToolTip toolTip;
        private System.Windows.Forms.Timer searchTimer;
        private System.Windows.Forms.TableLayoutPanel layoutTable;
        private System.Windows.Forms.TableLayoutPanel findTable;
        private System.Windows.Forms.Label findLabel;
        private System.Windows.Forms.TextBox findBox;
        private System.Windows.Forms.SplitContainer split;
        private System.Windows.Forms.ListView packagesListView;
        private System.Windows.Forms.ListView partsListView;
        private System.Windows.Forms.ColumnHeader exportedColumn;
        private System.Windows.Forms.ColumnHeader packageColumn;
        private System.Windows.Forms.ColumnHeader partCountColumn;
        private System.Windows.Forms.ColumnHeader shownColumn;
        private System.Windows.Forms.ColumnHeader exportedByColumn;
        private System.Windows.Forms.ColumnHeader partNameColumn;
        private System.Windows.Forms.ColumnHeader originalNameColumn;
        private System.Windows.Forms.ColumnHeader customerColumn;
        private System.Windows.Forms.ColumnHeader nestsColumn;
        private System.Windows.Forms.ColumnHeader materialColumn;
        private System.Windows.Forms.ColumnHeader thicknessColumn;
        private System.Windows.Forms.ColumnHeader quantityColumn;
        private System.Windows.Forms.TableLayoutPanel bottomTable;
        private System.Windows.Forms.Label statusLabel;
        private System.Windows.Forms.Button saveButton;
        private System.Windows.Forms.Button closeButton;
    }
}
