using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenNest.Actions;
using OpenNest.Collections;
using OpenNest.CommonLines;
using OpenNest.CutOffs;
using OpenNest.Diagnostics;
using OpenNest.Engine;
using OpenNest.Engine.Fill;
using OpenNest.Engine.Jobs.Placement;
using OpenNest.Forms;
using OpenNest.Geometry;
using OpenNest.Math;
using OpenNest.Undo;
using Timer = System.Timers.Timer;

namespace OpenNest.Controls
{
    public class PlateView : DrawControl
    {
        private readonly Timer redrawTimer;
        private readonly OverlapOverlayController overlapOverlay;
        private readonly ValidationOverlay validationOverlay;
        private readonly CutSimulationOverlay cutSimulation;
        private readonly SupportOverlay supportOverlay = new();
        private readonly SnowfallLayer snow;
        private Region snowPaintRegion;

        private string status;
        private Plate plate;
        private ActionManager actionManager;
        private CutOffSettings cutOffSettings = new CutOffSettings();
        private SelectionManager selection;
        private CutOffHandler cutOffHandler;
        private readonly ClampMenuHandler clampMenu;
        private readonly CutOffMenuHandler cutOffMenu;
        private readonly PartMenuHandler partMenu;
        private PreviewManager previewManager;
        protected List<LayoutPart> parts;
        private Point middleMouseDownPoint;
        private Box activeWorkArea;
        private List<Box> debugRemnants;
        private PlateRenderer renderer;
        private LayoutPart hoveredPart;
        private Point hoverPoint;
        private bool showTooltip;
        private bool hoverPending;
        private Timer hoverTimer;

        public Box ActiveWorkArea
        {
            get => activeWorkArea;
            set
            {
                activeWorkArea = value;
                Invalidate();
            }
        }

        public List<Box> DebugRemnants
        {
            get => debugRemnants;
            set
            {
                debugRemnants = value;
                Invalidate();
            }
        }

        public List<int> DebugRemnantPriorities { get; set; }

        public List<LayoutPart> SelectedParts => selection.SelectedParts;
        public ReadOnlyCollection<LayoutPart> Parts => new ReadOnlyCollection<LayoutPart>(parts);

        internal SelectionManager Selection => selection;
        internal CutOffHandler CutOffs => cutOffHandler;
        internal ClampMenuHandler ClampMenu => clampMenu;
        internal CutOffMenuHandler CutOffMenu => cutOffMenu;
        internal PartMenuHandler PartMenu => partMenu;
        internal ActionManager Actions => actionManager;
        internal PreviewManager Previews => previewManager;

        public event EventHandler<ItemAddedEventArgs<Part>> PartAdded;
        public event EventHandler<ItemRemovedEventArgs<Part>> PartRemoved;

        /// <summary>
        /// Raised after Display Only changed the selected parts, which moves their counts in or
        /// out of their drawings' nested quantities.
        /// </summary>
        public event EventHandler DisplayOnlyChanged;

        /// <summary>
        /// Raised after the plate's parts were reordered in place, for example by an applied cutting
        /// plan that also installed new programs. The view has already redrawn its parts in the new order.
        /// </summary>
        public event EventHandler PartsReordered;
        public event EventHandler StatusChanged;

        /// <summary>
        /// Raised when a mouse move changes <see cref="DrawControl.CurrentPoint"/>, even while edits
        /// are locked (Plan Cutting's inspection panel, a fill in progress), when the view raises no
        /// <see cref="Control.MouseMove"/> so that actions stay idle.
        /// </summary>
        public event EventHandler CursorMoved;

        /// <summary>
        /// Raised when files are dropped on the plate and something is listening (see
        /// <see cref="OnDragEnter"/>); callers decide which paths to act on.
        /// </summary>
        public event EventHandler<string[]> FilesDropped;

        public event EventHandler SelectionChanged
        {
            add => selection.SelectionChanged += value;
            remove => selection.SelectionChanged -= value;
        }

        public PlateView()
            : this(ColorScheme.Default) { }

        public PlateView(ColorScheme colorScheme)
        {
            overlapOverlay = new OverlapOverlayController(this);
            validationOverlay = new ValidationOverlay(this);
            cutSimulation = new CutSimulationOverlay(this);
            snow = new SnowfallLayer(this);
            Plate = new Plate(60, 120);
            origin = new PointF();
            parts = new List<LayoutPart>();
            selection = new SelectionManager(this);
            cutOffHandler = new CutOffHandler(this);
            clampMenu = new ClampMenuHandler(this);
            cutOffMenu = new CutOffMenuHandler(this);
            partMenu = new PartMenuHandler(this);
            previewManager = new PreviewManager(this);

            redrawTimer = new Timer()
            {
                AutoReset = false,
                Enabled = true,
                Interval = 50,
            };
            redrawTimer.Elapsed += redrawTimer_Elapsed;

            hoverTimer = new Timer() { AutoReset = false, Interval = 1000 };
            hoverTimer.Elapsed += hoverTimer_Elapsed;

            SetStyle(
                ControlStyles.AllPaintingInWmPaint
                    | ControlStyles.OptimizedDoubleBuffer
                    | ControlStyles.UserPaint,
                true
            );

            ViewScale = 1.0f;
            RotateIncrementAngle = 10;
            OffsetIncrementDistance = 10;
            ColorScheme = colorScheme;
            BackColor = colorScheme.BackgroundColor;
            Cursor = Cursors.Cross;
            AllowPan = true;
            AllowSelect = true;
            AllowZoom = true;
            AllowDrop = true;
            DrawOrigin = true;
            DrawRapid = false;
            DrawBounds = true;
            DrawOffset = false;
            FillParts = true;
            renderer = new PlateRenderer(this);
            actionManager = new ActionManager(this);
            actionManager.SetAction(typeof(ActionSelect));

            UpdateMatrix();
        }

        public ColorScheme ColorScheme { get; set; }

        internal bool InspectionOnly { get; set; }

        /// <summary>
        /// Whether the overlap check's status text is drawn in the corner. Read-only previews that
        /// never run a check turn it off, so they do not say "not checked".
        /// </summary>
        public bool ShowOverlapStatus { get; set; } = true;
        internal System.Action InspectionCloseRequested { get; set; }

        /// <summary>
        /// Asked before a right-click changes which clamps are on the sheet; false refuses
        /// (e.g. a nest run is using the clamps). Null allows.
        /// </summary>
        internal Func<bool> CanEditClamps { get; set; }

        /// <summary>
        /// Asked before input edits the plate; true makes the view read-only (its nest has been
        /// cut): parts still select, but nothing moves, turns, drops in or opens an edit menu.
        /// Null allows edits.
        /// </summary>
        internal Func<bool> ReadOnlyCheck { get; set; }

        /// <summary>True while <see cref="ReadOnlyCheck"/> makes the view read-only.</summary>
        internal bool IsReadOnly => ReadOnlyCheck?.Invoke() == true;

        /// <summary>
        /// The nest whose clamp rail Plate &gt; Edit Clamps changes; null when this view has
        /// no nest to edit (clamp edit mode then does nothing).
        /// </summary>
        internal Func<Nest> ClampNest { get; set; }

        /// <summary>
        /// Plate &gt; Arrange &gt; Join Common Line for the selected parts, offered on the part
        /// right-click menu; null leaves it off the menu. The host supplies the kerf.
        /// </summary>
        internal System.Action JoinCommonLineCommand { get; set; }

        /// <summary>
        /// Plate &gt; Arrange &gt; Remove Common Line for the selected parts, offered on the part
        /// right-click menu; null leaves it off the menu.
        /// </summary>
        internal System.Action RemoveCommonLineCommand { get; set; }

        /// <summary>
        /// Opens an undo scope in the nest document this view shows; null when the view is not a
        /// nest window, and then <see cref="BeginChange"/> records nothing.
        /// </summary>
        internal Func<string, object, ChangeScope> BeginChangeHandler { get; set; }

        /// <summary>Opens a scope that records one undoable edit of this view's nest.</summary>
        internal ChangeScope BeginChange(string label, object coalesceKey = null) =>
            BeginChangeHandler?.Invoke(label, coalesceKey) ?? ChangeScope.Detached();

        public bool AllowZoom { get; set; }

        public bool AllowSelect { get; set; }

        public bool AllowPan { get; set; }

        public bool DrawOrigin { get; set; }

        private ViewRulers rulers;

        /// <summary>
        /// Shows rulers in drawing units along the left and bottom edges, as the CAD Converter
        /// does; zooming to fit then keeps the plate clear of them.
        /// </summary>
        public bool ShowRulers
        {
            get => rulers != null;
            set
            {
                if (value == ShowRulers)
                    return;
                if (value)
                    rulers = new ViewRulers(this);
                else
                {
                    rulers.Dispose();
                    rulers = null;
                }
                Invalidate();
            }
        }

        public override Padding ViewMargins =>
            ShowRulers ? new Padding(ViewRulers.Size, 0, 0, ViewRulers.Size) : Padding.Empty;

        /// <summary>
        /// Lets snow fall behind the plate while the color scheme asks for it
        /// (<see cref="ColorScheme.Snowfall"/>). Off by default, so previews stay still.
        /// </summary>
        public bool AllowSnowfall { get; set; }

        /// <summary>
        /// Whether snow is falling now: not while the user inspects a cutting plan or plays the
        /// cut simulator, nor when Windows' animation effects are off.
        /// </summary>
        internal bool ShowsSnow =>
            AllowSnowfall && ColorScheme.Snowfall && !InspectionOnly && !cutSimulation.IsActive
            && AnimationsEnabled();

        /// <summary>Asks Windows whether to animate; tests answer for themselves.</summary>
        internal Func<bool> AnimationsEnabled { get; set; } = () => Win32.AnimationsEnabled;

        internal SnowfallLayer Snow => snow;

        public bool DrawRapid { get; set; }

        public bool DrawPiercePoints { get; set; }

        /// <summary>Draws the plate's support grid, each part's contacts and center of gravity.</summary>
        public bool DrawSupport { get; set; }

        public bool DrawBounds { get; set; }

        public bool DrawOffset { get; set; }

        public bool DrawCutDirection { get; set; }

        /// <summary>
        /// Draws bend lines, up-bend etch marks and grain warnings, and the grain indicator
        /// off the plate's corner that turns the grain when clicked.
        /// </summary>
        public bool ShowBendLines { get; set; }

        private bool grainIndicatorHot;
        private bool grainIndicatorClicked;

        /// <summary>Whether a click on the grain indicator would turn the live plate's grain.</summary>
        private bool CanTurnGrain =>
            ShowBendLines && plate != null && !HasProposalDisplay && !EditsLocked
            && actionManager.CurrentAction is ActionSelect;

        // Pixels within which a click on the plate picks the cut simulator's time.
        private const double SimulationPickPixels = 6;
        private bool simulationClicked;

        /// <summary>
        /// While the cut simulator is open, a left click sets its time to where the tool passes
        /// nearest the click, in place of selecting parts.
        /// </summary>
        private bool PicksSimulationTime =>
            cutSimulation.IsActive && !HasProposalDisplay && actionManager.CurrentAction is ActionSelect;

        private bool HitsGrainIndicator(Point controlPoint) =>
            plate != null
            && GrainIndicator.Bounds(this, plate).Contains(controlPoint.X - origin.X, controlPoint.Y - origin.Y);

        public double OffsetTolerance { get; set; } = 0.001;

        public bool FillParts { get; set; }

        internal List<LayoutPart> LayoutParts => parts;

        private Plate displayPlate;
        private List<LayoutPart> displayParts;
        private Func<bool> displayIsCurrent;
        internal Plate DisplayPlate => displayPlate ?? plate;
        internal List<LayoutPart> DisplayLayoutParts => displayParts ?? parts;
        internal bool HasProposalDisplay => displayPlate != null;

        internal void ShowProposalDisplay(Plate proposal, Func<bool> isCurrent)
        {
            if (!InspectionOnly)
                throw new InvalidOperationException("Proposal display requires an inspection lock.");
            ClearProposalDisplay();
            if (proposal == null || isCurrent?.Invoke() != true)
                return;
            var layouts = new List<LayoutPart>();
            try
            {
                foreach (var part in proposal.Parts)
                    layouts.Add(LayoutPart.Create(part, this));
                displayPlate = proposal;
                displayIsCurrent = isCurrent;
                displayParts = layouts;
            }
            catch
            {
                foreach (var layout in layouts)
                    layout.ReleaseDisplayResources();
                throw;
            }
            ClearHover();
            validationOverlay.Clear();
            Invalidate();
        }

        internal void ClearProposalDisplay()
        {
            var old = displayParts;
            displayPlate = null;
            displayParts = null;
            displayIsCurrent = null;
            if (old != null)
                foreach (var layout in old)
                    layout.ReleaseDisplayResources();
            validationOverlay?.Clear();
            if (!IsDisposed && !Disposing)
                Invalidate();
        }

        internal IReadOnlyList<LayoutPart> PreviewParts => HasProposalDisplay ? Array.Empty<LayoutPart>() : previewManager.PreviewParts;
        internal Brush PreviewBrush => previewManager.PreviewBrush;
        internal Pen PreviewPen => previewManager.PreviewPen;

        internal RectangleF GetViewBounds() => new RectangleF(-origin.X, -origin.Y, Width, Height);

        internal PlateRenderer Renderer => renderer;

        public CutOffSettings CutOffSettings
        {
            get => cutOffSettings;
            set
            {
                cutOffSettings = value;
                Plate?.RegenerateCutOffs(value);
                Invalidate();
            }
        }

        public double RotateIncrementAngle { get; set; }

        public double OffsetIncrementDistance { get; set; }

        /// <summary>
        /// When true, the arrow keys step the selection by its own size plus the part
        /// spacing instead of <see cref="OffsetIncrementDistance"/>.
        /// </summary>
        public bool CalculatedOffsetDistance { get; set; }

        public Plate Plate
        {
            get { return plate; }
            set { SetPlate(value); }
        }

        private void SetPlate(Plate p)
        {
            ClearProposalDisplay();
            if (plate != null)
            {
                plate.PartAdded -= plate_PartAdded;
                plate.PartRemoved -= plate_PartRemoved;
                plate.PartsReordered -= plate_PartsReordered;
                plate.ClampZonesChanged -= plate_ClampZonesChanged;
                parts.Clear();
                previewManager.Clear();
                selection.Clear();
            }

            validationOverlay.Clear();
            cutSimulation.Clear();
            plate = p;
            plate.PartAdded += plate_PartAdded;
            plate.PartRemoved += plate_PartRemoved;
            plate.PartsReordered += plate_PartsReordered;
            plate.ClampZonesChanged += plate_ClampZonesChanged;

            foreach (var part in plate.Parts)
                parts.Add(LayoutPart.Create(part, this));

            overlapOverlay.SetPlate(plate);
            actionManager?.OnPlateChanged();
        }

        internal OverlapOverlayController OverlapOverlay => overlapOverlay;
        internal ValidationOverlay ValidationOverlay => validationOverlay;
        internal CutSimulationOverlay CutSimulation => cutSimulation;

        /// <summary>
        /// Sequence numbers a tool previews in place of the parts' current order, without
        /// reordering the plate; null shows the plate's own order.
        /// </summary>
        internal IReadOnlyDictionary<Part, int> PreviewSequence { get; set; }

        /// <summary>Parts a tool draws muted, compared by reference; null mutes none.</summary>
        internal IReadOnlySet<Part> MutedParts { get; set; }
        internal (float Scale, PointF Origin) CaptureViewport() => (ViewScale, origin);
        internal void RestoreViewport((float Scale, PointF Origin) viewport)
        {
            ViewScale = viewport.Scale;
            origin = viewport.Origin;
            UpdateMatrix();
            Invalidate();
        }
        internal void ShowValidationFinding(PostVerificationFinding finding) => validationOverlay.Show(finding);
        internal void ClearValidationFinding() => validationOverlay.Clear();
        internal void CenterValidationPoint(Vector location, Point target)
        {
            var current = PointWorldToControl(location);
            origin.X += target.X - current.X;
            origin.Y += target.Y - current.Y;
            UpdateMatrix();
            Invalidate();
        }
        public OverlapCheckStatus OverlapStatus => overlapOverlay.Status;
        public PlateOverlapReport OverlapReport => overlapOverlay.Report;
        public string OverlapSummary => overlapOverlay.Summary;
        public string OverlapMessage => overlapOverlay.Message;
        public bool OverlapNeedsAttention => overlapOverlay.NeedsAttention;
        public bool IsOverlapCheckRunning => overlapOverlay.IsRunning;
        public OverlapDisplayMode OverlapDisplay
        {
            get => overlapOverlay.DisplayMode;
            set => overlapOverlay.DisplayMode = value;
        }
        public event EventHandler OverlapStateChanged
        {
            add => overlapOverlay.StateChanged += value;
            remove => overlapOverlay.StateChanged -= value;
        }
        public Task CheckOverlapsAsync(Units units) => overlapOverlay.CheckAsync(units);
        public void CancelOverlapCheck() => overlapOverlay.Cancel();
        /// <summary>
        /// Call before any editor that may mutate clean drawing programs in place: marks the
        /// report out of date and drops cached drawing material.
        /// </summary>
        public void InvalidateOverlapCheck() => overlapOverlay.InvalidateGeometry();

        /// <summary>
        /// Recheck overlaps automatically once layout edits have been quiet for
        /// <see cref="OverlapAutoCheckDelay"/> ms. Null restores manual-only checks.
        /// </summary>
        public void SetOverlapAutoCheck(Func<Units> units) => overlapOverlay.SetAutoCheck(units);

        public int OverlapAutoCheckDelay
        {
            get => overlapOverlay.AutoCheckDelay;
            set => overlapOverlay.AutoCheckDelay = value;
        }

        public string Status
        {
            get { return status; }
            set
            {
                status = value;

                if (StatusChanged != null)
                    StatusChanged.Invoke(this, new EventArgs());
            }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            ClearHover();
            rulers?.UpdateCursor(null);
            if (heatCursor != null)
            {
                heatCursor = null;
                Invalidate();
            }
            base.OnMouseLeave(e);
        }

        private void ClearHover()
        {
            overlapOverlay?.ClearHover();
            hoverTimer?.Stop();
            hoverPending = false;
            hoveredPart = null;
            showTooltip = false;
            if (grainIndicatorHot)
            {
                grainIndicatorHot = false;
                Cursor = Cursors.Cross;
            }
            Invalidate();
        }

        protected override void OnResize(EventArgs e)
        {
            ClearHover();
            base.OnResize(e);
        }

        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            ClearHover();
            base.OnDpiChangedAfterParent(e);
        }

        protected override void OnFontChanged(EventArgs e)
        {
            ClearHover();
            base.OnFontChanged(e);
        }

        protected override void OnDragEnter(DragEventArgs drgevent)
        {
            if (EditsLocked)
                return;
            // A cut nest takes no drawings; nest files still open from a drop.
            if (IsReadOnly)
            {
                if (FilesDropped != null && drgevent.Data.GetDataPresent(DataFormats.FileDrop))
                    drgevent.Effect = DragDropEffects.Copy;
                return;
            }
            if (drgevent.Data.GetData(typeof(Drawing)) != null)
                drgevent.Effect = DragDropEffects.Copy;
            else if (FilesDropped != null && drgevent.Data.GetDataPresent(DataFormats.FileDrop))
                drgevent.Effect = DragDropEffects.Copy;
        }

        protected override void OnDragDrop(DragEventArgs drgevent)
        {
            if (EditsLocked)
                return;
            if (drgevent.Data.GetDataPresent(DataFormats.FileDrop))
            {
                FilesDropped?.Invoke(this, (string[])drgevent.Data.GetData(DataFormats.FileDrop));
                return;
            }

            var dwg = drgevent.Data.GetData(typeof(Drawing)) as Drawing;

            if (dwg == null || IsReadOnly)
                return;

            var pt1 = PointToClient(new Point(drgevent.X, drgevent.Y));
            var pt2 = PointControlToWorld(pt1);

            AddPartFromDrawing(dwg, pt2);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            ClearHover();
            if (!Focused)
                Focus();

            // Moves made while a context menu was open never reached the view, so the cursor
            // may be stale: a press must act where it lands, and a drag must start from it.
            if (e.Button != MouseButtons.Middle)
                LastPoint = CurrentPoint = PointControlToWorld(e.Location);

            if (e.Button == MouseButtons.Middle)
                middleMouseDownPoint = e.Location;

            if (e.Button == MouseButtons.Left && PicksSimulationTime)
            {
                // The click is the simulator's; selection never sees it, down, up or double.
                simulationClicked = true;
                var point = CurrentPoint;
                cutSimulation.Step(p => p.SeekTo(point, SimulationPickPixels / ViewScale));
                return;
            }

            if (EditsLocked)
                return;

            // A read-only view still selects (the actions' own press) but starts no edit.
            if (IsReadOnly)
            {
                base.OnMouseDown(e);
                return;
            }

            if (e.Button == MouseButtons.Left && CanTurnGrain && HitsGrainIndicator(e.Location))
            {
                // The click is the indicator's; selection never sees it, down or up.
                grainIndicatorClicked = true;
                TurnGrain();
                return;
            }

            if (e.Button == MouseButtons.Left && actionManager.CurrentAction is ActionSelect)
            {
                var hitCutOff = cutOffHandler.TryStartDrag(CurrentPoint, 5.0 / ViewScale);
                if (hitCutOff != null)
                {
                    selection.DeselectParts();
                    selection.SelectedCutOffs.Clear();
                    selection.SelectedCutOffs.Add(hitCutOff);
                    Invalidate();
                    return;
                }
                else
                {
                    selection.DeselectCutOffs();
                }
            }

            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && simulationClicked)
            {
                simulationClicked = false;
                return;
            }
            if (EditsLocked)
                return;
            if (IsReadOnly)
            {
                base.OnMouseUp(e);
                return;
            }
            if (e.Button == MouseButtons.Left && grainIndicatorClicked)
            {
                grainIndicatorClicked = false;
                return;
            }
            if (e.Button == MouseButtons.Middle && SelectedParts.Count > 0)
            {
                var dx = e.X - middleMouseDownPoint.X;
                var dy = e.Y - middleMouseDownPoint.Y;

                if (dx * dx + dy * dy < 25)
                {
                    selection.RotateSelectedParts(Angle.ToRadians(90));
                    Invalidate();
                }
            }

            if (e.Button == MouseButtons.Left && cutOffHandler.IsDragging)
            {
                cutOffHandler.EndDrag();
                return;
            }

            if (e.Button == MouseButtons.Right)
            {
                if (!clampMenu.TryShow(e.Location, 3.0 / ViewScale)
                    && !cutOffMenu.TryShow(e.Location, 5.0 / ViewScale))
                    partMenu.TryShow(e.Location);
            }

            base.OnMouseUp(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (!InspectionOnly)
                base.OnMouseWheel(e);

            var multiplier = System.Math.Abs(e.Delta / 120);

            if (!EditsLocked && !IsReadOnly && SelectedParts.Count > 0 && ((ModifierKeys & Keys.Shift) == Keys.Shift))
            {
                var increment =
                    (ModifierKeys & Keys.Control) == Keys.Control
                        ? RotateIncrementAngle * 0.1
                        : RotateIncrementAngle;

                var angle = Angle.ToRadians((e.Delta > 0 ? -increment : increment) * multiplier);

                // A turn of the wheel is many steps; they undo as one rotation.
                selection.RotateSelectedParts(angle, coalesce: true);
            }
            else
            {
                if (AllowZoom)
                {
                    if (e.Delta > 0)
                        ZoomToControlPoint(
                            e.Location,
                            (float)System.Math.Pow(ZoomInFactor, multiplier)
                        );
                    else
                        ZoomToControlPoint(
                            e.Location,
                            (float)System.Math.Pow(ZoomOutFactor, multiplier)
                        );
                }
            }

            Invalidate();
        }

        // Where the cut simulator's heat reading follows the mouse, in control pixels.
        private Point? heatCursor;

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.None)
                ClearHover();
            if (cutSimulation.ShowsHeat)
            {
                heatCursor = e.Location;
                // Playback repaints itself below.
                if (!cutSimulation.IsPlaying)
                    Invalidate();
            }
            else
            {
                heatCursor = null;
            }
            // Mouse moves starve the playback timer; keep the frames coming.
            cutSimulation.KeepPlaying();
            if (e.Button == MouseButtons.Middle)
            {
                if (AllowPan)
                {
                    var diffx = e.X - lastPoint.X;
                    var diffy = e.Y - lastPoint.Y;

                    origin.X += diffx;
                    origin.Y += diffy;

                    Invalidate();
                }
            }
            else
            {
                LastPoint = CurrentPoint;
                CurrentPoint = PointControlToWorld(e.Location);
                CursorMoved?.Invoke(this, EventArgs.Empty);
            }

            lastPoint = e.Location;
            rulers?.UpdateCursor(e.Location);

            if (EditsLocked)
                return;

            if (!IsReadOnly && cutOffHandler.IsDragging && e.Button == MouseButtons.Left
                && selection.SelectedCutOffs.Count > 0)
            {
                cutOffHandler.UpdateDrag(CurrentPoint, selection.SelectedCutOffs[0]);
                return;
            }

            if (e.Button == MouseButtons.None)
            {
                var hot = CanTurnGrain && !IsReadOnly && HitsGrainIndicator(e.Location);
                if (hot != grainIndicatorHot)
                {
                    grainIndicatorHot = hot;
                    Cursor = hot ? Cursors.Hand : Cursors.Cross;
                    Invalidate();
                }
            }

            if (e.Button == MouseButtons.None && actionManager.CurrentAction is ActionSelect)
            {
                hoverPoint = e.Location;
                hoverPending = true;
                showTooltip = false;
                hoverTimer.Stop();
                hoverTimer.Start();

                if (hoveredPart != null)
                    Invalidate();
                overlapOverlay.UpdateHover(e.Location);
            }
            else
            {
                ClearHover();
            }

            base.OnMouseMove(e);
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && simulationClicked)
                return;
            if (!EditsLocked)
                base.OnMouseDoubleClick(e);

            if (e.Button == MouseButtons.Middle && (EditsLocked || SelectedParts.Count == 0))
                ZoomToFit();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (InspectionOnly)
            {
                if (keyData == Keys.Escape && InspectionCloseRequested != null)
                    InspectionCloseRequested();
                else if (keyData == Keys.F)
                    ZoomToFit();
                else if (keyData is (Keys.Control | Keys.Oemplus) or (Keys.Control | Keys.OemMinus))
                    return base.ProcessCmdKey(ref msg, keyData); // The host's zoom shortcuts stay live.
                return true;
            }
            // Audited: DrawControl/PlateView, Action key handlers, EditNestForm,
            // MainForm.ProcessCmdKey and menu shortcuts have no plain PgUp/PgDn
            // binding. BestFitViewerForm owns these only in its separate dialog.
            // No modifier keys, clicks, or wheel events are consumed by hover paging.
            if ((keyData == Keys.PageUp || keyData == Keys.PageDown)
                && overlapOverlay.TryPageHover(keyData == Keys.PageUp ? -1 : 1))
                return true;
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // The cut-off tools switch mode with Tab, which would otherwise move focus off the view.
        protected override bool IsInputKey(Keys keyData) =>
            keyData == Keys.Tab && actionManager.CurrentAction is ActionTrimExtendCutOff or ActionCutOff
            || base.IsInputKey(keyData);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (EditsLocked || IsReadOnly)
            {
                if (e.KeyData == Keys.F)
                    ZoomToFit();
                // Dimension only measures, so it works on a read-only plate too.
                else if (!EditsLocked && actionManager.CurrentAction is ActionDimension)
                    base.OnKeyDown(e);
                return;
            }
            switch (e.KeyCode)
            {
                case Keys.Delete:
                    // Clamp edit deletes its selected clamp, Dimension its selected dimension
                    // and Grain Mark the mark under the cursor, never parts; Clone's selection
                    // is its unplaced previews, so it handles Delete itself.
                    if (actionManager.CurrentAction is ActionClampEdit or ActionClone or ActionGrainMark
                        or ActionDimension)
                        base.OnKeyDown(e);
                    else
                        selection.DeleteSelected();
                    break;

                case Keys.F:
                    if ((ModifierKeys & Keys.Control) == 0)
                        ZoomToFit();
                    else
                        base.OnKeyDown(e);
                    break;

                default:
                    base.OnKeyDown(e);
                    break;
            }
        }

        public void ProcessEscapeKey() => actionManager.ProcessEscapeKey();

        public void EndAction() => actionManager.EndAction();

        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (InspectionOnly)
            {
                if (keyData == Keys.Escape)
                    InspectionCloseRequested?.Invoke();
                return true;
            }
            if (IsFillInProgress)
                return true;
            // A read-only view keeps Escape (it clears the selection) and nudges nothing.
            if (IsReadOnly && keyData != Keys.Escape)
                return base.ProcessDialogKey(keyData);
            // Only handle TAB, RETURN, ESC, and ARROW KEYS here.
            // All other keys can be handled in OnKeyDown method.

            switch (keyData)
            {
                case Keys.Escape:
                    ProcessEscapeKey();
                    break;

                case Keys.Left:
                    NudgeSelected(PushDirection.Left);
                    break;

                case Keys.X:
                case Keys.Shift | Keys.Left:
                    selection.PushSelected(PushDirection.Left);
                    break;

                case Keys.Shift | Keys.X:
                case Keys.Shift | Keys.Right:
                    selection.PushSelected(PushDirection.Right);
                    break;

                case Keys.Shift | Keys.Y:
                case Keys.Shift | Keys.Up:
                    selection.PushSelected(PushDirection.Up);
                    break;

                case Keys.Y:
                case Keys.Shift | Keys.Down:
                    selection.PushSelected(PushDirection.Down);
                    break;

                case Keys.Right:
                    NudgeSelected(PushDirection.Right);
                    break;

                case Keys.Up:
                    NudgeSelected(PushDirection.Up);
                    break;

                case Keys.Down:
                    NudgeSelected(PushDirection.Down);
                    break;
            }

            return base.ProcessDialogKey(keyData);
        }

        /// <summary>An arrow key: the fixed offset increment, or the calculated step.</summary>
        public void NudgeSelected(PushDirection direction)
        {
            if (CalculatedOffsetDistance)
            {
                selection.StepSelected(direction);
                return;
            }

            var offset = SpatialQuery.DirectionToOffset(direction, OffsetIncrementDistance);
            selection.NudgeSelected(offset.X, offset.Y);
        }

        /// <summary>
        /// While snow falls, notes exactly what needs painting: the flakes are scattered, and the
        /// rectangle around them all would redraw the whole plate every frame.
        /// </summary>
        protected override void WndProc(ref Message m)
        {
            const int WM_PAINT = 0x000F;
            if (m.Msg != WM_PAINT || !snow.IsRunning)
            {
                base.WndProc(ref m);
                return;
            }

            var started = Stopwatch.GetTimestamp();
            snowPaintRegion = Win32.GetUpdateRegion(Handle);
            try
            {
                base.WndProc(ref m);
            }
            finally
            {
                snowPaintRegion.Dispose();
                snowPaintRegion = null;
            }
            snow.FramePainted(Stopwatch.GetElapsedTime(started));
        }

        private void DrawSnow(Graphics g)
        {
            if (ShowsSnow)
                snow.Draw(g);
            else
                snow.Stop();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (snowPaintRegion != null)
                e.Graphics.SetClip(snowPaintRegion, CombineMode.Intersect);
            if (displayPlate != null && displayIsCurrent?.Invoke() != true)
                ClearProposalDisplay();
            if (BackColor != ColorScheme.BackgroundColor)
                BackColor = ColorScheme.BackgroundColor;

            e.Graphics.SmoothingMode = SmoothingMode.HighSpeed;

            // A cursor move repaints only the rulers; skip the plate, which costs most zoomed out
            // and would otherwise run once per mouse move.
            if (rulers != null && rulers.CoverClip(e.Graphics))
            {
                rulers.MatchBackground(ColorScheme.BackgroundColor);
                rulers.Draw(e.Graphics, origin);
                return;
            }

            DrawSnow(e.Graphics);

            if (DrawOrigin)
            {
                e.Graphics.DrawLine(ColorScheme.Gdi().OriginPen, origin.X, 0, origin.X, Height);
                e.Graphics.DrawLine(ColorScheme.Gdi().OriginPen, 0, origin.Y, Width, origin.Y);
            }

            e.Graphics.TranslateTransform(origin.X, origin.Y);

            renderer.DrawPlate(e.Graphics);
            renderer.DrawParts(e.Graphics);
            renderer.DrawGrainMarks(e.Graphics);
            renderer.DrawClampZones(e.Graphics);
            renderer.DrawRemovedClamps(e.Graphics);
            renderer.DrawCutOffs(e.Graphics);
            if (!HasProposalDisplay)
            {
                renderer.DrawCommonLines(e.Graphics);
                renderer.DrawActiveWorkArea(e.Graphics);
                renderer.DrawDebugRemnants(e.Graphics);
                DrawOverlapOverlay(e.Graphics);
            }
            // The support overlay follows the displayed plate, so it shows a proposal's tabbed parts too.
            if (DrawSupport)
                supportOverlay.Draw(e.Graphics, this);
            // Plan Cutting marks findings on its proposal as well as on the live plate.
            validationOverlay.Draw(e.Graphics);
            if (!HasProposalDisplay)
                cutSimulation.Draw(e.Graphics);
            if (ShowBendLines && DisplayPlate != null)
            {
                GrainIndicator.Draw(e.Graphics, GrainIndicator.Bounds(this, DisplayPlate),
                    DisplayPlate.GrainAngle, grainIndicatorHot, enabled: CanTurnGrain);
            }

            base.OnPaint(e);

            if (!HasProposalDisplay)
            {
                cutSimulation.DrawHeatScale(e.Graphics, Font);
                if (heatCursor != null)
                    cutSimulation.DrawHeatReading(e.Graphics, heatCursor.Value, Font);
            }

            if (rulers != null)
            {
                var state = e.Graphics.Save();
                e.Graphics.ResetTransform();
                e.Graphics.SmoothingMode = SmoothingMode.HighSpeed;
                rulers.MatchBackground(ColorScheme.BackgroundColor);
                rulers.Draw(e.Graphics, origin);
                e.Graphics.Restore(state);
            }

            if (grainIndicatorHot && ShowBendLines && DisplayPlate != null)
            {
                e.Graphics.ResetTransform();
                var bounds = GrainIndicator.Bounds(this, DisplayPlate);
                bounds.Offset(origin.X, origin.Y);
                GrainIndicator.DrawHint(e.Graphics, bounds, DisplayPlate.GrainAngle, Font, ClientSize);
            }
            else if (!InspectionOnly && !overlapOverlay.DrawHover(e.Graphics) && hoveredPart != null && showTooltip)
            {
                e.Graphics.ResetTransform();
                var text = hoveredPart.BasePart.BaseDrawing.Name;
                var size = e.Graphics.MeasureString(text, Font);
                var x = hoverPoint.X + 16f;
                var y = hoverPoint.Y - size.Height - 6f;

                if (x + size.Width + 8 > ClientSize.Width)
                    x = hoverPoint.X - size.Width - 8;
                if (y < 0)
                    y = hoverPoint.Y + 20;

                var rect = new RectangleF(x, y, size.Width + 6, size.Height + 4);
                using (var bgBrush = new SolidBrush(Color.FromArgb(230, Color.White)))
                    e.Graphics.FillRectangle(bgBrush, rect);
                e.Graphics.DrawRectangle(Pens.DimGray, rect.X, rect.Y, rect.Width, rect.Height);
                e.Graphics.DrawString(text, Font, Brushes.Black, x + 3, y + 2);
            }
        }

        private void DrawOverlapOverlay(Graphics graphics) => overlapOverlay.Draw(graphics);

        protected override void OnHandleDestroyed(EventArgs e)
        {
            ClearHover();
            overlapOverlay.ReleaseHandle();
            validationOverlay.Clear();
            base.OnHandleDestroyed(e);
            actionManager.Cleanup();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ClearProposalDisplay();
                InspectionCloseRequested = null;
                // A plate can outlive its view; stop it calling back into a disposed one.
                if (plate != null)
                {
                    plate.PartAdded -= plate_PartAdded;
                    plate.PartRemoved -= plate_PartRemoved;
                    plate.PartsReordered -= plate_PartsReordered;
                    plate.ClampZonesChanged -= plate_ClampZonesChanged;
                }
                clampMenu?.Dispose();
                cutOffMenu?.Dispose();
                partMenu?.Dispose();
                CanEditClamps = null;
                ReadOnlyCheck = null;
                ClampNest = null;
                JoinCommonLineCommand = null;
                RemoveCommonLineCommand = null;
                overlapOverlay?.Dispose();
                validationOverlay?.Dispose();
                cutSimulation?.Dispose();
                hoverTimer?.Dispose();
                hoverTimer = null;
                redrawTimer?.Dispose();
                snow?.Dispose();
                rulers?.Dispose();
                rulers = null;
            }
            base.Dispose(disposing);
        }

        public override void Refresh()
        {
            parts.ForEach(p => p.Update(this));
            previewManager.Update();
            Invalidate();
        }

        public CutOff GetCutOffAtPoint(Vector point, double tolerance) =>
            cutOffHandler.GetCutOffAtPoint(point, tolerance);

        public LayoutPart GetPartAtControlPoint(Point pt) => selection.GetPartAtControlPoint(pt);

        public LayoutPart GetPartAtGraphPoint(PointF pt) => selection.GetPartAtGraphPoint(pt);

        public LayoutPart GetPartAtPoint(Vector pt) => selection.GetPartAtPoint(pt);

        public IList<LayoutPart> GetPartsFromWindow(RectangleF rect, SelectionType selectionType) =>
            selection.GetPartsFromWindow(rect, selectionType);

        public void SetAction(Type type) => actionManager.SetAction(type);

        public void SetAction(Type type, params object[] args) =>
            actionManager.SetAction(type, args);

        /// <summary>Shows the current action's name and hint again after the hint changed.</summary>
        public void RefreshActionStatus() => actionManager.RefreshStatus();

        public void AlignSelected(AlignType alignType) => selection.AlignSelected(alignType);

        /// <summary>
        /// Slides the selected parts one <paramref name="kerf"/> apart along their facing straight
        /// edges and groups them for common-line cutting (see docs/common-line-cutting.md). Parts
        /// already in a group move with it. Nothing changes when the join fails.
        /// </summary>
        public CommonLineJoinResult JoinSelectedCommonLine(double kerf)
        {
            var parts = SelectedParts.Select(p => p.BasePart).ToList();
            var result = Desktop.Interaction.PlateArrange.JoinCommonLine(Plate, parts, kerf, label => BeginChange(label));
            if (!result.Succeeded)
                return result;
            foreach (var layout in this.parts.Where(p => result.Group.Contains(p.BasePart)))
                layout.IsDirty = true;
            Invalidate();
            return result;
        }

        /// <summary>
        /// Makes the selected parts display only, or cut again, as one undoable "Display Only"
        /// step (see docs/display-only-parts.md). False when nothing changed: a cut-off or a
        /// common-line member is selected, or every part already has that setting.
        /// </summary>
        public bool SetSelectedDisplayOnly(bool displayOnly)
        {
            if (IsReadOnly || !Desktop.Interaction.PlateArrange.SetDisplayOnly(Plate,
                    SelectedParts.Select(p => p.BasePart).ToList(), displayOnly, label => BeginChange(label)))
                return false;
            SelectedParts.ForEach(p => p.IsDirty = true);
            Invalidate();
            DisplayOnlyChanged?.Invoke(this, EventArgs.Empty);
            return true;
        }

        /// <summary>Removes the common-line groups of the selected parts; the parts stay where they are.</summary>
        public bool RemoveSelectedCommonLines()
        {
            if (!Desktop.Interaction.PlateArrange.RemoveCommonLines(Plate, SelectedParts.Select(p => p.BasePart).ToList(),
                    label => BeginChange(label)))
                return false;
            Invalidate();
            return true;
        }

        /// <summary>
        /// Sets whether the plate cuts its common lines twice (<see cref="Plate.CutCommonLinesTwice"/>),
        /// as an undoable edit. False when nothing changed.
        /// </summary>
        public bool SetCutCommonLinesTwice(bool twice)
        {
            if (!Desktop.Interaction.PlateArrange.SetCutCommonLinesTwice(Plate, twice, label => BeginChange(label)))
                return false;
            Invalidate();
            return true;
        }

        /// <summary>
        /// Turns the plate's grain a quarter turn (side to side ↔ front to back), as an undoable
        /// edit. Use it when the sheet's grain runs the other way from the plate as entered.
        /// </summary>
        public bool TurnGrain()
        {
            if (Plate == null)
                return false;
            using var change = BeginChange("Turn Grain");
            change.MarkChanged();
            Plate.GrainAngle = GrainIndicator.Turned(Plate.GrainAngle);
            Invalidate();
            change.Complete();
            return true;
        }

        public void AlignSelected(AlignType alignType, LayoutPart fixedPart) =>
            selection.AlignSelected(alignType, fixedPart);

        public void AddPartFromDrawing(Drawing dwg, Vector location)
        {
            var part = new Part(dwg, location);

            part.Offset(
                part.Location.X - part.BoundingBox.Center.X,
                part.Location.Y - part.BoundingBox.Center.Y
            );

            using var change = BeginChange("Add Part");
            change.MarkChanged();
            Plate.Parts.Add(part);
            change.Complete();
        }

        public void SetActiveParts(List<Part> parts) => previewManager.SetActiveParts(parts);

        public void ClearPreviewParts() => previewManager.ClearPreviewParts();

        public void AcceptPreviewParts(List<Part> parts)
        {
            using var change = BeginChange("Fill");
            if (parts?.Count > 0)
                change.MarkChanged();
            previewManager.AcceptPreviewParts(parts);
            change.Complete();
        }

        // UI-thread state: closing the progress window only requests cancellation.
        public bool IsFillInProgress { get; private set; }

        /// <summary>
        /// True while input must not edit the plate: an inspection, or a fill whose worker
        /// reads <see cref="Plate"/>'s parts until it returns, even after it is stopped.
        /// Panning and zooming stay live.
        /// </summary>
        private bool EditsLocked => InspectionOnly || IsFillInProgress;

        /// <param name="commonLineKerf">The kerf <paramref name="groupParts"/> are joined at when
        /// they are one common-line group: the area is then filled with whole groups, each joined
        /// like the source (see docs/common-line-cutting.md).</param>
        public async void FillWithProgress(List<Part> groupParts, Box workArea, double? commonLineKerf = null)
        {
            if (IsFillInProgress)
                return;

            // The service would throw this; the status bar tells the user why nothing happened.
            if (PlateFillService.Refusal(Plate) is { } refusal)
            {
                Status = refusal;
                return;
            }

            IsFillInProgress = true;
            var operationActive = true;
            try
            {
                var sw = Stopwatch.StartNew();
                using var cts = new CancellationTokenSource();
                using var progressForm = new NestProgressForm(cts, showPlateRow: false);
                try
                {
                    var progress = new Progress<NestProgress>(p =>
                    {
                        // This callback can outlive its operation, even into the next fill.
                        if (!operationActive || IsDisposed || progressForm.IsDisposed)
                            return;

                        progressForm.UpdateProgress(p);

                        if (p.IsOverallBest)
                            SetActiveParts(p.BestParts);

                        ActiveWorkArea = p.ActiveWorkArea;
                    });

                    progressForm.Show(FindForm());
                    var strategy = EngineSelection.FillStrategy;
                    var spacing = Plate.PartSpacing;
                    var proposal = await Task.Run(() => PlateFillService.FillGroup(
                        strategy,
                        Plate,
                        groupParts,
                        commonLineKerf,
                        workArea,
                        result =>
                        {
                            if (Plate.ClampZones.Count == 0)
                                Compactor.Settle(result, workArea, spacing);
                            else
                                Compactor.Settle(result, Plate, workArea);
                        },
                        progress,
                        cts.Token
                    ));
                    var parts = proposal.Parts;
                    operationActive = false;

                    if (parts.Count > 0 && (!cts.IsCancellationRequested || progressForm.Accepted))
                    {
                        // Recorded at the commit: a stopped fill that keeps nothing records nothing.
                        using var change = BeginChange("Fill");
                        SetActiveParts(parts);
                        AcceptPreviewParts(parts);
                        foreach (var group in proposal.CommonLines)
                            Plate.CommonLines.Add(group);

                        if (Plate.CutOffs.Count > 0)
                            Plate.RegenerateCutOffs(cutOffSettings);
                        change.Complete();

                        sw.Stop();
                        Status = $"Fill: {parts.Count} parts in {FormatFillTime(sw.Elapsed)}";
                    }
                    else
                    {
                        ClearPreviewParts();
                    }

                    progressForm.ShowCompleted();
                }
                finally
                {
                    operationActive = false;
                    ActiveWorkArea = null;
                    progressForm.Close();
                    Focus();
                }
            }
            catch (Exception)
            {
                ClearPreviewParts();
            }
            finally
            {
                operationActive = false;
                IsFillInProgress = false;
            }
        }

        // Truncates so a time just under a unit boundary never reads as "60.0 s".
        internal static string FormatFillTime(TimeSpan elapsed)
        {
            if (elapsed.TotalSeconds < 1)
                return $"{(int)elapsed.TotalMilliseconds} ms";

            if (elapsed.TotalMinutes < 1)
                return $"{(int)(elapsed.TotalSeconds * 10) / 10.0:0.0} s";

            return $"{(int)elapsed.TotalMinutes}m {elapsed.Seconds:00}s";
        }

        public void RemoveSelectedParts() => selection.RemoveSelectedParts();

        private void redrawTimer_Elapsed(object sender, System.Timers.ElapsedEventArgs e)
        {
            if (IsDisposed || !IsHandleCreated)
                return;
            BeginInvoke(new System.Action(Invalidate));
        }

        private void hoverTimer_Elapsed(object sender, System.Timers.ElapsedEventArgs e)
        {
            if (IsDisposed || !IsHandleCreated)
                return;
            BeginInvoke(new System.Action(HoverCheck));
        }

        private void HoverCheck()
        {
            if (!hoverPending || IsDisposed || Disposing)
                return;
            hoverPending = false;
            var graphPt = PointControlToGraph(hoverPoint);
            LayoutPart hitPart = null;

            for (var i = parts.Count - 1; i >= 0; --i)
            {
                var path = parts[i].SelectionPath;
                if (path?.GetBounds().Contains(graphPt) == true && path.IsVisible(graphPt))
                {
                    hitPart = parts[i];
                    break;
                }
            }

            hoveredPart = hitPart;
            showTooltip = hitPart != null;

            if (showTooltip)
                Invalidate();
        }

        private void plate_PartAdded(object sender, ItemAddedEventArgs<Part> e)
        {
            if (PartAdded != null)
                PartAdded.Invoke(this, e);

            parts.Insert(e.Index, LayoutPart.Create(e.Item, this));
            redrawTimer.Start();
        }

        private void plate_PartRemoved(object sender, ItemRemovedEventArgs<Part> e)
        {
            if (PartRemoved != null)
                PartRemoved.Invoke(this, e);

            parts.RemoveAll(p => p.BasePart == e.Item);
        }

        // Clamp zones are display-only here: repaint, nothing to select or rebuild.
        private void plate_ClampZonesChanged(object sender, EventArgs e) => Invalidate();

        private void plate_PartsReordered(object sender, EventArgs e)
        {
            // Part numbers are drawn from the layout order, and an applied cutting plan can also
            // replace programs, so follow the plate's order and rebuild every part's graphics.
            // A reorder keeps repeated references, so reuse each existing layout once.
            var layouts = new Dictionary<Part, Queue<LayoutPart>>(ReferenceEqualityComparer.Instance);
            foreach (var layout in parts)
            {
                if (!layouts.TryGetValue(layout.BasePart, out var queue))
                    layouts.Add(layout.BasePart, queue = new Queue<LayoutPart>());
                queue.Enqueue(layout);
            }
            var reordered = plate.Parts
                .Select(part => layouts.TryGetValue(part, out var queue) && queue.Count > 0
                    ? queue.Dequeue()
                    : LayoutPart.Create(part, this))
                .ToList();
            parts.Clear();
            parts.AddRange(reordered);
            foreach (var layout in parts)
                layout.IsDirty = true;

            PartsReordered?.Invoke(this, EventArgs.Empty);
            Invalidate();
        }

        public void DeselectAll() => selection.DeselectAll();

        public void SelectAll() => selection.SelectAll();

        public void NotifySelectionChanged() => selection.NotifySelectionChanged();

        public override void ZoomToPoint(Vector pt, float zoomFactor, bool redraw = true)
        {
            base.ZoomToPoint(pt, zoomFactor, false);

            if (redraw)
                Invalidate();
        }

        public override void ZoomToArea(
            double x,
            double y,
            double width,
            double height,
            bool redraw = true
        )
        {
            base.ZoomToArea(x, y, width, height, false);

            if (redraw)
                Invalidate();
        }

        public virtual void ZoomToFit(bool redraw = true)
        {
            ZoomToArea(DisplayPlate.BoundingBox(true), redraw);
        }

        public virtual void ZoomToSelected(bool redraw = true)
        {
            ZoomToArea(SelectedParts.Select(p => p.BasePart).ToList().GetBoundingBox(), redraw);
        }

        public virtual void ZoomToPlate(bool redraw = true)
        {
            ZoomToArea(plate.BoundingBox(false), redraw);
        }

        public void PushSelected(PushDirection direction) => selection.PushSelected(direction);

        public bool ExpandSelected(
            Func<Func<CancellationToken, Expander.Result>, Expander.Result> run = null
        ) => selection.ExpandSelected(run);

        public SpacingFixer.Result FixSpacing(
            Func<Func<CancellationToken, SpacingFixer.Result>, SpacingFixer.Result> run = null
        ) => selection.FixSpacing(run);

        public void RotateSelectedParts(double angle) => selection.RotateSelectedParts(angle);

        protected override void UpdateMatrix()
        {
            ClearHover();
            base.UpdateMatrix();
            // Geometry is unchanged: map the cached paths to the new scale, not rebuild them.
            parts.ForEach(p => p.UpdateView(this));
            displayParts?.ForEach(p => p.UpdateView(this));
            previewManager.UpdateView();
        }
    }
}
