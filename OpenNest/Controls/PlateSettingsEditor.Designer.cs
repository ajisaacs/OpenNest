namespace OpenNest.Controls
{
    partial class PlateSettingsEditor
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

        #region Component Designer generated code

        /// <summary>
        /// Required method for Designer support - do not modify
        /// the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            this.sizeTable = new System.Windows.Forms.TableLayoutPanel();
            this.labelSize = new System.Windows.Forms.Label();
            this.sizeBox = new System.Windows.Forms.TextBox();
            this.labelPartSpacing = new System.Windows.Forms.Label();
            this.partSpacingBox = new OpenNest.Controls.NumericUpDown();
            this.edgeSpacingGroup = new System.Windows.Forms.GroupBox();
            this.edgeSpacingTable = new System.Windows.Forms.TableLayoutPanel();
            this.labelEdgeSpacingLeft = new System.Windows.Forms.Label();
            this.labelEdgeSpacingTop = new System.Windows.Forms.Label();
            this.labelEdgeSpacingRight = new System.Windows.Forms.Label();
            this.labelEdgeSpacingBottom = new System.Windows.Forms.Label();
            this.leftSpacingBox = new OpenNest.Controls.NumericUpDown();
            this.topSpacingBox = new OpenNest.Controls.NumericUpDown();
            this.rightSpacingBox = new OpenNest.Controls.NumericUpDown();
            this.bottomSpacingBox = new OpenNest.Controls.NumericUpDown();
            this.quadrantGroup = new System.Windows.Forms.GroupBox();
            this.quadrantSelect = new OpenNest.Controls.QuadrantSelect();
            this.sizeTable.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.partSpacingBox)).BeginInit();
            this.edgeSpacingGroup.SuspendLayout();
            this.edgeSpacingTable.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.leftSpacingBox)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.topSpacingBox)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.rightSpacingBox)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.bottomSpacingBox)).BeginInit();
            this.quadrantGroup.SuspendLayout();
            this.SuspendLayout();
            //
            // sizeTable
            //
            this.sizeTable.ColumnCount = 2;
            this.sizeTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 104F));
            this.sizeTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this.sizeTable.Controls.Add(this.labelSize, 0, 0);
            this.sizeTable.Controls.Add(this.sizeBox, 1, 0);
            this.sizeTable.Controls.Add(this.labelPartSpacing, 0, 1);
            this.sizeTable.Controls.Add(this.partSpacingBox, 1, 1);
            this.sizeTable.Location = new System.Drawing.Point(0, 0);
            this.sizeTable.Name = "sizeTable";
            this.sizeTable.RowCount = 2;
            this.sizeTable.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 32F));
            this.sizeTable.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 32F));
            this.sizeTable.Size = new System.Drawing.Size(264, 64);
            this.sizeTable.TabIndex = 0;
            //
            // labelSize
            //
            this.labelSize.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this.labelSize.AutoSize = true;
            this.labelSize.Name = "labelSize";
            this.labelSize.TabIndex = 0;
            this.labelSize.Text = "Size :";
            //
            // sizeBox
            //
            this.sizeBox.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right)));
            this.sizeBox.Name = "sizeBox";
            this.sizeBox.Size = new System.Drawing.Size(160, 22);
            this.sizeBox.TabIndex = 1;
            this.sizeBox.TextChanged += new System.EventHandler(this.sizeBox_TextChanged);
            //
            // labelPartSpacing
            //
            this.labelPartSpacing.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this.labelPartSpacing.AutoSize = true;
            this.labelPartSpacing.Name = "labelPartSpacing";
            this.labelPartSpacing.TabIndex = 2;
            this.labelPartSpacing.Text = "Part Spacing :";
            //
            // partSpacingBox
            //
            this.partSpacingBox.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right)));
            this.partSpacingBox.DecimalPlaces = 4;
            this.partSpacingBox.Increment = new decimal(new int[] {
            25,
            0,
            0,
            131072});
            this.partSpacingBox.Maximum = new decimal(new int[] {
            999999,
            0,
            0,
            0});
            this.partSpacingBox.Name = "partSpacingBox";
            this.partSpacingBox.Size = new System.Drawing.Size(160, 22);
            this.partSpacingBox.Suffix = "";
            this.partSpacingBox.TabIndex = 3;
            this.partSpacingBox.ValueChanged += new System.EventHandler(this.spacing_ValueChanged);
            //
            // edgeSpacingGroup
            //
            this.edgeSpacingGroup.Controls.Add(this.edgeSpacingTable);
            this.edgeSpacingGroup.Location = new System.Drawing.Point(0, 70);
            this.edgeSpacingGroup.Name = "edgeSpacingGroup";
            this.edgeSpacingGroup.Padding = new System.Windows.Forms.Padding(6, 4, 6, 6);
            this.edgeSpacingGroup.Size = new System.Drawing.Size(270, 166);
            this.edgeSpacingGroup.TabIndex = 1;
            this.edgeSpacingGroup.TabStop = false;
            this.edgeSpacingGroup.Text = "Edge Spacing";
            //
            // edgeSpacingTable
            //
            this.edgeSpacingTable.ColumnCount = 2;
            this.edgeSpacingTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 100F));
            this.edgeSpacingTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this.edgeSpacingTable.Controls.Add(this.labelEdgeSpacingLeft, 0, 0);
            this.edgeSpacingTable.Controls.Add(this.leftSpacingBox, 1, 0);
            this.edgeSpacingTable.Controls.Add(this.labelEdgeSpacingTop, 0, 1);
            this.edgeSpacingTable.Controls.Add(this.topSpacingBox, 1, 1);
            this.edgeSpacingTable.Controls.Add(this.labelEdgeSpacingRight, 0, 2);
            this.edgeSpacingTable.Controls.Add(this.rightSpacingBox, 1, 2);
            this.edgeSpacingTable.Controls.Add(this.labelEdgeSpacingBottom, 0, 3);
            this.edgeSpacingTable.Controls.Add(this.bottomSpacingBox, 1, 3);
            this.edgeSpacingTable.Dock = System.Windows.Forms.DockStyle.Fill;
            this.edgeSpacingTable.Name = "edgeSpacingTable";
            this.edgeSpacingTable.RowCount = 4;
            this.edgeSpacingTable.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 25F));
            this.edgeSpacingTable.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 25F));
            this.edgeSpacingTable.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 25F));
            this.edgeSpacingTable.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 25F));
            this.edgeSpacingTable.TabIndex = 0;
            //
            // labelEdgeSpacingLeft
            //
            this.labelEdgeSpacingLeft.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this.labelEdgeSpacingLeft.AutoSize = true;
            this.labelEdgeSpacingLeft.Name = "labelEdgeSpacingLeft";
            this.labelEdgeSpacingLeft.TabIndex = 0;
            this.labelEdgeSpacingLeft.Text = "Left :";
            //
            // labelEdgeSpacingTop
            //
            this.labelEdgeSpacingTop.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this.labelEdgeSpacingTop.AutoSize = true;
            this.labelEdgeSpacingTop.Name = "labelEdgeSpacingTop";
            this.labelEdgeSpacingTop.TabIndex = 2;
            this.labelEdgeSpacingTop.Text = "Top :";
            //
            // labelEdgeSpacingRight
            //
            this.labelEdgeSpacingRight.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this.labelEdgeSpacingRight.AutoSize = true;
            this.labelEdgeSpacingRight.Name = "labelEdgeSpacingRight";
            this.labelEdgeSpacingRight.TabIndex = 4;
            this.labelEdgeSpacingRight.Text = "Right :";
            //
            // labelEdgeSpacingBottom
            //
            this.labelEdgeSpacingBottom.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this.labelEdgeSpacingBottom.AutoSize = true;
            this.labelEdgeSpacingBottom.Name = "labelEdgeSpacingBottom";
            this.labelEdgeSpacingBottom.TabIndex = 6;
            this.labelEdgeSpacingBottom.Text = "Bottom :";
            //
            // leftSpacingBox
            //
            this.leftSpacingBox.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right)));
            this.leftSpacingBox.DecimalPlaces = 4;
            this.leftSpacingBox.Increment = new decimal(new int[] {
            25,
            0,
            0,
            131072});
            this.leftSpacingBox.Maximum = new decimal(new int[] {
            999999,
            0,
            0,
            0});
            this.leftSpacingBox.Name = "leftSpacingBox";
            this.leftSpacingBox.Size = new System.Drawing.Size(160, 22);
            this.leftSpacingBox.Suffix = "";
            this.leftSpacingBox.TabIndex = 1;
            this.leftSpacingBox.ValueChanged += new System.EventHandler(this.spacing_ValueChanged);
            //
            // topSpacingBox
            //
            this.topSpacingBox.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right)));
            this.topSpacingBox.DecimalPlaces = 4;
            this.topSpacingBox.Increment = new decimal(new int[] {
            25,
            0,
            0,
            131072});
            this.topSpacingBox.Maximum = new decimal(new int[] {
            999999,
            0,
            0,
            0});
            this.topSpacingBox.Name = "topSpacingBox";
            this.topSpacingBox.Size = new System.Drawing.Size(160, 22);
            this.topSpacingBox.Suffix = "";
            this.topSpacingBox.TabIndex = 3;
            this.topSpacingBox.ValueChanged += new System.EventHandler(this.spacing_ValueChanged);
            //
            // rightSpacingBox
            //
            this.rightSpacingBox.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right)));
            this.rightSpacingBox.DecimalPlaces = 4;
            this.rightSpacingBox.Increment = new decimal(new int[] {
            25,
            0,
            0,
            131072});
            this.rightSpacingBox.Maximum = new decimal(new int[] {
            999999,
            0,
            0,
            0});
            this.rightSpacingBox.Name = "rightSpacingBox";
            this.rightSpacingBox.Size = new System.Drawing.Size(160, 22);
            this.rightSpacingBox.Suffix = "";
            this.rightSpacingBox.TabIndex = 5;
            this.rightSpacingBox.ValueChanged += new System.EventHandler(this.spacing_ValueChanged);
            //
            // bottomSpacingBox
            //
            this.bottomSpacingBox.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right)));
            this.bottomSpacingBox.DecimalPlaces = 4;
            this.bottomSpacingBox.Increment = new decimal(new int[] {
            25,
            0,
            0,
            131072});
            this.bottomSpacingBox.Maximum = new decimal(new int[] {
            999999,
            0,
            0,
            0});
            this.bottomSpacingBox.Name = "bottomSpacingBox";
            this.bottomSpacingBox.Size = new System.Drawing.Size(160, 22);
            this.bottomSpacingBox.Suffix = "";
            this.bottomSpacingBox.TabIndex = 7;
            this.bottomSpacingBox.ValueChanged += new System.EventHandler(this.spacing_ValueChanged);
            //
            // quadrantGroup
            //
            this.quadrantGroup.Anchor = ((System.Windows.Forms.AnchorStyles)((((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom)
            | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.quadrantGroup.Controls.Add(this.quadrantSelect);
            this.quadrantGroup.Location = new System.Drawing.Point(282, 0);
            this.quadrantGroup.Name = "quadrantGroup";
            this.quadrantGroup.Padding = new System.Windows.Forms.Padding(8, 6, 8, 8);
            this.quadrantGroup.Size = new System.Drawing.Size(268, 236);
            this.quadrantGroup.TabIndex = 2;
            this.quadrantGroup.TabStop = false;
            this.quadrantGroup.Text = "Quadrant";
            //
            // quadrantSelect
            //
            this.quadrantSelect.BackColor = System.Drawing.Color.White;
            this.quadrantSelect.Dock = System.Windows.Forms.DockStyle.Fill;
            this.quadrantSelect.Name = "quadrantSelect";
            this.quadrantSelect.Quadrant = 1;
            this.quadrantSelect.TabIndex = 0;
            this.quadrantSelect.Text = "quadrantSelect";
            //
            // PlateSettingsEditor
            //
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.None;
            this.Controls.Add(this.quadrantGroup);
            this.Controls.Add(this.edgeSpacingGroup);
            this.Controls.Add(this.sizeTable);
            this.Name = "PlateSettingsEditor";
            this.Size = new System.Drawing.Size(550, 236);
            this.sizeTable.ResumeLayout(false);
            this.sizeTable.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this.partSpacingBox)).EndInit();
            this.edgeSpacingGroup.ResumeLayout(false);
            this.edgeSpacingTable.ResumeLayout(false);
            this.edgeSpacingTable.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this.leftSpacingBox)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.topSpacingBox)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.rightSpacingBox)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.bottomSpacingBox)).EndInit();
            this.quadrantGroup.ResumeLayout(false);
            this.ResumeLayout(false);

        }

        #endregion

        private System.Windows.Forms.TableLayoutPanel sizeTable;
        private System.Windows.Forms.Label labelSize;
        private System.Windows.Forms.TextBox sizeBox;
        private System.Windows.Forms.Label labelPartSpacing;
        private OpenNest.Controls.NumericUpDown partSpacingBox;
        private System.Windows.Forms.GroupBox edgeSpacingGroup;
        private System.Windows.Forms.TableLayoutPanel edgeSpacingTable;
        private System.Windows.Forms.Label labelEdgeSpacingLeft;
        private System.Windows.Forms.Label labelEdgeSpacingTop;
        private System.Windows.Forms.Label labelEdgeSpacingRight;
        private System.Windows.Forms.Label labelEdgeSpacingBottom;
        private OpenNest.Controls.NumericUpDown leftSpacingBox;
        private OpenNest.Controls.NumericUpDown topSpacingBox;
        private OpenNest.Controls.NumericUpDown rightSpacingBox;
        private OpenNest.Controls.NumericUpDown bottomSpacingBox;
        private System.Windows.Forms.GroupBox quadrantGroup;
        private OpenNest.Controls.QuadrantSelect quadrantSelect;
    }
}
