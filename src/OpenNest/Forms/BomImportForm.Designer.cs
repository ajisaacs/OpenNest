namespace OpenNest.Forms
{
    partial class BomImportForm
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
            System.Windows.Forms.DataGridViewCellStyle thicknessCellStyle = new System.Windows.Forms.DataGridViewCellStyle();
            System.Windows.Forms.DataGridViewCellStyle qtyCellStyle = new System.Windows.Forms.DataGridViewCellStyle();
            System.Windows.Forms.DataGridViewCellStyle groupNumberStyle = new System.Windows.Forms.DataGridViewCellStyle();
            System.Windows.Forms.DataGridViewCellStyle groupCountStyle = new System.Windows.Forms.DataGridViewCellStyle();
            tblSource = new System.Windows.Forms.TableLayoutPanel();
            lblBomFile = new System.Windows.Forms.Label();
            txtBomFile = new System.Windows.Forms.TextBox();
            btnBrowseBom = new System.Windows.Forms.Button();
            lblDxfFolder = new System.Windows.Forms.Label();
            txtDxfFolder = new System.Windows.Forms.TextBox();
            btnBrowseDxf = new System.Windows.Forms.Button();
            lblJobName = new System.Windows.Forms.Label();
            pnlJob = new System.Windows.Forms.FlowLayoutPanel();
            txtJobName = new System.Windows.Forms.TextBox();
            lblNestNames = new System.Windows.Forms.Label();
            split = new System.Windows.Forms.SplitContainer();
            dgvParts = new System.Windows.Forms.DataGridView();
            colItemNum = new System.Windows.Forms.DataGridViewTextBoxColumn();
            colFileName = new System.Windows.Forms.DataGridViewTextBoxColumn();
            colDescription = new System.Windows.Forms.DataGridViewTextBoxColumn();
            colMaterial = new System.Windows.Forms.DataGridViewTextBoxColumn();
            colThickness = new System.Windows.Forms.DataGridViewTextBoxColumn();
            colQty = new System.Windows.Forms.DataGridViewTextBoxColumn();
            colStatus = new System.Windows.Forms.DataGridViewTextBoxColumn();
            partsMenu = new System.Windows.Forms.ContextMenuStrip(components);
            mnuSetMaterial = new System.Windows.Forms.ToolStripMenuItem();
            mnuSetGrade = new System.Windows.Forms.ToolStripMenuItem();
            mnuSetThickness = new System.Windows.Forms.ToolStripMenuItem();
            mnuPartsSeparator = new System.Windows.Forms.ToolStripSeparator();
            mnuChooseDrawing = new System.Windows.Forms.ToolStripMenuItem();
            mnuRemoveRows = new System.Windows.Forms.ToolStripMenuItem();
            lblEmpty = new System.Windows.Forms.Label();
            pnlPartsHeader = new System.Windows.Forms.Panel();
            lblPartsHint = new System.Windows.Forms.Label();
            lblParts = new System.Windows.Forms.Label();
            dgvGroups = new System.Windows.Forms.DataGridView();
            colGroupMaterial = new System.Windows.Forms.DataGridViewTextBoxColumn();
            colGroupThickness = new System.Windows.Forms.DataGridViewTextBoxColumn();
            colGroupParts = new System.Windows.Forms.DataGridViewTextBoxColumn();
            colGroupQty = new System.Windows.Forms.DataGridViewTextBoxColumn();
            colPlateSizes = new System.Windows.Forms.DataGridViewTextBoxColumn();
            colPartSpacing = new System.Windows.Forms.DataGridViewTextBoxColumn();
            colEdgeLeft = new System.Windows.Forms.DataGridViewTextBoxColumn();
            colEdgeBottom = new System.Windows.Forms.DataGridViewTextBoxColumn();
            colEdgeRight = new System.Windows.Forms.DataGridViewTextBoxColumn();
            colEdgeTop = new System.Windows.Forms.DataGridViewTextBoxColumn();
            pnlNestsHeader = new System.Windows.Forms.Panel();
            lblNestsHint = new System.Windows.Forms.Label();
            lblNests = new System.Windows.Forms.Label();
            pnlBottom = new System.Windows.Forms.Panel();
            lblSummary = new System.Windows.Forms.Label();
            chkNestAfter = new System.Windows.Forms.CheckBox();
            btnCreateNests = new System.Windows.Forms.Button();
            pnlButtonGap = new System.Windows.Forms.Panel();
            btnClose = new System.Windows.Forms.Button();
            tblSource.SuspendLayout();
            pnlJob.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)split).BeginInit();
            split.Panel1.SuspendLayout();
            split.Panel2.SuspendLayout();
            split.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)dgvParts).BeginInit();
            partsMenu.SuspendLayout();
            pnlPartsHeader.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)dgvGroups).BeginInit();
            pnlNestsHeader.SuspendLayout();
            pnlBottom.SuspendLayout();
            SuspendLayout();
            //
            // tblSource
            //
            tblSource.AutoSize = true;
            tblSource.ColumnCount = 3;
            tblSource.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            tblSource.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            tblSource.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            tblSource.Controls.Add(lblBomFile, 0, 0);
            tblSource.Controls.Add(txtBomFile, 1, 0);
            tblSource.Controls.Add(btnBrowseBom, 2, 0);
            tblSource.Controls.Add(lblDxfFolder, 0, 1);
            tblSource.Controls.Add(txtDxfFolder, 1, 1);
            tblSource.Controls.Add(btnBrowseDxf, 2, 1);
            tblSource.Controls.Add(lblJobName, 0, 2);
            tblSource.Controls.Add(pnlJob, 1, 2);
            tblSource.Dock = System.Windows.Forms.DockStyle.Top;
            tblSource.Location = new System.Drawing.Point(0, 0);
            tblSource.Name = "tblSource";
            tblSource.Padding = new System.Windows.Forms.Padding(9, 9, 9, 6);
            tblSource.RowCount = 3;
            tblSource.RowStyles.Add(new System.Windows.Forms.RowStyle());
            tblSource.RowStyles.Add(new System.Windows.Forms.RowStyle());
            tblSource.RowStyles.Add(new System.Windows.Forms.RowStyle());
            tblSource.Size = new System.Drawing.Size(984, 108);
            tblSource.TabIndex = 0;
            //
            // lblBomFile
            //
            lblBomFile.Anchor = System.Windows.Forms.AnchorStyles.Left;
            lblBomFile.AutoSize = true;
            lblBomFile.Location = new System.Drawing.Point(12, 17);
            lblBomFile.Name = "lblBomFile";
            lblBomFile.Size = new System.Drawing.Size(58, 15);
            lblBomFile.TabIndex = 0;
            lblBomFile.Text = "&BOM file:";
            //
            // txtBomFile
            //
            txtBomFile.Anchor = System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right;
            txtBomFile.Location = new System.Drawing.Point(110, 13);
            txtBomFile.Name = "txtBomFile";
            txtBomFile.PlaceholderText = "A BOM or a package's part list (.xlsx); browse, paste a path or drop the file here";
            txtBomFile.Size = new System.Drawing.Size(770, 23);
            txtBomFile.TabIndex = 1;
            txtBomFile.KeyDown += CommitBox_KeyDown;
            txtBomFile.Validated += BomFile_Validated;
            //
            // btnBrowseBom
            //
            btnBrowseBom.Location = new System.Drawing.Point(886, 12);
            btnBrowseBom.Margin = new System.Windows.Forms.Padding(3, 3, 0, 3);
            btnBrowseBom.Name = "btnBrowseBom";
            btnBrowseBom.Size = new System.Drawing.Size(86, 25);
            btnBrowseBom.TabIndex = 2;
            btnBrowseBom.Text = "Browse...";
            btnBrowseBom.Click += BrowseBom_Click;
            //
            // lblDxfFolder
            //
            lblDxfFolder.Anchor = System.Windows.Forms.AnchorStyles.Left;
            lblDxfFolder.AutoSize = true;
            lblDxfFolder.Location = new System.Drawing.Point(12, 48);
            lblDxfFolder.Name = "lblDxfFolder";
            lblDxfFolder.Size = new System.Drawing.Size(92, 15);
            lblDxfFolder.TabIndex = 3;
            lblDxfFolder.Text = "&Drawings folder:";
            //
            // txtDxfFolder
            //
            txtDxfFolder.Anchor = System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right;
            txtDxfFolder.Location = new System.Drawing.Point(110, 44);
            txtDxfFolder.Name = "txtDxfFolder";
            txtDxfFolder.PlaceholderText = "The folder with the BOM's .dxf or .dwg files; the BOM's own folder unless you choose another";
            txtDxfFolder.Size = new System.Drawing.Size(770, 23);
            txtDxfFolder.TabIndex = 4;
            txtDxfFolder.KeyDown += CommitBox_KeyDown;
            txtDxfFolder.Validated += DxfFolder_Validated;
            //
            // btnBrowseDxf
            //
            btnBrowseDxf.Location = new System.Drawing.Point(886, 43);
            btnBrowseDxf.Margin = new System.Windows.Forms.Padding(3, 3, 0, 3);
            btnBrowseDxf.Name = "btnBrowseDxf";
            btnBrowseDxf.Size = new System.Drawing.Size(86, 25);
            btnBrowseDxf.TabIndex = 5;
            btnBrowseDxf.Text = "Browse...";
            btnBrowseDxf.Click += BrowseDxf_Click;
            //
            // lblJobName
            //
            lblJobName.Anchor = System.Windows.Forms.AnchorStyles.Left;
            lblJobName.AutoSize = true;
            lblJobName.Location = new System.Drawing.Point(12, 79);
            lblJobName.Name = "lblJobName";
            lblJobName.Size = new System.Drawing.Size(61, 15);
            lblJobName.TabIndex = 6;
            lblJobName.Text = "&Job name:";
            //
            // pnlJob
            //
            pnlJob.AutoSize = true;
            tblSource.SetColumnSpan(pnlJob, 2);
            pnlJob.Controls.Add(txtJobName);
            pnlJob.Controls.Add(lblNestNames);
            pnlJob.Location = new System.Drawing.Point(107, 73);
            pnlJob.Margin = new System.Windows.Forms.Padding(0);
            pnlJob.Name = "pnlJob";
            pnlJob.Size = new System.Drawing.Size(600, 29);
            pnlJob.TabIndex = 7;
            pnlJob.WrapContents = false;
            //
            // txtJobName
            //
            txtJobName.Location = new System.Drawing.Point(3, 3);
            txtJobName.Name = "txtJobName";
            txtJobName.Size = new System.Drawing.Size(280, 23);
            txtJobName.TabIndex = 0;
            txtJobName.TextChanged += JobName_TextChanged;
            //
            // lblNestNames
            //
            lblNestNames.AutoSize = true;
            lblNestNames.ForeColor = System.Drawing.SystemColors.GrayText;
            lblNestNames.Location = new System.Drawing.Point(292, 7);
            lblNestNames.Margin = new System.Windows.Forms.Padding(6, 7, 3, 0);
            lblNestNames.Name = "lblNestNames";
            lblNestNames.Size = new System.Drawing.Size(0, 15);
            lblNestNames.TabIndex = 1;
            //
            // split
            //
            split.Dock = System.Windows.Forms.DockStyle.Fill;
            split.Location = new System.Drawing.Point(0, 108);
            split.Name = "split";
            split.Orientation = System.Windows.Forms.Orientation.Horizontal;
            //
            // split.Panel1
            //
            split.Panel1.Controls.Add(dgvParts);
            split.Panel1.Controls.Add(lblEmpty);
            split.Panel1.Controls.Add(pnlPartsHeader);
            split.Panel1.Padding = new System.Windows.Forms.Padding(9, 0, 9, 2);
            split.Panel1MinSize = 120;
            //
            // split.Panel2
            //
            split.Panel2.Controls.Add(dgvGroups);
            split.Panel2.Controls.Add(pnlNestsHeader);
            split.Panel2.Padding = new System.Windows.Forms.Padding(9, 0, 9, 0);
            split.Panel2MinSize = 110;
            split.Size = new System.Drawing.Size(984, 521);
            split.SplitterDistance = 320;
            split.SplitterWidth = 6;
            split.TabIndex = 1;
            split.TabStop = false;
            //
            // dgvParts
            //
            dgvParts.AllowUserToAddRows = false;
            dgvParts.AllowUserToDeleteRows = false;
            dgvParts.Columns.AddRange(new System.Windows.Forms.DataGridViewColumn[] { colItemNum, colFileName, colDescription, colMaterial, colThickness, colQty, colStatus });
            dgvParts.ContextMenuStrip = partsMenu;
            dgvParts.Dock = System.Windows.Forms.DockStyle.Fill;
            dgvParts.Location = new System.Drawing.Point(9, 26);
            dgvParts.Name = "dgvParts";
            dgvParts.RowHeadersVisible = false;
            dgvParts.SelectionMode = System.Windows.Forms.DataGridViewSelectionMode.FullRowSelect;
            dgvParts.Size = new System.Drawing.Size(966, 297);
            dgvParts.TabIndex = 0;
            dgvParts.Visible = false;
            dgvParts.CellBeginEdit += DgvParts_CellBeginEdit;
            dgvParts.CellDoubleClick += DgvParts_CellDoubleClick;
            dgvParts.CellEndEdit += DgvParts_CellEndEdit;
            dgvParts.CellFormatting += DgvParts_CellFormatting;
            dgvParts.CellMouseDown += DgvParts_CellMouseDown;
            dgvParts.CellParsing += DgvParts_CellParsing;
            dgvParts.CellToolTipTextNeeded += DgvParts_CellToolTipTextNeeded;
            dgvParts.CellValidating += DgvParts_CellValidating;
            dgvParts.DataError += Grid_DataError;
            dgvParts.EditingControlShowing += DgvParts_EditingControlShowing;
            //
            // colItemNum
            //
            colItemNum.DataPropertyName = "ItemNum";
            colItemNum.HeaderText = "Item #";
            colItemNum.Name = "colItemNum";
            colItemNum.ReadOnly = true;
            colItemNum.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            colItemNum.Width = 55;
            //
            // colFileName
            //
            colFileName.AutoSizeMode = System.Windows.Forms.DataGridViewAutoSizeColumnMode.Fill;
            colFileName.DataPropertyName = "FileName";
            colFileName.FillWeight = 45F;
            colFileName.HeaderText = "File Name";
            colFileName.MinimumWidth = 100;
            colFileName.Name = "colFileName";
            colFileName.ReadOnly = true;
            colFileName.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            //
            // colDescription
            //
            colDescription.AutoSizeMode = System.Windows.Forms.DataGridViewAutoSizeColumnMode.Fill;
            colDescription.DataPropertyName = "Description";
            colDescription.FillWeight = 55F;
            colDescription.HeaderText = "Description";
            colDescription.MinimumWidth = 60;
            colDescription.Name = "colDescription";
            colDescription.ReadOnly = true;
            colDescription.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            //
            // colMaterial
            //
            colMaterial.DataPropertyName = "Material";
            colMaterial.HeaderText = "Material";
            colMaterial.Name = "colMaterial";
            colMaterial.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            colMaterial.Width = 140;
            //
            // colThickness
            //
            thicknessCellStyle.Alignment = System.Windows.Forms.DataGridViewContentAlignment.MiddleRight;
            thicknessCellStyle.DataSourceNullValue = null;
            thicknessCellStyle.Format = "0.####";
            colThickness.DataPropertyName = "Thickness";
            colThickness.DefaultCellStyle = thicknessCellStyle;
            colThickness.HeaderText = "Thickness";
            colThickness.Name = "colThickness";
            colThickness.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            colThickness.Width = 80;
            //
            // colQty
            //
            qtyCellStyle.Alignment = System.Windows.Forms.DataGridViewContentAlignment.MiddleRight;
            qtyCellStyle.DataSourceNullValue = null;
            colQty.DataPropertyName = "Qty";
            colQty.DefaultCellStyle = qtyCellStyle;
            colQty.HeaderText = "Qty";
            colQty.Name = "colQty";
            colQty.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            colQty.Width = 60;
            //
            // colStatus
            //
            colStatus.DataPropertyName = "StatusText";
            colStatus.HeaderText = "Status";
            colStatus.Name = "colStatus";
            colStatus.ReadOnly = true;
            colStatus.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            colStatus.Width = 140;
            //
            // partsMenu
            //
            partsMenu.Items.AddRange(new System.Windows.Forms.ToolStripItem[] { mnuSetMaterial, mnuSetGrade, mnuSetThickness, mnuPartsSeparator, mnuChooseDrawing, mnuRemoveRows });
            partsMenu.Name = "partsMenu";
            partsMenu.Size = new System.Drawing.Size(201, 120);
            partsMenu.Opening += PartsMenu_Opening;
            //
            // mnuSetMaterial
            //
            mnuSetMaterial.Name = "mnuSetMaterial";
            mnuSetMaterial.Size = new System.Drawing.Size(200, 22);
            mnuSetMaterial.Text = "Material";
            //
            // mnuSetGrade
            //
            mnuSetGrade.Name = "mnuSetGrade";
            mnuSetGrade.Size = new System.Drawing.Size(200, 22);
            mnuSetGrade.Text = "Grade";
            //
            // mnuSetThickness
            //
            mnuSetThickness.Name = "mnuSetThickness";
            mnuSetThickness.Size = new System.Drawing.Size(200, 22);
            mnuSetThickness.Text = "Thickness";
            //
            // mnuPartsSeparator
            //
            mnuPartsSeparator.Name = "mnuPartsSeparator";
            mnuPartsSeparator.Size = new System.Drawing.Size(197, 6);
            //
            // mnuChooseDrawing
            //
            mnuChooseDrawing.Name = "mnuChooseDrawing";
            mnuChooseDrawing.Size = new System.Drawing.Size(200, 22);
            mnuChooseDrawing.Text = "Choose Drawing File...";
            mnuChooseDrawing.Click += ChooseDrawing_Click;
            //
            // mnuRemoveRows
            //
            mnuRemoveRows.Name = "mnuRemoveRows";
            mnuRemoveRows.Size = new System.Drawing.Size(200, 22);
            mnuRemoveRows.Text = "Leave Out of the Import";
            mnuRemoveRows.Click += RemoveRows_Click;
            //
            // lblEmpty
            //
            lblEmpty.Dock = System.Windows.Forms.DockStyle.Fill;
            lblEmpty.ForeColor = System.Drawing.SystemColors.GrayText;
            lblEmpty.Location = new System.Drawing.Point(9, 26);
            lblEmpty.Name = "lblEmpty";
            lblEmpty.Padding = new System.Windows.Forms.Padding(40, 0, 40, 0);
            lblEmpty.Size = new System.Drawing.Size(966, 297);
            lblEmpty.TabIndex = 2;
            lblEmpty.TextAlign = System.Drawing.ContentAlignment.MiddleCenter;
            //
            // pnlPartsHeader
            //
            pnlPartsHeader.Controls.Add(lblPartsHint);
            pnlPartsHeader.Controls.Add(lblParts);
            pnlPartsHeader.Dock = System.Windows.Forms.DockStyle.Top;
            pnlPartsHeader.Location = new System.Drawing.Point(9, 0);
            pnlPartsHeader.Name = "pnlPartsHeader";
            pnlPartsHeader.Size = new System.Drawing.Size(966, 26);
            pnlPartsHeader.TabIndex = 1;
            //
            // lblPartsHint
            //
            lblPartsHint.AutoEllipsis = true;
            lblPartsHint.Dock = System.Windows.Forms.DockStyle.Fill;
            lblPartsHint.ForeColor = System.Drawing.SystemColors.GrayText;
            lblPartsHint.Location = new System.Drawing.Point(35, 0);
            lblPartsHint.Name = "lblPartsHint";
            lblPartsHint.Size = new System.Drawing.Size(931, 26);
            lblPartsHint.TabIndex = 1;
            lblPartsHint.Text = "Highlighted cells need a value. Select several rows and type to fill them all at once.";
            lblPartsHint.TextAlign = System.Drawing.ContentAlignment.MiddleRight;
            //
            // lblParts
            //
            lblParts.AutoSize = true;
            lblParts.Dock = System.Windows.Forms.DockStyle.Left;
            lblParts.Font = new System.Drawing.Font("Segoe UI", 9F, System.Drawing.FontStyle.Bold);
            lblParts.Location = new System.Drawing.Point(0, 0);
            lblParts.Name = "lblParts";
            lblParts.Padding = new System.Windows.Forms.Padding(0, 5, 0, 0);
            lblParts.Size = new System.Drawing.Size(35, 20);
            lblParts.TabIndex = 0;
            lblParts.Text = "Parts";
            //
            // dgvGroups
            //
            dgvGroups.AllowUserToAddRows = false;
            dgvGroups.AllowUserToDeleteRows = false;
            dgvGroups.Columns.AddRange(new System.Windows.Forms.DataGridViewColumn[] { colGroupMaterial, colGroupThickness, colGroupParts, colGroupQty, colPlateSizes, colPartSpacing, colEdgeLeft, colEdgeBottom, colEdgeRight, colEdgeTop });
            dgvGroups.Dock = System.Windows.Forms.DockStyle.Fill;
            dgvGroups.Location = new System.Drawing.Point(9, 31);
            dgvGroups.Name = "dgvGroups";
            dgvGroups.RowHeadersVisible = false;
            dgvGroups.SelectionMode = System.Windows.Forms.DataGridViewSelectionMode.FullRowSelect;
            dgvGroups.Size = new System.Drawing.Size(966, 159);
            dgvGroups.TabIndex = 0;
            dgvGroups.CellEndEdit += DgvGroups_CellEndEdit;
            dgvGroups.CellParsing += DgvGroups_CellParsing;
            dgvGroups.CellToolTipTextNeeded += DgvGroups_CellToolTipTextNeeded;
            dgvGroups.CellValidating += DgvGroups_CellValidating;
            dgvGroups.DataError += Grid_DataError;
            //
            // colGroupMaterial
            //
            colGroupMaterial.AutoSizeMode = System.Windows.Forms.DataGridViewAutoSizeColumnMode.Fill;
            colGroupMaterial.DataPropertyName = "Material";
            colGroupMaterial.HeaderText = "Material";
            colGroupMaterial.MinimumWidth = 120;
            colGroupMaterial.Name = "colGroupMaterial";
            colGroupMaterial.ReadOnly = true;
            colGroupMaterial.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            //
            // colGroupThickness
            //
            groupNumberStyle.Alignment = System.Windows.Forms.DataGridViewContentAlignment.MiddleRight;
            groupNumberStyle.Format = "0.####";
            colGroupThickness.DataPropertyName = "Thickness";
            colGroupThickness.DefaultCellStyle = groupNumberStyle;
            colGroupThickness.HeaderText = "Thickness";
            colGroupThickness.Name = "colGroupThickness";
            colGroupThickness.ReadOnly = true;
            colGroupThickness.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            colGroupThickness.Width = 80;
            //
            // colGroupParts
            //
            groupCountStyle.Alignment = System.Windows.Forms.DataGridViewContentAlignment.MiddleRight;
            colGroupParts.DataPropertyName = "Parts";
            colGroupParts.DefaultCellStyle = groupCountStyle;
            colGroupParts.HeaderText = "Parts";
            colGroupParts.Name = "colGroupParts";
            colGroupParts.ReadOnly = true;
            colGroupParts.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            colGroupParts.Width = 55;
            //
            // colGroupQty
            //
            colGroupQty.DataPropertyName = "Total Qty";
            colGroupQty.DefaultCellStyle = groupCountStyle;
            colGroupQty.HeaderText = "Total Qty";
            colGroupQty.Name = "colGroupQty";
            colGroupQty.ReadOnly = true;
            colGroupQty.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            colGroupQty.Width = 70;
            //
            // colPlateSizes
            //
            colPlateSizes.DataPropertyName = "Plate Sizes";
            colPlateSizes.HeaderText = "Plate Sizes";
            colPlateSizes.Name = "colPlateSizes";
            colPlateSizes.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            colPlateSizes.Width = 200;
            //
            // colPartSpacing
            //
            colPartSpacing.DataPropertyName = "Part Spacing";
            colPartSpacing.DefaultCellStyle = groupNumberStyle;
            colPartSpacing.HeaderText = "Part Spacing";
            colPartSpacing.Name = "colPartSpacing";
            colPartSpacing.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            colPartSpacing.Width = 85;
            //
            // colEdgeLeft
            //
            colEdgeLeft.DataPropertyName = "Edge Left";
            colEdgeLeft.DefaultCellStyle = groupNumberStyle;
            colEdgeLeft.HeaderText = "Edge Left";
            colEdgeLeft.Name = "colEdgeLeft";
            colEdgeLeft.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            colEdgeLeft.Width = 70;
            //
            // colEdgeBottom
            //
            colEdgeBottom.DataPropertyName = "Edge Bottom";
            colEdgeBottom.DefaultCellStyle = groupNumberStyle;
            colEdgeBottom.HeaderText = "Edge Bottom";
            colEdgeBottom.Name = "colEdgeBottom";
            colEdgeBottom.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            colEdgeBottom.Width = 85;
            //
            // colEdgeRight
            //
            colEdgeRight.DataPropertyName = "Edge Right";
            colEdgeRight.DefaultCellStyle = groupNumberStyle;
            colEdgeRight.HeaderText = "Edge Right";
            colEdgeRight.Name = "colEdgeRight";
            colEdgeRight.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            colEdgeRight.Width = 75;
            //
            // colEdgeTop
            //
            colEdgeTop.DataPropertyName = "Edge Top";
            colEdgeTop.DefaultCellStyle = groupNumberStyle;
            colEdgeTop.HeaderText = "Edge Top";
            colEdgeTop.Name = "colEdgeTop";
            colEdgeTop.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            colEdgeTop.Width = 70;
            //
            // pnlNestsHeader
            //
            pnlNestsHeader.Controls.Add(lblNestsHint);
            pnlNestsHeader.Controls.Add(lblNests);
            pnlNestsHeader.Dock = System.Windows.Forms.DockStyle.Top;
            pnlNestsHeader.Location = new System.Drawing.Point(9, 0);
            pnlNestsHeader.Name = "pnlNestsHeader";
            pnlNestsHeader.Size = new System.Drawing.Size(966, 31);
            pnlNestsHeader.TabIndex = 1;
            //
            // lblNestsHint
            //
            lblNestsHint.AutoEllipsis = true;
            lblNestsHint.Dock = System.Windows.Forms.DockStyle.Fill;
            lblNestsHint.ForeColor = System.Drawing.SystemColors.GrayText;
            lblNestsHint.Location = new System.Drawing.Point(92, 0);
            lblNestsHint.Name = "lblNestsHint";
            lblNestsHint.Size = new System.Drawing.Size(874, 31);
            lblNestsHint.TabIndex = 1;
            lblNestsHint.Text = "One nest per material and thickness, on the plate sizes its machine settings list. Auto Nest chooses among them.";
            lblNestsHint.TextAlign = System.Drawing.ContentAlignment.MiddleRight;
            //
            // lblNests
            //
            lblNests.AutoSize = true;
            lblNests.Dock = System.Windows.Forms.DockStyle.Left;
            lblNests.Font = new System.Drawing.Font("Segoe UI", 9F, System.Drawing.FontStyle.Bold);
            lblNests.Location = new System.Drawing.Point(0, 0);
            lblNests.Name = "lblNests";
            lblNests.Padding = new System.Windows.Forms.Padding(0, 8, 0, 0);
            lblNests.Size = new System.Drawing.Size(92, 23);
            lblNests.TabIndex = 0;
            lblNests.Text = "Nests to create";
            //
            // pnlBottom
            //
            pnlBottom.Controls.Add(lblSummary);
            pnlBottom.Controls.Add(chkNestAfter);
            pnlBottom.Controls.Add(btnCreateNests);
            pnlBottom.Controls.Add(pnlButtonGap);
            pnlBottom.Controls.Add(btnClose);
            pnlBottom.Dock = System.Windows.Forms.DockStyle.Bottom;
            pnlBottom.Location = new System.Drawing.Point(0, 629);
            pnlBottom.Name = "pnlBottom";
            pnlBottom.Padding = new System.Windows.Forms.Padding(9, 11, 9, 11);
            pnlBottom.Size = new System.Drawing.Size(984, 52);
            pnlBottom.TabIndex = 2;
            //
            // lblSummary
            //
            lblSummary.AutoEllipsis = true;
            lblSummary.Dock = System.Windows.Forms.DockStyle.Fill;
            lblSummary.ForeColor = System.Drawing.SystemColors.GrayText;
            lblSummary.Location = new System.Drawing.Point(9, 11);
            lblSummary.Name = "lblSummary";
            lblSummary.Size = new System.Drawing.Size(595, 30);
            lblSummary.TabIndex = 0;
            lblSummary.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            //
            // chkNestAfter
            //
            chkNestAfter.AutoSize = true;
            chkNestAfter.Checked = true;
            chkNestAfter.CheckState = System.Windows.Forms.CheckState.Checked;
            chkNestAfter.Dock = System.Windows.Forms.DockStyle.Right;
            chkNestAfter.Location = new System.Drawing.Point(604, 11);
            chkNestAfter.Name = "chkNestAfter";
            chkNestAfter.Padding = new System.Windows.Forms.Padding(0, 0, 9, 0);
            chkNestAfter.Size = new System.Drawing.Size(135, 30);
            chkNestAfter.TabIndex = 1;
            chkNestAfter.Text = "Nest after creating";
            chkNestAfter.UseVisualStyleBackColor = true;
            //
            // btnCreateNests
            //
            btnCreateNests.Dock = System.Windows.Forms.DockStyle.Right;
            btnCreateNests.Enabled = false;
            btnCreateNests.Font = new System.Drawing.Font("Segoe UI", 9F, System.Drawing.FontStyle.Bold);
            btnCreateNests.Location = new System.Drawing.Point(739, 11);
            btnCreateNests.Name = "btnCreateNests";
            btnCreateNests.Size = new System.Drawing.Size(140, 30);
            btnCreateNests.TabIndex = 2;
            btnCreateNests.Text = "Create Nests";
            btnCreateNests.Click += CreateNests_Click;
            btnCreateNests.MouseUp += CreateNests_MouseUp;
            //
            // pnlButtonGap
            //
            pnlButtonGap.Dock = System.Windows.Forms.DockStyle.Right;
            pnlButtonGap.Location = new System.Drawing.Point(879, 11);
            pnlButtonGap.Name = "pnlButtonGap";
            pnlButtonGap.Size = new System.Drawing.Size(6, 30);
            pnlButtonGap.TabIndex = 4;
            //
            // btnClose
            //
            btnClose.CausesValidation = false;
            btnClose.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            btnClose.Dock = System.Windows.Forms.DockStyle.Right;
            btnClose.Location = new System.Drawing.Point(885, 11);
            btnClose.Name = "btnClose";
            btnClose.Size = new System.Drawing.Size(90, 30);
            btnClose.TabIndex = 3;
            btnClose.Text = "Cancel";
            btnClose.Click += BtnClose_Click;
            //
            // BomImportForm
            //
            AllowDrop = true;
            AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            CancelButton = btnClose;
            ClientSize = new System.Drawing.Size(984, 681);
            Controls.Add(split);
            Controls.Add(pnlBottom);
            Controls.Add(tblSource);
            Font = new System.Drawing.Font("Segoe UI", 9F);
            MinimizeBox = false;
            MinimumSize = new System.Drawing.Size(800, 560);
            Name = "BomImportForm";
            ShowInTaskbar = false;
            StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            Text = "Import BOM";
            DragDrop += BomImportForm_DragDrop;
            DragEnter += BomImportForm_DragEnter;
            tblSource.ResumeLayout(false);
            tblSource.PerformLayout();
            pnlJob.ResumeLayout(false);
            pnlJob.PerformLayout();
            split.Panel1.ResumeLayout(false);
            split.Panel2.ResumeLayout(false);
            ((System.ComponentModel.ISupportInitialize)split).EndInit();
            split.ResumeLayout(false);
            ((System.ComponentModel.ISupportInitialize)dgvParts).EndInit();
            partsMenu.ResumeLayout(false);
            pnlPartsHeader.ResumeLayout(false);
            pnlPartsHeader.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)dgvGroups).EndInit();
            pnlNestsHeader.ResumeLayout(false);
            pnlNestsHeader.PerformLayout();
            pnlBottom.ResumeLayout(false);
            ResumeLayout(false);
            PerformLayout();
        }

        #endregion

        private System.Windows.Forms.TableLayoutPanel tblSource;
        private System.Windows.Forms.Label lblBomFile;
        private System.Windows.Forms.TextBox txtBomFile;
        private System.Windows.Forms.Button btnBrowseBom;
        private System.Windows.Forms.Label lblDxfFolder;
        private System.Windows.Forms.TextBox txtDxfFolder;
        private System.Windows.Forms.Button btnBrowseDxf;
        private System.Windows.Forms.Label lblJobName;
        private System.Windows.Forms.FlowLayoutPanel pnlJob;
        private System.Windows.Forms.TextBox txtJobName;
        private System.Windows.Forms.Label lblNestNames;
        private System.Windows.Forms.SplitContainer split;
        private System.Windows.Forms.DataGridView dgvParts;
        private System.Windows.Forms.DataGridViewTextBoxColumn colItemNum;
        private System.Windows.Forms.DataGridViewTextBoxColumn colFileName;
        private System.Windows.Forms.DataGridViewTextBoxColumn colDescription;
        private System.Windows.Forms.DataGridViewTextBoxColumn colMaterial;
        private System.Windows.Forms.DataGridViewTextBoxColumn colThickness;
        private System.Windows.Forms.DataGridViewTextBoxColumn colQty;
        private System.Windows.Forms.DataGridViewTextBoxColumn colStatus;
        private System.Windows.Forms.ContextMenuStrip partsMenu;
        private System.Windows.Forms.ToolStripMenuItem mnuSetMaterial;
        private System.Windows.Forms.ToolStripMenuItem mnuSetGrade;
        private System.Windows.Forms.ToolStripMenuItem mnuSetThickness;
        private System.Windows.Forms.ToolStripSeparator mnuPartsSeparator;
        private System.Windows.Forms.ToolStripMenuItem mnuChooseDrawing;
        private System.Windows.Forms.ToolStripMenuItem mnuRemoveRows;
        private System.Windows.Forms.Label lblEmpty;
        private System.Windows.Forms.Panel pnlPartsHeader;
        private System.Windows.Forms.Label lblPartsHint;
        private System.Windows.Forms.Label lblParts;
        private System.Windows.Forms.DataGridView dgvGroups;
        private System.Windows.Forms.DataGridViewTextBoxColumn colGroupMaterial;
        private System.Windows.Forms.DataGridViewTextBoxColumn colGroupThickness;
        private System.Windows.Forms.DataGridViewTextBoxColumn colGroupParts;
        private System.Windows.Forms.DataGridViewTextBoxColumn colGroupQty;
        private System.Windows.Forms.DataGridViewTextBoxColumn colPlateSizes;
        private System.Windows.Forms.DataGridViewTextBoxColumn colPartSpacing;
        private System.Windows.Forms.DataGridViewTextBoxColumn colEdgeLeft;
        private System.Windows.Forms.DataGridViewTextBoxColumn colEdgeBottom;
        private System.Windows.Forms.DataGridViewTextBoxColumn colEdgeRight;
        private System.Windows.Forms.DataGridViewTextBoxColumn colEdgeTop;
        private System.Windows.Forms.Panel pnlNestsHeader;
        private System.Windows.Forms.Label lblNestsHint;
        private System.Windows.Forms.Label lblNests;
        private System.Windows.Forms.Panel pnlBottom;
        private System.Windows.Forms.Label lblSummary;
        private System.Windows.Forms.CheckBox chkNestAfter;
        private System.Windows.Forms.Button btnCreateNests;
        private System.Windows.Forms.Panel pnlButtonGap;
        private System.Windows.Forms.Button btnClose;
    }
}
