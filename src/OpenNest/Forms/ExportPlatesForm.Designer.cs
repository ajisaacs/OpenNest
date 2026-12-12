namespace OpenNest.Forms
{
    partial class ExportPlatesForm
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
            this.nameLabel = new System.Windows.Forms.Label();
            this.nameBox = new System.Windows.Forms.TextBox();
            this.typeLabel = new System.Windows.Forms.Label();
            this.typeBox = new System.Windows.Forms.ComboBox();
            this.folderLabel = new System.Windows.Forms.Label();
            this.folderBox = new System.Windows.Forms.TextBox();
            this.browseButton = new System.Windows.Forms.Button();
            this.filesLabel = new System.Windows.Forms.Label();
            this.progressBar = new System.Windows.Forms.ProgressBar();
            this.bottomPanel1 = new OpenNest.Controls.BottomPanel();
            this.exportButton = new System.Windows.Forms.Button();
            this.cancelButton = new System.Windows.Forms.Button();
            this.bottomPanel1.SuspendLayout();
            this.SuspendLayout();
            //
            // nameLabel
            //
            this.nameLabel.AutoSize = true;
            this.nameLabel.Location = new System.Drawing.Point(12, 15);
            this.nameLabel.Name = "nameLabel";
            this.nameLabel.Size = new System.Drawing.Size(65, 15);
            this.nameLabel.Text = "File name:";
            this.nameLabel.TabIndex = 0;
            //
            // nameBox
            //
            this.nameBox.Anchor = ((System.Windows.Forms.AnchorStyles)(System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right));
            this.nameBox.Location = new System.Drawing.Point(90, 12);
            this.nameBox.Name = "nameBox";
            this.nameBox.Size = new System.Drawing.Size(458, 23);
            this.nameBox.TabIndex = 1;
            this.nameBox.TextChanged += new System.EventHandler(this.Option_Changed);
            //
            // typeLabel
            //
            this.typeLabel.AutoSize = true;
            this.typeLabel.Location = new System.Drawing.Point(12, 45);
            this.typeLabel.Name = "typeLabel";
            this.typeLabel.Size = new System.Drawing.Size(65, 15);
            this.typeLabel.Text = "File type:";
            this.typeLabel.TabIndex = 2;
            //
            // typeBox
            //
            this.typeBox.Anchor = ((System.Windows.Forms.AnchorStyles)(System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right));
            this.typeBox.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.typeBox.FormattingEnabled = true;
            this.typeBox.MaxDropDownItems = 12;
            this.typeBox.Location = new System.Drawing.Point(90, 42);
            this.typeBox.Name = "typeBox";
            this.typeBox.Size = new System.Drawing.Size(458, 23);
            this.typeBox.TabIndex = 3;
            this.typeBox.SelectedIndexChanged += new System.EventHandler(this.Option_Changed);
            //
            // folderLabel
            //
            this.folderLabel.AutoSize = true;
            this.folderLabel.Location = new System.Drawing.Point(12, 75);
            this.folderLabel.Name = "folderLabel";
            this.folderLabel.Size = new System.Drawing.Size(65, 15);
            this.folderLabel.Text = "Save in:";
            this.folderLabel.TabIndex = 4;
            //
            // folderBox
            //
            this.folderBox.Anchor = ((System.Windows.Forms.AnchorStyles)(System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right));
            this.folderBox.Location = new System.Drawing.Point(90, 72);
            this.folderBox.Name = "folderBox";
            this.folderBox.Size = new System.Drawing.Size(372, 23);
            this.folderBox.TabIndex = 5;
            this.folderBox.TextChanged += new System.EventHandler(this.Option_Changed);
            //
            // browseButton
            //
            this.browseButton.Anchor = ((System.Windows.Forms.AnchorStyles)(System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right));
            this.browseButton.UseVisualStyleBackColor = true;
            this.browseButton.Location = new System.Drawing.Point(468, 71);
            this.browseButton.Name = "browseButton";
            this.browseButton.Size = new System.Drawing.Size(80, 25);
            this.browseButton.Text = "Browse...";
            this.browseButton.TabIndex = 6;
            this.browseButton.Click += new System.EventHandler(this.browseButton_Click);
            //
            // filesLabel
            //
            this.filesLabel.Anchor = ((System.Windows.Forms.AnchorStyles)(System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right));
            this.filesLabel.AutoEllipsis = true;
            this.filesLabel.UseMnemonic = false;
            this.filesLabel.Location = new System.Drawing.Point(90, 106);
            this.filesLabel.Name = "filesLabel";
            this.filesLabel.Size = new System.Drawing.Size(458, 18);
            this.filesLabel.TabIndex = 7;
            //
            // progressBar
            //
            this.progressBar.Anchor = ((System.Windows.Forms.AnchorStyles)(System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right));
            this.progressBar.Location = new System.Drawing.Point(90, 130);
            this.progressBar.Name = "progressBar";
            this.progressBar.Size = new System.Drawing.Size(458, 14);
            this.progressBar.Visible = false;
            this.progressBar.TabIndex = 8;
            //
            // bottomPanel1
            //
            this.bottomPanel1.Controls.Add(this.exportButton);
            this.bottomPanel1.Controls.Add(this.cancelButton);
            this.bottomPanel1.Dock = System.Windows.Forms.DockStyle.Bottom;
            this.bottomPanel1.Location = new System.Drawing.Point(0, 156);
            this.bottomPanel1.Name = "bottomPanel1";
            this.bottomPanel1.Size = new System.Drawing.Size(560, 50);
            this.bottomPanel1.TabIndex = 9;
            //
            // exportButton
            //
            this.exportButton.Anchor = ((System.Windows.Forms.AnchorStyles)(System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right));
            this.exportButton.UseVisualStyleBackColor = true;
            this.exportButton.Location = new System.Drawing.Point(362, 11);
            this.exportButton.Name = "exportButton";
            this.exportButton.Size = new System.Drawing.Size(90, 28);
            this.exportButton.Text = "Export";
            this.exportButton.TabIndex = 0;
            this.exportButton.Click += new System.EventHandler(this.exportButton_Click);
            //
            // cancelButton
            //
            this.cancelButton.Anchor = ((System.Windows.Forms.AnchorStyles)(System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right));
            this.cancelButton.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            this.cancelButton.UseVisualStyleBackColor = true;
            this.cancelButton.Location = new System.Drawing.Point(458, 11);
            this.cancelButton.Name = "cancelButton";
            this.cancelButton.Size = new System.Drawing.Size(90, 28);
            this.cancelButton.Text = "Cancel";
            this.cancelButton.TabIndex = 1;
            //
            // ExportPlatesForm
            //
            this.AcceptButton = this.exportButton;
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.CancelButton = this.cancelButton;
            this.ClientSize = new System.Drawing.Size(560, 206);
            this.Controls.Add(this.nameLabel);
            this.Controls.Add(this.nameBox);
            this.Controls.Add(this.typeLabel);
            this.Controls.Add(this.typeBox);
            this.Controls.Add(this.folderLabel);
            this.Controls.Add(this.folderBox);
            this.Controls.Add(this.browseButton);
            this.Controls.Add(this.filesLabel);
            this.Controls.Add(this.progressBar);
            this.Controls.Add(this.bottomPanel1);
            this.Font = new System.Drawing.Font("Segoe UI", 9F);
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.Name = "ExportPlatesForm";
            this.ShowIcon = false;
            this.ShowInTaskbar = false;
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "Export All Plates";
            this.bottomPanel1.ResumeLayout(false);
            this.ResumeLayout(false);
            this.PerformLayout();
        }

        #endregion

        private System.Windows.Forms.Label nameLabel;
        private System.Windows.Forms.TextBox nameBox;
        private System.Windows.Forms.Label typeLabel;
        private System.Windows.Forms.ComboBox typeBox;
        private System.Windows.Forms.Label folderLabel;
        private System.Windows.Forms.TextBox folderBox;
        private System.Windows.Forms.Button browseButton;
        private System.Windows.Forms.Label filesLabel;
        private System.Windows.Forms.ProgressBar progressBar;
        private OpenNest.Controls.BottomPanel bottomPanel1;
        private System.Windows.Forms.Button exportButton;
        private System.Windows.Forms.Button cancelButton;
    }
}
