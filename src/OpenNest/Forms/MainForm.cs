using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using OpenNest.Desktop;
using OpenNest.Engine.BestFit;
using OpenNest.Engine.Jobs;
using OpenNest.Forms.Commands;
using OpenNest.Help;
using OpenNest.IO;
using OpenNest.Properties;

namespace OpenNest.Forms
{
    public partial class MainForm : Form
    {
        private EditNestForm activeForm;

        private readonly MainStatusBar statusBar;
        private readonly ToolStripStatusLabel ledgerStatusLabel = MainStatusBar.CreateLedgerLabel();
        private readonly ToolStripStatusLabel layoutStatusLabel = MainStatusBar.CreateLayoutLabel();
        private readonly ToolStripStatusLabel processStatusLabel = MainStatusBar.CreateProcessLabel();
        private bool nestingInProgress;
        private CancellationTokenSource nestingCts;
        private readonly NestStorageController storage;
        private readonly ToolStripMenuItem storageModeMenu = new("Storage Mode...");
        private readonly ToolStripMenuItem exportNestMenu = new("Save Copy as .nest File...");
        private readonly ToolStripButton btnCutPlanner;
        private readonly ToolStripButton btnSimulateCutting;
        private readonly ToolStripButton btnSequenceByPath;
        // Every post that loaded, hidden ones included: hiding changes only the menus.
        private IReadOnlyList<IPostProcessor> loadedPosts = Array.Empty<IPostProcessor>();

        private readonly ToolStripSplitButton postButton = new()
        {
            Name = "btnPost",
            Text = "Post",
            ToolTipText = "Post with the machine's post",
            DisplayStyle = ToolStripItemDisplayStyle.Image,
            Image = Resources.post,
            ImageScaling = ToolStripItemImageScaling.None,
            Padding = new Padding(5, 0, 5, 0),
            Visible = false,
        };

        private const float ZoomInFactor = 1.5f;
        private const float ZoomOutFactor = 1.0f / ZoomInFactor;

        private bool disposeAfterCuttingInspection;

        internal bool DeferCuttingDisposal()
        {
            var panel = MdiChildren.OfType<EditNestForm>()
                .Select(form => form.CuttingInspection).FirstOrDefault(value => value != null);
            if (panel == null)
                return false;
            panel.RequestClose();
            if (panel.IsDisposed)
                return false;
            disposeAfterCuttingInspection = true;
            return true;
        }

        internal void ResumeDeferredCuttingDisposal()
        {
            if (!disposeAfterCuttingInspection)
                return;
            disposeAfterCuttingInspection = false;
            if (IsHandleCreated)
                BeginInvoke(new System.Action(Dispose));
            else
                Dispose();
        }

        /// <summary>Runs <paramref name="action"/> on the active nest document, if there is one.</summary>
        private void WithActive(Action<EditNestForm> action)
        {
            if (activeForm != null)
                action(activeForm);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            var inspected = MdiChildren.OfType<EditNestForm>().FirstOrDefault(form => form.IsInspecting);
            if (inspected != null)
            {
                if (keyData == Keys.Escape)
                {
                    inspected.EndInspection();
                    return true;
                }
                // Standard inspection navigation reaches the canvas/panel; menu shortcuts cannot mutate.
                // The zoom shortcuts stay live with the header zoom buttons.
                if (keyData == mnuViewZoomIn.ShortcutKeys)
                    ZoomIn_Click(this, EventArgs.Empty);
                else if (keyData == mnuViewZoomOut.ShortcutKeys)
                    ZoomOut_Click(this, EventArgs.Empty);
                if ((keyData & (Keys.Control | Keys.Alt)) != 0)
                    return true;
            }
            if (keyData == Keys.Escape && activeForm?.PlateView != null)
            {
                activeForm.PlateView.ProcessEscapeKey();
                return true;
            }
            if (ProcessUndoKeys(keyData))
                return true;
            // In a text box the clipboard keys cut, copy and paste its text, not parts.
            if (IsClipboardKey(keyData) && KeepsOwnUndo(FocusedControl()))
                return false;

            return base.ProcessCmdKey(ref msg, keyData);
        }

        public MainForm()
        {
            storage = new NestStorageController(this, text => statusLabel1.Text = text);
            storage.StateChanged += Storage_StateChanged;
            InitializeComponent();
            Icon = Resources.app_icon;
            statusStrip1.Items.Insert(statusStrip1.Items.IndexOf(materialStatusLabel) + 1, ledgerStatusLabel);
            ledgerStatusLabel.Click += LedgerStatusLabel_Click;
            statusStrip1.Items.Insert(statusStrip1.Items.IndexOf(materialStatusLabel) + 1, processStatusLabel);
            processStatusLabel.MouseUp += ProcessStatusLabel_MouseUp;
            statusStrip1.Items.Insert(statusStrip1.Items.IndexOf(plateUtilStatusLabel) + 1, layoutStatusLabel);
            statusStripToolTips = new StatusStripToolTips(statusStrip1); // The hold list lives in the ledger label's tooltip.
            statusBar = new MainStatusBar(statusLabel1, locationStatusLabel, selectionStatusLabel,
                machineStatusLabel, materialStatusLabel, plateUtilStatusLabel, ledgerStatusLabel, layoutStatusLabel, processStatusLabel);
            btnCutPlanner = CreateActionButton("btnCutPlanner", "Plan Cutting",
                Resources.cut_planner, ToolbarPlanCutting_Click);
            btnSimulateCutting = CreateActionButton("btnSimulateCutting", "Simulate Cutting",
                Resources.cut_simulate, SimulateCutting_Click);
            btnSequenceByPath = CreateActionButton("btnSequenceByPath", "Sequence by Path",
                Resources.manual_sequence, SequenceByPath_Click);
            // Parts are put in order before the cut is planned, and planned before it is simulated.
            toolStrip1.Items.Add(btnSequenceByPath);
            toolStrip1.Items.Add(btnCutPlanner);
            toolStrip1.Items.Add(btnSimulateCutting);
            toolStrip1.Items.Add(postButton);
            postButton.ButtonClick += PostButton_Click;
            postButton.DropDownOpening += PostMenu_Opening;
            mnuNestPost.DropDownOpening += PostMenu_Opening;
            storageModeMenu.Click += StorageMode_Click;
            exportNestMenu.Click += ExportNest_Click;
            // A local .nest copy is a save, not a plate export, so it sits with Save and Save As.
            mnuFile.DropDownItems.Insert(mnuFile.DropDownItems.IndexOf(mnuFileSaveAs) + 1, exportNestMenu);
            var exitIndex = mnuFile.DropDownItems.IndexOf(mnuFileExit);
            mnuFile.DropDownItems.Insert(exitIndex, new ToolStripSeparator());
            mnuFile.DropDownItems.Insert(exitIndex, storageModeMenu);
            InitializeAlignMenu();
            InitializeHelpMenu();
            UpdateOverlapMenu();
            MainWindowSettings.Load(this);

            var renderer = new ToolStripRenderer(ToolbarTheme.Toolbar);
            menuStrip1.Renderer = renderer;
            toolStrip1.Renderer = renderer;

            mnuViewZoomIn.ShortcutKeyDisplayString = "Ctrl+Plus";
            mnuViewZoomOut.ShortcutKeyDisplayString = "Ctrl+Minus";

            this.SetBevel(false);
            AllowDrop = true;

            LoadPosts(PostProcessorLoader.Load(PostProcessorLoader.DefaultDirectory));
            EnableCheck();
            statusBar.UpdateAll();

            // Jobs-side plug-in discovery: INestingEngine implementations are registered per
            // assembly/type with per-DLL isolation. Existing plug-ins must implement the jobs
            // contract and expose a public parameterless constructor.
            var enginesDir = Path.Combine(Application.StartupPath, "Engines");
            NestingEngineRegistry.LoadPlugins(enginesDir);
            var engineWarning = EngineSelection.LoadSavedSelection();
            if (!string.IsNullOrEmpty(engineWarning))
                Shown += (_, _) => statusLabel1.Text = engineWarning;

            OptionsForm.ApplyDisabledStrategies();
            ColorSchemeRegistry.Apply(ColorSchemeRegistry.Get(Settings.Default.ActiveColorScheme));
            Desktop.Rendering.PlateDimensionText.Apply(Settings.Default.DimensionTextSize);

            foreach (var name in EngineSelection.UiEngineNames)
                engineComboBox.Items.Add(name);

            EngineComboBoxDescriptions.Apply(engineComboBox.ComboBox);
            engineComboBox.SelectedItem = EngineSelection.EngineName;
            engineComboBox.ToolTipText = EngineSelection.ToolTip(EngineSelection.EngineName);
            engineComboBox.SelectedIndexChanged += EngineComboBox_SelectedIndexChanged;

            updaterStatus = new UpdaterStatus(this, statusStrip1);
            updaterStatus.Start();
            InitializeServerJobs();
        }

        private UpdaterStatus updaterStatus;
        private StatusStripToolTips statusStripToolTips;

        private void InitializeHelpMenu()
        {
            var contents = new ToolStripMenuItem("OpenNest &Help");
            contents.Click += (_, _) => HelpTopics.Show(this, HelpTopics.Home);
            var firstNest = new ToolStripMenuItem("&Your First Nest");
            firstNest.Click += (_, _) => HelpTopics.Show(this, HelpTopics.FirstNest);
            var checkForUpdates = new ToolStripMenuItem("Check for &Updates...");
            checkForUpdates.Click += (_, _) => updaterStatus?.CheckForUpdates();
            var about = new ToolStripMenuItem("&About OpenNest");
            about.Click += (_, _) => updaterStatus?.ShowAbout();
            var help = new ToolStripMenuItem("&Help");
            help.DropDownItems.AddRange(new ToolStripItem[]
            {
                contents, firstNest, new ToolStripSeparator(), checkForUpdates, about,
            });
            menuStrip1.Items.Add(help);
        }

        private static ToolStripButton CreateActionButton(string name, string text, Image image,
            EventHandler click)
        {
            var button = new ToolStripButton
            {
                Name = name,
                Text = text,
                ToolTipText = text,
                DisplayStyle = ToolStripItemDisplayStyle.Image,
                Image = image,
                ImageScaling = ToolStripItemImageScaling.None,
                Padding = new Padding(5, 0, 5, 0),
            };
            button.Click += click;
            return button;
        }

        private void LoadPosts(PostProcessorLoader.Result posts)
        {
            loadedPosts = posts.PostProcessors;
            MachineSettings.Posts = loadedPosts;
            BuildPostMenus();

            // Database mode: offer this PC's settings to a server that has none yet; then move
            // the clamps saved before machines held them onto a machine, once.
            Shown += (_, _) =>
            {
                SharedSettings.OfferUpload(this, posts.PostProcessors);
                MachineSettings.MigrateLegacyClamps(this);
            };

            if (posts.Failures.Count > 0)
                Shown += (_, _) => MessageBox.Show(this,
                    "These post processors could not be loaded:\n\n" + string.Join("\n", posts.Failures),
                    "Post Processors", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        /// <summary>Fills Nest &gt; Post and the toolbar's Post button with the posts not hidden in Options.</summary>
        private void BuildPostMenus()
        {
            FillPostMenu(mnuNestPost, ShownPosts(), null);
            FillPostMenu(postButton, ShownPosts(), null);
            mnuNestPost.Visible = mnuNestPost.DropDownItems.Count > 0;
            postButton.Visible = postButton.DropDownItems.Count > 0;
        }

        private IReadOnlyList<IPostProcessor> ShownPosts() =>
            PostProcessorVisibility.Shown(loadedPosts, PostProcessorVisibility.ParseHidden(Settings.Default.HiddenPostProcessors));

        // The post of the active nest's machine is checked, and listed even when hidden in Options.
        private void PostMenu_Opening(object sender, EventArgs e)
        {
            if (activeForm == null)
            {
                FillPostMenu((ToolStripDropDownItem)sender, ShownPosts(), null);
                return;
            }
            var machinePost = FindMachinePost(activeForm.Nest);
            FillPostMenu((ToolStripDropDownItem)sender, machinePost.AddTo(ShownPosts()), machinePost.Post);
        }

        private void FillPostMenu(ToolStripDropDownItem menu, IReadOnlyList<IPostProcessor> posts, IPostProcessor machinePost)
        {
            menu.DropDownItems.Clear();
            foreach (var post in posts)
            {
                var item = new ToolStripMenuItem(post.Name) { Tag = post, Checked = post == machinePost };
                item.Click += PostProcessor_Click;
                menu.DropDownItems.Add(item);
            }
        }

        #region Overrides

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            this.Refresh();
        }

        protected override void OnMdiChildActivate(EventArgs e)
        {
            foreach (var editor in MdiChildren.OfType<EditNestForm>()
                .Where(editor => editor.CuttingInspection != null && !ReferenceEquals(editor, ActiveMdiChild)))
                editor.CuttingInspection.RequestClose();
            base.OnMdiChildActivate(e);

            statusBar.Unbind();
            if (activeForm != null)
            {
                activeForm.PlateChanged -= EditForm_PlateChanged;
                activeForm.ReadOnlyChanged -= EditForm_ReadOnlyChanged;
                activeForm.PlateView.OverlapStateChanged -= OverlapStateChanged;
                activeForm.PlateView.PartAdded -= PlateView_PartAdded;
                activeForm.PlateView.PartRemoved -= PlateView_PartRemoved;
            }

            // If nesting is in progress and the active form changed, cancel nesting
            if (nestingInProgress && nestingCts != null)
            {
                nestingCts.Cancel();
            }

            activeForm = ActiveMdiChild as EditNestForm;
            UpdateOverlapMenu();
            BindUndoMenu(activeForm);

            EnableCheck();
            statusBar.Bind(activeForm);

            if (activeForm == null)
                return;

            activeForm.PlateChanged += EditForm_PlateChanged;
            activeForm.ReadOnlyChanged += EditForm_ReadOnlyChanged;
            activeForm.PlateView.OverlapStateChanged += OverlapStateChanged;
            activeForm.PlateView.PartAdded += PlateView_PartAdded;
            activeForm.PlateView.PartRemoved += PlateView_PartRemoved;
            var activeNest = activeForm.Nest;
            activeForm.PlateView.CanEditClamps = () => !ClampsInUse(activeNest);
            activeForm.PlateView.JoinCommonLineCommand = () => JoinCommonLine_Click(this, EventArgs.Empty);
            activeForm.PlateView.RemoveCommonLineCommand = () => RemoveCommonLine_Click(this, EventArgs.Empty);
            mnuViewDrawRapids.Checked = activeForm.PlateView.DrawRapid;
            mnuViewDrawPiercePoints.Checked = activeForm.PlateView.DrawPiercePoints;
            mnuViewDrawBounds.Checked = activeForm.PlateView.DrawBounds;
            mnuViewDrawCutDirection.Checked = activeForm.PlateView.DrawCutDirection;
            mnuViewDrawSupport.Checked = activeForm.PlateView.DrawSupport;
            mnuViewShowBendLines.Checked = activeForm.PlateView.ShowBendLines;
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            MainWindowSettings.MigrateNestTemplate();

            if (Settings.Default.CreateNewNestOnOpen)
                New_Click(this, new EventArgs());
        }

        protected override void OnDragEnter(DragEventArgs e)
        {
            base.OnDragEnter(e);
            e.Effect = HasDroppedNestFile(e.Data) ? DragDropEffects.Copy : DragDropEffects.None;
        }

        protected override void OnDragDrop(DragEventArgs e)
        {
            base.OnDragDrop(e);
            if (e.Data.GetData(DataFormats.FileDrop) is string[] paths)
                OpenDroppedNestFiles(paths);
        }

        private static bool HasDroppedNestFile(IDataObject data) =>
            data.GetData(DataFormats.FileDrop) is string[] paths
            && paths.Any(path => string.Equals(
                Path.GetExtension(path), NestFormat.FileExtension, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Opens dropped .nest files locally regardless of storage mode. Loaded documents are
        /// not bound to a server record, so Save/Save As follow the normal storage-mode rules
        /// (File mode writes to disk; Database mode creates a new record on first save).
        /// </summary>
        private void OpenDroppedNestFiles(IEnumerable<string> paths)
        {
            foreach (var path in paths)
            {
                if (!string.Equals(Path.GetExtension(path), NestFormat.FileExtension, StringComparison.OrdinalIgnoreCase))
                    continue;

                var reader = new NestReader(path) { BestFitStore = BestFitCacheStore.Shared };
                var nest = reader.Read();
                LoadNest(nest);
                ShowNestWarnings(reader);
            }
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            base.OnClosing(e);
            // The Drawing Sets window closes with this one; while Make Nests runs, neither does.
            if (!e.Cancel && drawingSetsForm is { IsDisposed: false } sets)
            {
                sets.Close();
                if (!sets.IsDisposed)
                    e.Cancel = true;
            }
            if (!e.Cancel)
                MainWindowSettings.Save(this);
        }

        #endregion

        #region Window Menu Events

        private void TileVertical_Click(object sender, EventArgs e)
        {
            LayoutMdi(MdiLayout.TileVertical);
        }

        private void TileHorizontal_Click(object sender, EventArgs e)
        {
            LayoutMdi(MdiLayout.TileHorizontal);
        }

        private void CascadeWindows_Click(object sender, EventArgs e)
        {
            LayoutMdi(MdiLayout.Cascade);
        }

        private void Close_Click(object sender, EventArgs e)
        {
            if (ActiveMdiChild != null)
                ActiveMdiChild.Close();
        }

        private void CloseAll_Click(object sender, EventArgs e)
        {
            foreach (var mdiChild in MdiChildren)
                mdiChild.Close();
        }

        #endregion Window Menu Events
    }
}
