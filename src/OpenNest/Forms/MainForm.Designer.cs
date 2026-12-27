namespace OpenNest.Forms
{
    partial class MainForm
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
            // Keep the MDI hierarchy alive until a cutting worker has joined.
            if (disposing && DeferCuttingDisposal())
                return;
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            if (disposing)
            {
                updaterStatus?.Dispose();
                statusStripToolTips?.Dispose();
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
            menuStrip1 = new System.Windows.Forms.MenuStrip();
            mnuFile = new System.Windows.Forms.ToolStripMenuItem();
            mnuFileNew = new System.Windows.Forms.ToolStripMenuItem();
            mnuFileOpen = new System.Windows.Forms.ToolStripMenuItem();
            mnuFileImportBom = new System.Windows.Forms.ToolStripMenuItem();
            mnuFileDrawingLibrary = new System.Windows.Forms.ToolStripMenuItem();
            mnuFileDrawingSets = new System.Windows.Forms.ToolStripMenuItem();
            toolStripMenuItem1 = new System.Windows.Forms.ToolStripSeparator();
            mnuFileSave = new System.Windows.Forms.ToolStripMenuItem();
            mnuFileSaveAs = new System.Windows.Forms.ToolStripMenuItem();
            toolStripMenuItem2 = new System.Windows.Forms.ToolStripSeparator();
            mnuFileExport = new System.Windows.Forms.ToolStripMenuItem();
            mnuFileExportAll = new System.Windows.Forms.ToolStripMenuItem();
            mnuFileViewNestReport = new System.Windows.Forms.ToolStripMenuItem();
            mnuFileReportsSeparator = new System.Windows.Forms.ToolStripSeparator();
            mnuFileViewPartPrintouts = new System.Windows.Forms.ToolStripMenuItem();
            mnuFileViewPartLabels = new System.Windows.Forms.ToolStripMenuItem();
            mnuFilePackagesSeparator = new System.Windows.Forms.ToolStripSeparator();
            mnuFileExportPackage = new System.Windows.Forms.ToolStripMenuItem();
            mnuFilePastPackages = new System.Windows.Forms.ToolStripMenuItem();
            toolStripMenuItem3 = new System.Windows.Forms.ToolStripSeparator();
            mnuFileExit = new System.Windows.Forms.ToolStripMenuItem();
            mnuEdit = new System.Windows.Forms.ToolStripMenuItem();
            mnuEditUndo = new System.Windows.Forms.ToolStripMenuItem();
            mnuEditRedo = new System.Windows.Forms.ToolStripMenuItem();
            mnuEditUndoSeparator = new System.Windows.Forms.ToolStripSeparator();
            mnuEditCut = new System.Windows.Forms.ToolStripMenuItem();
            mnuEditCopy = new System.Windows.Forms.ToolStripMenuItem();
            mnuEditPaste = new System.Windows.Forms.ToolStripMenuItem();
            mnuEditPasteInPlace = new System.Windows.Forms.ToolStripMenuItem();
            toolStripMenuItem4 = new System.Windows.Forms.ToolStripSeparator();
            mnuEditSelectAll = new System.Windows.Forms.ToolStripMenuItem();
            mnuView = new System.Windows.Forms.ToolStripMenuItem();
            mnuViewOverlapCheck = new System.Windows.Forms.ToolStripMenuItem();
            mnuOverlapOff = new System.Windows.Forms.ToolStripMenuItem();
            mnuOverlapAreas = new System.Windows.Forms.ToolStripMenuItem();
            mnuOverlapCentroids = new System.Windows.Forms.ToolStripMenuItem();
            mnuOverlapBoth = new System.Windows.Forms.ToolStripMenuItem();
            mnuViewDrawRapids = new System.Windows.Forms.ToolStripMenuItem();
            mnuViewDrawPiercePoints = new System.Windows.Forms.ToolStripMenuItem();
            mnuViewDrawBounds = new System.Windows.Forms.ToolStripMenuItem();
            mnuViewDrawOffset = new System.Windows.Forms.ToolStripMenuItem();
            mnuViewDrawCutDirection = new System.Windows.Forms.ToolStripMenuItem();
            mnuViewDrawSupport = new System.Windows.Forms.ToolStripMenuItem();
            mnuViewShowBendLines = new System.Windows.Forms.ToolStripMenuItem();
            toolStripMenuItem5 =new System.Windows.Forms.ToolStripSeparator();
            mnuViewZoomTo = new System.Windows.Forms.ToolStripMenuItem();
            mnuViewZoomToArea = new System.Windows.Forms.ToolStripMenuItem();
            mnuViewZoomToFit = new System.Windows.Forms.ToolStripMenuItem();
            mnuViewZoomToPlate = new System.Windows.Forms.ToolStripMenuItem();
            mnuViewZoomToSelected = new System.Windows.Forms.ToolStripMenuItem();
            mnuViewZoomIn = new System.Windows.Forms.ToolStripMenuItem();
            mnuViewZoomOut = new System.Windows.Forms.ToolStripMenuItem();
            mnuTools = new System.Windows.Forms.ToolStripMenuItem();
            mnuToolsMeasureArea = new System.Windows.Forms.ToolStripMenuItem();
            mnuToolsDimension = new System.Windows.Forms.ToolStripMenuItem();
            mnuToolsBestFitViewer = new System.Windows.Forms.ToolStripMenuItem();
            toolStripMenuItem14 = new System.Windows.Forms.ToolStripSeparator();
            mnuToolsMachineConfig = new System.Windows.Forms.ToolStripMenuItem();
            mnuToolsNestDefaults = new System.Windows.Forms.ToolStripMenuItem();
            mnuToolsShopRates = new System.Windows.Forms.ToolStripMenuItem();
            mnuToolsSaveCurrentAsDefaults = new System.Windows.Forms.ToolStripMenuItem();
            mnuToolsOptions = new System.Windows.Forms.ToolStripMenuItem();
            toolStripMenuItem15 = new System.Windows.Forms.ToolStripSeparator();
            mnuSetOffsetIncrement = new System.Windows.Forms.ToolStripMenuItem();
            mnuSetRotationIncrement = new System.Windows.Forms.ToolStripMenuItem();
            mnuNest = new System.Windows.Forms.ToolStripMenuItem();
            mnuNestEdit = new System.Windows.Forms.ToolStripMenuItem();
            mnuNestClamps = new System.Windows.Forms.ToolStripMenuItem();
            mnuNestSupportGrid = new System.Windows.Forms.ToolStripMenuItem();
            mnuNestMachine = new System.Windows.Forms.ToolStripMenuItem();
            mnuNestImportDrawing = new System.Windows.Forms.ToolStripMenuItem();
            mnuNestShapeLibrary = new System.Windows.Forms.ToolStripMenuItem();
            mnuNestDrawingLibrary = new System.Windows.Forms.ToolStripMenuItem();
            mnuNestUpdateDrawings = new System.Windows.Forms.ToolStripMenuItem();
            toolStripMenuItem7 = new System.Windows.Forms.ToolStripSeparator();
            mnuNestFirstPlate = new System.Windows.Forms.ToolStripMenuItem();
            mnuNestLastPlate = new System.Windows.Forms.ToolStripMenuItem();
            toolStripMenuItem6 = new System.Windows.Forms.ToolStripSeparator();
            mnuNestNextPlate = new System.Windows.Forms.ToolStripMenuItem();
            mnuNestPreviousPlate = new System.Windows.Forms.ToolStripMenuItem();
            toolStripMenuItem12 = new System.Windows.Forms.ToolStripSeparator();
            runAutoNestToolStripMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            mnuNestFillRemainingSpace = new System.Windows.Forms.ToolStripMenuItem();
            mnuNestServerJobs = new System.Windows.Forms.ToolStripMenuItem();
            mnuNestRemoveEmptyPlates = new System.Windows.Forms.ToolStripMenuItem();
            mnuNestClear = new System.Windows.Forms.ToolStripMenuItem();
            mnuNestValidate = new System.Windows.Forms.ToolStripMenuItem();
            mnuNestPost = new System.Windows.Forms.ToolStripMenuItem();
            toolStripMenuItem19 = new System.Windows.Forms.ToolStripSeparator();
            calculateCutTimeToolStripMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            mnuNestCostEstimate = new System.Windows.Forms.ToolStripMenuItem();
            toolStripMenuItem22 = new System.Windows.Forms.ToolStripSeparator();
            mnuNestAutomaticCutOff = new System.Windows.Forms.ToolStripMenuItem();
            mnuNestPlanCutting = new System.Windows.Forms.ToolStripMenuItem();
            mnuNestRemoveLeadIns = new System.Windows.Forms.ToolStripMenuItem();
            mnuNestRemoveImportedLeadIns = new System.Windows.Forms.ToolStripMenuItem();
            mnuPlate = new System.Windows.Forms.ToolStripMenuItem();
            mnuPlateEdit = new System.Windows.Forms.ToolStripMenuItem();
            mnuPlateSetAsDefault = new System.Windows.Forms.ToolStripMenuItem();
            toolStripMenuItem18 = new System.Windows.Forms.ToolStripSeparator();
            mnuPlateRotate = new System.Windows.Forms.ToolStripMenuItem();
            mnuPlateRotateCw = new System.Windows.Forms.ToolStripMenuItem();
            mnuPlateRotateCcw = new System.Windows.Forms.ToolStripMenuItem();
            toolStripSeparator2 = new System.Windows.Forms.ToolStripSeparator();
            mnuPlateRotate180 = new System.Windows.Forms.ToolStripMenuItem();
            mnuResizeToFitParts = new System.Windows.Forms.ToolStripMenuItem();
            toolStripMenuItem13 = new System.Windows.Forms.ToolStripSeparator();
            mnuPlateArrange = new System.Windows.Forms.ToolStripMenuItem();
            mnuPlateAlignLeft = new System.Windows.Forms.ToolStripMenuItem();
            mnuPlateAlignRight = new System.Windows.Forms.ToolStripMenuItem();
            mnuPlateAlignTop = new System.Windows.Forms.ToolStripMenuItem();
            mnuPlateAlignBottom = new System.Windows.Forms.ToolStripMenuItem();
            toolStripMenuItem11 = new System.Windows.Forms.ToolStripSeparator();
            mnuPlateAlignHorizontal = new System.Windows.Forms.ToolStripMenuItem();
            mnuPlateAlignVertically = new System.Windows.Forms.ToolStripMenuItem();
            toolStripMenuItem8 = new System.Windows.Forms.ToolStripSeparator();
            mnuPlateEvenlySpaceHorizontal = new System.Windows.Forms.ToolStripMenuItem();
            mnuPlateEvenlySpaceVertical = new System.Windows.Forms.ToolStripMenuItem();
            toolStripMenuItem23 = new System.Windows.Forms.ToolStripSeparator();
            centerPartsToolStripMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            toolStripMenuItem24 = new System.Windows.Forms.ToolStripSeparator();
            mnuPlatePatternTile = new System.Windows.Forms.ToolStripMenuItem();
            mnuPlateExpandSpacing = new System.Windows.Forms.ToolStripMenuItem();
            mnuPlateFixSpacing = new System.Windows.Forms.ToolStripMenuItem();
            toolStripMenuItemCommonLine = new System.Windows.Forms.ToolStripSeparator();
            mnuPlateJoinCommonLine = new System.Windows.Forms.ToolStripMenuItem();
            mnuPlateRemoveCommonLine = new System.Windows.Forms.ToolStripMenuItem();
            mnuPlateCutCommonLinesTwice = new System.Windows.Forms.ToolStripMenuItem();
            mnuSequenceParts = new System.Windows.Forms.ToolStripMenuItem();
            manualSequenceToolStripMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            sequenceByPathToolStripMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            mnuPlateSimulateCutting = new System.Windows.Forms.ToolStripMenuItem();
            toolStripMenuItem21 = new System.Windows.Forms.ToolStripSeparator();
            mnuPlatePlanCutting = new System.Windows.Forms.ToolStripMenuItem();
            mnuPlatePlaceLeadIn = new System.Windows.Forms.ToolStripMenuItem();
            mnuPlateRemoveLeadIns = new System.Windows.Forms.ToolStripMenuItem();
            toolStripMenuItem20 = new System.Windows.Forms.ToolStripSeparator();
            mnuPlateViewInCad = new System.Windows.Forms.ToolStripMenuItem();
            mnuPlateCutOff = new System.Windows.Forms.ToolStripMenuItem();
            mnuPlateTrimExtendCutOff = new System.Windows.Forms.ToolStripMenuItem();
            mnuPlateEditClamps = new System.Windows.Forms.ToolStripMenuItem();
            mnuPlateGrainMark = new System.Windows.Forms.ToolStripMenuItem();
            mnuPlateAutomaticCutOff = new System.Windows.Forms.ToolStripMenuItem();
            mnuWindow = new System.Windows.Forms.ToolStripMenuItem();
            mnuWindowCascade = new System.Windows.Forms.ToolStripMenuItem();
            mnuWindowTileVertical = new System.Windows.Forms.ToolStripMenuItem();
            mnuWindowTileHorizontal = new System.Windows.Forms.ToolStripMenuItem();
            toolStripMenuItem10 = new System.Windows.Forms.ToolStripSeparator();
            closeToolStripMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            mnuCloseAll = new System.Windows.Forms.ToolStripMenuItem();
            statusStrip1 = new System.Windows.Forms.StatusStrip();
            statusLabel1 = new System.Windows.Forms.ToolStripStatusLabel();
            locationStatusLabel = new System.Windows.Forms.ToolStripStatusLabel();
            spacerLabel = new System.Windows.Forms.ToolStripStatusLabel();
            machineStatusLabel = new System.Windows.Forms.ToolStripStatusLabel();
            materialStatusLabel = new System.Windows.Forms.ToolStripStatusLabel();
            plateUtilStatusLabel = new System.Windows.Forms.ToolStripStatusLabel();
            selectionStatusLabel = new System.Windows.Forms.ToolStripStatusLabel();
            toolStrip1 = new System.Windows.Forms.ToolStrip();
            btnNew = new System.Windows.Forms.ToolStripButton();
            btnOpen = new System.Windows.Forms.ToolStripButton();
            btnSave = new System.Windows.Forms.ToolStripButton();
            btnSaveAs = new System.Windows.Forms.ToolStripButton();
            toolStripSeparator1 = new System.Windows.Forms.ToolStripSeparator();
            engineLabel = new System.Windows.Forms.ToolStripLabel();
            engineComboBox = new System.Windows.Forms.ToolStripComboBox();
            btnAutoNest = new System.Windows.Forms.ToolStripButton();
            btnShowRemnants = new System.Windows.Forms.ToolStripButton();
            toolStripSeparator5 = new System.Windows.Forms.ToolStripSeparator();
            btnCutOff = new System.Windows.Forms.ToolStripButton();
            btnTrimExtendCutOff = new System.Windows.Forms.ToolStripButton();
            btnDimension = new System.Windows.Forms.ToolStripButton();
            pEPToolStripMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            openNestToolStripMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            menuStrip1.SuspendLayout();
            statusStrip1.SuspendLayout();
            toolStrip1.SuspendLayout();
            SuspendLayout();
            // 
            // menuStrip1
            // 
            menuStrip1.Items.AddRange(new System.Windows.Forms.ToolStripItem[] { mnuFile, mnuEdit, mnuView, mnuTools, mnuNest, mnuPlate, mnuWindow });
            menuStrip1.Location = new System.Drawing.Point(0, 0);
            menuStrip1.MdiWindowListItem = mnuWindow;
            menuStrip1.Name = "menuStrip1";
            menuStrip1.Padding = new System.Windows.Forms.Padding(7, 2, 0, 2);
            menuStrip1.Size = new System.Drawing.Size(1281, 24);
            menuStrip1.TabIndex = 7;
            menuStrip1.Text = "menuStrip1";
            // 
            // mnuFile
            // 
            mnuFile.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] { mnuFileNew, mnuFileOpen, mnuFileImportBom, mnuFileDrawingLibrary, mnuFileDrawingSets, toolStripMenuItem1, mnuFileSave, mnuFileSaveAs, toolStripMenuItem2, mnuFileExport, mnuFileExportAll, mnuFileReportsSeparator, mnuFileViewNestReport, mnuFileViewPartPrintouts, mnuFileViewPartLabels, mnuFilePackagesSeparator, mnuFileExportPackage, mnuFilePastPackages, toolStripMenuItem3, mnuFileExit });
            mnuFile.Name = "mnuFile";
            mnuFile.DropDownOpening += FileMenu_Opening;
            mnuFile.Size = new System.Drawing.Size(37, 20);
            mnuFile.Text = "&File";
            // 
            // mnuFileNew
            // 
            mnuFileNew.Image = Properties.Resources.doc_new;
            mnuFileNew.Name = "mnuFileNew";
            mnuFileNew.ShortcutKeys = System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.N;
            mnuFileNew.Size = new System.Drawing.Size(146, 22);
            mnuFileNew.Text = "New";
            mnuFileNew.Click += New_Click;
            // 
            // mnuFileOpen
            //
            mnuFileOpen.Image = Properties.Resources.doc_open;
            mnuFileOpen.Name = "mnuFileOpen";
            mnuFileOpen.ShortcutKeys = System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.O;
            mnuFileOpen.Size = new System.Drawing.Size(146, 22);
            mnuFileOpen.Text = "Open";
            mnuFileOpen.Click += Open_Click;
            //
            // mnuFileImportBom
            //
            mnuFileImportBom.Name = "mnuFileImportBom";
            mnuFileImportBom.Size = new System.Drawing.Size(180, 22);
            mnuFileImportBom.Text = "Import BOM...";
            mnuFileImportBom.Click += ImportBom_Click;
            //
            // mnuFileDrawingLibrary
            //
            mnuFileDrawingLibrary.Name = "mnuFileDrawingLibrary";
            mnuFileDrawingLibrary.Size = new System.Drawing.Size(180, 22);
            mnuFileDrawingLibrary.Text = "Drawing Library...";
            mnuFileDrawingLibrary.Click += FileDrawingLibrary_Click;
            //
            // mnuFileDrawingSets
            //
            mnuFileDrawingSets.Name = "mnuFileDrawingSets";
            mnuFileDrawingSets.Size = new System.Drawing.Size(180, 22);
            mnuFileDrawingSets.Text = "Drawing Sets...";
            mnuFileDrawingSets.Click += DrawingSets_Click;
            //
            // toolStripMenuItem1
            // 
            toolStripMenuItem1.Name = "toolStripMenuItem1";
            toolStripMenuItem1.Size = new System.Drawing.Size(143, 6);
            // 
            // mnuFileSave
            // 
            mnuFileSave.Enabled = false;
            mnuFileSave.Image = Properties.Resources.save;
            mnuFileSave.Name = "mnuFileSave";
            mnuFileSave.ShortcutKeys = System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.S;
            mnuFileSave.Size = new System.Drawing.Size(146, 22);
            mnuFileSave.Text = "Save";
            mnuFileSave.Click += Save_Click;
            // 
            // mnuFileSaveAs
            // 
            mnuFileSaveAs.Enabled = false;
            mnuFileSaveAs.Image = Properties.Resources.save_as;
            mnuFileSaveAs.Name = "mnuFileSaveAs";
            mnuFileSaveAs.Size = new System.Drawing.Size(146, 22);
            mnuFileSaveAs.Text = "Save As";
            mnuFileSaveAs.Click += SaveAs_Click;
            // 
            // toolStripMenuItem2
            // 
            toolStripMenuItem2.Name = "toolStripMenuItem2";
            toolStripMenuItem2.Size = new System.Drawing.Size(143, 6);
            // 
            // mnuFileExport
            // 
            mnuFileExport.Name = "mnuFileExport";
            mnuFileExport.Size = new System.Drawing.Size(146, 22);
            mnuFileExport.Text = "Export Plate...";
            mnuFileExport.Click += Export_Click;
            // 
            // mnuFileExportAll
            // 
            mnuFileExportAll.Name = "mnuFileExportAll";
            mnuFileExportAll.Size = new System.Drawing.Size(146, 22);
            mnuFileExportAll.Text = "Export All Plates...";
            mnuFileExportAll.Click += ExportAll_Click;
            // 
            // mnuFileReportsSeparator
            // 
            mnuFileReportsSeparator.Name = "mnuFileReportsSeparator";
            mnuFileReportsSeparator.Size = new System.Drawing.Size(143, 6);
            // 
            // mnuFileViewNestReport
            // 
            mnuFileViewNestReport.Enabled = false;
            mnuFileViewNestReport.Name = "mnuFileViewNestReport";
            mnuFileViewNestReport.Size = new System.Drawing.Size(146, 22);
            mnuFileViewNestReport.Text = "Nest Report...";
            mnuFileViewNestReport.Click += ViewNestReport_Click;
            // 
            // mnuFileViewPartPrintouts
            // 
            mnuFileViewPartPrintouts.Enabled = false;
            mnuFileViewPartPrintouts.Name = "mnuFileViewPartPrintouts";
            mnuFileViewPartPrintouts.Size = new System.Drawing.Size(146, 22);
            mnuFileViewPartPrintouts.Text = "Part Printouts...";
            mnuFileViewPartPrintouts.Click += ViewPartPrintouts_Click;
            // 
            // mnuFileViewPartLabels
            // 
            mnuFileViewPartLabels.Enabled = false;
            mnuFileViewPartLabels.Name = "mnuFileViewPartLabels";
            mnuFileViewPartLabels.Size = new System.Drawing.Size(146, 22);
            mnuFileViewPartLabels.Text = "Part Labels...";
            mnuFileViewPartLabels.Click += ViewPartLabels_Click;
            // 
            // mnuFilePackagesSeparator
            // 
            mnuFilePackagesSeparator.Name = "mnuFilePackagesSeparator";
            mnuFilePackagesSeparator.Size = new System.Drawing.Size(143, 6);
            // 
            // mnuFileExportPackage
            // 
            mnuFileExportPackage.Enabled = false;
            mnuFileExportPackage.Name = "mnuFileExportPackage";
            mnuFileExportPackage.Size = new System.Drawing.Size(146, 22);
            mnuFileExportPackage.Text = "Export Package...";
            mnuFileExportPackage.Click += ExportPackage_Click;
            // 
            // mnuFilePastPackages
            // 
            mnuFilePastPackages.Name = "mnuFilePastPackages";
            mnuFilePastPackages.Size = new System.Drawing.Size(146, 22);
            mnuFilePastPackages.Text = "Past Packages...";
            mnuFilePastPackages.Click += PastPackages_Click;
            // 
            // toolStripMenuItem3
            // 
            toolStripMenuItem3.Name = "toolStripMenuItem3";
            toolStripMenuItem3.Size = new System.Drawing.Size(143, 6);
            // 
            // mnuFileExit
            // 
            mnuFileExit.Name = "mnuFileExit";
            mnuFileExit.ShortcutKeys = System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Q;
            mnuFileExit.Size = new System.Drawing.Size(146, 22);
            mnuFileExit.Text = "Exit";
            mnuFileExit.Click += Exit_Click;
            // 
            // mnuEdit
            // 
            mnuEdit.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] { mnuEditUndo, mnuEditRedo, mnuEditUndoSeparator, mnuEditCut, mnuEditCopy, mnuEditPaste, mnuEditPasteInPlace, toolStripMenuItem4, mnuEditSelectAll });
            mnuEdit.Name = "mnuEdit";
            mnuEdit.Size = new System.Drawing.Size(39, 20);
            mnuEdit.Text = "&Edit";
            mnuEdit.DropDownOpening += EditMenu_DropDownOpening;
            //
            // mnuEditUndo
            //
            mnuEditUndo.Enabled = false;
            mnuEditUndo.Name = "mnuEditUndo";
            mnuEditUndo.ShortcutKeyDisplayString = "Ctrl+Z";
            mnuEditUndo.Size = new System.Drawing.Size(164, 22);
            mnuEditUndo.Text = "Undo";
            mnuEditUndo.Click += EditUndo_Click;
            //
            // mnuEditRedo
            //
            mnuEditRedo.Enabled = false;
            mnuEditRedo.Name = "mnuEditRedo";
            mnuEditRedo.ShortcutKeyDisplayString = "Ctrl+Y";
            mnuEditRedo.Size = new System.Drawing.Size(164, 22);
            mnuEditRedo.Text = "Redo";
            mnuEditRedo.Click += EditRedo_Click;
            //
            // mnuEditUndoSeparator
            //
            mnuEditUndoSeparator.Name = "mnuEditUndoSeparator";
            mnuEditUndoSeparator.Size = new System.Drawing.Size(161, 6);
            // 
            // mnuEditCut
            // 
            mnuEditCut.Name = "mnuEditCut";
            mnuEditCut.ShortcutKeys = System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.X;
            mnuEditCut.Size = new System.Drawing.Size(164, 22);
            mnuEditCut.Text = "Cut";
            mnuEditCut.Click += EditCut_Click;
            // 
            // mnuEditCopy
            // 
            mnuEditCopy.Name = "mnuEditCopy";
            mnuEditCopy.ShortcutKeys = System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.C;
            mnuEditCopy.Size = new System.Drawing.Size(164, 22);
            mnuEditCopy.Text = "Copy";
            mnuEditCopy.Click += EditCopy_Click;
            // 
            // mnuEditPaste
            // 
            mnuEditPaste.Enabled = false;
            mnuEditPaste.Name = "mnuEditPaste";
            mnuEditPaste.ShortcutKeys = System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.V;
            mnuEditPaste.Size = new System.Drawing.Size(212, 22);
            mnuEditPaste.Text = "Paste";
            mnuEditPaste.Click += EditPaste_Click;
            // 
            // mnuEditPasteInPlace
            // 
            mnuEditPasteInPlace.Enabled = false;
            mnuEditPasteInPlace.Name = "mnuEditPasteInPlace";
            mnuEditPasteInPlace.ShortcutKeys = System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Shift | System.Windows.Forms.Keys.V;
            mnuEditPasteInPlace.Size = new System.Drawing.Size(212, 22);
            mnuEditPasteInPlace.Text = "Paste in Place";
            mnuEditPasteInPlace.Click += EditPasteInPlace_Click;
            // 
            // toolStripMenuItem4
            // 
            toolStripMenuItem4.Name = "toolStripMenuItem4";
            toolStripMenuItem4.Size = new System.Drawing.Size(161, 6);
            // 
            // mnuEditSelectAll
            // 
            mnuEditSelectAll.Name = "mnuEditSelectAll";
            mnuEditSelectAll.ShortcutKeys = System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.A;
            mnuEditSelectAll.Size = new System.Drawing.Size(164, 22);
            mnuEditSelectAll.Text = "Select All";
            mnuEditSelectAll.Click += EditSelectAll_Click;
            // 
            // mnuView
            // 
            mnuView.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] { mnuViewDrawRapids, mnuViewDrawPiercePoints, mnuViewDrawBounds, mnuViewDrawOffset, mnuViewDrawCutDirection, mnuViewDrawSupport, mnuViewShowBendLines, mnuViewOverlapCheck, toolStripMenuItem5, mnuViewZoomTo, mnuViewZoomIn, mnuViewZoomOut });
            mnuView.Name = "mnuView";
            mnuView.Size = new System.Drawing.Size(44, 20);
            mnuView.Text = "&View";
            mnuView.DropDownOpening += OverlapMenu_Opening;
            //
            // mnuViewOverlapCheck
            //
            mnuViewOverlapCheck.Name = "mnuViewOverlapCheck";
            mnuViewOverlapCheck.Text = "Overlap Check";
            mnuViewOverlapCheck.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] { mnuOverlapOff, mnuOverlapAreas, mnuOverlapCentroids, mnuOverlapBoth });
            mnuViewOverlapCheck.DropDownOpening += OverlapMenu_Opening;
            //
            // mnuOverlapOff
            //
            mnuOverlapOff.Name = "mnuOverlapOff";
            mnuOverlapOff.Text = "Off";
            mnuOverlapOff.Click += OverlapOff_Click;
            //
            // mnuOverlapAreas
            //
            mnuOverlapAreas.Name = "mnuOverlapAreas";
            mnuOverlapAreas.Text = "Areas";
            mnuOverlapAreas.Click += OverlapAreas_Click;
            //
            // mnuOverlapCentroids
            //
            mnuOverlapCentroids.Name = "mnuOverlapCentroids";
            mnuOverlapCentroids.Text = "Markers";
            mnuOverlapCentroids.Click += OverlapCentroids_Click;
            //
            // mnuOverlapBoth
            //
            mnuOverlapBoth.Name = "mnuOverlapBoth";
            mnuOverlapBoth.Text = "Both";
            mnuOverlapBoth.Click += OverlapBoth_Click;
            // 
            // mnuViewDrawRapids
            // 
            mnuViewDrawRapids.Name = "mnuViewDrawRapids";
            mnuViewDrawRapids.Size = new System.Drawing.Size(222, 22);
            mnuViewDrawRapids.Text = "Draw Rapids";
            mnuViewDrawRapids.Click += ToggleDrawRapids_Click;
            //
            // mnuViewDrawPiercePoints
            //
            mnuViewDrawPiercePoints.CheckOnClick = true;
            mnuViewDrawPiercePoints.Name = "mnuViewDrawPiercePoints";
            mnuViewDrawPiercePoints.Size = new System.Drawing.Size(222, 22);
            mnuViewDrawPiercePoints.Text = "Draw Pierce Points";
            mnuViewDrawPiercePoints.Click += ToggleDrawPiercePoints_Click;
            //
            // mnuViewDrawBounds
            // 
            mnuViewDrawBounds.CheckOnClick = true;
            mnuViewDrawBounds.Name = "mnuViewDrawBounds";
            mnuViewDrawBounds.Size = new System.Drawing.Size(222, 22);
            mnuViewDrawBounds.Text = "Draw Bounds";
            mnuViewDrawBounds.Click += ToggleDrawBounds_Click;
            // 
            // mnuViewDrawOffset
            // 
            mnuViewDrawOffset.CheckOnClick = true;
            mnuViewDrawOffset.Name = "mnuViewDrawOffset";
            mnuViewDrawOffset.Size = new System.Drawing.Size(222, 22);
            mnuViewDrawOffset.Text = "Draw Offset";
            mnuViewDrawOffset.Click += ToggleDrawOffset_Click;
            //
            // mnuViewDrawCutDirection
            //
            mnuViewDrawCutDirection.CheckOnClick = true;
            mnuViewDrawCutDirection.Name = "mnuViewDrawCutDirection";
            mnuViewDrawCutDirection.Size = new System.Drawing.Size(222, 22);
            mnuViewDrawCutDirection.Text = "Draw Cut Direction";
            mnuViewDrawCutDirection.Click += ToggleDrawCutDirection_Click;
            //
            // mnuViewDrawSupport
            //
            mnuViewDrawSupport.CheckOnClick = true;
            mnuViewDrawSupport.Name = "mnuViewDrawSupport";
            mnuViewDrawSupport.Size = new System.Drawing.Size(222, 22);
            mnuViewDrawSupport.Text = "Draw Support";
            mnuViewDrawSupport.Click += ToggleDrawSupport_Click;
            //
            // mnuViewShowBendLines
            //
            mnuViewShowBendLines.CheckOnClick = true;
            mnuViewShowBendLines.Name = "mnuViewShowBendLines";
            mnuViewShowBendLines.Size = new System.Drawing.Size(222, 22);
            mnuViewShowBendLines.Text = "Show Bend Lines";
            mnuViewShowBendLines.ToolTipText = "Show bend lines on bent parts, colored by how each runs against the plate's grain";
            mnuViewShowBendLines.Click += ToggleShowBendLines_Click;
            //
            // toolStripMenuItem5
            // 
            toolStripMenuItem5.Name = "toolStripMenuItem5";
            toolStripMenuItem5.Size = new System.Drawing.Size(219, 6);
            // 
            // mnuViewZoomTo
            // 
            mnuViewZoomTo.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] { mnuViewZoomToArea, mnuViewZoomToFit, mnuViewZoomToPlate, mnuViewZoomToSelected });
            mnuViewZoomTo.Name = "mnuViewZoomTo";
            mnuViewZoomTo.Size = new System.Drawing.Size(222, 22);
            mnuViewZoomTo.Text = "Zoom To";
            // 
            // mnuViewZoomToArea
            // 
            mnuViewZoomToArea.Image = Properties.Resources.zoom_area;
            mnuViewZoomToArea.Name = "mnuViewZoomToArea";
            mnuViewZoomToArea.Size = new System.Drawing.Size(118, 22);
            mnuViewZoomToArea.Text = "Area";
            mnuViewZoomToArea.Click += ZoomToArea_Click;
            // 
            // mnuViewZoomToFit
            // 
            mnuViewZoomToFit.Image = Properties.Resources.zoom_all;
            mnuViewZoomToFit.Name = "mnuViewZoomToFit";
            mnuViewZoomToFit.Size = new System.Drawing.Size(118, 22);
            mnuViewZoomToFit.Text = "Fit";
            mnuViewZoomToFit.Click += ZoomToFit_Click;
            // 
            // mnuViewZoomToPlate
            // 
            mnuViewZoomToPlate.Name = "mnuViewZoomToPlate";
            mnuViewZoomToPlate.Size = new System.Drawing.Size(118, 22);
            mnuViewZoomToPlate.Text = "Plate";
            mnuViewZoomToPlate.Click += ZoomToPlate_Click;
            // 
            // mnuViewZoomToSelected
            // 
            mnuViewZoomToSelected.Name = "mnuViewZoomToSelected";
            mnuViewZoomToSelected.Size = new System.Drawing.Size(118, 22);
            mnuViewZoomToSelected.Text = "Selected";
            mnuViewZoomToSelected.Click += ZoomToSelected_Click;
            // 
            // mnuViewZoomIn
            // 
            mnuViewZoomIn.Image = Properties.Resources.zoom_in;
            mnuViewZoomIn.Name = "mnuViewZoomIn";
            mnuViewZoomIn.ShortcutKeys = System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Oemplus;
            mnuViewZoomIn.Size = new System.Drawing.Size(222, 22);
            mnuViewZoomIn.Text = "Zoom In";
            mnuViewZoomIn.Click += ZoomIn_Click;
            // 
            // mnuViewZoomOut
            // 
            mnuViewZoomOut.Image = Properties.Resources.zoom_out;
            mnuViewZoomOut.Name = "mnuViewZoomOut";
            mnuViewZoomOut.ShortcutKeys = System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.OemMinus;
            mnuViewZoomOut.Size = new System.Drawing.Size(222, 22);
            mnuViewZoomOut.Text = "Zoom Out";
            mnuViewZoomOut.Click += ZoomOut_Click;
            // 
            // mnuTools
            // 
            mnuTools.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] { mnuToolsMeasureArea, mnuToolsDimension, mnuToolsBestFitViewer, toolStripMenuItem14, mnuToolsMachineConfig, mnuToolsNestDefaults, mnuToolsShopRates, mnuToolsSaveCurrentAsDefaults, mnuToolsOptions, toolStripMenuItem15, mnuSetOffsetIncrement, mnuSetRotationIncrement });
            mnuTools.Name = "mnuTools";
            mnuTools.Size = new System.Drawing.Size(47, 20);
            mnuTools.Text = "&Tools";
            // 
            // mnuToolsMeasureArea
            // 
            mnuToolsMeasureArea.Name = "mnuToolsMeasureArea";
            mnuToolsMeasureArea.Size = new System.Drawing.Size(214, 22);
            mnuToolsMeasureArea.Text = "Measure Area";
            mnuToolsMeasureArea.Click += MeasureArea_Click;
            // 
            // mnuToolsDimension
            // 
            mnuToolsDimension.Image = Properties.Resources.dimension;
            mnuToolsDimension.Name = "mnuToolsDimension";
            mnuToolsDimension.Size = new System.Drawing.Size(214, 22);
            mnuToolsDimension.Text = "Dimension";
            mnuToolsDimension.Click += Dimension_Click;
            // 
            // mnuToolsBestFitViewer
            // 
            mnuToolsBestFitViewer.Name = "mnuToolsBestFitViewer";
            mnuToolsBestFitViewer.Size = new System.Drawing.Size(214, 22);
            mnuToolsBestFitViewer.Text = "Best-Fit Viewer";
            mnuToolsBestFitViewer.Click += BestFitViewer_Click;
            //
            // toolStripMenuItem14
            // 
            toolStripMenuItem14.Name = "toolStripMenuItem14";
            toolStripMenuItem14.Size = new System.Drawing.Size(211, 6);
            // 
            // mnuSetOffsetIncrement
            // 
            mnuSetOffsetIncrement.Name = "mnuSetOffsetIncrement";
            mnuSetOffsetIncrement.ShortcutKeys = System.Windows.Forms.Keys.F5;
            mnuSetOffsetIncrement.Size = new System.Drawing.Size(214, 22);
            mnuSetOffsetIncrement.Text = "Set Offset Increment";
            mnuSetOffsetIncrement.Click += SetOffsetIncrement_Click;
            // 
            // mnuSetRotationIncrement
            // 
            mnuSetRotationIncrement.Name = "mnuSetRotationIncrement";
            mnuSetRotationIncrement.ShortcutKeys = System.Windows.Forms.Keys.F6;
            mnuSetRotationIncrement.Size = new System.Drawing.Size(214, 22);
            mnuSetRotationIncrement.Text = "Set Rotation Increment";
            mnuSetRotationIncrement.Click += SetRotationIncrement_Click;
            // 
            // toolStripMenuItem15
            // 
            toolStripMenuItem15.Name = "toolStripMenuItem15";
            toolStripMenuItem15.Size = new System.Drawing.Size(211, 6);
            // 
            // mnuToolsMachineConfig
            //
            mnuToolsMachineConfig.Name = "mnuToolsMachineConfig";
            mnuToolsMachineConfig.Size = new System.Drawing.Size(214, 22);
            mnuToolsMachineConfig.Text = "Machine Configuration...";
            mnuToolsMachineConfig.Click += MachineConfig_Click;
            //
            // mnuToolsNestDefaults
            //
            mnuToolsNestDefaults.Name = "mnuToolsNestDefaults";
            mnuToolsNestDefaults.Size = new System.Drawing.Size(214, 22);
            mnuToolsNestDefaults.Text = "Nest Defaults...";
            mnuToolsNestDefaults.Click += NestDefaults_Click;
            //
            // mnuToolsShopRates
            //
            mnuToolsShopRates.Name = "mnuToolsShopRates";
            mnuToolsShopRates.Size = new System.Drawing.Size(214, 22);
            mnuToolsShopRates.Text = "Shop Rates...";
            mnuToolsShopRates.Click += ShopRates_Click;
            //
            // mnuToolsSaveCurrentAsDefaults
            //
            mnuToolsSaveCurrentAsDefaults.Name = "mnuToolsSaveCurrentAsDefaults";
            mnuToolsSaveCurrentAsDefaults.Size = new System.Drawing.Size(214, 22);
            mnuToolsSaveCurrentAsDefaults.Text = "Save Current Plate as Defaults";
            mnuToolsSaveCurrentAsDefaults.Click += SaveCurrentAsDefaults_Click;
            //
            // mnuToolsOptions
            //
            mnuToolsOptions.Name = "mnuToolsOptions";
            mnuToolsOptions.Size = new System.Drawing.Size(214, 22);
            mnuToolsOptions.Text = "Options";
            mnuToolsOptions.Click += Options_Click;
            // 
            // mnuNest
            // 
            mnuNest.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] { mnuNestEdit, mnuNestMachine, mnuNestClamps, mnuNestSupportGrid, mnuNestImportDrawing, mnuNestShapeLibrary, mnuNestDrawingLibrary, mnuNestUpdateDrawings, toolStripMenuItem7, mnuNestFirstPlate, mnuNestLastPlate, toolStripMenuItem6, mnuNestNextPlate, mnuNestPreviousPlate, toolStripMenuItem12, runAutoNestToolStripMenuItem, mnuNestFillRemainingSpace, mnuNestServerJobs, mnuNestRemoveEmptyPlates, mnuNestClear, mnuNestValidate, mnuNestPost, toolStripMenuItem19, calculateCutTimeToolStripMenuItem, mnuNestCostEstimate, toolStripMenuItem22, mnuNestAutomaticCutOff, mnuNestPlanCutting, mnuNestRemoveLeadIns, mnuNestRemoveImportedLeadIns });
            mnuNest.Name = "mnuNest";
            mnuNest.Size = new System.Drawing.Size(43, 20);
            mnuNest.Text = "&Nest";
            mnuNest.DropDownOpening += NestMenu_Opening;
            // 
            // mnuNestEdit
            // 
            mnuNestEdit.Name = "mnuNestEdit";
            mnuNestEdit.Size = new System.Drawing.Size(205, 22);
            mnuNestEdit.Text = "Edit";
            mnuNestEdit.Click += EditNest_Click;
            //
            // mnuNestMachine
            //
            mnuNestMachine.Name = "mnuNestMachine";
            mnuNestMachine.Size = new System.Drawing.Size(205, 22);
            mnuNestMachine.Text = "Machine";
            // 
            // mnuNestClamps
            // 
            mnuNestClamps.Name = "mnuNestClamps";
            mnuNestClamps.Size = new System.Drawing.Size(205, 22);
            mnuNestClamps.Text = "Clamps...";
            mnuNestClamps.Click += Clamps_Click;
            //
            // mnuNestSupportGrid
            //
            mnuNestSupportGrid.Name = "mnuNestSupportGrid";
            mnuNestSupportGrid.Size = new System.Drawing.Size(205, 22);
            mnuNestSupportGrid.Text = "Support Bed...";
            mnuNestSupportGrid.Click += SupportGrid_Click;
            // 
            // mnuNestImportDrawing
            // 
            mnuNestImportDrawing.Image = Properties.Resources.import;
            mnuNestImportDrawing.Name = "mnuNestImportDrawing";
            mnuNestImportDrawing.Size = new System.Drawing.Size(205, 22);
            mnuNestImportDrawing.Text = "Import Drawing";
            mnuNestImportDrawing.Click += Import_Click;
            //
            // mnuNestShapeLibrary
            //
            mnuNestShapeLibrary.Name = "mnuNestShapeLibrary";
            mnuNestShapeLibrary.Size = new System.Drawing.Size(205, 22);
            mnuNestShapeLibrary.Text = "Shape Library";
            mnuNestShapeLibrary.Click += ShapeLibrary_Click;
            //
            // mnuNestDrawingLibrary
            //
            mnuNestDrawingLibrary.Name = "mnuNestDrawingLibrary";
            mnuNestDrawingLibrary.Size = new System.Drawing.Size(205, 22);
            mnuNestDrawingLibrary.Text = "Add from Drawing Library...";
            mnuNestDrawingLibrary.Click += DrawingLibrary_Click;
            //
            // mnuNestUpdateDrawings
            //
            mnuNestUpdateDrawings.Name = "mnuNestUpdateDrawings";
            mnuNestUpdateDrawings.Size = new System.Drawing.Size(205, 22);
            mnuNestUpdateDrawings.Text = "Update Drawings...";
            mnuNestUpdateDrawings.Click += UpdateDrawings_Click;
            //
            // toolStripMenuItem7
            // 
            toolStripMenuItem7.Name = "toolStripMenuItem7";
            toolStripMenuItem7.Size = new System.Drawing.Size(202, 6);
            // 
            // mnuNestFirstPlate
            // 
            mnuNestFirstPlate.Image = Properties.Resources.move_first;
            mnuNestFirstPlate.Name = "mnuNestFirstPlate";
            mnuNestFirstPlate.Size = new System.Drawing.Size(205, 22);
            mnuNestFirstPlate.Text = "First Plate";
            mnuNestFirstPlate.Click += LoadFirstPlate_Click;
            // 
            // mnuNestLastPlate
            // 
            mnuNestLastPlate.Image = Properties.Resources.move_last;
            mnuNestLastPlate.Name = "mnuNestLastPlate";
            mnuNestLastPlate.Size = new System.Drawing.Size(205, 22);
            mnuNestLastPlate.Text = "Last Plate";
            mnuNestLastPlate.Click += LoadLastPlate_Click;
            // 
            // toolStripMenuItem6
            // 
            toolStripMenuItem6.Name = "toolStripMenuItem6";
            toolStripMenuItem6.Size = new System.Drawing.Size(202, 6);
            // 
            // mnuNestNextPlate
            // 
            mnuNestNextPlate.Image = Properties.Resources.move_next;
            mnuNestNextPlate.Name = "mnuNestNextPlate";
            mnuNestNextPlate.ShortcutKeys = System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Right;
            mnuNestNextPlate.Size = new System.Drawing.Size(205, 22);
            mnuNestNextPlate.Text = "Next Plate";
            mnuNestNextPlate.Click += LoadNextPlate_Click;
            // 
            // mnuNestPreviousPlate
            // 
            mnuNestPreviousPlate.Image = Properties.Resources.move_previous;
            mnuNestPreviousPlate.Name = "mnuNestPreviousPlate";
            mnuNestPreviousPlate.ShortcutKeys = System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Left;
            mnuNestPreviousPlate.Size = new System.Drawing.Size(205, 22);
            mnuNestPreviousPlate.Text = "Previous Plate";
            mnuNestPreviousPlate.Click += LoadPreviousPlate_Click;
            // 
            // toolStripMenuItem12
            // 
            toolStripMenuItem12.Name = "toolStripMenuItem12";
            toolStripMenuItem12.Size = new System.Drawing.Size(202, 6);
            // 
            // runAutoNestToolStripMenuItem
            // 
            runAutoNestToolStripMenuItem.Name = "runAutoNestToolStripMenuItem";
            runAutoNestToolStripMenuItem.Size = new System.Drawing.Size(205, 22);
            runAutoNestToolStripMenuItem.Text = "Auto Nest";
            runAutoNestToolStripMenuItem.Click += RunAutoNest_Click;
            //
            // mnuNestFillRemainingSpace
            //
            mnuNestFillRemainingSpace.Name = "mnuNestFillRemainingSpace";
            mnuNestFillRemainingSpace.Size = new System.Drawing.Size(205, 22);
            mnuNestFillRemainingSpace.Text = "Fill Remaining Space...";
            mnuNestFillRemainingSpace.Click += FillRemainingSpace_Click;
            //
            // mnuNestServerJobs
            //
            mnuNestServerJobs.Name = "mnuNestServerJobs";
            mnuNestServerJobs.Size = new System.Drawing.Size(205, 22);
            mnuNestServerJobs.Text = "My Server Jobs...";
            mnuNestServerJobs.Click += ServerJobs_Click;
            // 
            // mnuNestRemoveEmptyPlates
            // 
            mnuNestRemoveEmptyPlates.Name = "mnuNestRemoveEmptyPlates";
            mnuNestRemoveEmptyPlates.Size = new System.Drawing.Size(205, 22);
            mnuNestRemoveEmptyPlates.Text = "Remove Empty Plates";
            mnuNestRemoveEmptyPlates.Click += RemoveEmptyPlates_Click;
            // 
            // mnuNestClear
            // 
            mnuNestClear.Name = "mnuNestClear";
            mnuNestClear.Size = new System.Drawing.Size(205, 22);
            mnuNestClear.Text = "Clear Nest...";
            mnuNestClear.Click += ClearNest_Click;
            // 
            // mnuNestValidate
            //
            mnuNestValidate.Name = "mnuNestValidate";
            mnuNestValidate.Size = new System.Drawing.Size(205, 22);
            mnuNestValidate.Text = "Validate Nest...";
            mnuNestValidate.Click += ValidateNest_Click;
            //
            // mnuNestPost
            // 
            mnuNestPost.Name = "mnuNestPost";
            mnuNestPost.Size = new System.Drawing.Size(205, 22);
            mnuNestPost.Text = "Post";
            // 
            // toolStripMenuItem19
            // 
            toolStripMenuItem19.Name = "toolStripMenuItem19";
            toolStripMenuItem19.Size = new System.Drawing.Size(202, 6);
            // 
            // calculateCutTimeToolStripMenuItem
            // 
            calculateCutTimeToolStripMenuItem.Name = "calculateCutTimeToolStripMenuItem";
            calculateCutTimeToolStripMenuItem.Size = new System.Drawing.Size(205, 22);
            calculateCutTimeToolStripMenuItem.Text = "Calculate Cut Time";
            calculateCutTimeToolStripMenuItem.Click += CalculateNestCutTime_Click;
            //
            // mnuNestCostEstimate
            //
            mnuNestCostEstimate.Name = "mnuNestCostEstimate";
            mnuNestCostEstimate.Size = new System.Drawing.Size(205, 22);
            mnuNestCostEstimate.Text = "Cost Estimate...";
            mnuNestCostEstimate.Click += CostEstimate_Click;
            //
            // toolStripMenuItem22
            //
            toolStripMenuItem22.Name = "toolStripMenuItem22";
            toolStripMenuItem22.Size = new System.Drawing.Size(202, 6);
            //
            // mnuNestAutomaticCutOff
            //
            mnuNestAutomaticCutOff.Name = "mnuNestAutomaticCutOff";
            mnuNestAutomaticCutOff.Size = new System.Drawing.Size(205, 22);
            mnuNestAutomaticCutOff.Text = "Automatic Scrap Cutoffs (All Plates)...";
            mnuNestAutomaticCutOff.Click += NestAutomaticCutOff_Click;
            //
            // mnuNestPlanCutting
            //
            mnuNestPlanCutting.Name = "mnuNestPlanCutting";
            mnuNestPlanCutting.Size = new System.Drawing.Size(205, 22);
            mnuNestPlanCutting.Text = "Plan Cutting (All Plates)...";
            mnuNestPlanCutting.Click += NestPlanCutting_Click;
            //
            // mnuNestRemoveLeadIns
            //
            mnuNestRemoveLeadIns.Name = "mnuNestRemoveLeadIns";
            mnuNestRemoveLeadIns.Size = new System.Drawing.Size(205, 22);
            mnuNestRemoveLeadIns.Text = "Remove Lead-ins (All Plates)";
            mnuNestRemoveLeadIns.Click += NestRemoveLeadIns_Click;
            //
            // mnuNestRemoveImportedLeadIns
            //
            mnuNestRemoveImportedLeadIns.Name = "mnuNestRemoveImportedLeadIns";
            mnuNestRemoveImportedLeadIns.Size = new System.Drawing.Size(205, 22);
            mnuNestRemoveImportedLeadIns.Text = "Remove Imported Lead-ins...";
            mnuNestRemoveImportedLeadIns.ToolTipText = "Removes lead-ins that came in as cut geometry with the drawings";
            mnuNestRemoveImportedLeadIns.Click += NestRemoveImportedLeadIns_Click;
            //
            // mnuPlate
            //
            mnuPlate.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] { mnuPlateEdit, mnuPlateSetAsDefault, toolStripMenuItem18, mnuPlateCutOff, mnuPlateTrimExtendCutOff, mnuPlateAutomaticCutOff, mnuPlateGrainMark, mnuPlateEditClamps, mnuPlateRotate, mnuResizeToFitParts, toolStripMenuItem13, mnuPlateArrange, mnuSequenceParts, mnuPlateSimulateCutting, toolStripMenuItem21, mnuPlatePlanCutting, mnuPlatePlaceLeadIn, mnuPlateRemoveLeadIns, toolStripMenuItem20, mnuPlateViewInCad });
            mnuPlate.Name = "mnuPlate";
            mnuPlate.Size = new System.Drawing.Size(45, 20);
            mnuPlate.Text = "&Plate";
            // 
            // mnuPlateEdit
            // 
            mnuPlateEdit.Name = "mnuPlateEdit";
            mnuPlateEdit.Size = new System.Drawing.Size(177, 22);
            mnuPlateEdit.Text = "Edit";
            mnuPlateEdit.Click += EditPlate_Click;
            // 
            // mnuPlateSetAsDefault
            // 
            mnuPlateSetAsDefault.Name = "mnuPlateSetAsDefault";
            mnuPlateSetAsDefault.Size = new System.Drawing.Size(177, 22);
            mnuPlateSetAsDefault.Text = "Set as Default";
            mnuPlateSetAsDefault.Click += SetAsNestDefault_Click;
            // 
            // toolStripMenuItem18
            // 
            toolStripMenuItem18.Name = "toolStripMenuItem18";
            toolStripMenuItem18.Size = new System.Drawing.Size(174, 6);
            //
            // mnuPlateCutOff
            //
            mnuPlateCutOff.Name = "mnuPlateCutOff";
            mnuPlateCutOff.Size = new System.Drawing.Size(177, 22);
            mnuPlateCutOff.Text = "Sheet Cut-Off";
            mnuPlateCutOff.Click += CutOff_Click;
            //
            // mnuPlateTrimExtendCutOff
            //
            mnuPlateTrimExtendCutOff.Name = "mnuPlateTrimExtendCutOff";
            mnuPlateTrimExtendCutOff.Size = new System.Drawing.Size(177, 22);
            mnuPlateTrimExtendCutOff.Text = "Trim/Extend Cut-Off";
            mnuPlateTrimExtendCutOff.Click += TrimExtendCutOff_Click;
            //
            // mnuPlateEditClamps
            //
            mnuPlateEditClamps.Name = "mnuPlateEditClamps";
            mnuPlateEditClamps.Size = new System.Drawing.Size(177, 22);
            mnuPlateEditClamps.Text = "Edit Clamps";
            mnuPlateEditClamps.Click += EditClamps_Click;
            //
            // mnuPlateGrainMark
            //
            mnuPlateGrainMark.Name = "mnuPlateGrainMark";
            mnuPlateGrainMark.Size = new System.Drawing.Size(177, 22);
            mnuPlateGrainMark.Text = "Grain Mark";
            mnuPlateGrainMark.ToolTipText = "Place or remove grain marks by hand, etched before anything is cut";
            mnuPlateGrainMark.Click += GrainMark_Click;
            //
            // mnuPlateAutomaticCutOff
            //
            mnuPlateAutomaticCutOff.Name = "mnuPlateAutomaticCutOff";
            mnuPlateAutomaticCutOff.Size = new System.Drawing.Size(215, 22);
            mnuPlateAutomaticCutOff.Text = "Automatic Scrap Cutoffs...";
            mnuPlateAutomaticCutOff.Click += AutomaticCutOff_Click;
            //
            // mnuPlateRotate
            // 
            mnuPlateRotate.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] { mnuPlateRotateCw, mnuPlateRotateCcw, toolStripSeparator2, mnuPlateRotate180 });
            mnuPlateRotate.Name = "mnuPlateRotate";
            mnuPlateRotate.Size = new System.Drawing.Size(177, 22);
            mnuPlateRotate.Text = "Rotate";
            // 
            // mnuPlateRotateCw
            // 
            mnuPlateRotateCw.Image = Properties.Resources.rotate_cw;
            mnuPlateRotateCw.Name = "mnuPlateRotateCw";
            mnuPlateRotateCw.Size = new System.Drawing.Size(121, 22);
            mnuPlateRotateCw.Text = "90° CW";
            mnuPlateRotateCw.Click += RotateCw_Click;
            // 
            // mnuPlateRotateCcw
            // 
            mnuPlateRotateCcw.Image = Properties.Resources.rotate_ccw;
            mnuPlateRotateCcw.Name = "mnuPlateRotateCcw";
            mnuPlateRotateCcw.Size = new System.Drawing.Size(121, 22);
            mnuPlateRotateCcw.Text = "90° CCW";
            mnuPlateRotateCcw.Click += RotateCcw_Click;
            // 
            // toolStripSeparator2
            // 
            toolStripSeparator2.Name = "toolStripSeparator2";
            toolStripSeparator2.Size = new System.Drawing.Size(118, 6);
            // 
            // mnuPlateRotate180
            // 
            mnuPlateRotate180.Name = "mnuPlateRotate180";
            mnuPlateRotate180.Size = new System.Drawing.Size(121, 22);
            mnuPlateRotate180.Text = "180°";
            mnuPlateRotate180.Click += Rotate180_Click;
            // 
            // mnuResizeToFitParts
            //
            mnuResizeToFitParts.Name = "mnuResizeToFitParts";
            mnuResizeToFitParts.ShortcutKeys = System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.P;
            mnuResizeToFitParts.Size = new System.Drawing.Size(177, 22);
            mnuResizeToFitParts.Text = "Resize to Fit";
            mnuResizeToFitParts.Click += ResizeToFitParts_Click;
            //
            // toolStripMenuItem13
            //
            toolStripMenuItem13.Name = "toolStripMenuItem13";
            toolStripMenuItem13.Size = new System.Drawing.Size(174, 6);
            //
            // mnuPlateArrange
            //
            mnuPlateArrange.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] { mnuPlateAlignLeft, mnuPlateAlignRight, mnuPlateAlignTop, mnuPlateAlignBottom, toolStripMenuItem11, mnuPlateAlignHorizontal, mnuPlateAlignVertically, toolStripMenuItem8, mnuPlateEvenlySpaceHorizontal, mnuPlateEvenlySpaceVertical, toolStripMenuItem23, centerPartsToolStripMenuItem, toolStripMenuItem24, mnuPlatePatternTile, mnuPlateExpandSpacing, mnuPlateFixSpacing, toolStripMenuItemCommonLine, mnuPlateJoinCommonLine, mnuPlateRemoveCommonLine, mnuPlateCutCommonLinesTwice });
            mnuPlateArrange.Name = "mnuPlateArrange";
            mnuPlateArrange.Size = new System.Drawing.Size(177, 22);
            mnuPlateArrange.Text = "Arrange";
            mnuPlateArrange.DropDownOpening += ArrangeMenu_Opening;
            //
            // mnuPlateAlignLeft
            //
            mnuPlateAlignLeft.Name = "mnuPlateAlignLeft";
            mnuPlateAlignLeft.Size = new System.Drawing.Size(209, 22);
            mnuPlateAlignLeft.Text = "Left";
            mnuPlateAlignLeft.Click += Align_Click;
            //
            // mnuPlateAlignRight
            //
            mnuPlateAlignRight.Name = "mnuPlateAlignRight";
            mnuPlateAlignRight.Size = new System.Drawing.Size(209, 22);
            mnuPlateAlignRight.Text = "Right";
            mnuPlateAlignRight.Click += Align_Click;
            //
            // mnuPlateAlignTop
            //
            mnuPlateAlignTop.Name = "mnuPlateAlignTop";
            mnuPlateAlignTop.Size = new System.Drawing.Size(209, 22);
            mnuPlateAlignTop.Text = "Top";
            mnuPlateAlignTop.Click += Align_Click;
            //
            // mnuPlateAlignBottom
            //
            mnuPlateAlignBottom.Name = "mnuPlateAlignBottom";
            mnuPlateAlignBottom.Size = new System.Drawing.Size(209, 22);
            mnuPlateAlignBottom.Text = "Bottom";
            mnuPlateAlignBottom.Click += Align_Click;
            //
            // toolStripMenuItem11
            //
            toolStripMenuItem11.Name = "toolStripMenuItem11";
            toolStripMenuItem11.Size = new System.Drawing.Size(206, 6);
            //
            // mnuPlateAlignHorizontal
            //
            mnuPlateAlignHorizontal.Name = "mnuPlateAlignHorizontal";
            mnuPlateAlignHorizontal.Size = new System.Drawing.Size(209, 22);
            mnuPlateAlignHorizontal.Text = "Horizontally";
            mnuPlateAlignHorizontal.Click += Align_Click;
            //
            // mnuPlateAlignVertically
            //
            mnuPlateAlignVertically.Name = "mnuPlateAlignVertically";
            mnuPlateAlignVertically.Size = new System.Drawing.Size(209, 22);
            mnuPlateAlignVertically.Text = "Vertically";
            mnuPlateAlignVertically.Click += Align_Click;
            //
            // toolStripMenuItem8
            //
            toolStripMenuItem8.Name = "toolStripMenuItem8";
            toolStripMenuItem8.Size = new System.Drawing.Size(206, 6);
            //
            // mnuPlateEvenlySpaceHorizontal
            //
            mnuPlateEvenlySpaceHorizontal.Name = "mnuPlateEvenlySpaceHorizontal";
            mnuPlateEvenlySpaceHorizontal.Size = new System.Drawing.Size(209, 22);
            mnuPlateEvenlySpaceHorizontal.Text = "Evenly Space Horizontally";
            mnuPlateEvenlySpaceHorizontal.Click += Align_Click;
            //
            // mnuPlateEvenlySpaceVertical
            //
            mnuPlateEvenlySpaceVertical.Name = "mnuPlateEvenlySpaceVertical";
            mnuPlateEvenlySpaceVertical.Size = new System.Drawing.Size(209, 22);
            mnuPlateEvenlySpaceVertical.Text = "Evenly Space Vertically";
            mnuPlateEvenlySpaceVertical.Click += Align_Click;
            //
            // toolStripMenuItem23
            //
            toolStripMenuItem23.Name = "toolStripMenuItem23";
            toolStripMenuItem23.Size = new System.Drawing.Size(206, 6);
            //
            // centerPartsToolStripMenuItem
            //
            centerPartsToolStripMenuItem.Name = "centerPartsToolStripMenuItem";
            centerPartsToolStripMenuItem.Size = new System.Drawing.Size(209, 22);
            centerPartsToolStripMenuItem.Text = "Center Parts";
            centerPartsToolStripMenuItem.Click += CenterParts_Click;
            //
            // toolStripMenuItem24
            //
            toolStripMenuItem24.Name = "toolStripMenuItem24";
            toolStripMenuItem24.Size = new System.Drawing.Size(206, 6);
            //
            // mnuPlatePatternTile
            //
            mnuPlatePatternTile.Name = "mnuPlatePatternTile";
            mnuPlatePatternTile.Size = new System.Drawing.Size(209, 22);
            mnuPlatePatternTile.Text = "Pattern Tile";
            mnuPlatePatternTile.Click += PatternTile_Click;
            //
            // mnuPlateExpandSpacing
            //
            mnuPlateExpandSpacing.Name = "mnuPlateExpandSpacing";
            mnuPlateExpandSpacing.Size = new System.Drawing.Size(209, 22);
            mnuPlateExpandSpacing.Text = "Expand Spacing";
            mnuPlateExpandSpacing.Click += ExpandSpacing_Click;
            //
            // mnuPlateFixSpacing
            //
            mnuPlateFixSpacing.Name = "mnuPlateFixSpacing";
            mnuPlateFixSpacing.Size = new System.Drawing.Size(209, 22);
            mnuPlateFixSpacing.Text = "Fix Spacing";
            mnuPlateFixSpacing.ToolTipText = "Push apart only the overlapping or too-close parts, rippling into the parts they crowd";
            mnuPlateFixSpacing.Click += FixSpacing_Click;
            //
            // toolStripMenuItemCommonLine
            //
            toolStripMenuItemCommonLine.Name = "toolStripMenuItemCommonLine";
            toolStripMenuItemCommonLine.Size = new System.Drawing.Size(206, 6);
            //
            // mnuPlateJoinCommonLine
            //
            mnuPlateJoinCommonLine.Name = "mnuPlateJoinCommonLine";
            mnuPlateJoinCommonLine.Size = new System.Drawing.Size(209, 22);
            mnuPlateJoinCommonLine.Text = "Join Common Line";
            mnuPlateJoinCommonLine.ToolTipText = "Slide the selected parts one kerf apart so they share their facing edges' cut.";
            mnuPlateJoinCommonLine.Click += JoinCommonLine_Click;
            //
            // mnuPlateRemoveCommonLine
            //
            mnuPlateRemoveCommonLine.Name = "mnuPlateRemoveCommonLine";
            mnuPlateRemoveCommonLine.Size = new System.Drawing.Size(209, 22);
            mnuPlateRemoveCommonLine.Text = "Remove Common Line";
            mnuPlateRemoveCommonLine.Click += RemoveCommonLine_Click;
            //
            // mnuPlateCutCommonLinesTwice
            //
            mnuPlateCutCommonLinesTwice.Name = "mnuPlateCutCommonLinesTwice";
            mnuPlateCutCommonLinesTwice.Size = new System.Drawing.Size(209, 22);
            mnuPlateCutCommonLinesTwice.Text = "Cut Common Lines Twice";
            mnuPlateCutCommonLinesTwice.ToolTipText = "Cut every shared edge with both parts' whole perimeters, for a post that cannot cut a common line once.";
            mnuPlateCutCommonLinesTwice.Click += CutCommonLinesTwice_Click;
            //
            // mnuSequenceParts
            //
            mnuSequenceParts.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] { manualSequenceToolStripMenuItem, sequenceByPathToolStripMenuItem });
            mnuSequenceParts.Name = "mnuSequenceParts";
            mnuSequenceParts.Size = new System.Drawing.Size(177, 22);
            mnuSequenceParts.Text = "Sequence Parts";
            //
            // manualSequenceToolStripMenuItem
            //
            manualSequenceToolStripMenuItem.Name = "manualSequenceToolStripMenuItem";
            manualSequenceToolStripMenuItem.Size = new System.Drawing.Size(168, 22);
            manualSequenceToolStripMenuItem.Text = "Manual Sequence";
            manualSequenceToolStripMenuItem.Click += ManualSequenceParts_Click;
            //
            // sequenceByPathToolStripMenuItem
            //
            sequenceByPathToolStripMenuItem.Name = "sequenceByPathToolStripMenuItem";
            sequenceByPathToolStripMenuItem.Size = new System.Drawing.Size(168, 22);
            sequenceByPathToolStripMenuItem.Text = "Sequence by Path";
            sequenceByPathToolStripMenuItem.Click += SequenceByPath_Click;
            //
            // mnuPlateSimulateCutting
            //
            mnuPlateSimulateCutting.Name = "mnuPlateSimulateCutting";
            mnuPlateSimulateCutting.Size = new System.Drawing.Size(177, 22);
            mnuPlateSimulateCutting.Text = "Simulate Cutting";
            mnuPlateSimulateCutting.Click += SimulateCutting_Click;
            //
            // toolStripMenuItem21
            //
            toolStripMenuItem21.Name = "toolStripMenuItem21";
            toolStripMenuItem21.Size = new System.Drawing.Size(174, 6);
            //
            // mnuPlatePlanCutting
            //
            mnuPlatePlanCutting.Name = "mnuPlatePlanCutting";
            mnuPlatePlanCutting.Size = new System.Drawing.Size(177, 22);
            mnuPlatePlanCutting.Text = "Plan Cutting...";
            mnuPlatePlanCutting.Click += PlatePlanCutting_Click;
            //
            // mnuPlatePlaceLeadIn
            //
            mnuPlatePlaceLeadIn.Name = "mnuPlatePlaceLeadIn";
            mnuPlatePlaceLeadIn.Size = new System.Drawing.Size(177, 22);
            mnuPlatePlaceLeadIn.Text = "Place Lead-in";
            mnuPlatePlaceLeadIn.Click += PlatePlaceLeadIn_Click;
            //
            // mnuPlateRemoveLeadIns
            //
            mnuPlateRemoveLeadIns.Name = "mnuPlateRemoveLeadIns";
            mnuPlateRemoveLeadIns.Size = new System.Drawing.Size(177, 22);
            mnuPlateRemoveLeadIns.Text = "Remove Lead-ins";
            mnuPlateRemoveLeadIns.Click += PlateRemoveLeadIns_Click;
            //
            // toolStripMenuItem20
            //
            toolStripMenuItem20.Name = "toolStripMenuItem20";
            toolStripMenuItem20.Size = new System.Drawing.Size(174, 6);
            //
            // mnuPlateViewInCad
            //
            mnuPlateViewInCad.Name = "mnuPlateViewInCad";
            mnuPlateViewInCad.Size = new System.Drawing.Size(177, 22);
            mnuPlateViewInCad.Text = "View in CAD";
            mnuPlateViewInCad.Click += OpenInExternalCad_Click;
            //
            // mnuWindow
            // 
            mnuWindow.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] { mnuWindowCascade, mnuWindowTileVertical, mnuWindowTileHorizontal, toolStripMenuItem10, closeToolStripMenuItem, mnuCloseAll });
            mnuWindow.Name = "mnuWindow";
            mnuWindow.Size = new System.Drawing.Size(63, 20);
            mnuWindow.Text = "&Window";
            // 
            // mnuWindowCascade
            // 
            mnuWindowCascade.Name = "mnuWindowCascade";
            mnuWindowCascade.Size = new System.Drawing.Size(151, 22);
            mnuWindowCascade.Text = "Cascade";
            mnuWindowCascade.Click += CascadeWindows_Click;
            // 
            // mnuWindowTileVertical
            // 
            mnuWindowTileVertical.Name = "mnuWindowTileVertical";
            mnuWindowTileVertical.Size = new System.Drawing.Size(151, 22);
            mnuWindowTileVertical.Text = "Tile Vertical";
            mnuWindowTileVertical.Click += TileVertical_Click;
            // 
            // mnuWindowTileHorizontal
            // 
            mnuWindowTileHorizontal.Name = "mnuWindowTileHorizontal";
            mnuWindowTileHorizontal.Size = new System.Drawing.Size(151, 22);
            mnuWindowTileHorizontal.Text = "Tile Horizontal";
            mnuWindowTileHorizontal.Click += TileHorizontal_Click;
            // 
            // toolStripMenuItem10
            // 
            toolStripMenuItem10.Name = "toolStripMenuItem10";
            toolStripMenuItem10.Size = new System.Drawing.Size(148, 6);
            // 
            // closeToolStripMenuItem
            // 
            closeToolStripMenuItem.Name = "closeToolStripMenuItem";
            closeToolStripMenuItem.Size = new System.Drawing.Size(151, 22);
            closeToolStripMenuItem.Text = "Close";
            closeToolStripMenuItem.Click += Close_Click;
            // 
            // mnuCloseAll
            // 
            mnuCloseAll.Name = "mnuCloseAll";
            mnuCloseAll.Size = new System.Drawing.Size(151, 22);
            mnuCloseAll.Text = "Close All";
            mnuCloseAll.Click += CloseAll_Click;
            // 
            // statusStrip1
            // 
            statusStrip1.Items.AddRange(new System.Windows.Forms.ToolStripItem[] { statusLabel1, locationStatusLabel, selectionStatusLabel, spacerLabel, machineStatusLabel, materialStatusLabel, plateUtilStatusLabel });
            statusStrip1.Location = new System.Drawing.Point(0, 630);
            statusStrip1.Name = "statusStrip1";
            statusStrip1.Padding = new System.Windows.Forms.Padding(1, 0, 16, 0);
            statusStrip1.Size = new System.Drawing.Size(1281, 24);
            statusStrip1.TabIndex = 9;
            statusStrip1.Text = "statusStrip1";
            // 
            // statusLabel1
            // 
            statusLabel1.Name = "statusLabel1";
            statusLabel1.Padding = new System.Windows.Forms.Padding(5, 0, 5, 0);
            statusLabel1.Size = new System.Drawing.Size(10, 19);
            // 
            // locationStatusLabel
            // 
            locationStatusLabel.BorderSides = System.Windows.Forms.ToolStripStatusLabelBorderSides.Left;
            locationStatusLabel.Name = "locationStatusLabel";
            locationStatusLabel.Padding = new System.Windows.Forms.Padding(5, 0, 5, 0);
            locationStatusLabel.Size = new System.Drawing.Size(102, 19);
            locationStatusLabel.Text = "Location : [0, 0]";
            locationStatusLabel.Click += LocationStatusLabel_Click;
            //
            // selectionStatusLabel
            //
            selectionStatusLabel.BorderSides = System.Windows.Forms.ToolStripStatusLabelBorderSides.Left;
            selectionStatusLabel.Name = "selectionStatusLabel";
            selectionStatusLabel.Padding = new System.Windows.Forms.Padding(5, 0, 5, 0);
            selectionStatusLabel.Size = new System.Drawing.Size(14, 19);
            //
            // spacerLabel
            // 
            spacerLabel.Name = "spacerLabel";
            spacerLabel.Padding = new System.Windows.Forms.Padding(5, 0, 5, 0);
            spacerLabel.Size = new System.Drawing.Size(931, 19);
            spacerLabel.Spring = true;
            //
            // machineStatusLabel
            //
            machineStatusLabel.BorderSides = System.Windows.Forms.ToolStripStatusLabelBorderSides.Left;
            machineStatusLabel.Name = "machineStatusLabel";
            machineStatusLabel.Padding = new System.Windows.Forms.Padding(5, 0, 5, 0);
            machineStatusLabel.Size = new System.Drawing.Size(95, 19);
            machineStatusLabel.Text = "Machine: (none)";
            machineStatusLabel.ToolTipText = "Click or right-click to change the machine";
            machineStatusLabel.MouseUp += MachineStatusLabel_MouseUp;
            //
            // materialStatusLabel
            //
            materialStatusLabel.BorderSides = System.Windows.Forms.ToolStripStatusLabelBorderSides.Left;
            materialStatusLabel.Name = "materialStatusLabel";
            materialStatusLabel.Padding = new System.Windows.Forms.Padding(5, 0, 5, 0);
            materialStatusLabel.Size = new System.Drawing.Size(85, 19);
            materialStatusLabel.Text = "Material: (none)";
            materialStatusLabel.ToolTipText = "Click to edit nest info; right-click for more";
            materialStatusLabel.MouseUp += MaterialStatusLabel_MouseUp;
            //
            // plateUtilStatusLabel
            //
            plateUtilStatusLabel.BorderSides = System.Windows.Forms.ToolStripStatusLabelBorderSides.Left;
            plateUtilStatusLabel.Name = "plateUtilStatusLabel";
            plateUtilStatusLabel.Padding = new System.Windows.Forms.Padding(5, 0, 5, 0);
            plateUtilStatusLabel.Size = new System.Drawing.Size(75, 19);
            plateUtilStatusLabel.Text = "Util : 0.0%";
            // 
            // toolStrip1
            // 
            toolStrip1.AutoSize = false;
            toolStrip1.Items.AddRange(new System.Windows.Forms.ToolStripItem[] { btnNew, btnOpen, btnSave, btnSaveAs, toolStripSeparator1, engineLabel, engineComboBox, btnAutoNest, btnShowRemnants, toolStripSeparator5, btnCutOff, btnTrimExtendCutOff, btnDimension });
            toolStrip1.Location = new System.Drawing.Point(0, 24);
            toolStrip1.Name = "toolStrip1";
            toolStrip1.Size = new System.Drawing.Size(1281, 40);
            toolStrip1.TabIndex = 10;
            toolStrip1.Text = "toolStrip1";
            // 
            // btnNew
            // 
            btnNew.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image;
            btnNew.Image = Properties.Resources.doc_new;
            btnNew.ImageScaling = System.Windows.Forms.ToolStripItemImageScaling.None;
            btnNew.Name = "btnNew";
            btnNew.Padding = new System.Windows.Forms.Padding(5, 0, 5, 0);
            btnNew.RightToLeft = System.Windows.Forms.RightToLeft.No;
            btnNew.Size = new System.Drawing.Size(38, 37);
            btnNew.Text = "New";
            btnNew.Click += New_Click;
            // 
            // btnOpen
            // 
            btnOpen.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image;
            btnOpen.Image = Properties.Resources.doc_open;
            btnOpen.ImageScaling = System.Windows.Forms.ToolStripItemImageScaling.None;
            btnOpen.Name = "btnOpen";
            btnOpen.Padding = new System.Windows.Forms.Padding(5, 0, 5, 0);
            btnOpen.RightToLeft = System.Windows.Forms.RightToLeft.No;
            btnOpen.Size = new System.Drawing.Size(38, 37);
            btnOpen.Text = "Open";
            btnOpen.Click += Open_Click;
            // 
            // btnSave
            // 
            btnSave.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image;
            btnSave.Image = Properties.Resources.save;
            btnSave.ImageScaling = System.Windows.Forms.ToolStripItemImageScaling.None;
            btnSave.Name = "btnSave";
            btnSave.Padding = new System.Windows.Forms.Padding(5, 0, 5, 0);
            btnSave.RightToLeft = System.Windows.Forms.RightToLeft.No;
            btnSave.Size = new System.Drawing.Size(38, 37);
            btnSave.Text = "Save";
            btnSave.Click += Save_Click;
            // 
            // btnSaveAs
            // 
            btnSaveAs.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image;
            btnSaveAs.Image = Properties.Resources.save_as;
            btnSaveAs.ImageScaling = System.Windows.Forms.ToolStripItemImageScaling.None;
            btnSaveAs.Name = "btnSaveAs";
            btnSaveAs.Padding = new System.Windows.Forms.Padding(5, 0, 5, 0);
            btnSaveAs.RightToLeft = System.Windows.Forms.RightToLeft.No;
            btnSaveAs.Size = new System.Drawing.Size(38, 37);
            btnSaveAs.Text = "Save As";
            btnSaveAs.Click += SaveAs_Click;
            // 
            // toolStripSeparator1
            // 
            toolStripSeparator1.Name = "toolStripSeparator1";
            toolStripSeparator1.Size = new System.Drawing.Size(6, 40);
            // 
            // engineLabel
            // 
            engineLabel.Font = new System.Drawing.Font("Segoe UI", 9F, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point, 0);
            engineLabel.Name = "engineLabel";
            engineLabel.Size = new System.Drawing.Size(47, 37);
            engineLabel.Text = "Engine:";
            // 
            // engineComboBox
            // 
            engineComboBox.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            engineComboBox.Name = "engineComboBox";
            engineComboBox.Size = new System.Drawing.Size(116, 40);
            // 
            // btnAutoNest
            // 
            btnAutoNest.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Text;
            btnAutoNest.Name = "btnAutoNest";
            btnAutoNest.Size = new System.Drawing.Size(64, 37);
            btnAutoNest.Text = "Auto Nest";
            btnAutoNest.Click += RunAutoNest_Click;
            //
            // btnShowRemnants
            //
            btnShowRemnants.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image;
            btnShowRemnants.Image = Properties.Resources.remnants;
            btnShowRemnants.ImageScaling = System.Windows.Forms.ToolStripItemImageScaling.None;
            btnShowRemnants.Name = "btnShowRemnants";
            btnShowRemnants.Padding = new System.Windows.Forms.Padding(5, 0, 5, 0);
            btnShowRemnants.Size = new System.Drawing.Size(38, 37);
            btnShowRemnants.Text = "Remnants";
            btnShowRemnants.Click += ShowRemnants_Click;
            //
            // toolStripSeparator5
            //
            toolStripSeparator5.Name = "toolStripSeparator5";
            toolStripSeparator5.Size = new System.Drawing.Size(6, 40);
            //
            // btnCutOff
            //
            btnCutOff.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image;
            btnCutOff.Image = Properties.Resources.cutoff;
            btnCutOff.ImageScaling = System.Windows.Forms.ToolStripItemImageScaling.None;
            btnCutOff.Name = "btnCutOff";
            btnCutOff.Padding = new System.Windows.Forms.Padding(5, 0, 5, 0);
            btnCutOff.Size = new System.Drawing.Size(38, 37);
            btnCutOff.Text = "Sheet Cut-Off";
            btnCutOff.Click += CutOff_Click;
            //
            // btnTrimExtendCutOff
            //
            btnTrimExtendCutOff.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image;
            btnTrimExtendCutOff.Image = Properties.Resources.cutoff_trim;
            btnTrimExtendCutOff.ImageScaling = System.Windows.Forms.ToolStripItemImageScaling.None;
            btnTrimExtendCutOff.Name = "btnTrimExtendCutOff";
            btnTrimExtendCutOff.Padding = new System.Windows.Forms.Padding(5, 0, 5, 0);
            btnTrimExtendCutOff.Size = new System.Drawing.Size(38, 37);
            btnTrimExtendCutOff.Text = "Trim/Extend Cut-Off";
            btnTrimExtendCutOff.Click += TrimExtendCutOff_Click;
            //
            // btnDimension
            //
            btnDimension.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image;
            btnDimension.Image = Properties.Resources.dimension;
            btnDimension.ImageScaling = System.Windows.Forms.ToolStripItemImageScaling.None;
            btnDimension.Name = "btnDimension";
            btnDimension.Padding = new System.Windows.Forms.Padding(5, 0, 5, 0);
            btnDimension.Size = new System.Drawing.Size(38, 37);
            btnDimension.Text = "Dimension";
            btnDimension.Click += Dimension_Click;
            //
            // pEPToolStripMenuItem
            // 
            pEPToolStripMenuItem.Name = "pEPToolStripMenuItem";
            pEPToolStripMenuItem.Size = new System.Drawing.Size(32, 19);
            // 
            // openNestToolStripMenuItem
            // 
            openNestToolStripMenuItem.Name = "openNestToolStripMenuItem";
            openNestToolStripMenuItem.Size = new System.Drawing.Size(32, 19);
            // 
            // MainForm
            // 
            AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            BackgroundImage = Properties.Resources.watermark;
            BackgroundImageLayout = System.Windows.Forms.ImageLayout.Center;
            ClientSize = new System.Drawing.Size(1281, 654);
            Controls.Add(toolStrip1);
            Controls.Add(statusStrip1);
            Controls.Add(menuStrip1);
            DoubleBuffered = true;
            IsMdiContainer = true;
            MainMenuStrip = menuStrip1;
            Margin = new System.Windows.Forms.Padding(4, 3, 4, 3);
            MinimumSize = new System.Drawing.Size(588, 381);
            Name = "MainForm";
            Text = "OpenNest";
            WindowState = System.Windows.Forms.FormWindowState.Maximized;
            menuStrip1.ResumeLayout(false);
            menuStrip1.PerformLayout();
            statusStrip1.ResumeLayout(false);
            statusStrip1.PerformLayout();
            toolStrip1.ResumeLayout(false);
            toolStrip1.PerformLayout();
            ResumeLayout(false);
            PerformLayout();

        }

        #endregion

        private System.Windows.Forms.MenuStrip menuStrip1;
        private System.Windows.Forms.ToolStripMenuItem mnuFile;
        private System.Windows.Forms.ToolStripMenuItem mnuFileNew;
        private System.Windows.Forms.ToolStripMenuItem mnuFileOpen;
        private System.Windows.Forms.ToolStripMenuItem mnuFileImportBom;
        private System.Windows.Forms.ToolStripMenuItem mnuFileDrawingLibrary;
        private System.Windows.Forms.ToolStripMenuItem mnuFileDrawingSets;
        private System.Windows.Forms.ToolStripSeparator toolStripMenuItem1;
        private System.Windows.Forms.ToolStripMenuItem mnuFileSave;
        private System.Windows.Forms.ToolStripMenuItem mnuFileSaveAs;
        private System.Windows.Forms.ToolStripSeparator toolStripMenuItem2;
        private System.Windows.Forms.ToolStripMenuItem mnuFileExport;
        private System.Windows.Forms.ToolStripSeparator toolStripMenuItem3;
        private System.Windows.Forms.ToolStripMenuItem mnuFileExit;
        private System.Windows.Forms.ToolStripMenuItem mnuEdit;
        private System.Windows.Forms.ToolStripMenuItem mnuEditUndo;
        private System.Windows.Forms.ToolStripMenuItem mnuEditRedo;
        private System.Windows.Forms.ToolStripSeparator mnuEditUndoSeparator;
        private System.Windows.Forms.ToolStripMenuItem mnuEditCut;
        private System.Windows.Forms.ToolStripMenuItem mnuEditCopy;
        private System.Windows.Forms.ToolStripMenuItem mnuEditPaste;
        private System.Windows.Forms.ToolStripMenuItem mnuEditPasteInPlace;
        private System.Windows.Forms.ToolStripSeparator toolStripMenuItem4;
        private System.Windows.Forms.ToolStripMenuItem mnuEditSelectAll;
        private System.Windows.Forms.ToolStripMenuItem mnuView;
        private System.Windows.Forms.ToolStripMenuItem mnuViewOverlapCheck;
        private System.Windows.Forms.ToolStripMenuItem mnuOverlapOff;
        private System.Windows.Forms.ToolStripMenuItem mnuOverlapAreas;
        private System.Windows.Forms.ToolStripMenuItem mnuOverlapCentroids;
        private System.Windows.Forms.ToolStripMenuItem mnuOverlapBoth;
        private System.Windows.Forms.ToolStripMenuItem mnuViewDrawRapids;
        private System.Windows.Forms.ToolStripMenuItem mnuViewDrawPiercePoints;
        private System.Windows.Forms.ToolStripMenuItem mnuViewDrawBounds;
        private System.Windows.Forms.ToolStripMenuItem mnuViewDrawOffset;
        private System.Windows.Forms.ToolStripMenuItem mnuViewDrawCutDirection;
        private System.Windows.Forms.ToolStripMenuItem mnuViewDrawSupport;
        private System.Windows.Forms.ToolStripMenuItem mnuViewShowBendLines;
        private System.Windows.Forms.ToolStripSeparator toolStripMenuItem5;
        private System.Windows.Forms.ToolStripMenuItem mnuTools;
        private System.Windows.Forms.ToolStripMenuItem mnuToolsMachineConfig;
        private System.Windows.Forms.ToolStripMenuItem mnuToolsNestDefaults;
        private System.Windows.Forms.ToolStripMenuItem mnuToolsShopRates;
        private System.Windows.Forms.ToolStripMenuItem mnuToolsSaveCurrentAsDefaults;
        private System.Windows.Forms.ToolStripMenuItem mnuToolsOptions;
        private System.Windows.Forms.ToolStripMenuItem mnuNest;
        private System.Windows.Forms.ToolStripMenuItem mnuNestEdit;
        private System.Windows.Forms.ToolStripMenuItem mnuNestClamps;
        private System.Windows.Forms.ToolStripMenuItem mnuNestSupportGrid;
        private System.Windows.Forms.ToolStripMenuItem mnuNestMachine;
        private System.Windows.Forms.ToolStripMenuItem mnuPlateEditClamps;
        private System.Windows.Forms.ToolStripMenuItem mnuPlateGrainMark;
        private System.Windows.Forms.ToolStripMenuItem mnuNestImportDrawing;
        private System.Windows.Forms.ToolStripMenuItem mnuNestShapeLibrary;
        private System.Windows.Forms.ToolStripMenuItem mnuNestDrawingLibrary;
        private System.Windows.Forms.ToolStripMenuItem mnuNestUpdateDrawings;
        private System.Windows.Forms.ToolStripSeparator toolStripMenuItem7;
        private System.Windows.Forms.ToolStripMenuItem mnuNestFirstPlate;
        private System.Windows.Forms.ToolStripMenuItem mnuNestLastPlate;
        private System.Windows.Forms.ToolStripSeparator toolStripMenuItem6;
        private System.Windows.Forms.ToolStripMenuItem mnuNestNextPlate;
        private System.Windows.Forms.ToolStripMenuItem mnuNestPreviousPlate;
        private System.Windows.Forms.ToolStripMenuItem mnuPlate;
        private System.Windows.Forms.ToolStripMenuItem mnuPlateEdit;
        private System.Windows.Forms.ToolStripMenuItem mnuPlateRotate;
        private System.Windows.Forms.ToolStripMenuItem mnuPlateRotateCw;
        private System.Windows.Forms.ToolStripMenuItem mnuPlateRotateCcw;
        private System.Windows.Forms.ToolStripSeparator toolStripSeparator2;
        private System.Windows.Forms.ToolStripMenuItem mnuPlateRotate180;
        private System.Windows.Forms.StatusStrip statusStrip1;
        private System.Windows.Forms.ToolStripStatusLabel locationStatusLabel;
        private System.Windows.Forms.ToolStrip toolStrip1;
        private System.Windows.Forms.ToolStripButton btnOpen;
        private System.Windows.Forms.ToolStripStatusLabel machineStatusLabel;
        private System.Windows.Forms.ToolStripStatusLabel materialStatusLabel;
        private System.Windows.Forms.ToolStripSeparator toolStripSeparator1;
        private System.Windows.Forms.ToolStripMenuItem mnuWindow;
        private System.Windows.Forms.ToolStripMenuItem mnuWindowCascade;
        private System.Windows.Forms.ToolStripMenuItem mnuWindowTileVertical;
        private System.Windows.Forms.ToolStripMenuItem mnuWindowTileHorizontal;
        private System.Windows.Forms.ToolStripSeparator toolStripMenuItem10;
        private System.Windows.Forms.ToolStripMenuItem mnuCloseAll;
        private System.Windows.Forms.ToolStripStatusLabel plateUtilStatusLabel;
        private System.Windows.Forms.ToolStripMenuItem mnuFileExportAll;
        private System.Windows.Forms.ToolStripMenuItem mnuFileViewNestReport;
        private System.Windows.Forms.ToolStripSeparator mnuFileReportsSeparator;
        private System.Windows.Forms.ToolStripMenuItem mnuFileViewPartPrintouts;
        private System.Windows.Forms.ToolStripMenuItem mnuFileViewPartLabels;
        private System.Windows.Forms.ToolStripSeparator mnuFilePackagesSeparator;
        private System.Windows.Forms.ToolStripMenuItem mnuFileExportPackage;
        private System.Windows.Forms.ToolStripMenuItem mnuFilePastPackages;
        private System.Windows.Forms.ToolStripMenuItem openNestToolStripMenuItem;
        private System.Windows.Forms.ToolStripMenuItem pEPToolStripMenuItem;
        private System.Windows.Forms.ToolStripMenuItem mnuViewZoomTo;
        private System.Windows.Forms.ToolStripMenuItem mnuViewZoomToArea;
        private System.Windows.Forms.ToolStripMenuItem mnuViewZoomToFit;
        private System.Windows.Forms.ToolStripMenuItem mnuViewZoomToPlate;
        private System.Windows.Forms.ToolStripMenuItem mnuViewZoomToSelected;
        private System.Windows.Forms.ToolStripMenuItem mnuResizeToFitParts;
        private System.Windows.Forms.ToolStripMenuItem mnuPlateArrange;
        private System.Windows.Forms.ToolStripMenuItem mnuPlateAlignLeft;
        private System.Windows.Forms.ToolStripMenuItem mnuPlateAlignRight;
        private System.Windows.Forms.ToolStripMenuItem mnuPlateAlignTop;
        private System.Windows.Forms.ToolStripMenuItem mnuPlateAlignBottom;
        private System.Windows.Forms.ToolStripSeparator toolStripMenuItem11;
        private System.Windows.Forms.ToolStripMenuItem mnuPlateAlignHorizontal;
        private System.Windows.Forms.ToolStripMenuItem mnuPlateAlignVertically;
        private System.Windows.Forms.ToolStripSeparator toolStripMenuItem8;
        private System.Windows.Forms.ToolStripMenuItem mnuPlateEvenlySpaceHorizontal;
        private System.Windows.Forms.ToolStripMenuItem mnuPlateEvenlySpaceVertical;
        private System.Windows.Forms.ToolStripSeparator toolStripMenuItem23;
        private System.Windows.Forms.ToolStripSeparator toolStripMenuItem24;
        private System.Windows.Forms.ToolStripSeparator toolStripMenuItem12;
        private System.Windows.Forms.ToolStripMenuItem mnuNestValidate;
        private System.Windows.Forms.ToolStripMenuItem mnuNestPost;
        private System.Windows.Forms.ToolStripSeparator toolStripMenuItem13;
        private System.Windows.Forms.ToolStripMenuItem mnuPlateViewInCad;
        private System.Windows.Forms.ToolStripButton btnNew;
        private System.Windows.Forms.ToolStripMenuItem mnuNestRemoveEmptyPlates;
        private System.Windows.Forms.ToolStripMenuItem mnuNestClear;
        private System.Windows.Forms.ToolStripMenuItem mnuViewZoomIn;
        private System.Windows.Forms.ToolStripMenuItem mnuViewZoomOut;
        private System.Windows.Forms.ToolStripSeparator toolStripMenuItem14;
        private System.Windows.Forms.ToolStripMenuItem mnuSetOffsetIncrement;
        private System.Windows.Forms.ToolStripMenuItem mnuSetRotationIncrement;
        private System.Windows.Forms.ToolStripSeparator toolStripMenuItem15;
        private System.Windows.Forms.ToolStripMenuItem mnuPlateSetAsDefault;
        private System.Windows.Forms.ToolStripStatusLabel statusLabel1;
        private System.Windows.Forms.ToolStripStatusLabel spacerLabel;
        private System.Windows.Forms.ToolStripSeparator toolStripMenuItem18;
        private System.Windows.Forms.ToolStripButton btnSave;
        private System.Windows.Forms.ToolStripSeparator toolStripMenuItem19;
        private System.Windows.Forms.ToolStripMenuItem calculateCutTimeToolStripMenuItem;
        private System.Windows.Forms.ToolStripMenuItem mnuNestCostEstimate;
        private System.Windows.Forms.ToolStripSeparator toolStripMenuItem20;
        private System.Windows.Forms.ToolStripMenuItem mnuPlateSimulateCutting;
        private System.Windows.Forms.ToolStripMenuItem mnuSequenceParts;
        private System.Windows.Forms.ToolStripMenuItem closeToolStripMenuItem;
        private System.Windows.Forms.ToolStripMenuItem runAutoNestToolStripMenuItem;
        private System.Windows.Forms.ToolStripMenuItem mnuNestFillRemainingSpace;
        private System.Windows.Forms.ToolStripMenuItem mnuNestServerJobs;
        private System.Windows.Forms.ToolStripMenuItem manualSequenceToolStripMenuItem;
        private System.Windows.Forms.ToolStripMenuItem sequenceByPathToolStripMenuItem;
        private System.Windows.Forms.ToolStripMenuItem mnuToolsMeasureArea;
        private System.Windows.Forms.ToolStripMenuItem mnuToolsDimension;
        private System.Windows.Forms.ToolStripMenuItem mnuToolsBestFitViewer;
        private System.Windows.Forms.ToolStripMenuItem mnuPlatePatternTile;
        private System.Windows.Forms.ToolStripMenuItem mnuPlateExpandSpacing;
        private System.Windows.Forms.ToolStripMenuItem mnuPlateFixSpacing;
        private System.Windows.Forms.ToolStripSeparator toolStripMenuItemCommonLine;
        private System.Windows.Forms.ToolStripMenuItem mnuPlateJoinCommonLine;
        private System.Windows.Forms.ToolStripMenuItem mnuPlateRemoveCommonLine;
        private System.Windows.Forms.ToolStripMenuItem mnuPlateCutCommonLinesTwice;
        private System.Windows.Forms.ToolStripButton btnSaveAs;
        private System.Windows.Forms.ToolStripMenuItem centerPartsToolStripMenuItem;
        private System.Windows.Forms.ToolStripStatusLabel selectionStatusLabel;
        private System.Windows.Forms.ToolStripLabel engineLabel;
        private System.Windows.Forms.ToolStripComboBox engineComboBox;
        private System.Windows.Forms.ToolStripButton btnAutoNest;
        private System.Windows.Forms.ToolStripButton btnShowRemnants;
        private System.Windows.Forms.ToolStripSeparator toolStripSeparator5;
        private System.Windows.Forms.ToolStripButton btnCutOff;
        private System.Windows.Forms.ToolStripMenuItem mnuPlateCutOff;
        private System.Windows.Forms.ToolStripMenuItem mnuPlateTrimExtendCutOff;
        private System.Windows.Forms.ToolStripButton btnTrimExtendCutOff;
        private System.Windows.Forms.ToolStripButton btnDimension;
        private System.Windows.Forms.ToolStripMenuItem mnuPlateAutomaticCutOff;
        private System.Windows.Forms.ToolStripSeparator toolStripMenuItem21;
        private System.Windows.Forms.ToolStripMenuItem mnuPlatePlanCutting;
        private System.Windows.Forms.ToolStripMenuItem mnuPlatePlaceLeadIn;
        private System.Windows.Forms.ToolStripMenuItem mnuPlateRemoveLeadIns;
        private System.Windows.Forms.ToolStripSeparator toolStripMenuItem22;
        private System.Windows.Forms.ToolStripMenuItem mnuNestAutomaticCutOff;
        private System.Windows.Forms.ToolStripMenuItem mnuNestPlanCutting;
        private System.Windows.Forms.ToolStripMenuItem mnuNestRemoveLeadIns;
        private System.Windows.Forms.ToolStripMenuItem mnuNestRemoveImportedLeadIns;
    }
}