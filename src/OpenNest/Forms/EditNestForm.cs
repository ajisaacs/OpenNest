using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenNest.Actions;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Collections;
using OpenNest.Controls;
using OpenNest.Data;
using OpenNest.Data.MaterialLedger;
using OpenNest.Desktop;
using OpenNest.Diagnostics;
using OpenNest.Engine;
using OpenNest.IO;
using OpenNest.Math;
using OpenNest.Properties;
using OpenNest.Reporting;
using OpenNest.Reporting;
using Timer = System.Timers.Timer;

namespace OpenNest.Forms
{
    public partial class EditNestForm : Form
    {
        public event EventHandler PlateChanged;

        public readonly Document Document;
        public readonly PlateView PlateView;

        public System.Threading.Tasks.Task CheckOverlapsAsync() => PlateView.CheckOverlapsAsync(Nest.Units);
        public void CancelOverlapCheck() => PlateView.CancelOverlapCheck();
        public OverlapDisplayMode OverlapDisplay
        {
            get => PlateView.OverlapDisplay;
            set => PlateView.OverlapDisplay = value;
        }

        /// <summary>Navigates the current nest's plates; replaced whenever an undo swaps the nest.</summary>
        public PlateManager PlateManager { get; private set; }

        public Nest Nest => Document.Nest;

        /// <summary>What Recent Nests lists this nest as; null until it is opened from or saved to storage.</summary>
        internal RecentNest RecentNest { get; set; }

        /// <summary>The nest's MaterialLedger holds; shown only for saved server nests.</summary>
        public readonly NestHoldStatus HoldStatus;

        private readonly Timer updateDrawingListTimer;

        // The window's UI thread. updateDrawingListTimer fires on a pool thread, which must
        // never touch a control: Control.Invoke reads Handle, and a handle destroyed between
        // the check and the call is then re-created on the pool thread while this window is
        // being disposed ("Dispose() cannot be called while doing CreateHandle()").
        private readonly SynchronizationContext uiContext;

        /// <summary>The Drawings tab's order; a new window starts with the last one chosen.</summary>
        private DrawingSortOrder drawingSortOrder = DrawingSort.Parse(Settings.Default.DrawingSortOrder);

        /// <summary>The sort button's icon, drawn once and shared by every nest window.</summary>
        private static Bitmap sortDrawingsImage;

        private bool updatingPlateList;
        private bool addingToSet;
        private CutSimulatorForm cutSimulatorForm;

        private Panel plateHeaderPanel;
        private Label plateInfoLabel;
        private Button btnFirstPlate;

        private Button btnPreviousPlate;
        private Button btnNextPlate;
        private Button btnLastPlate;

        private SplitContainer viewSplitContainer;
        private NestProgressPanel progressPanel;
        private Panel sidePanel;
        private Label sidePanelTitle;

        /// <summary>
        /// Used to distinguish between single/double click on drawing within drawinglistbox.
        /// If double click, this is set to false so the single click action won't be triggered.
        /// </summary>
        private bool addPart;

        private EditNestForm()
        {
            PlateView = new PlateView();
            PlateView.MouseEnter += PlateView_MouseEnter;
            PlateView.Enter += PlateView_Enter;
            PlateView.PartAdded += PlateView_PartAdded;
            PlateView.PartRemoved += PlateView_PartRemoved;
            PlateView.PartsReordered += PlateView_PartsReordered;
            // Display Only moves counts in or out of the drawings' nested quantities, as adding
            // or removing a part does.
            PlateView.DisplayOnlyChanged += PlateView_DisplayOnlyChanged;
            PlateView.SelectionChanged += PlateView_SelectionChanged;
            PlateView.Dock = DockStyle.Fill;
            PlateView.ShowRulers = true;
            PlateView.AllowSnowfall = true;
            PlateView.ClampNest = () => Nest;
            PlateView.SheetNest = () => Nest;

            InitializeComponent();
            CreatePlateHeader();
            CreateSidePanel();
            CreateProgressPanel();

            splitContainer.Panel2.Controls.Add(viewSplitContainer);
            splitContainer.Panel2.Controls.Add(plateHeaderPanel);

            var renderer = new ToolStripRenderer(ToolbarTheme.Toolbar);
            toolStrip1.Renderer = renderer;
            toolStrip2.Renderer = renderer;

            platesListView.ToolTipProvider = PlateRowToolTip;
            platesListView.SelectedIndexChanged += (sender, e) =>
            {
                if (updatingPlateList || platesListView.SelectedIndex < 0)
                    return;

                PlateManager.LoadAt(platesListView.SelectedIndex);
            };
            InitializePlateReordering();
        }

        /// <summary>The workflow checklist docked under the Drawings and Plates tabs.</summary>
        private void CreateProgressPanel()
        {
            progressPanel = new NestProgressPanel { Name = "progressPanel" };
            // Docked after the tabs, so it takes the bottom and the tabs fill the rest.
            splitContainer.Panel1.Controls.Add(progressPanel);
            progressPanel.Bind(() => Document?.Nest);
        }

        /// <summary>
        /// Recomputes the Progress checklist once the current message is handled: after parts,
        /// plates, plans, posts or the nest's status change.
        /// </summary>
        internal void RefreshProgress() => progressPanel?.RequestRefresh();

        /// <summary>
        /// After a post stamped the plates: the stamps are saved with the nest but are not an
        /// undo step, so the nest is marked unsaved without one, and Progress shows the post.
        /// </summary>
        internal void NotePosted()
        {
            UndoRecorder.MarkPosted();
            UpdateTitle();
            RefreshProgress();
        }

        /// <summary>What a program posted from this nest now says it came from.</summary>
        internal PostSource PostSource =>
            Document.PostSource(UpdaterService.DisplayVersion(), UndoRecorder.HasEditsBesidesPosts);

        /// <summary>The Progress checklist, for tests.</summary>
        internal NestProgressPanel ProgressPanel => progressPanel;

        private void CreatePlateHeader()
        {
            plateHeaderPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 30,
                BackColor = Color.FromArgb(240, 240, 240),
                Padding = new Padding(4, 0, 4, 0),
            };

            plateInfoLabel = new Label
            {
                AutoSize = false,
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI", 12f, FontStyle.Bold),
                ForeColor = Color.FromArgb(120, 120, 120),
                Padding = new Padding(4, 4, 4, 4),
            };

            var btnSize = new System.Drawing.Size(28, 28);

            btnFirstPlate = CreateNavButton(Resources.move_first);
            btnFirstPlate.Click += (s, e) => PlateManager.LoadFirst();

            btnPreviousPlate = CreateNavButton(Resources.move_previous);
            btnPreviousPlate.Click += (s, e) => PlateManager.LoadPrevious();

            btnNextPlate = CreateNavButton(Resources.move_next);
            btnNextPlate.Click += (s, e) => PlateManager.LoadNext();

            btnLastPlate = CreateNavButton(Resources.move_last);
            btnLastPlate.Click += (s, e) => PlateManager.LoadLast();

            var zoomOutButton = CreateNavButton(Resources.zoom_out);
            zoomOutButton.Name = "btnZoomOut";
            zoomOutButton.AccessibleName = "Zoom Out";
            zoomOutButton.Click += (s, e) => ZoomPlateView(1.0f / 1.5f);

            var zoomInButton = CreateNavButton(Resources.zoom_in);
            zoomInButton.Name = "btnZoomIn";
            zoomInButton.AccessibleName = "Zoom In";
            zoomInButton.Click += (s, e) => ZoomPlateView(1.5f);

            var zoomToFitButton = CreateNavButton(Resources.zoom_all);
            zoomToFitButton.Name = "btnZoomToFit";
            zoomToFitButton.AccessibleName = "Zoom To Fit";
            zoomToFitButton.Click += (s, e) => PlateView.ZoomToFit();

            var zoomToAreaButton = CreateNavButton(Resources.zoom_area);
            zoomToAreaButton.Name = "btnZoomToArea";
            zoomToAreaButton.AccessibleName = "Zoom To Area";
            zoomToAreaButton.Click += (s, e) => PlateView.SetAction(typeof(ActionZoomWindow));

            var toolTip = new ToolTip(components);
            toolTip.SetToolTip(zoomOutButton, "Zoom Out (Ctrl+Minus)");
            toolTip.SetToolTip(zoomInButton, "Zoom In (Ctrl+Plus)");
            toolTip.SetToolTip(zoomToFitButton, "Zoom To Fit (F)");
            toolTip.SetToolTip(zoomToAreaButton, "Zoom To Area");

            // Keep navigation and zoom controls together in the header.
            var navPanel = new Panel
            {
                Width = btnSize.Width * 8 + 8,
                Height = btnSize.Height,
                Anchor = AnchorStyles.None,
            };

            btnFirstPlate.Location = new Point(0, 0);
            btnPreviousPlate.Location = new Point(btnSize.Width, 0);
            btnNextPlate.Location = new Point(btnSize.Width * 2, 0);
            btnLastPlate.Location = new Point(btnSize.Width * 3, 0);

            // Inspection locks plate navigation as one container but leaves zoom live.
            var plateButtons = new Panel { Size = new System.Drawing.Size(btnSize.Width * 4, btnSize.Height) };
            plateButtons.Controls.AddRange(
                new Control[] { btnFirstPlate, btnPreviousPlate, btnNextPlate, btnLastPlate });
            ZoomControls = [zoomOutButton, zoomInButton, zoomToFitButton];
            PlateNavigation = plateButtons;

            zoomOutButton.Location = new Point(btnSize.Width * 4 + 8, 0);
            zoomInButton.Location = new Point(btnSize.Width * 5 + 8, 0);
            zoomToFitButton.Location = new Point(btnSize.Width * 6 + 8, 0);
            zoomToAreaButton.Location = new Point(btnSize.Width * 7 + 8, 0);

            var separator = new Panel
            {
                Location = new Point(btnSize.Width * 4 + 3, 4),
                Size = new System.Drawing.Size(1, btnSize.Height - 8),
                BackColor = SystemColors.ControlDark,
                TabStop = false,
            };

            navPanel.Controls.AddRange(
                new Control[]
                {
                    plateButtons, separator, zoomOutButton, zoomInButton, zoomToFitButton, zoomToAreaButton
                }
            );

            plateHeaderPanel.Controls.Add(plateInfoLabel);
            plateHeaderPanel.Controls.Add(navPanel);
            plateHeaderPanel.Layout += (s, e) => CenterPlateHeaderControls(navPanel);
            CenterPlateHeaderControls(navPanel);
        }

        private void CenterPlateHeaderControls(Panel navPanel)
        {
            navPanel.Left = (plateHeaderPanel.ClientSize.Width - navPanel.Width) / 2;
            navPanel.Top = (plateHeaderPanel.ClientSize.Height - navPanel.Height) / 2;

            // Reserve the space before the centered buttons for the plate label.
            var labelLeft = plateHeaderPanel.Padding.Left;
            plateInfoLabel.SetBounds(labelLeft, 0,
                System.Math.Max(0, navPanel.Left - labelLeft), plateHeaderPanel.ClientSize.Height);
        }

        private void ZoomPlateView(float factor)
        {
            var point = new Point(PlateView.Width / 2, PlateView.Height / 2);
            PlateView.ZoomToControlPoint(point, factor);
        }

        private void CreateSidePanel()
        {
            sidePanel = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = Color.White,
            };

            // The header sits outside the scrolling content so Close stays visible.
            sidePanelTitle = new Label
            {
                Dock = DockStyle.Fill,
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            };

            var closeButton = new Button
            {
                Name = "sidePanelCloseButton",
                Text = "\u00D7",
                AccessibleName = "Close panel",
                Dock = DockStyle.Right,
                Width = 30,
                Font = new Font("Segoe UI", 12f),
                FlatStyle = FlatStyle.Flat,
                FlatAppearance = { BorderSize = 0 },
                Cursor = Cursors.Hand,
            };
            closeButton.Click += (s, e) => CloseSidePanel();
            new ToolTip(components).SetToolTip(closeButton, "Close (Esc)");

            var sidePanelHeader = new Panel
            {
                Dock = DockStyle.Top,
                Height = 30,
                BackColor = Color.FromArgb(240, 240, 240),
                Padding = new Padding(8, 0, 0, 0),
            };
            sidePanelHeader.Controls.Add(sidePanelTitle);
            sidePanelHeader.Controls.Add(closeButton);
            SidePanelHeader = sidePanelHeader;

            viewSplitContainer = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                FixedPanel = FixedPanel.Panel2,
                Panel2MinSize = 0,
            };

            viewSplitContainer.Panel1.Controls.Add(PlateView);
            viewSplitContainer.Panel2.Controls.Add(sidePanel);
            viewSplitContainer.Panel2.Controls.Add(sidePanelHeader);
            viewSplitContainer.Panel2Collapsed = true;
        }

        public bool IsSidePanelVisible => !viewSplitContainer.Panel2Collapsed;

        internal Control SidePanelHeader { get; private set; }
        internal Control[] ZoomControls { get; private set; }
        internal Control PlateNavigation { get; private set; }
        internal CuttingInspectionPanel CuttingInspection { get; private set; }

        /// <summary>True while Plan Cutting or the Cut Simulator holds the nest view-only.</summary>
        internal bool IsInspecting => CuttingInspection != null || cutSimulatorForm != null;

        internal void EndInspection()
        {
            if (CuttingInspection != null)
                CuttingInspection.RequestClose();
            else
                cutSimulatorForm?.Close();
        }

        private bool disposeAfterCuttingInspection;
        private bool closeAfterCuttingInspection;
        internal bool DeferCuttingDisposal()
        {
            if (CuttingInspection == null)
                return false;
            CuttingInspection.RequestClose();
            if (CuttingInspection == null)
                return false;
            disposeAfterCuttingInspection = true;
            return true;
        }
        internal System.Action<System.Threading.CancellationToken> CuttingBeforePlan { get; set; }

        /// <summary>
        /// Ledger location of each item code Auto Nest loaded in this window, for the plate list's
        /// stock tooltip. Display-only: only the codes are saved with the nest.
        /// </summary>
        internal Dictionary<string, string> LedgerLocations { get; } = new(StringComparer.Ordinal);

        internal void OpenValidationInspection()
        {
            if (CuttingInspection != null)
            {
                CuttingInspection.SwitchMode(CuttingInspectionMode.Validate);
                return;
            }
            OpenInspection(true, CuttingInspectionMode.Validate);
        }

        internal void OpenCuttingInspection(bool allPlates = false)
        {
            if (RefuseIfReadOnly("Plan Cutting"))
                return;
            if (CuttingInspection != null)
            {
                CuttingInspection.SwitchMode(CuttingInspectionMode.Plan);
                return;
            }
            OpenInspection(allPlates, CuttingInspectionMode.Plan);
        }

        private void OpenInspection(bool allPlates, CuttingInspectionMode mode)
        {
            if (CuttingInspection != null)
                return;
            PlateView.EndAction();
            var panel = new CuttingInspectionPanel(this, MachineSettings.CuttingParametersFor(PlateView.Plate, Nest), allPlates, mode)
            {
                BeforePlan = CuttingBeforePlan
            };
            CuttingInspection = panel;
            ShowSidePanel(panel, "Cutting Inspection — Plan / Validate", 480);
            panel.Open();
        }

        internal void CompleteCuttingApply(CuttingParameters parameters, OpenNest.CNC.CuttingPlanning.CuttingCommitResult commit)
        {
            if (commit.Status != OpenNest.CNC.CuttingPlanning.CuttingCommitStatus.Applied)
                return;
            SaveCuttingParameters(parameters);
            UpdatePlateList();
            if (commit.RefreshErrors.Count > 0)
                MessageBox.Show(this, "The cutting plan was applied, but part of the display did not refresh: "
                    + commit.RefreshErrors[0].Message, "Plan Cutting", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        internal void FinishCuttingInspection(CuttingInspectionPanel panel)
        {
            if (!ReferenceEquals(CuttingInspection, panel))
                return;
            CuttingInspection = null;
            var main = MdiParent as MainForm;
            HideSidePanel();
            if (disposeAfterCuttingInspection)
            {
                disposeAfterCuttingInspection = false;
                Dispose();
            }
            else if (closeAfterCuttingInspection)
            {
                closeAfterCuttingInspection = false;
                Close();
            }
            else
            {
                PlateView.Focus();
                // Once the panel has closed: saving to the library is an edit of its own.
                if (panel.FixedDrawings.Count > 0)
                    BeginInvoke(() => OfferLibrarySave(panel.FixedDrawings));
            }
            main?.ResumeDeferredCuttingDisposal();
        }

        public void ShowSidePanel(Control content, string title, int width = 390)
        {
            if (CuttingInspection != null && !ReferenceEquals(content, CuttingInspection))
            {
                CuttingInspection.RequestClose();
                return;
            }
            sidePanel.Controls.Clear();
            content.Dock = DockStyle.Fill;
            sidePanel.Controls.Add(content);
            sidePanelTitle.Text = title;
            var widest = System.Math.Max(viewSplitContainer.Panel1MinSize,
                viewSplitContainer.Width - viewSplitContainer.Panel2MinSize - viewSplitContainer.SplitterWidth);
            viewSplitContainer.SplitterDistance = System.Math.Clamp(viewSplitContainer.Width - width,
                viewSplitContainer.Panel1MinSize, widest);
            viewSplitContainer.Panel2Collapsed = false;
        }

        public void HideSidePanel()
        {
            if (CuttingInspection != null)
            {
                CuttingInspection.RequestClose();
                return;
            }
            viewSplitContainer.Panel2Collapsed = true;
            sidePanel.Controls.Clear();
            sidePanelTitle.Text = string.Empty;
        }

        private void CloseSidePanel()
        {
            if (CuttingInspection != null)
            {
                CuttingInspection.RequestClose();
                return;
            }
            // Side panels belong to the plate action that opened them; ending the
            // action hides its panel. Hide directly as well so Close always closes.
            PlateView.EndAction();
            if (IsSidePanelVisible)
                HideSidePanel();
            PlateView.Focus();
        }

        private static Button CreateNavButton(System.Drawing.Image image)
        {
            return new Button
            {
                Image = image,
                Size = new System.Drawing.Size(28, 28),
                FlatStyle = FlatStyle.Flat,
                FlatAppearance = { BorderSize = 0 },
                Cursor = Cursors.Hand,
            };
        }

        // Applying a colour scheme recolours the drawings of every open nest window. Subscribed
        // once, before any nest window can exist.
        static EditNestForm()
        {
            ColorSchemeRegistry.Applied += (_, _) =>
            {
                foreach (Form f in Application.OpenForms)
                {
                    if (f is EditNestForm enf)
                        ColorSchemeRegistry.RecolorDrawings(enf.Nest);
                }
            };
        }

        public EditNestForm(Nest nest)
            : this()
        {
            updateDrawingListTimer = new Timer()
            {
                AutoReset = false,
                Enabled = true,
                Interval = 50,
            };
            updateDrawingListTimer.Elapsed += drawingListUpdateTimer_Elapsed;
            uiContext = SynchronizationContext.Current;

            Document = new Document { Nest = nest };
            HoldStatus = new NestHoldStatus(Document);
            HoldStatus.CloseoutNoteRequested += HoldStatus_CloseoutNoteRequested;
            FormClosed += (_, _) => HoldStatus.Dispose();

            BindNest(nest);
            PlateManager.LoadFirst();

            drawingListBox1.DeleteRequested += drawingListBox1_DeleteRequested;
            drawingListBox1.SaveToLibraryRequested += drawingListBox1_SaveToLibraryRequested;
            drawingListBox1.UpdateDrawingsRequested += drawingListBox1_UpdateDrawingsRequested;
            drawingListBox1.AddToSetRequested += drawingListBox1_AddToSetRequested;
            drawingListBox1.RemoveUnusedRequested += drawingListBox1_RemoveUnusedRequested;
            drawingListBox1.OpenInConverterRequested += drawingListBox1_OpenInConverterRequested;
            drawingListBox1.FixRequested += (_, drawing) => FixDrawing(drawing);
            // Every nest window (opened, new or from BOM import) lives in the main window.
            drawingListBox1.PartPrintoutRequested += (_, drawing) =>
                (MdiParent as MainForm)?.ViewPartPrintouts(this, new[] { drawing });
            drawingListBox1.DrawingPickedUp += drawingListBox1_DrawingPickedUp;
            drawingListBox1.DrawingDropped += drawingListBox1_DrawingDropped;
            drawingListBox1.EmptyTextClicked += (_, _) => hideNestedButton.Checked = false;
            InitializeSortDrawingsButton();
            Activated += (_, _) => UpdateDrawingLibraryCommand();
            UpdateDrawingLibraryCommand();
            PlateView.BeginChangeHandler = BeginChange;
            PlateView.ReadOnlyCheck = () => IsReadOnly;
            InitializeHistory();
            UpdateReadOnly();
        }

        /// <summary>
        /// Binds this window to <paramref name="nest"/>, the document's nest: the view's
        /// per-nest settings, a plate manager for its plates and the plate and drawing lists.
        /// Opening and undo share it; neither loads a plate yet.
        /// </summary>
        private void BindNest(Nest nest)
        {
            // Units are read when each check starts, matching the manual command.
            PlateView.SetOverlapAutoCheck(() => Nest.Units);
            CutOffHeadLockDefaults.Load(PlateView.CutOffSettings, nest.Units);
            MachineSettings.ApplyCutOffDefaults(PlateView, nest);

            PlateManager = new PlateManager(nest);
            PlateManager.CurrentPlateChanged += PlateManager_CurrentPlateChanged;
            PlateManager.PlateListChanged += PlateManager_PlateListChanged;

            PlateManager.EnsureSentinel();

            UpdatePlateList();
            UpdateDrawingList();
            UpdateRemovePlateButton();

            UpdateTitle();
            drawingListBox1.Units = Nest.Units;
            drawingListBox1.Plate = PlateManager.CurrentPlate;
        }

        private void UnbindNest()
        {
            PlateManager.CurrentPlateChanged -= PlateManager_CurrentPlateChanged;
            PlateManager.PlateListChanged -= PlateManager_PlateListChanged;
            PlateManager.Dispose();
        }

        public void UpdatePlateList()
        {
            updatingPlateList = true;
            var focused = ContainsFocus ? GetFocusedControl() : null;

            platesListView.ColorScheme = PlateView.ColorScheme;
            platesListView.SetPlates(Nest.Plates.ToList());

            if (PlateManager.CurrentIndex < platesListView.Items.Count)
                platesListView.SelectedIndex = PlateManager.CurrentIndex;

            updatingPlateList = false;
            tabPage1.Text = $"Plates ({PlateTabCount(Nest.Plates)})";
            RefreshProgress();

            if (focused != null && focused != platesListView)
                focused.Focus();
        }

        /// <summary>
        /// The plates the Plates tab counts: every plate but the trailing empty one the window
        /// keeps for the next placement, which is not yet a plate of the job.
        /// </summary>
        internal static int PlateTabCount(IList<Plate> plates) =>
            plates.Count > 0 && plates[^1].Parts.Count == 0 ? plates.Count - 1 : plates.Count;

        private Control GetFocusedControl()
        {
            Control ctrl = this;
            while (ctrl is ContainerControl container && container.ActiveControl != null)
                ctrl = container.ActiveControl;
            return ctrl;
        }

        public void UpdateDrawingList()
        {
            var topIndex = drawingListBox1.TopIndex;
            var selected = drawingListBox1.SelectedItem;

            drawingListBox1.BeginUpdate();

            drawingListBox1.Items.Clear();

            foreach (var dwg in ArrangeDrawings())
                drawingListBox1.Items.Add(dwg);

            if (selected != null && drawingListBox1.Items.Contains(selected))
                drawingListBox1.SelectedItem = selected;

            if (topIndex < drawingListBox1.Items.Count)
                drawingListBox1.TopIndex = topIndex;

            drawingListBox1.EndUpdate();
            UpdateDrawingListEmptyText();
        }

        /// <summary>The drawings the list shows, in the chosen order, less any Hide Fully Nested hides.</summary>
        private List<Drawing> ArrangeDrawings() =>
            DrawingSort.Arrange(Nest.Drawings, drawingSortOrder, hideNestedButton.Checked);

        /// <summary>
        /// Rebuilds the list only when its drawings or their order changed, so a placement that
        /// leaves the list as it was does not flicker or move the selection.
        /// </summary>
        private void RefreshDrawingListOrder()
        {
            var arranged = ArrangeDrawings();
            var unchanged = arranged.Count == drawingListBox1.Items.Count;
            for (var i = 0; unchanged && i < arranged.Count; i++)
                unchanged = ReferenceEquals(arranged[i], drawingListBox1.Items[i]);

            if (!unchanged)
                UpdateDrawingList();
        }

        private void InitializeSortDrawingsButton()
        {
            sortDrawingsButton.Image = sortDrawingsImage ??= CreateSortDrawingsImage();
            foreach (var (order, text) in DrawingSort.Choices)
            {
                var item = new ToolStripMenuItem(text) { Tag = order, Checked = order == drawingSortOrder };
                item.Click += SortDrawingsItem_Click;
                sortDrawingsButton.DropDownItems.Add(item);
            }
            UpdateSortDrawingsToolTip();
        }

        private void SortDrawingsItem_Click(object sender, EventArgs e)
        {
            var order = (DrawingSortOrder)((ToolStripMenuItem)sender).Tag;
            foreach (ToolStripMenuItem item in sortDrawingsButton.DropDownItems)
                item.Checked = (DrawingSortOrder)item.Tag == order;

            if (order == drawingSortOrder)
                return;

            drawingSortOrder = order;
            Settings.Default.DrawingSortOrder = order.ToString();
            Settings.Default.Save();
            UpdateSortDrawingsToolTip();
            UpdateDrawingList();
        }

        private void UpdateSortDrawingsToolTip()
        {
            var text = DrawingSort.Choices.First(c => c.Order == drawingSortOrder).Text;
            sortDrawingsButton.ToolTipText = $"Sort drawings: {text}";
        }

        /// <summary>Three bars shortening downward beside a down arrow: the sort button's icon.</summary>
        private static Bitmap CreateSortDrawingsImage()
        {
            var image = new Bitmap(20, 20);
            using var g = Graphics.FromImage(image);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

            using var bar = new SolidBrush(Color.FromArgb(70, 70, 70));
            g.FillRectangle(bar, 2, 3, 10, 3);
            g.FillRectangle(bar, 2, 9, 7, 3);
            g.FillRectangle(bar, 2, 15, 4, 3);

            using var arrow = new SolidBrush(Color.FromArgb(30, 136, 229));
            g.FillRectangle(arrow, 13.5f, 2, 3, 11);
            g.FillPolygon(arrow, new[] { new PointF(10.5f, 12), new PointF(19.5f, 12), new PointF(15, 18.5f) });
            return image;
        }

        /// <summary>
        /// Explains an empty list that only Hide Fully Nested Drawings emptied, so the drawings
        /// don't look lost; clicking the note turns the filter off. The filter stays the user's
        /// choice and is never turned off on its own.
        /// </summary>
        private void UpdateDrawingListEmptyText()
        {
            drawingListBox1.EmptyText = DrawingListRow.EmptyText(hideNestedButton.Checked, Nest.Drawings.Count);
            // The tab counts every drawing in the nest, including any Hide Fully Nested hides.
            tabPage2.Text = $"Drawings ({Nest.Drawings.Count})";
        }

        public void Save()
        {
            if (Document.HasSavePath)
                SaveAs(Document.LastSavePath);
            else
                SaveAs();
        }

        public void SaveAs()
        {
            var dlg = new SaveFileDialog();
            dlg.Filter = NestFormat.FileFilter;
            dlg.FileName = Nest.Name;

            if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                SaveAs(dlg.FileName);
        }

        public void SaveAs(string path)
        {
            // The save marks the history's current state saved, so it must include every edit.
            RecordUnrecordedChange();
            try
            {
                Document.SaveAs(path);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this,
                    $"The nest was not saved. Any copy already at that path was left as it was.\n\n{path}\n\n{ex.Message}",
                    "Save Nest", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            UpdateTitle();
        }

        public void Import()
        {
            if (RefuseIfReadOnly("Import Drawings"))
                return;

            var dlg = new OpenFileDialog();
            dlg.Multiselect = true;
            dlg.Filter = CadFormats.OpenFileFilter;

            if (dlg.ShowDialog() != DialogResult.OK)
                return;

            ImportFiles(dlg.FileNames);
        }

        /// <summary>Converts <paramref name="files"/> in the CAD converter and adds the drawings it returns.</summary>
        internal void ImportFiles(string[] files)
        {
            if (RefuseIfReadOnly("Import Drawings"))
                return;

            using var converter = new CadConverterForm { DrawingUnits = Nest.Units, MaterialThickness = Nest.Thickness };
            converter.AddFiles(files);

            if (converter.ShowDialog() != DialogResult.OK)
                return;

            AddDrawings("Import Drawings", converter.GetDrawings());
        }

        /// <summary>Adds <paramref name="drawings"/> to the nest as one undoable step.</summary>
        public void AddDrawings(string label, IReadOnlyCollection<Drawing> drawings)
        {
            if (drawings.Count == 0)
                return;

            RecordChange(label, () =>
            {
                foreach (var drawing in drawings)
                    Nest.Drawings.Add(drawing);
            });
            UpdateDrawingList();
        }

        public bool Export()
        {
            var suggestedFileName = PlateExport.SuggestedFileName(Nest.Name, PlateManager.CurrentIndex + 1);
            var target = ShowPlateExportDialog(suggestedFileName);
            if (target == null)
                return false;

            return TryExportPlate(PlateView.Plate, target.Value.Destination, target.Value.FilterIndex);
        }

        internal virtual (string Destination, int FilterIndex)? ShowPlateExportDialog(string suggestedFileName)
        {
            using var dlg = new SaveFileDialog
            {
                Filter = PlateExport.DialogFilter,
                FileName = suggestedFileName,
                AddExtension = true,
                DefaultExt = ".",
            };
            SaveFileTypes.Restore(dlg, Settings.Default.PlateExportFileType, PlateExport.DefaultFilterIndex);
            if (dlg.ShowDialog(this) != DialogResult.OK)
                return null;

            Settings.Default.PlateExportFileType = SaveFileTypes.Chosen(dlg);
            Settings.Default.Save();
            return (dlg.FileName, dlg.FilterIndex);
        }

        internal bool TryExportPlate(Plate plate, string destination, int filterIndex)
        {
            try
            {
                WritePlateExport(plate, destination, filterIndex);
                return true;
            }
            catch (Exception ex)
            {
                ReportPlateExportFailure(destination, ex);
                return false;
            }
        }

        internal virtual void WritePlateExport(Plate plate, string destination, int filterIndex)
        {
            var choice = PlateExport.FromFilterIndex(filterIndex);
            PlateExport.Write(plate, Nest.Units, destination, choice.Format, WriteViewImage, choice.DxfVersion);
        }

        // The image of the plate view as shown, as a JPEG the size of the view.
        private void WriteViewImage(string destination)
        {
            using var img = new Bitmap(PlateView.Width, PlateView.Height);
            PlateView.DrawToBitmap(img, new Rectangle(0, 0, PlateView.Width, PlateView.Height));
            img.Save(destination, System.Drawing.Imaging.ImageFormat.Jpeg);
        }

        internal virtual void ReportPlateExportFailure(string destination, Exception error) =>
            MessageBox.Show(this, $"Could not export plate to '{destination}': {error.Message}",
                "Export Plate", MessageBoxButtons.OK, MessageBoxIcon.Error);

        /// <summary>
        /// File &gt; Export All Plates: asks once for the name, type and folder, then writes every
        /// plate that has parts. Returns the dialog's summary, or null when nothing was exported.
        /// </summary>
        public string ExportAll()
        {
            var folder = Settings.Default.PlateExportFolder;
            if (!Directory.Exists(folder))
                folder = Path.GetDirectoryName(Document.LastSavePath ?? "");
            if (!Directory.Exists(folder))
                folder = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

            var shown = PlateManager.CurrentIndex;
            using var dialog = new ExportPlatesForm(Nest, folder, WritePlateOfAll);
            try
            {
                ShowExportPlatesDialog(dialog);
            }
            finally
            {
                // An image export shows each plate in turn.
                if (PlateManager.CurrentIndex != shown)
                    PlateManager.LoadAt(shown);
            }
            return dialog.Summary;
        }

        /// <summary>Shows the options dialog; internal so tests drive it without a modal loop.</summary>
        internal virtual void ShowExportPlatesDialog(ExportPlatesForm dialog) => dialog.ShowDialog(this);

        private void WritePlateOfAll(PlateExportFile file, string destination, int filterIndex)
        {
            // The image is of the plate view, so the plate has to be in it.
            if (PlateExport.FromFilterIndex(filterIndex).Format == PlateExportFormat.Image)
                PlateManager.LoadAt(file.Index);
            WritePlateExport(file.Plate, destination, filterIndex);
        }

        /// <summary>The report target fixed before the save dialog opens.</summary>
        internal sealed record NestReportTargets(Nest Nest, string SuggestedFileName);

        /// <summary>
        /// Capture the report target before the owned save dialog opens. The exact nest
        /// reference is fixed here; later failures are reported against it, not a newer
        /// active document. Whole-job nesting, open progress windows (via <paramref name="isJobBusy"/>),
        /// interactive fill and busy plate actions on every view sharing this nest are rejected.
        /// </summary>
        internal NestReportTargets CaptureReportTargets(Func<bool> isJobBusy)
        {
            ArgumentNullException.ThrowIfNull(isJobBusy);
            var nest = Nest;
            // The nest name becomes the suggested file name; reject unusable names before the dialog.
            var fileName = NestReportExport.ReportFileName(nest);

            if (isJobBusy() || IsReportTargetBusy(nest))
                throw new InvalidOperationException(
                    $"Finish or cancel the current nesting or plate action before creating the report for '{nest.Name}'."
                );

            return new NestReportTargets(nest, fileName);
        }

        /// <summary>
        /// Revalidate the fixed target, then synchronously capture the snapshot on the UI thread
        /// and write it. A caller that pumps messages between capture and write (a dialog) lets an
        /// async fill commit or start meanwhile; once capture begins nothing yields.
        /// </summary>
        internal void WriteNestReport(
            NestReportTargets targets,
            string destination,
            Func<bool> isJobBusy
        )
        {
            ArgumentNullException.ThrowIfNull(targets);
            ArgumentException.ThrowIfNullOrWhiteSpace(destination);
            ArgumentNullException.ThrowIfNull(isJobBusy);

            if (!ReferenceEquals(targets.Nest, Nest))
                throw new InvalidOperationException(
                    "The active document changed while saving. No report was written."
                );
            if (isJobBusy() || IsReportTargetBusy(targets.Nest))
                throw new InvalidOperationException(
                    "A nesting or plate operation started while saving. No report was written."
                );

            // Reporting must have no accounting side effects: no quantity refresh, no
            // selection or dirty-state change. Only the detached snapshot reaches the writer.
            var snapshot = NestReportExport.Capture(
                targets.Nest,
                DateTimeOffset.Now,
                MachineSettings.FindMachine(targets.Nest.Machine),
                MachineSettings.LoadMaterials(),
                SavedCutParameters.Load(targets.Nest)
            );
            NestReportExport.Write(snapshot, destination);
        }

        /// <summary>
        /// Writes one printout page per drawing, in order. Capture is synchronous on the UI thread
        /// and reads only drawings, so it has no accounting or dirty-state side effects.
        /// </summary>
        internal void WritePartPrintouts(IReadOnlyList<Drawing> drawings, string destination)
        {
            ArgumentNullException.ThrowIfNull(drawings);
            ArgumentException.ThrowIfNullOrWhiteSpace(destination);
            var material = Nest.Material;
            var machine = MachineSettings.FindMachine(Nest.Machine);
            var catalogDensity = Data.MaterialDensityLookup.Resolve(
                material?.Name,
                material?.Grade,
                machine,
                MachineSettings.LoadMaterials()
            );
            var snapshot = PartPrintoutBuilder.Capture(Nest, drawings, DateTimeOffset.Now, catalogDensity) with
            {
                ThicknessName = NestReportExport.ThicknessName(machine, Nest),
                BendAngle = PrintoutBendAngleOption.Parse(Settings.Default.PrintoutBendAngle),
            };
            PartPrintoutWriter.Write(snapshot, destination);
        }

        /// <summary>True while a fill is placing parts in this nest, in any window showing it.</summary>
        internal bool IsFillRunning =>
            Application.OpenForms.OfType<EditNestForm>()
                .Any(form => ReferenceEquals(form.Nest, Nest) && !form.PlateView.IsDisposed && form.PlateView.IsFillInProgress);

        private bool IsReportTargetBusy(Nest nest) =>
            Application
                .OpenForms.OfType<EditNestForm>()
                .Where(form => ReferenceEquals(form.Nest, nest))
                .Select(form => form.PlateView)
                .Any(view =>
                    !view.IsDisposed
                    && (view.IsFillInProgress || view.Actions.CurrentAction?.IsBusy() == true)
                );

        public void RotateCw()
        {
            PlateCommands.Rotate(PlateView.Plate, PlateRotation.Clockwise, label => BeginChange(label));
            PlateView.ZoomToFit();
        }

        public void RotateCcw()
        {
            PlateCommands.Rotate(PlateView.Plate, PlateRotation.CounterClockwise, label => BeginChange(label));
            PlateView.ZoomToFit();
        }

        public void Rotate180()
        {
            PlateCommands.Rotate(PlateView.Plate, PlateRotation.HalfTurn, label => BeginChange(label));
            PlateView.ZoomToFit();
        }

        public async Task ShowNestInfoEditorAsync()
        {
            var form = new EditNestInfoForm
            {
                AllowRename = NestStorage.Settings.IsDatabaseMode,
                OfferNewNestDefaults = true,
            };
            form.SetMaterialCatalog(MachineSettings.LoadMaterials());
            form.SetMachine(MachineSettings.FindMachine(Nest.Machine));
            form.SetThicknessMachines(MachineSettings.LoadThicknessNameMachines(Nest));
            form.SetProcessPost(MachineSettings.ProcessPostFor(Nest));
            form.LoadNestInfo(Nest);
            _ = ShowReleaseOriginAsync(form);
            _ = form.AddSavedJobsAsync(() => NestStorage.Settings.IsDatabaseMode ? NestStorage.CreateRepository() : null);
            var statusBefore = Nest.Status;

            while (form.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                // A declined duplicate name reopens the editor with the user's edits intact.
                if (form.NestName != Nest.Name && !await ConfirmRenameAsync(form.NestName))
                    continue;

                // Leaving Has Been Cut unlocks the nest first, so the dialog's other edits are kept.
                if (IsReadOnly && !NestStatuses.IsReadOnly(form.Status))
                    Nest.Status = form.Status;

                // The name, status, author and creation date stay as they are through undo, so
                // an edit of only those records nothing. The material, thickness or units may
                // have changed the view's cut-off defaults; a refused edit keeps them.
                NestCommands.EditNestInfo(Nest, PlateManager, form.GetValues(), MachineSettings.FindMachine(Nest.Machine),
                    label => BeginChange(label), () => MachineSettings.ApplyCutOffDefaults(PlateView, Nest));
                form.RememberEntries();
                if (form.UseForNewNests)
                    MachineSettings.SaveNestDefaults(this,
                        NestCommands.NewNestDefaults(Nest, MachineSettings.LoadSavedNestDefaults(out _)));
                UpdateReadOnly();
                drawingListBox1.Units = Nest.Units;
                drawingListBox1.Invalidate();
                RefreshProgress();
                if (statusBefore != NestStatus.HasBeenCut && Nest.Status == NestStatus.HasBeenCut)
                    _ = HoldStatus.NoteCutAsync();
                return;
            }
        }

        private void HoldStatus_CloseoutNoteRequested(object sender, int openHolds)
        {
            if (IsDisposed)
                return;
            var note = new LedgerCloseoutNote(Nest.Name, openHolds, HoldStatus.LedgerNestUrl);
            note.FormClosed += (_, _) => note.Dispose();
            note.ShowBeside(MdiParent ?? this);
        }

        /// <summary>
        /// Shows which drawing set releases made or merged into this nest, when it is a server
        /// nest that came from one. Best effort and in the background: Nest Info never waits for the server.
        /// </summary>
        private async Task ShowReleaseOriginAsync(EditNestInfoForm form)
        {
            var serverUrl = NestStorage.Settings.ServerUrl;
            if (!NestStorage.Settings.IsDatabaseMode || Document.RemoteId == Guid.Empty || Document.IsFirstDatabaseSave(serverUrl))
                return;

            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                // A merged nest can be in several releases: name the newest, count the rest.
                var releases = await NestStorage.CreateDrawingSetStore()
                    .QueryReleasesAsync(nestId: Document.RemoteId, limit: 1, cancellationToken: timeout.Token);
                if (releases.Items.Count > 0 && !form.IsDisposed)
                {
                    var origin = SetReleaseText.Origin(releases.Items[0], Document.RemoteId);
                    form.ReleaseOrigin = releases.Total > 1 ? $"{origin} (+{releases.Total - 1} earlier)" : origin;
                }
            }
            catch (Exception ex) when (ex is IOException or System.Net.Http.HttpRequestException
                or OperationCanceledException or ArgumentException or System.Text.Json.JsonException)
            {
                // An older server, or none reachable: the dialog simply shows no origin.
            }
        }

        /// <summary>Renames go up with the next Save; warn now about a duplicate name.</summary>
        private async Task<bool> ConfirmRenameAsync(string name)
        {
            INestRepository repository;
            try
            {
                repository = NestStorage.CreateRepository();
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException)
            {
                return true; // No usable server address; Save reports that itself.
            }

            var duplicateAccepted = await NestRenameConfirmation.ConfirmAsync(this, repository, name, Document.RemoteId);
            if (duplicateAccepted == true)
                Document.AcceptedDuplicateName = name; // So the first Save does not ask again.
            return duplicateAccepted != false;
        }

        public void ResizePlateToFitParts()
        {
            PlateCommands.ResizeToFit(PlateView.Plate, Settings.Default.AutoSizePlateFactor, label => BeginChange(label));
            PlateView.ZoomToPlate();
            PlateView.Refresh();
            UpdatePlateList();
            UpdatePlateHeader();
        }

        public void SelectAllParts()
        {
            PlateView.SelectAll();
            PlateView.Invalidate();
        }

        public void ToggleRapid()
        {
            PlateView.DrawRapid = !PlateView.DrawRapid;
            PlateView.Invalidate();
        }

        public void TogglePiercePoints()
        {
            PlateView.DrawPiercePoints = !PlateView.DrawPiercePoints;
            PlateView.Invalidate();
        }

        public void ToggleDrawBounds()
        {
            PlateView.DrawBounds = !PlateView.DrawBounds;
            PlateView.Invalidate();
        }

        public void ToggleBendLines()
        {
            PlateView.ShowBendLines = !PlateView.ShowBendLines;
            PlateView.Invalidate();
        }

        public void ToggleDrawOffset()
        {
            PlateView.DrawOffset = !PlateView.DrawOffset;
            PlateView.Invalidate();
        }

        public void ToggleCutDirection()
        {
            PlateView.DrawCutDirection = !PlateView.DrawCutDirection;
            PlateView.Invalidate();
        }

        public void ToggleSupport()
        {
            PlateView.DrawSupport = !PlateView.DrawSupport;
            PlateView.Invalidate();
        }

        public void ToggleFillParts()
        {
            PlateView.FillParts = !PlateView.FillParts;
            PlateView.Invalidate();
        }

        // The defaults are saved with the nest and the trailing empty plate follows them.
        public void SetCurrentPlateAsNestDefault() =>
            PlateCommands.SetAsNestDefault(Nest, PlateManager, PlateView.Plate, label => BeginChange(label));

        public void EditPlate()
        {
            // The dialog writes the plate when OK is clicked, so the scope spans it.
            using var change = BeginChange("Edit Plate");
            using var form = new EditPlateForm(PlateView.Plate);
            form.Units = Nest.Units;
            // The hints read the settings as last read, so opening the dialog never waits on the server.
            form.SetCostContext(Desktop.Estimating.PlateCostContext.FromSavedSettings(Nest, MachineSettings.Source));

            if (form.ShowDialog() == DialogResult.OK)
            {
                change.MarkChanged();
                PlateView.Invalidate();
                FirePlateChanged(false);
                UpdatePlateList();

                // An empty plate's new settings become the nest's defaults.
                PlateCommands.FollowEditedPlate(Nest, PlateManager, PlateView.Plate);
            }

            Nest.UpdateDrawingQuantities();
            drawingListBox1.Refresh();
            change.Complete();
        }

        /// <summary>
        /// Opens the current plate as a DXF file by the default program set in Windows.
        /// </summary>
        public void OpenCurrentPlate()
        {
            var plate = PlateView.Plate;
            var name = ExternalCadFileName(Nest.Name, PlateManager.CurrentIndex + 1);
            var path = Path.Combine(Path.GetTempPath(), name);
            try
            {
                WritePlateExport(plate, path, 1);
                LaunchExternalCad(path);
            }
            catch (Exception ex)
            {
                ReportExternalCadFailure(path, ex);
            }
        }

        /// <summary>
        /// Temp DXF name for View in CAD; characters a file name cannot hold become underscores.
        /// </summary>
        internal static string ExternalCadFileName(string nestName, int plateNumber) =>
            PlateExport.ExternalCadFileName(nestName, plateNumber);

        // The shell opens the DXF in the program associated with .dxf.
        internal static ProcessStartInfo ExternalCadStartInfo(string path) => ExternalFileLauncher.StartInfo(path);

        internal virtual void LaunchExternalCad(string path) => ExternalFileLauncher.Open(path);

        internal virtual void ReportExternalCadFailure(string path, Exception error) =>
            MessageBox.Show(this, $"Could not open '{path}' in CAD: {error.Message}",
                "View in CAD", MessageBoxButtons.OK, MessageBoxIcon.Error);

        public void AddPlate()
        {
            using var change = BeginChange("Add Plate");
            change.MarkChanged();
            Nest.CreatePlate();
            change.Complete();
        }

        public void RemoveCurrentPlate() => PlateCommands.RemoveCurrentPlate(PlateManager, label => BeginChange(label));

        public void ClearNest() => NestCommands.ClearNest(PlateManager, label => BeginChange(label));

        // The trailing empty plate comes back as the new-plate sentinel.
        public void RemoveEmptyPlates() => PlateCommands.RemoveEmptyPlates(Nest, label => BeginChange(label));

        /// <summary>
        /// Nest &gt; Calculate Cut Time: where the nest's cut time goes, timed with its machine's
        /// values, which the window lets the user override.
        /// </summary>
        public void CalculateNestCutTime()
        {
            using var form = new TimingForm(Nest, MachineSettings.FindLinkedMachine(Nest));
            form.ShowDialog(DialogOwner);
        }

        /// <summary>
        /// Nest &gt; Cost Estimate: times and prices the nest on a copy, so this nest is never
        /// changed, even for plates it plans.
        /// </summary>
        public void ShowCostEstimate()
        {
            using var form = new CostEstimateForm(Nest);
            form.ShowDialog(DialogOwner);
        }

        public void SimulateCutting()
        {
            if (cutSimulatorForm is { IsDisposed: false })
            {
                cutSimulatorForm.Activate();
                return;
            }
            if (CuttingInspection != null)
                return;

            PlateView.EndAction();
            cutSimulatorForm = new CutSimulatorForm(this);
            cutSimulatorForm.FormClosed += (_, _) => cutSimulatorForm = null;
            var owner = DialogOwner;
            var corner = owner.PointToScreen(new Point(owner.ClientSize.Width, owner.ClientSize.Height));
            cutSimulatorForm.Show(owner);
            cutSimulatorForm.Location = new Point(
                System.Math.Max(owner.Left, corner.X - cutSimulatorForm.Width - 24),
                System.Math.Max(owner.Top, corner.Y - cutSimulatorForm.Height - 48));
        }

        private void FirePlateChanged(bool updateListView = true)
        {
            if (updateListView)
                SelectCurrentPlateInList();

            UpdatePlateHeader();
            PlateChanged?.Invoke(this, EventArgs.Empty);
        }

        private void SelectCurrentPlateInList()
        {
            var index = PlateManager.CurrentIndex;
            if (index < 0 || index >= platesListView.Items.Count)
                return;

            if (platesListView.SelectedIndex == index)
                return;

            // Guarded so the list's own SelectedIndexChanged doesn't reload the plate. Selecting
            // a row scrolls it into view.
            var wasUpdating = updatingPlateList;
            updatingPlateList = true;
            platesListView.SelectedIndex = index;
            updatingPlateList = wasUpdating;
        }

        private void UpdatePlateHeader()
        {
            var plate = PlateManager.CurrentPlate;

            // Display-only numbering: the trailing empty new-plate sentinel is excluded from the
            // total (and labeled as such); navigation and storage indexes are untouched.
            plateInfoLabel.Text = PlateDisplayNumbering.FormatHeader(
                Nest.Plates, PlateManager.CurrentIndex, plate.Size.ToString(4), plate.Quantity);

            btnFirstPlate.Enabled = !PlateManager.IsFirst;
            btnPreviousPlate.Enabled = !PlateManager.IsFirst;
            btnNextPlate.Enabled = !PlateManager.IsLast;
            btnLastPlate.Enabled = !PlateManager.IsLast;
        }

        #region Overrides

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            PlateView.Invalidate();
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            Icon = Icon.Clone() as Icon;
            PlateView.DrawBounds = Settings.Default.PlateViewDrawBounds;
            PlateView.DrawRapid = Settings.Default.PlateViewDrawRapid;
            splitContainer.SplitterDistance = Settings.Default.SplitterDistance;
        }

        // Set by CloseDiscardingChanges: this close does not ask to save.
        private bool discardOnClose;

        /// <summary>
        /// Closes the window without asking to save, for a nest whose owner discards it (Make
        /// Nests closing a nest it did not save). A close the cutting inspection defers stays
        /// unasked.
        /// </summary>
        internal void CloseDiscardingChanges()
        {
            discardOnClose = true;
            Close();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (CuttingInspection != null)
            {
                CuttingInspection.RequestClose();
                if (CuttingInspection != null)
                {
                    closeAfterCuttingInspection = true;
                    e.Cancel = true;
                    return;
                }
            }
            base.OnClosing(e);
            if (!e.Cancel && !ConfirmCloseWithUnsavedChanges())
                e.Cancel = true;
        }

        /// <summary>
        /// Asks whether to save the nest's unsaved changes before closing (Yes, No or Cancel);
        /// tests replace it so a closing window never waits on a message box.
        /// </summary>
        internal static Func<EditNestForm, DialogResult> UnsavedChangesPrompt = form =>
            MessageBox.Show(form, $"Save changes to '{form.Nest.Name}' before closing?",
                "Unsaved Changes", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);

        // Whether the window may close now. A save that has to wait on the nest server cancels
        // this close and closes the window once the nest is saved.
        private bool ConfirmCloseWithUnsavedChanges()
        {
            if (discardOnClose || !HasUnsavedChanges)
                return true;
            switch (UnsavedChangesPrompt(this))
            {
                case DialogResult.No:
                    return true;
                case DialogResult.Yes:
                    var save = SaveChangesAsync();
                    if (save.IsCompleted)
                        return !HasUnsavedChanges;
                    _ = CloseWhenSavedAsync(save);
                    return false;
                default:
                    return false;
            }
        }

        // The main window saves to the nest storage in use; a window without one saves to a file.
        private Task SaveChangesAsync()
        {
            if (MdiParent is MainForm main)
                return main.SaveNestAsync(this);
            Save();
            return Task.CompletedTask;
        }

        private async Task CloseWhenSavedAsync(Task save)
        {
            await save;
            if (!IsDisposed && !HasUnsavedChanges)
                Close();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            // Released here, not while closing: another window can still cancel closing the app.
            PlateManager.Dispose();

            Settings.Default.PlateViewDrawBounds = PlateView.DrawBounds;
            Settings.Default.PlateViewDrawRapid = PlateView.DrawRapid;
            Settings.Default.SplitterDistance = splitContainer.SplitterDistance;
            Settings.Default.Save();
            base.OnFormClosed(e);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            PlateView.Invalidate();
        }

        #endregion

        #region Plates/Drawings Panel Events

        private void EditSelectedPlate_Click(object sender, EventArgs e)
        {
            if (platesListView.SelectedIndex >= 0 && !RefuseIfReadOnly("Edit Plate"))
                EditPlate();
        }

        private void RemoveSelectedPlate_Click(object sender, EventArgs e)
        {
            RemoveCurrentPlate();
        }

        public void RemoveLeadIns_Click(object sender, EventArgs e)
        {
            if (PlateView?.Plate == null)
                return;

            var plate = PlateView.Plate;
            if (!plate.Parts.Any(part => part.HasManualLeadIns) && plate.CutOffs.All(c => c.SafetyRaises.Count == 0))
                return;

            using (var change = BeginChange("Remove Lead-Ins"))
            {
                change.MarkChanged();
                foreach (var part in plate.Parts)
                {
                    if (part.HasManualLeadIns)
                        part.RemoveLeadIns();
                }

                plate.ClearCutOffRaises();
                plate.CuttingParameters = null;
                // Lead-ins placed again by hand are no plan, even at the planned poses.
                plate.CuttingPlan = null;
                change.Complete();
            }

            // Rebuild all layout part graphics
            foreach (var lp in PlateView.Parts)
            {
                lp.IsDirty = true;
                lp.Update();
            }

            PlateView.Invalidate();
        }

        public void RemoveLeadInsAllPlates()
        {
            if (Nest == null)
                return;

            using (var change = BeginChange("Remove Lead-Ins"))
            {
                if (Nest.Plates.Any(plate => plate.CuttingParameters != null || plate.CuttingPlan != null
                    || plate.Parts.Any(part => part.HasManualLeadIns)
                    || plate.CutOffs.Any(c => c.SafetyRaises.Count > 0)))
                    change.MarkChanged();
                foreach (var plate in Nest.Plates)
                {
                    foreach (var part in plate.Parts)
                    {
                        if (part.HasManualLeadIns)
                            part.RemoveLeadIns();
                    }

                    plate.ClearCutOffRaises();
                    plate.CuttingParameters = null;
                    plate.CuttingPlan = null;
                }
                change.Complete();
            }

            foreach (var lp in PlateView.Parts)
            {
                lp.IsDirty = true;
                lp.Update();
            }

            PlateView.Invalidate();
        }

        /// <summary>
        /// Nest &gt; Remove Imported Lead-ins, once confirmed: removes the lead-ins drawn as cut
        /// geometry from the nest's drawings and their parts as one undo step, and redraws the
        /// parts that changed. Returns what was removed.
        /// </summary>
        public ImportedLeadInSummary RemoveImportedLeadIns()
        {
            if (Nest == null)
                return new ImportedLeadInSummary([]);

            var removed = NestCommands.RemoveImportedLeadIns(Nest, label => BeginChange(label));
            if (!removed.Any)
                return removed;

            RedrawPartsOf(removed.Drawings.Select(found => found.Drawing));
            UpdateDrawingList();
            return removed;
        }

        /// <summary>Redraws the shown parts of <paramref name="changed"/>, whose outlines changed in place.</summary>
        private void RedrawPartsOf(IEnumerable<Drawing> changed)
        {
            var drawings = new HashSet<Drawing>(changed, ReferenceEqualityComparer.Instance);
            PlateView.InvalidateOverlapCheck();
            foreach (var layoutPart in PlateView.Parts)
            {
                if (!drawings.Contains(layoutPart.BasePart.BaseDrawing))
                    continue;

                layoutPart.IsDirty = true;
                layoutPart.InvalidateOffset();
            }

            PlateView.Invalidate();
        }

        public void PlaceLeadIn_Click(object sender, EventArgs e)
        {
            if (PlateView?.Plate == null)
                return;

            // The tool's panel starts from the user's parameters; the plate takes them with
            // its first lead-in, so opening the tool changes nothing.
            PlateView.SetAction(typeof(Actions.ActionLeadIn));
        }

        /// <summary>
        /// Saves cutting settings edited for this nest: on its machine's thickness when it has one,
        /// otherwise as this PC's (see <see cref="MachineSettings.SaveCuttingParameters"/>).
        /// </summary>
        internal void SaveCuttingParameters(CuttingParameters parameters) =>
            MachineSettings.SaveCuttingParameters(this, Nest, parameters);

        private void ImportDrawings_Click(object sender, EventArgs e)
        {
            Import();
        }

        private void ShapeLibrary_Click(object sender, EventArgs e)
        {
            if (RefuseIfReadOnly("Shape Library"))
                return;

            using var form = new ShapeLibraryForm(Nest.Drawings.Select(d => d.Name), ShapeLibraryInputs.Load());
            form.ShowDialog();
            form.LastInputs.Save();

            AddDrawings("Shape Library", form.GetDrawings());
        }

        private void DrawingLibrary_Click(object sender, EventArgs e)
        {
            AddFromDrawingLibrary();
        }

        /// <summary>The library is on the nest server, so it is offered in Database mode only.</summary>
        public void UpdateDrawingLibraryCommand()
        {
            var enabled = NestStorage.Settings.IsDatabaseMode;
            drawingLibraryButton.Enabled = enabled && !IsReadOnly;
            drawingLibraryButton.ToolTipText = enabled ? "Add from Drawing Library" : NestStorage.DatabaseModeOnly;
            drawingListBox1.SaveToLibraryUnavailableReason = enabled ? null : NestStorage.DatabaseModeOnly;
        }

        /// <summary>
        /// The top-level window that owns this tab's dialogs. An MDI child is a child window, and a
        /// dialog owned by one is not kept above the main window, so it can fall behind it.
        /// </summary>
        private Form DialogOwner => MdiParent ?? this;

        /// <summary>Opens the drawing library browser and lists whatever it added.</summary>
        public void AddFromDrawingLibrary()
        {
            if (!NestStorage.Settings.IsDatabaseMode || RefuseIfReadOnly("Drawing Library"))
                return;

            IDrawingLibraryStore library;
            IDrawingSetStore sets;
            try
            {
                library = NestStorage.CreateDrawingLibrary();
                sets = NestStorage.CreateDrawingSetStore();
            }
            catch (ArgumentException ex)
            {
                MessageBox.Show(this, ex.Message, "Drawing Library", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            using var form = new DrawingLibraryForm(library, NestStorage.Settings.ServerUrl, Nest, sets);
            // Released nests open in their own tabs beside this one.
            if (MdiParent is MainForm main)
                form.EnableRelease(NestStorage.CreateRepository(), main.OpenServerNest, main.IsServerNestOpen);
            // The dialog adds drawings and sets quantities as the operator works in it.
            using var change = BeginChange("Drawing Library");
            var job = (Nest.Material, Nest.Thickness);
            // Each add shows on the Drawings tab behind the dialog right away.
            form.NestChanged += (_, drawing) => ShowLibraryChange(drawing);
            form.ShowDialog(DialogOwner);
            if (form.AddedDrawings.Count > 0 || form.QuantitiesChanged)
            {
                change.MarkChanged();
                UpdateDrawingList();
            }
            // A blank nest takes its material and thickness from the first library drawing.
            if (job != (Nest.Material, Nest.Thickness))
            {
                PlateManager.ChangePlateDefaults(
                    () => MachineCuttingDefaults.ApplySpacingTo(Nest, MachineSettings.FindMachine(Nest.Machine)));
                MachineSettings.ApplyCutOffDefaults(PlateView, Nest);
                FirePlateChanged(false);
            }
            change.Complete();
        }

        /// <summary>
        /// Lists a drawing the open Drawing Library dialog just added or changed: brings the
        /// Drawings tab forward and selects it there.
        /// </summary>
        internal void ShowLibraryChange(Drawing drawing)
        {
            UpdateDrawingList();
            tabControl1.SelectedTab = tabPage2;
            if (drawing != null && drawingListBox1.Items.Contains(drawing))
                drawingListBox1.SelectedItem = drawing;
        }

        private void drawingListBox1_SaveToLibraryRequested(object sender, Drawing drawing)
        {
            SaveDrawingToLibrary(drawing);
        }

        /// <summary>
        /// Saves one nest drawing to the drawing library as a new drawing or a revision of a
        /// matching one. On success only the drawing's library link changes.
        /// </summary>
        public void SaveDrawingToLibrary(Drawing drawing)
        {
            if (drawing == null || !NestStorage.Settings.IsDatabaseMode || RefuseIfReadOnly("Save to Drawing Library"))
                return;

            IDrawingLibraryStore library;
            try
            {
                library = NestStorage.CreateDrawingLibrary();
            }
            catch (ArgumentException ex)
            {
                MessageBox.Show(this, ex.Message, "Drawing Library", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            var lastCutType = Enum.TryParse<CutType>(Properties.Settings.Default.DrawingLibraryCutType, out var cutType)
                && Enum.IsDefined(cutType) ? cutType : CutType.Laser;
            using var form = new SaveToDrawingLibraryForm(library, NestStorage.Settings.ServerUrl, Nest, drawing,
                lastCutType, Environment.UserName);
            // The library itself is on the server; the drawing's link to it is saved with the nest.
            using var change = BeginChange("Save to Drawing Library");
            if (form.ShowDialog(DialogOwner) != DialogResult.OK || form.Result == null)
            {
                change.Complete();
                return;
            }
            change.MarkChanged();
            change.Complete();

            Properties.Settings.Default.DrawingLibraryCutType = form.Result.Saved.CutType.ToString();
            Properties.Settings.Default.Save();
            UpdateDrawingList();
        }

        private async void drawingListBox1_UpdateDrawingsRequested(object sender, Drawing drawing)
        {
            await UpdateLibraryDrawingsAsync(drawing);
        }

        /// <summary>
        /// Updates chosen drawings to their latest library revision, keeping the layout, as one undo
        /// step, then checks the changed plates and says what it found. The nest is saved by the user.
        /// </summary>
        /// <param name="selected">The drawing the dialog starts with checked; null checks every one with a newer revision.</param>
        public async Task UpdateLibraryDrawingsAsync(Drawing selected = null)
        {
            const string caption = "Update Drawings";
            if (!NestStorage.Settings.IsDatabaseMode || RefuseIfReadOnly(caption))
                return;
            if (IsInspecting || (MdiParent as MainForm)?.IsUndoBusy(this) == true)
            {
                MessageBox.Show(this, "Finish or cancel the current nesting, save, cutting inspection or plate action first.",
                    caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            IDrawingLibraryStore library;
            try
            {
                library = NestStorage.CreateDrawingLibrary();
            }
            catch (ArgumentException ex)
            {
                MessageBox.Show(this, ex.Message, caption, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            using var form = new UpdateDrawingsForm(library, NestStorage.Settings.ServerUrl, Nest, selected);
            if (form.ShowDialog(DialogOwner) != DialogResult.OK || form.PlannedUpdate == null)
                return;

            await ApplyLibraryUpdateAsync(form.PlannedUpdate, (text, icon) =>
                MessageBox.Show(DialogOwner, text, caption, MessageBoxButtons.OK, icon));
        }

        /// <summary>Applies <paramref name="update"/> as one undo step, then reports the layout check.</summary>
        internal async Task ApplyLibraryUpdateAsync(LibraryDrawingUpdate update, Action<string, MessageBoxIcon> showResult)
        {
            // Actions, previews and side panels can hold the parts about to be replaced.
            PlateView.SetAction(typeof(ActionSelect));
            PlateView.DeselectAll();
            PlateView.ClearPreviewParts();
            drawingListBox1.CancelPickup();
            addPart = false;
            if (IsSidePanelVisible)
                HideSidePanel();

            RecordChange("Update Drawings", update.Apply);
            UpdateDrawingList();
            UpdatePlateList();
            PlateView.Invalidate();

            // The plates are captured before the first await, so later edits cannot reach the check.
            var checks = await update.CheckAsync();
            if (!IsDisposed)
                showResult(update.Describe(checks),
                    checks.All(check => check.IsClear) ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }

        private async void drawingListBox1_AddToSetRequested(object sender, EventArgs e)
        {
            await AddLibraryDrawingsToSetAsync();
        }

        /// <summary>
        /// Adds the nest's library drawings, with their required quantities, to a chosen or new
        /// drawing set, which the operator reviews and saves in the set editor.
        /// </summary>
        public async Task AddLibraryDrawingsToSetAsync()
        {
            if (addingToSet || !NestStorage.Settings.IsDatabaseMode)
                return;

            IDrawingLibraryStore library;
            IDrawingSetStore sets;
            try
            {
                library = NestStorage.CreateDrawingLibrary();
                sets = NestStorage.CreateDrawingSetStore();
            }
            catch (ArgumentException ex)
            {
                MessageBox.Show(this, ex.Message, "Drawing Sets", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            addingToSet = true;
            try
            {
                await new NestDrawingsToSet(DialogOwner, sets, library, NestStorage.Settings.ServerUrl).RunAsync(Nest);
            }
            finally
            {
                addingToSet = false;
            }
        }

        private void EditDrawingsInConverter_Click(object sender, EventArgs e)
        {
            if (Nest.Drawings.Count == 0 || RefuseIfReadOnly("Edit Drawings"))
                return;

            EditDrawingsInConverter(Nest.Drawings);
        }

        /// <summary>A Plates list row's tooltip: its stock assignment, then its plan status once planned.</summary>
        internal string PlateRowToolTip(Plate plate)
        {
            var stock = LedgerStockAssignment.Describe(plate, LedgerLocations);
            var plan = platesListView.PlanStatus(plate);
            if (plan.Badge.Length == 0)
                return stock;
            var planTip = plan.Text + ". " + plan.ToolTip;
            return string.IsNullOrEmpty(stock) ? planTip : stock + Environment.NewLine + planTip;
        }

        private void drawingListBox1_OpenInConverterRequested(object sender, Drawing drawing)
        {
            if (RefuseIfReadOnly("Edit Drawings"))
                return;
            EditDrawingsInConverter(new[] { drawing });
        }

        private void EditDrawingsInConverter(IEnumerable<Drawing> drawings)
        {
            var editedDrawings = drawings.ToList();

            // Open before loading the editor: its conversion can mutate programs in place.
            using var change = BeginChange("Edit Drawings");
            static string ProgramText(CNC.Program program) =>
                NestWriter.GetProgramText(program) + "\0" + NestWriter.GetSubProgramsText(program);
            var snapshot = DrawingProgramSnapshot.Capture(editedDrawings, ProgramText);
            var loaded = editedDrawings.Select(d => ProgramText(d.Program)).ToList();
            using var converter = new CadConverterForm { DrawingUnits = Nest.Units, MaterialThickness = Nest.Thickness };
            // LoadDrawings can edit live programs even when the dialog is canceled.
            PlateView.InvalidateOverlapCheck();
            converter.LoadDrawings(editedDrawings);

            if (converter.ShowDialog() != DialogResult.OK)
            {
                // Cancel puts back any program the editor changed in place: a changed scope
                // left incomplete rolls the nest back to before the editor opened.
                if (!editedDrawings.Select(d => ProgramText(d.Program)).SequenceEqual(loaded))
                    change.MarkChanged();
                else
                    change.Complete();
                return;
            }
            change.MarkChanged();

            var newDrawings = converter.GetDrawings();
            var newByName = newDrawings.ToDictionary(d => d.Name);

            // Update existing drawings in-place so parts keep their BaseDrawing references
            foreach (var existing in editedDrawings)
            {
                if (newByName.TryGetValue(existing.Name, out var updated))
                {
                    CadImporter.ApplyEdit(
                        existing, updated, converter.CutPinsOf(updated.Name));
                    newByName.Remove(existing.Name);
                }
                else
                {
                    Nest.Drawings.Remove(existing);
                }
            }

            // Add any new drawings that weren't in the original set
            foreach (var d in newByName.Values)
                Nest.Drawings.Add(d);

            // Leave unchanged parts' lead-ins, tabs, locks and program instances intact.
            var updatedParts = snapshot.UpdateChangedParts(Nest.Plates).ToHashSet();
            foreach (var layoutPart in PlateView.Parts)
            {
                if (!updatedParts.Contains(layoutPart.BasePart))
                    continue;

                layoutPart.IsDirty = true;
                layoutPart.InvalidateOffset();
            }

            UpdateDrawingList();
            PlateView.Invalidate();
            change.Complete();
        }

        private void drawingListBox1_RemoveUnusedRequested(object sender, EventArgs e)
        {
            if (RefuseIfReadOnly("Clean Drawings"))
                return;

            var result = MessageBox.Show(
                DrawingCommands.CleanUnusedPrompt,
                DrawingCommands.CleanUnusedTitle,
                MessageBoxButtons.YesNoCancel,
                MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button1
            );

            if (result == DialogResult.Yes)
                CleanUnusedDrawings();
        }

        /// <summary>
        /// The drawing menu's Fix Drawing: shows the drawing's outline gaps and, once confirmed,
        /// closes the small ones here and offers to save the drawing to the library.
        /// </summary>
        private void FixDrawing(Drawing drawing)
        {
            const string title = OutlineGapText.FixCommand;
            if (RefuseIfReadOnly(title))
                return;
            if (IsInspecting)
            {
                MessageBox.Show(DialogOwner, "Close cutting inspection first.", title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var reports = DrawingCommands.PreviewOutlineFix(new[] { drawing }, Nest.Plates.ToList(), Nest.Units);
            if (!reports[0].Gaps.Any(gap => gap.CanFix))
            {
                MessageBox.Show(DialogOwner, OutlineGapText.CannotFix(reports[0], Nest.Units), title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (ConfirmFixDrawings(reports) && FixDrawings(new[] { drawing }))
                OfferLibrarySave(new[] { drawing });
        }

        internal bool ConfirmFixDrawings(IReadOnlyList<OutlineGapReport> reports) =>
            MessageBox.Show(DialogOwner, OutlineGapText.Question(reports, Nest.Units), OutlineGapText.FixCommand,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;

        /// <summary>
        /// Closes the small outline gaps of <paramref name="drawings"/> as one undo step and redraws
        /// their parts. Returns whether anything changed.
        /// </summary>
        internal bool FixDrawings(IReadOnlyList<Drawing> drawings)
        {
            if (!DrawingCommands.FixOutlines(drawings, Nest.Plates.ToList(), Nest.Units, label => BeginChange(label)))
                return false;

            RedrawPartsOf(drawings);
            UpdateDrawingList();
            return true;
        }

        /// <summary>
        /// Offers to save each fixed library drawing back, so the next nest does not get the gap again.
        /// </summary>
        private void OfferLibrarySave(IReadOnlyList<Drawing> drawings)
        {
            if (IsDisposed || IsReadOnly || !NestStorage.Settings.IsDatabaseMode)
                return;
            foreach (var drawing in drawings.Where(d => d.Library != null && Nest.Drawings.Any(n => ReferenceEquals(n, d))))
            {
                var answer = MessageBox.Show(DialogOwner,
                    $"Save the fixed '{drawing.Name}' to the Drawing Library as a new revision?\n\n"
                        + "Until it is saved there, new nests get the drawing with the gap.",
                    OutlineGapText.FixCommand, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (answer == DialogResult.Yes)
                    SaveDrawingToLibrary(drawing);
            }
        }

        /// <summary>Removes the drawings with no part on any plate.</summary>
        public void CleanUnusedDrawings()
        {
            if (!DrawingCommands.CleanUnusedDrawings(Nest, label => BeginChange(label)))
                return;

            UpdateDrawingList();
        }

        private void HideNestedButton_CheckedChanged(object sender, EventArgs e)
        {
            UpdateDrawingList();
        }

        #endregion

        #region PlateManager Events

        private void PlateManager_CurrentPlateChanged(object sender, PlateChangedEventArgs e)
        {
            PlateView.Plate = PlateManager.CurrentPlate;
            PlateView.ZoomToFit();
            drawingListBox1.Plate = PlateManager.CurrentPlate;
            drawingListBox1.Invalidate();
            SelectCurrentPlateInList();
            UpdatePlateHeader();
            UpdateRemovePlateButton();
            PlateChanged?.Invoke(this, EventArgs.Empty);
        }

        private void PlateManager_PlateListChanged(object sender, EventArgs e)
        {
            UpdatePlateList();
            UpdatePlateHeader();
            UpdateRemovePlateButton();
        }

        private void UpdateRemovePlateButton()
        {
            toolStripLabel2.Enabled = PlateManager.CanRemoveCurrent && !IsReadOnly;
        }

        #endregion

        private void PlateView_PartRemoved(object sender, ItemRemovedEventArgs<Part> e)
        {
            updateDrawingListTimer.Stop();
            updateDrawingListTimer.Start();
        }

        private void PlateView_PartAdded(object sender, ItemAddedEventArgs<Part> e)
        {
            updateDrawingListTimer.Stop();
            updateDrawingListTimer.Start();
        }

        private void PlateView_DisplayOnlyChanged(object sender, EventArgs e)
        {
            updateDrawingListTimer.Stop();
            updateDrawingListTimer.Start();
        }

        /// <summary>
        /// Selects the selected parts' drawing in the drawing list when they all share one, so
        /// picking a part on the plate shows its drawing. A mixed or empty selection, or a
        /// drawing the list hides, leaves the list's selection as it was.
        /// </summary>
        private void PlateView_SelectionChanged(object sender, EventArgs e)
        {
            var parts = PlateView.SelectedParts.Select(p => p.BasePart);
            var drawing = DrawingListSync.SharedDrawing(parts);
            if (drawing == null || ReferenceEquals(drawingListBox1.SelectedItem, drawing)
                || !drawingListBox1.Items.Contains(drawing))
                return;

            drawingListBox1.SelectedItem = drawing;
        }

        private void PlateView_PartsReordered(object sender, EventArgs e)
        {
            updateDrawingListTimer.Stop();
            updateDrawingListTimer.Start();
        }

        private void drawingListUpdateTimer_Elapsed(object sender, System.Timers.ElapsedEventArgs e) =>
            uiContext?.Post(_ =>
                {
                    // Runs on the UI thread, so this check cannot race the window's disposal.
                    if (IsDisposed || Disposing || !drawingListBox1.IsHandleCreated)
                        return;

                    // Placing parts can hide a drawing or, sorted by remaining quantity, move it.
                    RefreshDrawingListOrder();
                    UpdateDrawingListEmptyText();
                    drawingListBox1.Invalidate();

                    // Parts were added or removed: rebuild the plate rows so the
                    // part-count and utilization columns stay current. The debounce
                    // timer collapses a fill's many per-part events into one refresh.
                    UpdatePlateList();
                },
                null);

        private void drawingListBox1_DoubleClick(object sender, EventArgs e)
        {
            addPart = false;

            var drawing = drawingListBox1.SelectedItem as Drawing;

            if (drawing == null || RefuseIfReadOnly("Drawing Properties"))
                return;

            using var form = new EditDrawingForm();
            form.LoadDrawing(drawing, Nest);

            if (form.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                RecordChange(DrawingCommands.PropertiesLabel, () => form.SaveDrawing(drawing));

                RefreshDrawingColor(drawing);

                UpdateDrawingList();
                PlateView.Invalidate();
            }
        }

        internal void RefreshDrawingColor(Drawing drawing)
        {
            // Metadata edits only refresh color; never rebuild the placed part program.
            foreach (var layoutPart in PlateView.Parts)
                if (ReferenceEquals(layoutPart.BasePart.BaseDrawing, drawing))
                    layoutPart.Update();
        }

        private void drawingListBox1_DeleteRequested(object sender, Drawing drawing)
        {
            if (RefuseIfReadOnly("Delete Drawing"))
                return;

            var result = MessageBox.Show(
                DrawingCommands.DeletePrompt(drawing),
                DrawingCommands.DeleteTitle,
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2
            );

            if (result != DialogResult.Yes)
                return;

            DeleteDrawing(drawing);
        }

        /// <summary>Deletes <paramref name="drawing"/> and its parts from every plate.</summary>
        public void DeleteDrawing(Drawing drawing)
        {
            DrawingCommands.DeleteDrawing(Nest, drawing, label => BeginChange(label));
            UpdateDrawingList();
            UpdatePlateList();
            PlateView.Invalidate();
        }

        private void drawingListBox1_DrawingPickedUp(object sender, Drawing drawing)
        {
            // Armed on the press, so moving the mouse before release still
            // attaches the part when the pointer reaches the plate. A cut nest takes no parts.
            addPart = !IsReadOnly;
        }

        private void drawingListBox1_DrawingDropped(object sender, Drawing drawing)
        {
            // The drop already placed the part; don't attach another copy.
            addPart = false;
        }

        private void PlateView_MouseEnter(object sender, EventArgs e)
        {
            if (!PlateView.Focused)
                PlateView.Focus();
        }

        private void PlateView_Enter(object sender, EventArgs e)
        {
            if (!addPart)
                return;

            var drawing = drawingListBox1.SelectedItem as Drawing;

            if (drawing == null)
                return;

            PlateView.SetAction(typeof(ActionClone), drawing);

            addPart = false;
        }

        private void toolStripLabel2_Click(object sender, EventArgs e)
        {
            RemoveSelectedPlate_Click(sender, e);
        }
    }
}
