using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Desktop.Rendering;
using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.Desktop.Interaction;

/// <summary>
/// The dimensions already placed: pressing one by its value or its line selects it, and dragging
/// moves it as the CAD Converter does, measuring the same geometry. Only while no pick is in
/// progress, so a pick's clicks always reach the geometry.
/// </summary>
public sealed partial class DimensionTool
{
    public const string PlacedHint = "drag the dimension to move it, or click it and press Delete";
    public const string DragHint = "release to place the dimension";

    private readonly List<PlacedDimension> placed = new();
    private DragState drag;

    /// <summary>What a dimension measures: a distance, or a circle or arc.</summary>
    private readonly record struct Measured(LinearMeasurement Distance, Entity Curve);

    private readonly record struct PlacedDimension(Measured Measured, DimensionLayout Layout);

    /// <summary>
    /// The drag of the selected dimension: where it was pressed, how far its anchor lay from
    /// there, so it does not jump to the pointer, and what Escape restores.
    /// </summary>
    private sealed record DragState(Vector Pressed, Vector Grab, PlacedDimension Original);

    /// <summary>The dimensions placed since the tool started, oldest first.</summary>
    public IReadOnlyList<DimensionLayout> Placed => placed.Select(p => p.Layout).ToList();

    /// <summary>The index in <see cref="Placed"/> of the selected dimension, or null.</summary>
    public int? SelectedPlaced { get; private set; }

    /// <summary>The index in <see cref="Placed"/> of the one under the pointer, or null.</summary>
    public int? HoverPlaced { get; private set; }

    public bool IsDragging => drag != null;

    /// <summary>
    /// The drawn size of a value in pixels, set by the view that draws it. Without it a dimension
    /// is picked by its line only.
    /// </summary>
    public Func<string, (double Width, double Height)> MeasureLabel { get; set; }

    /// <summary>Whether the dimension at <paramref name="index"/> is drawn highlighted.</summary>
    public bool IsHighlighted(int index) => index == SelectedPlaced || index == HoverPlaced;

    /// <summary>Removes the last placed dimension (Ctrl+Z inside the tool).</summary>
    /// <returns>Whether there was one to remove.</returns>
    public bool TryUndoStep()
    {
        if (placed.Count == 0)
            return false;
        RemovePlaced(placed.Count - 1);
        return true;
    }

    /// <summary>Removes the selected dimension (the Delete key).</summary>
    /// <returns>Whether one was selected.</returns>
    public bool DeleteSelected()
    {
        if (SelectedPlaced is not { } index)
            return false;
        RemovePlaced(index);
        return true;
    }

    private void RemovePlaced(int index)
    {
        EndDrag();
        placed.RemoveAt(index);
        SelectedPlaced = null;
        HoverPlaced = null;
        Changed();
    }

    private void ClearPlaced()
    {
        EndDrag();
        placed.Clear();
        SelectedPlaced = null;
        HoverPlaced = null;
    }

    private void AddPlaced(Measured measured, Vector world) =>
        placed.Add(new PlacedDimension(measured, LayoutAt(measured, world)));

    private DimensionLayout LayoutAt(Measured measured, Vector world) =>
        measured.Curve != null
            ? RadialAt(measured.Curve, world)
            : DimensionBuilder.Aligned(measured.Distance, world);

    /// <summary>
    /// Selects the placed dimension under the pointer, or none, and starts dragging it.
    /// </summary>
    private bool BeginDrag(Vector world)
    {
        SelectedPlaced = HoverPlaced;
        if (SelectedPlaced is not { } index)
            return false;
        var original = placed[index];
        drag = new DragState(world, Anchor(original.Layout) - world, original);
        return true;
    }

    // The point LayoutAt puts at the pointer: a radial leader's end, or the value.
    private static Vector Anchor(DimensionLayout layout) =>
        layout.IsRadial ? layout.LineEnd : layout.LabelPoint;

    private void DragTo(Vector world)
    {
        // A click that does not move the pointer only selects.
        if (SelectedPlaced is not { } index || world.Equals(drag.Pressed))
            return;
        var measured = drag.Original.Measured;
        placed[index] = new PlacedDimension(measured, LayoutAt(measured, world + drag.Grab));
    }

    private void EndDrag() => drag = null;

    private void CancelDrag()
    {
        if (IsDragging && SelectedPlaced is { } index)
            placed[index] = drag.Original;
        EndDrag();
    }

    /// <summary>
    /// The placed dimension at the pointer: the topmost value, else the nearest dimension line,
    /// unless <paramref name="under"/> (the geometry there) is nearer than the line.
    /// </summary>
    private int? PlacedAt(ToolPointer pointer, Entity under)
    {
        for (var i = placed.Count - 1; i >= 0; i--)
        {
            if (IsOnLabel(placed[i].Layout, pointer.Screen))
                return i;
        }

        var nearest = (int?)null;
        var best = under == null ? Pixels(HitPixels) : DistanceTo(under, pointer.World);
        for (var i = 0; i < placed.Count; i++)
        {
            var layout = placed[i].Layout;
            var distance = DistanceTo(DrawnLine(layout), pointer.World);
            if (distance > best)
                continue;
            best = distance;
            nearest = i;
        }
        return nearest;
    }

    // The leader, or the dimension line with its run out to a value outside.
    private Line DrawnLine(DimensionLayout layout)
    {
        if (layout.IsRadial)
            return new Line(layout.LineStart, layout.LineEnd);
        var width = MeasureLabel?.Invoke(layout.DisplayText).Width ?? 0;
        var drawing = DimensionGeometry.Linear(layout, Host.View.WorldToScreen, width);
        return new Line(Host.View.ScreenToWorld(drawing.LineFrom),
            Host.View.ScreenToWorld(drawing.LineTo));
    }

    private bool IsOnLabel(DimensionLayout layout, ScreenPoint point)
    {
        if (MeasureLabel == null)
            return false;
        var (width, height) = MeasureLabel(layout.DisplayText);
        return DimensionGeometry.LabelContains(layout, Host.View.WorldToScreen, width, height,
            point);
    }

    private static double DistanceTo(Entity entity, Vector point) =>
        entity.ClosestPointTo(point).DistanceTo(point);
}
