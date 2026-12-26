using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.Desktop.Interaction;

/// <summary>
/// Tools &gt; Dimension on the plate view, toolkit-neutral: temporary measurements of the
/// plate's geometry (<see cref="DimensionTargets"/>), picked with a
/// <see cref="DimensionPicker"/>. A placed dimension can be selected, dragged and deleted. Placed
/// dimensions are never saved: they are cleared when the tool ends or the plate's parts change
/// (added, removed, replaced, reordered, moved in place or given new programs), and the tool never
/// edits the plate.
/// </summary>
public sealed partial class DimensionTool : PlateTool
{
    public const string IdleHint = DimensionPicker.IdleHint;
    public const string SecondHint = DimensionPicker.SecondHint;
    public const string PlaceHint = DimensionPicker.PlaceHint;

    private readonly DimensionPicker picker;
    private bool stale = true;
    private Plate watched;

    public DimensionTool(IPlateToolHost host)
        : base(host)
    {
        picker = new DimensionPicker(Pixels);
    }

    public override string Name => "Dimension";

    public override bool IsBusy => picker.IsPicking || IsDragging;

    /// <summary>
    /// The geometry the tool picks from, reread once after the tool resumes or the plate changes.
    /// </summary>
    public DimensionTargets Targets
    {
        get
        {
            RefreshTargets();
            return picker.Targets;
        }
    }

    /// <summary>The line picked first, while the second pick is awaited.</summary>
    public Line First => picker.First;

    /// <summary>The line, arc or circle the next click picks, or null.</summary>
    public Entity HoverEntity => picker.HoverEntity;

    /// <summary>The snap point the next click picks, or null.</summary>
    public DimensionSnap? HoverSnap => picker.HoverSnap;

    /// <summary>The dimension a click would place at the pointer, or null.</summary>
    public DimensionLayout Preview => picker.Preview;

    public override string Hint =>
        IsDragging ? DragHint : HoverPlaced != null ? PlacedHint : picker.Hint;

    /// <summary>
    /// Starts or resumes the tool. The plate may have changed while it was paused, so its
    /// geometry is reread at the next pointer event.
    /// </summary>
    public override void Activate()
    {
        Watch(Host.Plate);
        stale = true;
    }

    public override void Deactivate()
    {
        Watch(null);
        ClearPlaced();
        ResetPick();
    }

    public override void Cancel()
    {
        CancelDrag();
        ResetPick();
        Changed();
    }

    public override void OnPlateChanged() => MarkStale();

    public override bool PointerMoved(ToolPointer pointer)
    {
        RefreshTargets();
        if (IsDragging && pointer.Button != ToolButton.Left)
            EndDrag();
        if (IsDragging)
            DragTo(pointer.World);
        else
            Track(pointer);
        Changed();
        return true;
    }

    public override bool PointerPressed(ToolPointer pointer)
    {
        if (pointer.Button != ToolButton.Left)
            return false;
        RefreshTargets();
        Track(pointer);
        if (BeginDrag(pointer.World))
        {
            Changed();
            return true;
        }
        if (picker.Press() is { } pick)
            AddPlaced(pick, pointer.World);
        Track(pointer);
        Changed();
        return true;
    }

    public override bool PointerReleased(ToolPointer pointer)
    {
        if (pointer.Button != ToolButton.Left || !IsDragging)
            return false;
        EndDrag();
        Track(pointer);
        Changed();
        return true;
    }

    public override void PointerCaptureLost()
    {
        EndDrag();
        Changed();
    }

    private void Track(ToolPointer pointer)
    {
        picker.Track(pointer.World);
        HoverPlaced = picker.IsPicking ? null : PlacedAt(pointer, picker.HoverEntity);
        if (HoverPlaced != null)
            picker.ClearHover();
    }

    private double Pixels(double pixels) => Host.View.LengthToWorld(pixels);

    private void ResetPick()
    {
        picker.Reset();
        HoverPlaced = null;
    }

    /// <summary>
    /// Drops every dimension and pick, so no shown value is measured from geometry that has
    /// since changed, and rereads the plate at the next pointer event: once, however many parts
    /// a bulk edit changes.
    /// </summary>
    private void MarkStale()
    {
        stale = true;
        ClearPlaced();
        ResetPick();
        Changed();
    }

    /// <summary>
    /// Rereads the plate when it is marked stale, is another plate or no longer holds the
    /// geometry the targets were read from (a part moved in place raises no plate event).
    /// </summary>
    private void RefreshTargets()
    {
        if (!stale && ReferenceEquals(picker.Targets.Plate, Host.Plate)
            && picker.Targets.IsCurrent())
            return;
        if (watched != null)
            Watch(Host.Plate);
        picker.Targets = new DimensionTargets(Host.Plate);
        stale = false;
        ClearPlaced();
        ResetPick();
    }

    private void Watch(Plate plate)
    {
        if (watched != null)
        {
            watched.PartAdded -= OnPartsChanged;
            watched.PartRemoved -= OnPartsChanged;
            watched.PartChanged -= OnPartsChanged;
            watched.PartsReordered -= OnPartsChanged;
        }
        watched = plate;
        if (watched != null)
        {
            watched.PartAdded += OnPartsChanged;
            watched.PartRemoved += OnPartsChanged;
            watched.PartChanged += OnPartsChanged;
            watched.PartsReordered += OnPartsChanged;
        }
    }

    private void OnPartsChanged(object sender, System.EventArgs e) => MarkStale();

    private void Changed()
    {
        Host.Invalidate();
        RaiseHintChanged();
    }
}
