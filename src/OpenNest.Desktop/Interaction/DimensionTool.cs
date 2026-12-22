using System.Collections.Generic;
using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.Desktop.Interaction;

/// <summary>
/// Tools &gt; Dimension on the plate view, toolkit-neutral: temporary measurements of the
/// plate's geometry (<see cref="DimensionTargets"/>). Click a line, then empty space for its
/// length, a second line for the distance between them, or a snap point (an end, middle or
/// center) for its perpendicular distance from the line extended; anywhere on a circle or arc
/// measures to its tangent point or center, whichever is nearest the pointer. Click a circle
/// for its diameter or an arc for its radius. Once measured, the dimension follows the pointer
/// and a click places it; a placed one can be selected, dragged and deleted. Placed dimensions
/// are never saved: they are cleared when the tool ends or the plate's parts change (added,
/// removed, replaced, reordered, moved in place or given new programs), and the tool never edits the plate.
/// </summary>
public sealed partial class DimensionTool : PlateTool
{
    /// <summary>How near the pointer a snap point is picked, in pixels.</summary>
    public const double SnapPixels = 8;

    /// <summary>How near the pointer a line, arc or circle is picked, in pixels.</summary>
    public const double HitPixels = 6;

    /// <summary>
    /// How far a radius or diameter label stays from its curve and center, in pixels.
    /// </summary>
    public const double RadialMinimumPixels = 12;

    public const string IdleHint = "click a line, circle or arc";
    public const string SecondHint =
        "click a point or a second line, or empty space for its length";
    public const string PlaceHint = "click to place the dimension";

    private DimensionTargets targets;
    private bool stale = true;
    private Plate watched;
    private LinearMeasurement measurement;
    private Entity curve;
    private string refusal;

    public DimensionTool(IPlateToolHost host)
        : base(host) { }

    public override string Name => "Dimension";

    public override bool IsBusy =>
        First != null || measurement != null || curve != null || IsDragging;

    /// <summary>
    /// The geometry the tool picks from, reread once after the tool resumes or the plate changes.
    /// </summary>
    public DimensionTargets Targets
    {
        get
        {
            RefreshTargets();
            return targets;
        }
    }

    /// <summary>The line picked first, while the second pick is awaited.</summary>
    public Line First { get; private set; }

    /// <summary>The line, arc or circle the next click picks, or null.</summary>
    public Entity HoverEntity { get; private set; }

    /// <summary>The snap point the next click picks, or null.</summary>
    public DimensionSnap? HoverSnap { get; private set; }

    /// <summary>The dimension a click would place at the pointer, or null.</summary>
    public DimensionLayout Preview { get; private set; }

    public override string Hint => refusal ?? StepHint();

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
        if (measurement != null || curve != null)
            Place(pointer.World);
        else if (First != null)
            PickSecond(pointer.World);
        else
            PickFirst();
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

    private void PickFirst()
    {
        if (HoverEntity is Line line)
            First = line;
        else if (HoverEntity != null && DimensionBuilder.IsRadialTarget(HoverEntity))
            curve = HoverEntity;
    }

    private void PickSecond(Vector world)
    {
        var candidate = Candidate();
        if (candidate == null)
        {
            // Empty space: the first line's length, placed where clicked.
            AddPlaced(new Measured(LinearMeasure.Length(First), null), world);
            ResetPick();
        }
        else if (!candidate.IsValid)
            refusal = candidate.Error;
        else
        {
            measurement = candidate;
            First = null;
        }
    }

    private void Place(Vector world)
    {
        if (Preview is { IsValid: true })
            AddPlaced(new Measured(measurement, curve), world);
        ResetPick();
    }

    /// <summary>
    /// The measurement between the first line and what the pointer is on, or null.
    /// </summary>
    private LinearMeasurement Candidate()
    {
        if (HoverSnap is { } snap)
            return LinearMeasure.ToPoint(First, snap.Point);
        if (HoverEntity is Line line)
            return LinearMeasure.Between(First, line);
        return null;
    }

    private void Track(ToolPointer pointer)
    {
        var world = pointer.World;
        var entity = (Entity)null;
        var snap = (DimensionSnap?)null;
        HoverPlaced = null;
        if (First != null)
            (entity, snap) = SecondPickAt(world);
        else if (measurement == null && curve == null)
        {
            entity = targets.EntityAt(world, Pixels(HitPixels));
            HoverPlaced = PlacedAt(pointer, entity);
            if (HoverPlaced != null)
                entity = null;
        }
        if (!ReferenceEquals(entity, HoverEntity) || !Equals(snap, HoverSnap))
            refusal = null;
        HoverEntity = entity;
        HoverSnap = snap;
        Preview = PreviewAt(world);
    }

    /// <summary>
    /// What the first line would be measured to at <paramref name="world"/>: a point near the
    /// pointer, else the line under it, else the nearest tangent point or center of the circle
    /// or arc under it. Points on the first line (extended) measure nothing and are passed over.
    /// </summary>
    private (Entity Entity, DimensionSnap? Snap) SecondPickAt(Vector world)
    {
        if (targets.SnapFrom(First, world, Pixels(SnapPixels)) is { } near)
            return (null, near);
        var entity = targets.EntityAt(world, Pixels(HitPixels));
        if (entity is Line)
            return (ReferenceEquals(entity, First) ? null : entity, null);
        return (null, entity == null ? null : targets.CurveSnapFrom(First, entity, world));
    }

    private DimensionLayout PreviewAt(Vector world)
    {
        if (measurement != null || curve != null)
            return LayoutAt(new Measured(measurement, curve), world);
        if (First == null)
            return null;
        var candidate = Candidate() ?? LinearMeasure.Length(First);
        return candidate.IsValid ? DimensionBuilder.Aligned(candidate, world) : null;
    }

    /// <summary>
    /// The radius or diameter of <paramref name="curve"/> with its label at
    /// <paramref name="world"/>.
    /// </summary>
    private DimensionLayout RadialAt(Entity curve, Vector world)
    {
        var minimum = Pixels(RadialMinimumPixels);
        var full = curve is Circle || curve is Arc arc && arc.IsFullCircle();
        var dimension = new DrawingDimension
        {
            Kind = full ? DimensionKind.Diameter : DimensionKind.Radius,
            EntityId = curve.Id,
            Offset = minimum,
        };
        var entities = new[] { curve };
        var layout = DimensionBuilder.Layout(entities, dimension);
        if (!layout.IsValid)
            return layout;
        (dimension.Offset, dimension.Angle) = layout.RadialPlacementAt(world, minimum);
        return DimensionBuilder.Layout(entities, dimension);
    }

    private string StepHint()
    {
        if (IsDragging)
            return DragHint;
        if (measurement != null || curve != null)
            return PlaceHint;
        if (First != null)
        {
            if (HoverSnap is { } snap)
                return $"click the {SnapName(snap.Kind)} for its distance from the line";
            return HoverEntity != null
                ? "click the line for the distance between the lines"
                : SecondHint;
        }
        if (HoverPlaced != null)
            return PlacedHint;
        return HoverEntity switch
        {
            Line => "click the line",
            Circle => "click the circle",
            Arc arc => arc.IsFullCircle() ? "click the circle" : "click the arc",
            _ => IdleHint,
        };
    }

    private static string SnapName(DimensionSnapKind kind) => kind switch
    {
        DimensionSnapKind.Endpoint => "endpoint",
        DimensionSnapKind.Midpoint => "midpoint",
        DimensionSnapKind.Tangent => "tangent point",
        _ => "center",
    };

    private double Pixels(double pixels) => Host.View.LengthToWorld(pixels);

    private void ResetPick()
    {
        First = null;
        measurement = null;
        curve = null;
        refusal = null;
        HoverEntity = null;
        HoverSnap = null;
        HoverPlaced = null;
        Preview = null;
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
        if (!stale && ReferenceEquals(targets.Plate, Host.Plate) && targets.IsCurrent())
            return;
        if (watched != null)
            Watch(Host.Plate);
        targets = new DimensionTargets(Host.Plate);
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
