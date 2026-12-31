namespace OpenNest.Forms
{
    partial class CadConverterForm
    {
        private System.ComponentModel.IContainer components = null;

        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
                components.Dispose();
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        private void InitializeComponent()
        {
            components = new System.ComponentModel.Container();
            mainSplit = new System.Windows.Forms.SplitContainer();
            fileList = new OpenNest.Controls.FileListControl();
            viewTabs = new System.Windows.Forms.TabControl();
            tabPart = new System.Windows.Forms.TabPage();
            cadViewSplit = new System.Windows.Forms.SplitContainer();
            filterPanel = new OpenNest.Controls.FilterPanel();
            entityView1 = new OpenNest.Controls.EntityView();
            detailBar = new System.Windows.Forms.FlowLayoutPanel();
            lblQty = new System.Windows.Forms.Label();
            numQuantity = new System.Windows.Forms.NumericUpDown();
            lblCust = new System.Windows.Forms.Label();
            txtCustomer = new System.Windows.Forms.TextBox();
            lblDimensions = new System.Windows.Forms.Label();
            lblEntityCount = new System.Windows.Forms.Label();
            lblScaleNote = new System.Windows.Forms.Label();
            lblLeftOut = new System.Windows.Forms.Label();
            drawingPanel = new System.Windows.Forms.TableLayoutPanel();
            sizePanel = new System.Windows.Forms.FlowLayoutPanel();
            btnSimplify = new System.Windows.Forms.Button();
            btnSeparate = new System.Windows.Forms.Button();
            btnMakeDrawings = new System.Windows.Forms.Button();
            btnCancelSeparate = new System.Windows.Forms.Button();
            separateGroup = new System.Windows.Forms.FlowLayoutPanel();
            fixDivider = new System.Windows.Forms.Label();
            btnDimension = new System.Windows.Forms.CheckBox();
            btnHoleTable = new System.Windows.Forms.Button();
            btnDimensionCheck = new System.Windows.Forms.Button();
            menuDivider = new System.Windows.Forms.Label();
            btnTools = new System.Windows.Forms.Button();
            btnView = new System.Windows.Forms.Button();
            toolsMenu = new System.Windows.Forms.ContextMenuStrip(components);
            mnuSplit = new System.Windows.Forms.ToolStripMenuItem();
            mnuScale = new System.Windows.Forms.ToolStripMenuItem();
            mnuFlip = new System.Windows.Forms.ToolStripMenuItem();
            mnuTreadSide = new System.Windows.Forms.ToolStripMenuItem();
            mnuTreadUp = new System.Windows.Forms.ToolStripMenuItem();
            mnuTreadDown = new System.Windows.Forms.ToolStripMenuItem();
            mnuTreadNotSet = new System.Windows.Forms.ToolStripMenuItem();
            mnuSimplify = new System.Windows.Forms.ToolStripMenuItem();
            mnuLabelBox = new System.Windows.Forms.ToolStripMenuItem();
            mnuFindLabelBox = new System.Windows.Forms.ToolStripMenuItem();
            mnuTurnLabelBox = new System.Windows.Forms.ToolStripMenuItem();
            mnuLevelLabelBox = new System.Windows.Forms.ToolStripMenuItem();
            mnuRemoveLabelBox = new System.Windows.Forms.ToolStripMenuItem();
            mnuExport = new System.Windows.Forms.ToolStripMenuItem();
            viewMenu = new System.Windows.Forms.ContextMenuStrip(components);
            mnuShowOriginal = new System.Windows.Forms.ToolStripMenuItem();
            mnuShowLabels = new System.Windows.Forms.ToolStripMenuItem();
            mnuShowSymmetry = new System.Windows.Forms.ToolStripMenuItem();
            tabProgram = new System.Windows.Forms.TabPage();
            programEditor = new OpenNest.Controls.ProgramEditorControl();
            bottomPanel1 = new OpenNest.Controls.BottomPanel();
            cancelButton = new System.Windows.Forms.Button();
            acceptButton = new System.Windows.Forms.Button();
            ((System.ComponentModel.ISupportInitialize)mainSplit).BeginInit();
            mainSplit.Panel1.SuspendLayout();
            mainSplit.Panel2.SuspendLayout();
            mainSplit.SuspendLayout();
            viewTabs.SuspendLayout();
            tabPart.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)cadViewSplit).BeginInit();
            cadViewSplit.Panel1.SuspendLayout();
            cadViewSplit.Panel2.SuspendLayout();
            cadViewSplit.SuspendLayout();
            drawingPanel.SuspendLayout();
            sizePanel.SuspendLayout();
            toolsMenu.SuspendLayout();
            viewMenu.SuspendLayout();
            detailBar.SuspendLayout();
            separateGroup.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)numQuantity).BeginInit();
            tabProgram.SuspendLayout();
            bottomPanel1.SuspendLayout();
            SuspendLayout();
            // 
            // mainSplit
            // 
            mainSplit.Dock = System.Windows.Forms.DockStyle.Fill;
            mainSplit.FixedPanel = System.Windows.Forms.FixedPanel.Panel1;
            mainSplit.Location = new System.Drawing.Point(0, 0);
            mainSplit.Name = "mainSplit";
            // 
            // mainSplit.Panel1
            // 
            mainSplit.Panel1.Controls.Add(fileList);
            mainSplit.Panel1.Controls.Add(drawingPanel);
            mainSplit.Panel1MinSize = 200;
            // 
            // mainSplit.Panel2
            // 
            mainSplit.Panel2.Controls.Add(viewTabs);
            mainSplit.Size = new System.Drawing.Size(1024, 670);
            mainSplit.SplitterDistance = 260;
            mainSplit.SplitterWidth = 5;
            mainSplit.TabIndex = 2;
            // 
            // fileList
            // 
            fileList.AllowDrop = true;
            fileList.BackColor = System.Drawing.Color.White;
            fileList.Dock = System.Windows.Forms.DockStyle.Fill;
            fileList.Font = new System.Drawing.Font("Segoe UI", 9F);
            fileList.Location = new System.Drawing.Point(0, 0);
            fileList.Name = "fileList";
            fileList.Size = new System.Drawing.Size(260, 670);
            fileList.TabIndex = 0;
            // 
            // viewTabs
            // 
            viewTabs.Alignment = System.Windows.Forms.TabAlignment.Bottom;
            viewTabs.Controls.Add(tabPart);
            viewTabs.Controls.Add(tabProgram);
            viewTabs.Dock = System.Windows.Forms.DockStyle.Fill;
            viewTabs.Location = new System.Drawing.Point(0, 0);
            viewTabs.Name = "viewTabs";
            viewTabs.SelectedIndex = 0;
            viewTabs.Size = new System.Drawing.Size(759, 670);
            viewTabs.TabIndex = 0;
            // 
            // tabPart
            // 
            tabPart.Controls.Add(cadViewSplit);
            tabPart.Location = new System.Drawing.Point(4, 24);
            tabPart.Name = "tabPart";
            tabPart.Size = new System.Drawing.Size(751, 642);
            tabPart.TabIndex = 0;
            tabPart.Text = "Part";
            tabPart.UseVisualStyleBackColor = true;
            // 
            // cadViewSplit
            // 
            cadViewSplit.Dock = System.Windows.Forms.DockStyle.Fill;
            cadViewSplit.FixedPanel = System.Windows.Forms.FixedPanel.Panel1;
            cadViewSplit.Location = new System.Drawing.Point(0, 0);
            cadViewSplit.Name = "cadViewSplit";
            // 
            // cadViewSplit.Panel1
            // 
            cadViewSplit.Panel1.Controls.Add(filterPanel);
            cadViewSplit.Panel1MinSize = 150;
            // 
            // cadViewSplit.Panel2
            // 
            cadViewSplit.Panel2.Controls.Add(entityView1);
            cadViewSplit.Panel2.Controls.Add(detailBar);
            cadViewSplit.Size = new System.Drawing.Size(751, 642);
            cadViewSplit.SplitterDistance = 200;
            cadViewSplit.SplitterWidth = 5;
            cadViewSplit.TabIndex = 0;
            // 
            // filterPanel
            // 
            filterPanel.AutoScroll = true;
            filterPanel.BackColor = System.Drawing.Color.White;
            filterPanel.Dock = System.Windows.Forms.DockStyle.Fill;
            filterPanel.Location = new System.Drawing.Point(0, 0);
            filterPanel.Name = "filterPanel";
            filterPanel.Size = new System.Drawing.Size(200, 642);
            filterPanel.TabIndex = 0;
            filterPanel.Paint += filterPanel_Paint;
            // 
            // entityView1
            // 
            entityView1.BackColor = System.Drawing.Color.FromArgb(33, 40, 48);
            entityView1.Cursor = System.Windows.Forms.Cursors.Cross;
            entityView1.Dock = System.Windows.Forms.DockStyle.Fill;
            entityView1.IsPickingBendLine = false;
            entityView1.Location = new System.Drawing.Point(0, 0);
            entityView1.Name = "entityView1";
            entityView1.OriginalEntities = null;
            entityView1.PaintOverlay = null;
            entityView1.ShowEntityLabels = false;
            entityView1.SimplifierHighlight = null;
            entityView1.SimplifierPreview = null;
            entityView1.SimplifierToleranceLeft = null;
            entityView1.SimplifierToleranceRight = null;
            entityView1.Size = new System.Drawing.Size(546, 606);
            entityView1.TabIndex = 0;
            // 
            // detailBar
            // 
            detailBar.AutoSize = true;
            detailBar.AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowAndShrink;
            detailBar.BackColor = System.Drawing.Color.FromArgb(245, 245, 245);
            detailBar.Controls.Add(separateGroup);
            detailBar.Controls.Add(btnSimplify);
            detailBar.Controls.Add(fixDivider);
            detailBar.Controls.Add(btnDimension);
            detailBar.Controls.Add(btnHoleTable);
            detailBar.Controls.Add(btnDimensionCheck);
            detailBar.Controls.Add(menuDivider);
            detailBar.Controls.Add(btnTools);
            detailBar.Controls.Add(btnView);
            detailBar.Dock = System.Windows.Forms.DockStyle.Bottom;
            detailBar.Location = new System.Drawing.Point(0, 606);
            detailBar.Name = "detailBar";
            detailBar.Padding = new System.Windows.Forms.Padding(4, 6, 4, 0);
            detailBar.Size = new System.Drawing.Size(546, 36);
            detailBar.TabIndex = 1;
            // 
            // drawingPanel
            // 
            drawingPanel.AutoSize = true;
            drawingPanel.AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowAndShrink;
            drawingPanel.BackColor = System.Drawing.Color.FromArgb(245, 245, 245);
            drawingPanel.ColumnCount = 2;
            drawingPanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            drawingPanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            drawingPanel.Controls.Add(lblQty, 0, 0);
            drawingPanel.Controls.Add(numQuantity, 1, 0);
            drawingPanel.Controls.Add(lblCust, 0, 1);
            drawingPanel.Controls.Add(txtCustomer, 1, 1);
            drawingPanel.Controls.Add(sizePanel, 0, 2);
            drawingPanel.SetColumnSpan(sizePanel, 2);
            drawingPanel.Dock = System.Windows.Forms.DockStyle.Bottom;
            drawingPanel.Name = "drawingPanel";
            drawingPanel.Padding = new System.Windows.Forms.Padding(4, 6, 4, 4);
            drawingPanel.RowCount = 3;
            drawingPanel.RowStyles.Add(new System.Windows.Forms.RowStyle());
            drawingPanel.RowStyles.Add(new System.Windows.Forms.RowStyle());
            drawingPanel.RowStyles.Add(new System.Windows.Forms.RowStyle());
            drawingPanel.TabIndex = 1;
            // 
            // sizePanel
            // 
            sizePanel.AutoSize = true;
            sizePanel.AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowAndShrink;
            sizePanel.Controls.Add(lblDimensions);
            sizePanel.Controls.Add(lblEntityCount);
            sizePanel.Controls.Add(lblScaleNote);
            sizePanel.Controls.Add(lblLeftOut);
            sizePanel.Margin = new System.Windows.Forms.Padding(0);
            sizePanel.Name = "sizePanel";
            sizePanel.TabIndex = 4;
            // 
            // lblQty
            // 
            lblQty.Anchor = System.Windows.Forms.AnchorStyles.Left;
            lblQty.AutoSize = true;
            lblQty.Font = new System.Drawing.Font("Segoe UI", 9F);
            lblQty.Name = "lblQty";
            lblQty.TabIndex = 0;
            lblQty.Text = "Qty";
            // 
            // numQuantity
            // 
            numQuantity.Font = new System.Drawing.Font("Segoe UI", 9F);
            numQuantity.Maximum = new decimal(new int[] { 9999, 0, 0, 0 });
            numQuantity.Minimum = new decimal(new int[] { 0, 0, 0, 0 });
            numQuantity.Name = "numQuantity";
            numQuantity.Size = new System.Drawing.Size(70, 23);
            numQuantity.TabIndex = 1;
            numQuantity.Value = new decimal(new int[] { 1, 0, 0, 0 });
            // 
            // lblCust
            // 
            lblCust.Anchor = System.Windows.Forms.AnchorStyles.Left;
            lblCust.AutoSize = true;
            lblCust.Font = new System.Drawing.Font("Segoe UI", 9F);
            lblCust.Name = "lblCust";
            lblCust.TabIndex = 2;
            lblCust.Text = "Customer";
            // 
            // txtCustomer
            // 
            txtCustomer.Anchor = System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right;
            txtCustomer.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            txtCustomer.Font = new System.Drawing.Font("Segoe UI", 9F);
            txtCustomer.Name = "txtCustomer";
            txtCustomer.Size = new System.Drawing.Size(100, 23);
            txtCustomer.TabIndex = 3;
            // 
            // lblDimensions
            // 
            lblDimensions.AutoSize = true;
            lblDimensions.Font = new System.Drawing.Font("Segoe UI", 9F);
            lblDimensions.ForeColor = System.Drawing.Color.Gray;
            lblDimensions.Margin = new System.Windows.Forms.Padding(3, 3, 8, 3);
            lblDimensions.Name = "lblDimensions";
            lblDimensions.TabIndex = 0;
            // 
            // lblScaleNote
            // 
            lblScaleNote.AutoSize = true;
            lblScaleNote.Margin = new System.Windows.Forms.Padding(4, 3, 0, 3);
            lblScaleNote.Name = "lblScaleNote";
            // 
            // lblLeftOut
            // 
            lblLeftOut.AutoSize = true;
            lblLeftOut.Margin = new System.Windows.Forms.Padding(4, 3, 0, 3);
            lblLeftOut.Name = "lblLeftOut";
            // 
            // lblEntityCount
            // 
            lblEntityCount.AutoSize = true;
            lblEntityCount.Font = new System.Drawing.Font("Segoe UI", 9F);
            lblEntityCount.ForeColor = System.Drawing.Color.Gray;
            lblEntityCount.Margin = new System.Windows.Forms.Padding(3, 3, 8, 3);
            lblEntityCount.Name = "lblEntityCount";
            lblEntityCount.TabIndex = 1;
            // 
            // btnSeparate
            // 
            btnSeparate.AutoSize = true;
            btnSeparate.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            btnSeparate.Font = new System.Drawing.Font("Segoe UI", 9F);
            btnSeparate.Margin = new System.Windows.Forms.Padding(0, 0, 4, 0);
            btnSeparate.Name = "btnSeparate";
            btnSeparate.Size = new System.Drawing.Size(75, 27);
            btnSeparate.TabIndex = 0;
            btnSeparate.Text = "Separate";
            btnSeparate.Click += OnSeparateClicked;
            // 
            // btnMakeDrawings
            // 
            btnMakeDrawings.AutoSize = true;
            btnMakeDrawings.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            btnMakeDrawings.Font = new System.Drawing.Font("Segoe UI", 9F);
            btnMakeDrawings.Margin = new System.Windows.Forms.Padding(0, 0, 4, 0);
            btnMakeDrawings.Name = "btnMakeDrawings";
            btnMakeDrawings.Size = new System.Drawing.Size(75, 27);
            btnMakeDrawings.TabIndex = 1;
            btnMakeDrawings.Text = "Make Drawings";
            btnMakeDrawings.Click += OnMakeDrawingsClicked;
            // 
            // btnCancelSeparate
            // 
            btnCancelSeparate.AutoSize = true;
            btnCancelSeparate.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            btnCancelSeparate.Font = new System.Drawing.Font("Segoe UI", 9F);
            btnCancelSeparate.Margin = new System.Windows.Forms.Padding(0, 0, 4, 0);
            btnCancelSeparate.Name = "btnCancelSeparate";
            btnCancelSeparate.Size = new System.Drawing.Size(75, 27);
            btnCancelSeparate.TabIndex = 2;
            btnCancelSeparate.Text = "Cancel";
            btnCancelSeparate.Click += OnCancelSeparateClicked;
            // 
            // separateGroup
            // 
            separateGroup.AutoSize = true;
            separateGroup.AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowAndShrink;
            separateGroup.Controls.Add(btnSeparate);
            separateGroup.Controls.Add(btnMakeDrawings);
            separateGroup.Controls.Add(btnCancelSeparate);
            separateGroup.Margin = new System.Windows.Forms.Padding(0, 0, 4, 4);
            separateGroup.Name = "separateGroup";
            separateGroup.TabIndex = 1;
            separateGroup.Visible = false;
            separateGroup.WrapContents = false;
            // 
            // btnSimplify
            // 
            btnSimplify.AutoSize = true;
            btnSimplify.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            btnSimplify.Font = new System.Drawing.Font("Segoe UI", 9F);
            btnSimplify.Margin = new System.Windows.Forms.Padding(0, 0, 8, 4);
            btnSimplify.Name = "btnSimplify";
            btnSimplify.Size = new System.Drawing.Size(75, 27);
            btnSimplify.TabIndex = 2;
            btnSimplify.Text = "Simplify";
            btnSimplify.Visible = false;
            btnSimplify.Click += OnSimplifyClick;
            // 
            // fixDivider
            // 
            fixDivider.BackColor = System.Drawing.Color.FromArgb(200, 200, 200);
            fixDivider.Margin = new System.Windows.Forms.Padding(2, 3, 10, 4);
            fixDivider.Name = "fixDivider";
            fixDivider.Size = new System.Drawing.Size(1, 21);
            fixDivider.TabIndex = 3;
            fixDivider.Visible = false;
            // 
            // btnDimension
            // 
            btnDimension.Anchor = System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom;
            btnDimension.Appearance = System.Windows.Forms.Appearance.Button;
            btnDimension.FlatAppearance.CheckedBackColor = System.Drawing.Color.FromArgb(255, 214, 140);
            btnDimension.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            btnDimension.Font = new System.Drawing.Font("Segoe UI", 9F);
            btnDimension.Margin = new System.Windows.Forms.Padding(0, 0, 8, 4);
            btnDimension.Name = "btnDimension";
            btnDimension.Size = new System.Drawing.Size(80, 27);
            btnDimension.TabIndex = 4;
            btnDimension.Text = "Dimension";
            btnDimension.TextAlign = System.Drawing.ContentAlignment.MiddleCenter;
            // 
            // btnHoleTable
            // 
            btnHoleTable.AutoSize = true;
            btnHoleTable.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            btnHoleTable.Font = new System.Drawing.Font("Segoe UI", 9F);
            btnHoleTable.Margin = new System.Windows.Forms.Padding(0, 0, 8, 4);
            btnHoleTable.Name = "btnHoleTable";
            btnHoleTable.Size = new System.Drawing.Size(60, 27);
            btnHoleTable.TabIndex = 5;
            btnHoleTable.Text = "Holes...";
            btnHoleTable.Click += OnHoleTableClick;
            // 
            // btnDimensionCheck
            // 
            btnDimensionCheck.AutoSize = true;
            btnDimensionCheck.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            btnDimensionCheck.Font = new System.Drawing.Font("Segoe UI", 9F);
            btnDimensionCheck.Margin = new System.Windows.Forms.Padding(0, 0, 8, 4);
            btnDimensionCheck.Name = "btnDimensionCheck";
            btnDimensionCheck.Size = new System.Drawing.Size(96, 27);
            btnDimensionCheck.TabIndex = 6;
            btnDimensionCheck.Text = "Check Dims...";
            btnDimensionCheck.Click += OnDimensionCheckClick;
            // 
            // menuDivider
            // 
            menuDivider.BackColor = System.Drawing.Color.FromArgb(200, 200, 200);
            menuDivider.Margin = new System.Windows.Forms.Padding(2, 3, 10, 4);
            menuDivider.Name = "menuDivider";
            menuDivider.Size = new System.Drawing.Size(1, 21);
            menuDivider.TabIndex = 7;
            // 
            // btnTools
            // 
            btnTools.AutoSize = true;
            btnTools.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            btnTools.Font = new System.Drawing.Font("Segoe UI", 9F);
            btnTools.Margin = new System.Windows.Forms.Padding(0, 0, 8, 4);
            btnTools.Name = "btnTools";
            btnTools.Size = new System.Drawing.Size(60, 27);
            btnTools.TabIndex = 8;
            btnTools.Text = "Tools ▾";
            btnTools.Click += OnToolsClicked;
            // 
            // btnView
            // 
            btnView.AutoSize = true;
            btnView.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            btnView.Font = new System.Drawing.Font("Segoe UI", 9F);
            btnView.Margin = new System.Windows.Forms.Padding(0, 0, 8, 4);
            btnView.Name = "btnView";
            btnView.Size = new System.Drawing.Size(60, 27);
            btnView.TabIndex = 9;
            btnView.Text = "View ▾";
            btnView.Click += OnViewClicked;
            // 
            // toolsMenu
            // 
            toolsMenu.Items.AddRange(new System.Windows.Forms.ToolStripItem[] { mnuSplit, mnuScale, mnuFlip, mnuTreadSide, mnuSimplify, new System.Windows.Forms.ToolStripSeparator(), mnuLabelBox, new System.Windows.Forms.ToolStripSeparator(), mnuExport });
            toolsMenu.Name = "toolsMenu";
            toolsMenu.Opening += OnToolsMenuOpening;
            // 
            // mnuSplit
            // 
            mnuSplit.Name = "mnuSplit";
            mnuSplit.Text = "Split...";
            mnuSplit.ToolTipText = "Cut a part too big for your sheets into pieces";
            mnuSplit.Click += OnSplitClicked;
            // 
            // mnuScale
            // 
            mnuScale.Name = "mnuScale";
            mnuScale.Text = "Scale...";
            mnuScale.ToolTipText = "Make the drawing larger or smaller; its dimensions are checked at the new size";
            mnuScale.Click += OnScaleClicked;
            // 
            // mnuFlip
            // 
            mnuFlip.Name = "mnuFlip";
            mnuFlip.Text = "Flip";
            mnuFlip.ToolTipText = "Turn the part over so it is cut bottom side up: up bends become down bends";
            mnuFlip.Click += OnFlipClicked;
            // 
            // mnuTreadSide
            // 
            mnuTreadSide.Name = "mnuTreadSide";
            mnuTreadSide.Text = "Tread Side";
            mnuTreadSide.ToolTipText = "Which side of the part, as shown, the tread is on; Flip swaps it";
            mnuTreadSide.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] { mnuTreadUp, mnuTreadDown, mnuTreadNotSet });
            // 
            // mnuTreadUp
            // 
            mnuTreadUp.Name = "mnuTreadUp";
            mnuTreadUp.Text = "Up";
            mnuTreadUp.Click += OnTreadSideClicked;
            // 
            // mnuTreadDown
            // 
            mnuTreadDown.Name = "mnuTreadDown";
            mnuTreadDown.Text = "Down";
            mnuTreadDown.Click += OnTreadSideClicked;
            // 
            // mnuTreadNotSet
            // 
            mnuTreadNotSet.Name = "mnuTreadNotSet";
            mnuTreadNotSet.Text = "Not Set";
            mnuTreadNotSet.Click += OnTreadSideClicked;
            // 
            // mnuSimplify
            // 
            mnuSimplify.Name = "mnuSimplify";
            mnuSimplify.Text = "Simplify...";
            mnuSimplify.ToolTipText = "Replace runs of short lines with arcs";
            mnuSimplify.Click += OnSimplifyClick;
            // 
            // mnuLabelBox
            // 
            mnuLabelBox.Name = "mnuLabelBox";
            mnuLabelBox.Text = "Label Box";
            mnuLabelBox.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] { mnuFindLabelBox, mnuTurnLabelBox, mnuLevelLabelBox, new System.Windows.Forms.ToolStripSeparator(), mnuRemoveLabelBox });
            // 
            // mnuFindLabelBox
            // 
            mnuFindLabelBox.Name = "mnuFindLabelBox";
            mnuFindLabelBox.Text = "Find Best Location";
            mnuFindLabelBox.ToolTipText = "Put the etched part number on the roomiest flat spot";
            mnuFindLabelBox.Click += OnFindLabelBoxClicked;
            // 
            // mnuTurnLabelBox
            // 
            mnuTurnLabelBox.Name = "mnuTurnLabelBox";
            mnuTurnLabelBox.Text = "Rotate 90°";
            mnuTurnLabelBox.Click += OnTurnLabelBoxClicked;
            // 
            // mnuLevelLabelBox
            // 
            mnuLevelLabelBox.Name = "mnuLevelLabelBox";
            mnuLevelLabelBox.Text = "Make Horizontal";
            mnuLevelLabelBox.Click += OnLevelLabelBoxClicked;
            // 
            // mnuRemoveLabelBox
            // 
            mnuRemoveLabelBox.Name = "mnuRemoveLabelBox";
            mnuRemoveLabelBox.Text = "Remove";
            mnuRemoveLabelBox.Click += OnRemoveLabelBoxClicked;
            // 
            // mnuExport
            // 
            mnuExport.Name = "mnuExport";
            mnuExport.Text = "Export...";
            mnuExport.ToolTipText = "Save the drawing as DXF, DWG or SVG";
            mnuExport.Click += OnExportClick;
            // 
            // viewMenu
            // 
            viewMenu.Items.AddRange(new System.Windows.Forms.ToolStripItem[] { mnuShowOriginal, mnuShowLabels, mnuShowSymmetry });
            viewMenu.Name = "viewMenu";
            // 
            // mnuShowOriginal
            // 
            mnuShowOriginal.Name = "mnuShowOriginal";
            mnuShowOriginal.Text = "Original";
            mnuShowOriginal.CheckOnClick = true;
            mnuShowOriginal.CheckedChanged += OnShowOriginalChanged;
            mnuShowOriginal.ToolTipText = "Show the file as it was read, faded behind the drawing";
            // 
            // mnuShowLabels
            // 
            mnuShowLabels.Name = "mnuShowLabels";
            mnuShowLabels.Text = "Labels";
            mnuShowLabels.CheckOnClick = true;
            mnuShowLabels.CheckedChanged += OnLabelsChanged;
            mnuShowLabels.ToolTipText = "Number each entity";
            // 
            // mnuShowSymmetry
            // 
            mnuShowSymmetry.Name = "mnuShowSymmetry";
            mnuShowSymmetry.Text = "Symmetry";
            mnuShowSymmetry.CheckOnClick = true;
            mnuShowSymmetry.CheckedChanged += OnShowSymmetryChanged;
            mnuShowSymmetry.ToolTipText = "Check the part for symmetry and show its lines of symmetry";
            // 
            // tabProgram
            // 
            tabProgram.Controls.Add(programEditor);
            tabProgram.Location = new System.Drawing.Point(4, 24);
            tabProgram.Name = "tabProgram";
            tabProgram.Size = new System.Drawing.Size(751, 642);
            tabProgram.TabIndex = 1;
            tabProgram.Text = "Program";
            tabProgram.UseVisualStyleBackColor = true;
            // 
            // programEditor
            // 
            programEditor.Dock = System.Windows.Forms.DockStyle.Fill;
            programEditor.Location = new System.Drawing.Point(0, 0);
            programEditor.Name = "programEditor";
            programEditor.Size = new System.Drawing.Size(751, 642);
            programEditor.TabIndex = 0;
            // 
            // bottomPanel1
            // 
            bottomPanel1.Controls.Add(cancelButton);
            bottomPanel1.Controls.Add(acceptButton);
            bottomPanel1.Dock = System.Windows.Forms.DockStyle.Bottom;
            bottomPanel1.Location = new System.Drawing.Point(0, 670);
            bottomPanel1.Name = "bottomPanel1";
            bottomPanel1.Size = new System.Drawing.Size(1024, 50);
            bottomPanel1.TabIndex = 3;
            // 
            // cancelButton
            // 
            cancelButton.Anchor = System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right;
            cancelButton.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            cancelButton.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            cancelButton.Font = new System.Drawing.Font("Segoe UI", 9F);
            cancelButton.Location = new System.Drawing.Point(922, 10);
            cancelButton.Name = "cancelButton";
            cancelButton.Size = new System.Drawing.Size(90, 28);
            cancelButton.TabIndex = 0;
            cancelButton.Text = "Cancel";
            // 
            // acceptButton
            // 
            acceptButton.Anchor = System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right;
            acceptButton.DialogResult = System.Windows.Forms.DialogResult.OK;
            acceptButton.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            acceptButton.Font = new System.Drawing.Font("Segoe UI", 9F);
            acceptButton.Location = new System.Drawing.Point(826, 10);
            acceptButton.Name = "acceptButton";
            acceptButton.Size = new System.Drawing.Size(90, 28);
            acceptButton.TabIndex = 1;
            acceptButton.Text = "Accept";
            // 
            // CadConverterForm
            // 
            AllowDrop = true;
            AutoScaleMode = System.Windows.Forms.AutoScaleMode.None;
            ClientSize = new System.Drawing.Size(1024, 720);
            Controls.Add(mainSplit);
            Controls.Add(bottomPanel1);
            Font = new System.Drawing.Font("Segoe UI", 9F);
            MinimizeBox = false;
            Name = "CadConverterForm";
            ShowIcon = false;
            ShowInTaskbar = false;
            StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            Text = "CAD Converter";
            WindowState = System.Windows.Forms.FormWindowState.Maximized;
            mainSplit.Panel1.ResumeLayout(false);
            mainSplit.Panel2.ResumeLayout(false);
            ((System.ComponentModel.ISupportInitialize)mainSplit).EndInit();
            mainSplit.ResumeLayout(false);
            viewTabs.ResumeLayout(false);
            tabPart.ResumeLayout(false);
            cadViewSplit.Panel1.ResumeLayout(false);
            cadViewSplit.Panel2.ResumeLayout(false);
            ((System.ComponentModel.ISupportInitialize)cadViewSplit).EndInit();
            cadViewSplit.ResumeLayout(false);
            separateGroup.ResumeLayout(false);
            separateGroup.PerformLayout();
            sizePanel.ResumeLayout(false);
            sizePanel.PerformLayout();
            drawingPanel.ResumeLayout(false);
            drawingPanel.PerformLayout();
            toolsMenu.ResumeLayout(false);
            viewMenu.ResumeLayout(false);
            detailBar.ResumeLayout(false);
            detailBar.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)numQuantity).EndInit();
            tabProgram.ResumeLayout(false);
            bottomPanel1.ResumeLayout(false);
            ResumeLayout(false);
        }

        #endregion

        private System.Windows.Forms.SplitContainer mainSplit;
        private System.Windows.Forms.SplitContainer cadViewSplit;
        private Controls.FileListControl fileList;
        private Controls.FilterPanel filterPanel;
        private Controls.EntityView entityView1;
        private System.Windows.Forms.FlowLayoutPanel detailBar;
        private System.Windows.Forms.Label lblDimensions;
        private System.Windows.Forms.Label lblEntityCount;
        private System.Windows.Forms.Label lblScaleNote;
        private System.Windows.Forms.Label lblLeftOut;
        private System.Windows.Forms.NumericUpDown numQuantity;
        private System.Windows.Forms.TextBox txtCustomer;
        private System.Windows.Forms.TableLayoutPanel drawingPanel;
        private System.Windows.Forms.FlowLayoutPanel sizePanel;
        private System.Windows.Forms.Button btnSeparate;
        private System.Windows.Forms.Button btnMakeDrawings;
        private System.Windows.Forms.Button btnCancelSeparate;
        private System.Windows.Forms.FlowLayoutPanel separateGroup;
        private System.Windows.Forms.Button btnSimplify;
        private System.Windows.Forms.Label fixDivider;
        private System.Windows.Forms.CheckBox btnDimension;
        private System.Windows.Forms.Button btnHoleTable;
        private System.Windows.Forms.Button btnDimensionCheck;
        private System.Windows.Forms.Label menuDivider;
        private System.Windows.Forms.Button btnTools;
        private System.Windows.Forms.Button btnView;
        private System.Windows.Forms.ContextMenuStrip toolsMenu;
        private System.Windows.Forms.ToolStripMenuItem mnuSplit;
        private System.Windows.Forms.ToolStripMenuItem mnuScale;
        private System.Windows.Forms.ToolStripMenuItem mnuFlip;
        private System.Windows.Forms.ToolStripMenuItem mnuTreadSide;
        private System.Windows.Forms.ToolStripMenuItem mnuTreadUp;
        private System.Windows.Forms.ToolStripMenuItem mnuTreadDown;
        private System.Windows.Forms.ToolStripMenuItem mnuTreadNotSet;
        private System.Windows.Forms.ToolStripMenuItem mnuSimplify;
        private System.Windows.Forms.ToolStripMenuItem mnuLabelBox;
        private System.Windows.Forms.ToolStripMenuItem mnuFindLabelBox;
        private System.Windows.Forms.ToolStripMenuItem mnuTurnLabelBox;
        private System.Windows.Forms.ToolStripMenuItem mnuLevelLabelBox;
        private System.Windows.Forms.ToolStripMenuItem mnuRemoveLabelBox;
        private System.Windows.Forms.ToolStripMenuItem mnuExport;
        private System.Windows.Forms.ContextMenuStrip viewMenu;
        private System.Windows.Forms.ToolStripMenuItem mnuShowOriginal;
        private System.Windows.Forms.ToolStripMenuItem mnuShowLabels;
        private System.Windows.Forms.ToolStripMenuItem mnuShowSymmetry;
        private System.Windows.Forms.Label lblQty;
        private System.Windows.Forms.Label lblCust;
        private Controls.BottomPanel bottomPanel1;
        private System.Windows.Forms.Button acceptButton;
        private System.Windows.Forms.Button cancelButton;
        private System.Windows.Forms.TabControl viewTabs;
        private System.Windows.Forms.TabPage tabPart;
        private System.Windows.Forms.TabPage tabProgram;
        private Controls.ProgramEditorControl programEditor;
    }
}
