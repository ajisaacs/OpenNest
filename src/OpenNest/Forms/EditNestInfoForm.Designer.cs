namespace OpenNest.Forms
{
    partial class EditNestInfoForm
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
            this.components = new System.ComponentModel.Container();
            this.tabControl1 = new System.Windows.Forms.TabControl();
            this.infoPage = new System.Windows.Forms.TabPage();
            this.nestGroup = new System.Windows.Forms.GroupBox();
            this.nestTable = new System.Windows.Forms.TableLayoutPanel();
            this.labelName = new System.Windows.Forms.Label();
            this.nameBox = new System.Windows.Forms.TextBox();
            this.labelCustomer = new System.Windows.Forms.Label();
            this.customerBox = new System.Windows.Forms.ComboBox();
            this.labelJobNumber = new System.Windows.Forms.Label();
            this.jobNumberBox = new System.Windows.Forms.ComboBox();
            this.labelStatus = new System.Windows.Forms.Label();
            this.statusBox = new System.Windows.Forms.ComboBox();
            this.labelMadeBy = new System.Windows.Forms.Label();
            this.madeByBox = new System.Windows.Forms.TextBox();
            this.labelUnits = new System.Windows.Forms.Label();
            this.unitsPanel = new System.Windows.Forms.FlowLayoutPanel();
            this.inchesButton = new System.Windows.Forms.RadioButton();
            this.millimetersButton = new System.Windows.Forms.RadioButton();
            this.materialGroup = new System.Windows.Forms.GroupBox();
            this.materialTable = new System.Windows.Forms.TableLayoutPanel();
            this.labelMaterial = new System.Windows.Forms.Label();
            this.materialBox = new System.Windows.Forms.ComboBox();
            this.labelThickness = new System.Windows.Forms.Label();
            this.thicknessBox = new OpenNest.Controls.ThicknessComboBox();
            this.labelProcess = new System.Windows.Forms.Label();
            this.processBox = new System.Windows.Forms.ComboBox();
            this.machineWarningLabel = new System.Windows.Forms.Label();
            this.datesLabel = new System.Windows.Forms.Label();
            this.defaultsPage = new System.Windows.Forms.TabPage();
            this.defaultsLabel = new System.Windows.Forms.Label();
            this.plateSettings = new OpenNest.Controls.PlateSettingsEditor();
            this.useForNewNestsBox = new System.Windows.Forms.CheckBox();
            this.labelDefaultCost = new System.Windows.Forms.Label();
            this.defaultCostBox = new System.Windows.Forms.TextBox();
            this.defaultCostHint = new System.Windows.Forms.Label();
            this.notesPage = new System.Windows.Forms.TabPage();
            this.notesBox = new System.Windows.Forms.TextBox();
            this.bottomPanel1 = new OpenNest.Controls.BottomPanel();
            this.releaseLabel = new System.Windows.Forms.Label();
            this.applyButton = new System.Windows.Forms.Button();
            this.cancelButton = new System.Windows.Forms.Button();
            this.toolTip = new System.Windows.Forms.ToolTip(this.components);
            this.tabControl1.SuspendLayout();
            this.infoPage.SuspendLayout();
            this.nestGroup.SuspendLayout();
            this.nestTable.SuspendLayout();
            this.unitsPanel.SuspendLayout();
            this.materialGroup.SuspendLayout();
            this.materialTable.SuspendLayout();
            this.defaultsPage.SuspendLayout();
            this.notesPage.SuspendLayout();
            this.bottomPanel1.SuspendLayout();
            this.SuspendLayout();
            //
            // tabControl1
            //
            this.tabControl1.Anchor = ((System.Windows.Forms.AnchorStyles)((((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom)
            | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.tabControl1.Controls.Add(this.infoPage);
            this.tabControl1.Controls.Add(this.defaultsPage);
            this.tabControl1.Controls.Add(this.notesPage);
            this.tabControl1.ItemSize = new System.Drawing.Size(100, 22);
            this.tabControl1.Location = new System.Drawing.Point(12, 12);
            this.tabControl1.Name = "tabControl1";
            this.tabControl1.SelectedIndex = 0;
            this.tabControl1.Size = new System.Drawing.Size(576, 382);
            this.tabControl1.SizeMode = System.Windows.Forms.TabSizeMode.Fixed;
            this.tabControl1.TabIndex = 0;
            //
            // infoPage
            //
            this.infoPage.Controls.Add(this.datesLabel);
            this.infoPage.Controls.Add(this.materialGroup);
            this.infoPage.Controls.Add(this.nestGroup);
            this.infoPage.Name = "infoPage";
            this.infoPage.Padding = new System.Windows.Forms.Padding(3);
            this.infoPage.TabIndex = 0;
            this.infoPage.Text = "Info";
            this.infoPage.UseVisualStyleBackColor = true;
            //
            // nestGroup
            //
            this.nestGroup.Controls.Add(this.nestTable);
            this.nestGroup.Location = new System.Drawing.Point(9, 9);
            this.nestGroup.Name = "nestGroup";
            this.nestGroup.Padding = new System.Windows.Forms.Padding(8, 4, 8, 6);
            this.nestGroup.Size = new System.Drawing.Size(550, 160);
            this.nestGroup.TabIndex = 0;
            this.nestGroup.TabStop = false;
            this.nestGroup.Text = "Nest";
            //
            // nestTable
            //
            this.nestTable.ColumnCount = 4;
            this.nestTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 84F));
            this.nestTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 50F));
            this.nestTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 100F));
            this.nestTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 50F));
            this.nestTable.Controls.Add(this.labelName, 0, 0);
            this.nestTable.Controls.Add(this.nameBox, 1, 0);
            this.nestTable.Controls.Add(this.labelCustomer, 0, 1);
            this.nestTable.Controls.Add(this.customerBox, 1, 1);
            this.nestTable.Controls.Add(this.labelJobNumber, 2, 1);
            this.nestTable.Controls.Add(this.jobNumberBox, 3, 1);
            this.nestTable.Controls.Add(this.labelMadeBy, 0, 2);
            this.nestTable.Controls.Add(this.madeByBox, 1, 2);
            this.nestTable.Controls.Add(this.labelStatus, 2, 2);
            this.nestTable.Controls.Add(this.statusBox, 3, 2);
            this.nestTable.Controls.Add(this.labelUnits, 0, 3);
            this.nestTable.Controls.Add(this.unitsPanel, 1, 3);
            this.nestTable.Dock = System.Windows.Forms.DockStyle.Fill;
            this.nestTable.Name = "nestTable";
            this.nestTable.RowCount = 4;
            this.nestTable.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 32F));
            this.nestTable.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 32F));
            this.nestTable.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 32F));
            this.nestTable.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 32F));
            this.nestTable.SetColumnSpan(this.nameBox, 3);
            this.nestTable.TabIndex = 0;
            //
            // labelName
            //
            this.labelName.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this.labelName.AutoSize = true;
            this.labelName.Name = "labelName";
            this.labelName.TabIndex = 0;
            this.labelName.Text = "Name :";
            //
            // nameBox
            //
            this.nameBox.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right)));
            this.nameBox.Name = "nameBox";
            this.nameBox.ReadOnly = true;
            this.nameBox.Size = new System.Drawing.Size(440, 22);
            this.nameBox.TabIndex = 1;
            //
            // labelCustomer
            //
            this.labelCustomer.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this.labelCustomer.AutoSize = true;
            this.labelCustomer.Name = "labelCustomer";
            this.labelCustomer.TabIndex = 2;
            this.labelCustomer.Text = "Customer :";
            //
            // customerBox
            //
            this.customerBox.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right)));
            this.customerBox.AutoCompleteMode = System.Windows.Forms.AutoCompleteMode.Suggest;
            this.customerBox.AutoCompleteSource = System.Windows.Forms.AutoCompleteSource.ListItems;
            this.customerBox.FormattingEnabled = true;
            this.customerBox.MaxDropDownItems = 16;
            this.customerBox.Name = "customerBox";
            this.customerBox.Size = new System.Drawing.Size(170, 24);
            this.customerBox.TabIndex = 3;
            //
            // labelJobNumber
            //
            this.labelJobNumber.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this.labelJobNumber.AutoSize = true;
            this.labelJobNumber.Margin = new System.Windows.Forms.Padding(12, 0, 3, 0);
            this.labelJobNumber.Name = "labelJobNumber";
            this.labelJobNumber.TabIndex = 4;
            this.labelJobNumber.Text = "Job # :";
            this.toolTip.SetToolTip(this.labelJobNumber, "The job this nest cuts parts for. Separate several with commas, such as 1001-88R, 1002-02.");
            //
            // jobNumberBox
            //
            this.jobNumberBox.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right)));
            this.jobNumberBox.AutoCompleteMode = System.Windows.Forms.AutoCompleteMode.Suggest;
            this.jobNumberBox.AutoCompleteSource = System.Windows.Forms.AutoCompleteSource.ListItems;
            this.jobNumberBox.FormattingEnabled = true;
            this.jobNumberBox.MaxDropDownItems = 16;
            this.jobNumberBox.Name = "jobNumberBox";
            this.jobNumberBox.Size = new System.Drawing.Size(170, 24);
            this.jobNumberBox.TabIndex = 5;
            this.toolTip.SetToolTip(this.jobNumberBox, "The job this nest cuts parts for. Separate several with commas, such as 1001-88R, 1002-02.");
            //
            // labelStatus
            //
            this.labelStatus.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this.labelStatus.AutoSize = true;
            this.labelStatus.Margin = new System.Windows.Forms.Padding(12, 0, 3, 0);
            this.labelStatus.Name = "labelStatus";
            this.labelStatus.TabIndex = 8;
            this.labelStatus.Text = "Status :";
            //
            // statusBox
            //
            this.statusBox.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right)));
            this.statusBox.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.statusBox.FormattingEnabled = true;
            this.statusBox.Name = "statusBox";
            this.statusBox.Size = new System.Drawing.Size(170, 24);
            this.statusBox.TabIndex = 9;
            //
            // labelMadeBy
            //
            this.labelMadeBy.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this.labelMadeBy.AutoSize = true;
            this.labelMadeBy.Name = "labelMadeBy";
            this.labelMadeBy.TabIndex = 6;
            this.labelMadeBy.Text = "Made By :";
            //
            // madeByBox
            //
            this.madeByBox.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right)));
            this.madeByBox.Name = "madeByBox";
            this.madeByBox.Size = new System.Drawing.Size(170, 22);
            this.madeByBox.TabIndex = 7;
            //
            // labelUnits
            //
            this.labelUnits.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this.labelUnits.AutoSize = true;
            this.labelUnits.Name = "labelUnits";
            this.labelUnits.TabIndex = 10;
            this.labelUnits.Text = "Units :";
            //
            // unitsPanel
            //
            this.unitsPanel.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right)));
            this.unitsPanel.Controls.Add(this.inchesButton);
            this.unitsPanel.Controls.Add(this.millimetersButton);
            this.unitsPanel.Name = "unitsPanel";
            this.unitsPanel.Size = new System.Drawing.Size(170, 26);
            this.unitsPanel.TabIndex = 11;
            this.unitsPanel.WrapContents = false;
            //
            // inchesButton
            //
            this.inchesButton.AutoSize = true;
            this.inchesButton.Margin = new System.Windows.Forms.Padding(0, 3, 12, 3);
            this.inchesButton.Name = "inchesButton";
            this.inchesButton.TabIndex = 0;
            this.inchesButton.TabStop = true;
            this.inchesButton.Text = "Inches";
            this.inchesButton.UseVisualStyleBackColor = true;
            this.inchesButton.CheckedChanged += new System.EventHandler(this.Units_Changed);
            //
            // millimetersButton
            //
            this.millimetersButton.AutoSize = true;
            this.millimetersButton.Margin = new System.Windows.Forms.Padding(0, 3, 0, 3);
            this.millimetersButton.Name = "millimetersButton";
            this.millimetersButton.TabIndex = 1;
            this.millimetersButton.TabStop = true;
            this.millimetersButton.Text = "Millimeters";
            this.millimetersButton.UseVisualStyleBackColor = true;
            this.millimetersButton.CheckedChanged += new System.EventHandler(this.Units_Changed);
            //
            // materialGroup
            //
            this.materialGroup.Controls.Add(this.materialTable);
            this.materialGroup.Location = new System.Drawing.Point(9, 179);
            this.materialGroup.Name = "materialGroup";
            this.materialGroup.Padding = new System.Windows.Forms.Padding(8, 4, 8, 6);
            this.materialGroup.Size = new System.Drawing.Size(550, 102);
            this.materialGroup.TabIndex = 1;
            this.materialGroup.TabStop = false;
            this.materialGroup.Text = "Material";
            //
            // materialTable
            //
            this.materialTable.ColumnCount = 4;
            this.materialTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 84F));
            this.materialTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 50F));
            this.materialTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 100F));
            this.materialTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 50F));
            this.materialTable.Controls.Add(this.labelMaterial, 0, 0);
            this.materialTable.Controls.Add(this.materialBox, 1, 0);
            this.materialTable.Controls.Add(this.labelThickness, 2, 0);
            this.materialTable.Controls.Add(this.thicknessBox, 3, 0);
            this.materialTable.Controls.Add(this.labelProcess, 0, 1);
            this.materialTable.Controls.Add(this.processBox, 1, 1);
            this.materialTable.SetColumnSpan(this.processBox, 3);
            this.materialTable.Controls.Add(this.machineWarningLabel, 0, 2);
            this.materialTable.SetColumnSpan(this.machineWarningLabel, 4);
            this.materialTable.Dock = System.Windows.Forms.DockStyle.Fill;
            this.materialTable.Name = "materialTable";
            this.materialTable.RowCount = 3;
            this.materialTable.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 32F));
            this.materialTable.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 0F));
            this.materialTable.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 38F));
            this.materialTable.TabIndex = 0;
            //
            // labelMaterial
            //
            this.labelMaterial.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this.labelMaterial.AutoSize = true;
            this.labelMaterial.Name = "labelMaterial";
            this.labelMaterial.TabIndex = 0;
            this.labelMaterial.Text = "Material :";
            this.toolTip.SetToolTip(this.labelMaterial, "The material and grade, as the machine's configuration lists them. You can type one it does not have.");
            //
            // materialBox
            //
            this.materialBox.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right)));
            this.materialBox.FormattingEnabled = true;
            this.materialBox.Name = "materialBox";
            this.materialBox.DropDownWidth = 260;
            this.materialBox.Size = new System.Drawing.Size(170, 24);
            this.materialBox.TabIndex = 1;
            this.toolTip.SetToolTip(this.materialBox, "The material and grade, as the machine's configuration lists them. You can type one it does not have.");
            //
            // labelThickness
            //
            this.labelThickness.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this.labelThickness.AutoSize = true;
            this.labelThickness.Margin = new System.Windows.Forms.Padding(12, 0, 3, 0);
            this.labelThickness.Name = "labelThickness";
            this.labelThickness.TabIndex = 4;
            this.labelThickness.Text = "Thickness :";
            this.toolTip.SetToolTip(this.labelThickness, "The machine's thicknesses for this material come first, under the names its configuration gives them. You can also type a gauge, fraction or decimal.");
            //
            // thicknessBox
            //
            this.thicknessBox.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right)));
            this.thicknessBox.FormattingEnabled = true;
            this.thicknessBox.Name = "thicknessBox";
            this.thicknessBox.DropDownWidth = 220;
            this.thicknessBox.Size = new System.Drawing.Size(170, 24);
            this.thicknessBox.TabIndex = 5;
            //
            // labelProcess
            //
            this.labelProcess.Anchor = System.Windows.Forms.AnchorStyles.Left;
            this.labelProcess.AutoSize = true;
            this.labelProcess.Name = "labelProcess";
            this.labelProcess.TabIndex = 6;
            this.labelProcess.Text = "Process :";
            this.labelProcess.Visible = false;
            this.toolTip.SetToolTip(this.labelProcess, "What this material and thickness is cut with: an amperage from the post, or a laser cut profile (lens, nozzle, gas). Default is the first row.");
            //
            // processBox
            //
            this.processBox.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right)));
            this.processBox.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.processBox.FormattingEnabled = true;
            this.processBox.Name = "processBox";
            this.processBox.Size = new System.Drawing.Size(440, 24);
            this.processBox.TabIndex = 7;
            this.processBox.Visible = false;
            this.toolTip.SetToolTip(this.processBox, "What this material and thickness is cut with: an amperage from the post, or a laser cut profile (lens, nozzle, gas). Default is the first row.");
            //
            // machineWarningLabel
            //
            this.machineWarningLabel.Dock = System.Windows.Forms.DockStyle.Fill;
            this.machineWarningLabel.Name = "machineWarningLabel";
            this.machineWarningLabel.TabIndex = 8;
            this.machineWarningLabel.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            //
            // datesLabel
            //
            this.datesLabel.AutoSize = true;
            this.datesLabel.ForeColor = System.Drawing.SystemColors.GrayText;
            this.datesLabel.Location = new System.Drawing.Point(12, 292);
            this.datesLabel.Name = "datesLabel";
            this.datesLabel.TabIndex = 2;
            //
            // defaultsPage
            //
            this.defaultsPage.Controls.Add(this.useForNewNestsBox);
            this.defaultsPage.Controls.Add(this.labelDefaultCost);
            this.defaultsPage.Controls.Add(this.defaultCostBox);
            this.defaultsPage.Controls.Add(this.defaultCostHint);
            this.defaultsPage.Controls.Add(this.plateSettings);
            this.defaultsPage.Controls.Add(this.defaultsLabel);
            this.defaultsPage.Name = "defaultsPage";
            this.defaultsPage.Padding = new System.Windows.Forms.Padding(3);
            this.defaultsPage.TabIndex = 1;
            this.defaultsPage.Text = "Defaults";
            this.defaultsPage.UseVisualStyleBackColor = true;
            //
            // defaultsLabel
            //
            this.defaultsLabel.AutoSize = true;
            this.defaultsLabel.ForeColor = System.Drawing.SystemColors.GrayText;
            this.defaultsLabel.Location = new System.Drawing.Point(9, 10);
            this.defaultsLabel.Name = "defaultsLabel";
            this.defaultsLabel.TabIndex = 0;
            this.defaultsLabel.Text = "Plates added to this nest start with these settings.";
            //
            // plateSettings
            //
            this.plateSettings.Location = new System.Drawing.Point(9, 36);
            this.plateSettings.Name = "plateSettings";
            this.plateSettings.Size = new System.Drawing.Size(550, 236);
            this.plateSettings.TabIndex = 1;
            this.plateSettings.SizeTextChanged += new System.EventHandler(this.sizeBox_TextChanged);
            //
            // useForNewNestsBox
            //
            this.useForNewNestsBox.AutoSize = true;
            this.useForNewNestsBox.Location = new System.Drawing.Point(12, 316);
            this.useForNewNestsBox.Name = "useForNewNestsBox";
            this.useForNewNestsBox.TabIndex = 5;
            this.useForNewNestsBox.Text = "Also use these defaults for new nests";
            this.useForNewNestsBox.UseVisualStyleBackColor = true;
            this.useForNewNestsBox.Visible = false;
            //
            // labelDefaultCost
            //
            this.labelDefaultCost.AutoSize = true;
            this.labelDefaultCost.Location = new System.Drawing.Point(12, 285);
            this.labelDefaultCost.Name = "labelDefaultCost";
            this.labelDefaultCost.TabIndex = 2;
            this.labelDefaultCost.Text = "Sheet cost :";
            //
            // defaultCostBox
            //
            this.defaultCostBox.Location = new System.Drawing.Point(116, 282);
            this.defaultCostBox.Name = "defaultCostBox";
            this.defaultCostBox.Size = new System.Drawing.Size(110, 22);
            this.defaultCostBox.TabIndex = 3;
            this.toolTip.SetToolTip(this.defaultCostBox, "What one sheet of the default size costs. Plates of that size without their own cost use it.");
            //
            // defaultCostHint
            //
            this.defaultCostHint.AutoEllipsis = true;
            this.defaultCostHint.ForeColor = System.Drawing.SystemColors.GrayText;
            this.defaultCostHint.Location = new System.Drawing.Point(234, 285);
            this.defaultCostHint.Name = "defaultCostHint";
            this.defaultCostHint.Size = new System.Drawing.Size(325, 18);
            this.defaultCostHint.TabIndex = 4;
            this.defaultCostHint.Text = "For plates of the default size; blank for none";
            //
            // notesPage
            //
            this.notesPage.Controls.Add(this.notesBox);
            this.notesPage.Name = "notesPage";
            this.notesPage.Padding = new System.Windows.Forms.Padding(9);
            this.notesPage.TabIndex = 2;
            this.notesPage.Text = "Notes";
            this.notesPage.UseVisualStyleBackColor = true;
            //
            // notesBox
            //
            this.notesBox.AcceptsReturn = true;
            this.notesBox.Dock = System.Windows.Forms.DockStyle.Fill;
            this.notesBox.Multiline = true;
            this.notesBox.Name = "notesBox";
            this.notesBox.ScrollBars = System.Windows.Forms.ScrollBars.Vertical;
            this.notesBox.TabIndex = 0;
            //
            // bottomPanel1
            //
            this.bottomPanel1.Controls.Add(this.releaseLabel);
            this.bottomPanel1.Controls.Add(this.applyButton);
            this.bottomPanel1.Controls.Add(this.cancelButton);
            this.bottomPanel1.Dock = System.Windows.Forms.DockStyle.Bottom;
            this.bottomPanel1.Location = new System.Drawing.Point(0, 402);
            this.bottomPanel1.Name = "bottomPanel1";
            this.bottomPanel1.Size = new System.Drawing.Size(600, 50);
            this.bottomPanel1.TabIndex = 1;
            //
            // releaseLabel
            //
            this.releaseLabel.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.releaseLabel.AutoEllipsis = true;
            this.releaseLabel.ForeColor = System.Drawing.SystemColors.GrayText;
            this.releaseLabel.Location = new System.Drawing.Point(12, 16);
            this.releaseLabel.Name = "releaseLabel";
            this.releaseLabel.Size = new System.Drawing.Size(380, 18);
            this.releaseLabel.TabIndex = 2;
            //
            // applyButton
            //
            this.applyButton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right)));
            this.applyButton.DialogResult = System.Windows.Forms.DialogResult.OK;
            this.applyButton.Enabled = false;
            this.applyButton.Location = new System.Drawing.Point(402, 11);
            this.applyButton.Name = "applyButton";
            this.applyButton.Size = new System.Drawing.Size(90, 28);
            this.applyButton.TabIndex = 0;
            this.applyButton.Text = "Done";
            this.applyButton.UseVisualStyleBackColor = true;
            //
            // cancelButton
            //
            this.cancelButton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right)));
            this.cancelButton.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            this.cancelButton.Location = new System.Drawing.Point(498, 11);
            this.cancelButton.Name = "cancelButton";
            this.cancelButton.Size = new System.Drawing.Size(90, 28);
            this.cancelButton.TabIndex = 1;
            this.cancelButton.Text = "Cancel";
            this.cancelButton.UseVisualStyleBackColor = true;
            //
            // EditNestInfoForm
            //
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.None;
            this.CancelButton = this.cancelButton;
            this.ClientSize = new System.Drawing.Size(600, 452);
            this.Controls.Add(this.tabControl1);
            this.Controls.Add(this.bottomPanel1);
            this.Font = new System.Drawing.Font("Microsoft Sans Serif", 9.75F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedSingle;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.Name = "EditNestInfoForm";
            this.ShowIcon = false;
            this.ShowInTaskbar = false;
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "Edit Nest";
            this.tabControl1.ResumeLayout(false);
            this.infoPage.ResumeLayout(false);
            this.infoPage.PerformLayout();
            this.nestGroup.ResumeLayout(false);
            this.nestTable.ResumeLayout(false);
            this.nestTable.PerformLayout();
            this.unitsPanel.ResumeLayout(false);
            this.unitsPanel.PerformLayout();
            this.materialGroup.ResumeLayout(false);
            this.materialTable.ResumeLayout(false);
            this.materialTable.PerformLayout();
            this.defaultsPage.ResumeLayout(false);
            this.defaultsPage.PerformLayout();
            this.notesPage.ResumeLayout(false);
            this.notesPage.PerformLayout();
            this.bottomPanel1.ResumeLayout(false);
            this.ResumeLayout(false);

        }

        #endregion

        private System.Windows.Forms.TabControl tabControl1;
        private System.Windows.Forms.TabPage infoPage;
        private System.Windows.Forms.GroupBox nestGroup;
        private System.Windows.Forms.TableLayoutPanel nestTable;
        private System.Windows.Forms.Label labelName;
        private System.Windows.Forms.TextBox nameBox;
        private System.Windows.Forms.Label labelCustomer;
        private System.Windows.Forms.ComboBox customerBox;
        private System.Windows.Forms.Label labelJobNumber;
        private System.Windows.Forms.ComboBox jobNumberBox;
        private System.Windows.Forms.Label labelStatus;
        private System.Windows.Forms.ComboBox statusBox;
        private System.Windows.Forms.Label labelMadeBy;
        private System.Windows.Forms.TextBox madeByBox;
        private System.Windows.Forms.Label labelUnits;
        private System.Windows.Forms.FlowLayoutPanel unitsPanel;
        private System.Windows.Forms.RadioButton inchesButton;
        private System.Windows.Forms.RadioButton millimetersButton;
        private System.Windows.Forms.GroupBox materialGroup;
        private System.Windows.Forms.TableLayoutPanel materialTable;
        private System.Windows.Forms.Label labelMaterial;
        private System.Windows.Forms.ComboBox materialBox;
        private System.Windows.Forms.Label labelThickness;
        private OpenNest.Controls.ThicknessComboBox thicknessBox;
        private System.Windows.Forms.Label labelProcess;
        private System.Windows.Forms.ComboBox processBox;
        private System.Windows.Forms.Label machineWarningLabel;
        private System.Windows.Forms.Label datesLabel;
        private System.Windows.Forms.TabPage defaultsPage;
        private System.Windows.Forms.Label defaultsLabel;
        private OpenNest.Controls.PlateSettingsEditor plateSettings;
        private System.Windows.Forms.CheckBox useForNewNestsBox;
        private System.Windows.Forms.Label labelDefaultCost;
        private System.Windows.Forms.TextBox defaultCostBox;
        private System.Windows.Forms.Label defaultCostHint;
        private System.Windows.Forms.TabPage notesPage;
        private System.Windows.Forms.TextBox notesBox;
        private OpenNest.Controls.BottomPanel bottomPanel1;
        private System.Windows.Forms.Label releaseLabel;
        private System.Windows.Forms.Button applyButton;
        private System.Windows.Forms.Button cancelButton;
        private System.Windows.Forms.ToolTip toolTip;
    }
}
