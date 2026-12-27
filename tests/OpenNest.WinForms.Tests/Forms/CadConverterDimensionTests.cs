using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using OpenNest.Bending;
using OpenNest.Controls;
using OpenNest.Dimensions;
using OpenNest.Forms;
using OpenNest.Geometry;
using OpenNest.IO;
using static OpenNest.WinForms.Tests.FormTesting;

namespace OpenNest.WinForms.Tests.Forms;

/// <summary>
/// Drives the CAD Converter's overall dimensions through its real mouse handling: a 10 x 6 part
/// from (0, 0) to (10, 6).
/// </summary>
public class CadConverterDimensionTests
{
    [Fact]
    public void AddingOverallDimensions_DraggingMovesThem_RemoveDropsThem() => ArchUnitsTests.RunSta(() =>
    {
        using var form = new DimensionTestForm();
        Show(form);
        form.LoadDrawings([Part()]);
        var view = Field<EntityView>(form, "entityView1");
        var item = Field<FileListControl>(form, "fileList").SelectedItem!;

        Invoke(form, "OnAddDimensionsClicked", null, EventArgs.Empty);

        Assert.Equal(2, item.Dimensions.Count);
        Assert.Equal(new[] { 10.0, 6.0 }, view.DimensionLayouts.Select(l => l.Value));

        // Adding again changes nothing: each overall exists once.
        Invoke(form, "OnAddDimensionsClicked", null, EventArgs.Empty);
        Assert.Equal(2, item.Dimensions.Count);

        // Drag the horizontal dimension from below the part to above it.
        var press = view.PointWorldToControl(view.DimensionLayouts[0].MidPoint);
        var release = view.PointWorldToControl(new Vector(5, 8));
        Mouse(view, "OnMouseDown", press);
        Mouse(view, "OnMouseMove", release);
        Mouse(view, "OnMouseUp", release);
        Assert.InRange(item.Dimensions[0].Offset, 1.8, 2.2);
        Assert.InRange(view.DimensionLayouts[0].LineStart.Y, 7.8, 8.2);

        var drawing = Assert.Single(form.GetDrawings());
        Assert.Equal(item.Dimensions.Select(d => d.Offset), drawing.Dimensions.Select(d => d.Offset));

        Invoke(form, "OnDimensionRemoved", null, 0);
        Assert.Equal(DimensionKind.OverallVertical, Assert.Single(item.Dimensions).Kind);
        Assert.Single(view.DimensionLayouts);
        form.Close();
    });

    [Fact]
    public void ExcludingTheWidestEntity_RemeasuresTheDimension() => ArchUnitsTests.RunSta(() =>
    {
        var part = Part();
        var spike = new Line(10, 3, 14, 3) { Layer = part.SourceEntities![0].Layer };
        part.SourceEntities.Add(spike);

        using var form = new DimensionTestForm();
        Show(form);
        form.LoadDrawings([part]);
        var view = Field<EntityView>(form, "entityView1");

        Invoke(form, "OnAddDimensionsClicked", null, EventArgs.Empty);
        Assert.Equal(14, view.DimensionLayouts[0].Value, 9);

        Invoke(form, "OnEntityActionRequested", null,
            new EntityActionEventArgs(EntityAction.Exclude, [spike]));

        Assert.Equal(10, view.DimensionLayouts[0].Value, 9);
        form.Close();
    });

    [Fact]
    public void NothingToMeasure_ExplainsAndAddsNothing() => ArchUnitsTests.RunSta(() =>
    {
        var part = Part();
        foreach (var entity in part.SourceEntities!)
            part.SuppressedEntityIds.Add(entity.Id);

        using var form = new DimensionTestForm();
        Show(form);
        form.LoadDrawings([part]);

        Invoke(form, "OnAddDimensionsClicked", null, EventArgs.Empty);

        Assert.Single(form.Messages);
        Assert.Empty(Field<FileListControl>(form, "fileList").SelectedItem!.Dimensions);
        form.Close();
    });

    [Fact]
    public void ReopenedDrawing_ShowsItsDimensions_AndZoomFitsThem() => ArchUnitsTests.RunSta(() =>
    {
        var part = Part();
        part.Dimensions.Add(new DrawingDimension { Kind = DimensionKind.OverallHorizontal, Offset = -3 });

        using var form = new DimensionTestForm();
        Show(form);
        form.LoadDrawings([part]);

        var view = Field<EntityView>(form, "entityView1");
        var layout = Assert.Single(view.DimensionLayouts);
        Assert.True(layout.IsValid, layout.Error);
        Assert.Equal(10, layout.Value, 9);
        Assert.True(view.ClientRectangle.Contains(view.PointWorldToControl(layout.MidPoint)));

        var item = Field<FileListControl>(form, "fileList").SelectedItem!;
        item.Dimensions[0].Offset = -5;
        Assert.Equal(-3, part.Dimensions[0].Offset);
        form.Close();
    });

    [Fact]
    public void RadiusAndDiameter_FromTheEntityMenu_DragAroundTheHole_AndSurviveReopening() => ArchUnitsTests.RunSta(() =>
    {
        var part = Part();
        var hole = new Circle(5, 3, 1) { Layer = part.SourceEntities![0].Layer };
        part.SourceEntities.Add(hole);

        using var form = new DimensionTestForm();
        Show(form);
        form.LoadDrawings([part]);
        var view = Field<EntityView>(form, "entityView1");
        var item = Field<FileListControl>(form, "fileList").SelectedItem!;

        Invoke(form, "OnEntityActionRequested", null, new EntityActionEventArgs(EntityAction.AddRadiusDimension, [hole]));
        Invoke(form, "OnEntityActionRequested", null, new EntityActionEventArgs(EntityAction.AddDiameterDimension, [hole]));
        // Each kind exists once per curve.
        Invoke(form, "OnEntityActionRequested", null, new EntityActionEventArgs(EntityAction.AddRadiusDimension, [hole]));

        Assert.Equal(new[] { DimensionKind.Radius, DimensionKind.Diameter }, item.Dimensions.Select(d => d.Kind));
        Assert.Equal(new[] { 1.0, 2.0 }, view.DimensionLayouts.Select(l => l.Value));

        // Drag the radius label to straight left of the hole, 2 past its edge.
        var press = view.PointWorldToControl(view.DimensionLayouts[0].LineEnd);
        var release = view.PointWorldToControl(new Vector(2, 3));
        Mouse(view, "OnMouseDown", press);
        Mouse(view, "OnMouseMove", release);
        Mouse(view, "OnMouseUp", release);
        Assert.InRange(item.Dimensions[0].Offset, 1.9, 2.1);
        Assert.InRange(view.DimensionLayouts[0].ArrowPoint.X, 3.99, 4.01);

        var saved = Assert.Single(form.GetDrawings());
        Assert.All(saved.Dimensions, d => Assert.Equal(hole.Id, d.EntityId));
        form.Close();

        // Reopened, both still measure the hole; excluded, they are listed as not shown.
        using var reopened = new DimensionTestForm();
        Show(reopened);
        reopened.LoadDrawings([saved]);
        var reopenedView = Field<EntityView>(reopened, "entityView1");
        Assert.Equal(new[] { 1.0, 2.0 }, reopenedView.DimensionLayouts.Select(l => l.Value));

        var reopenedHole = Field<FileListControl>(reopened, "fileList").SelectedItem!.Entities.Single(e => e.Id == hole.Id);
        Invoke(reopened, "OnEntityActionRequested", null, new EntityActionEventArgs(EntityAction.Exclude, [reopenedHole]));
        Assert.All(reopenedView.DimensionLayouts, l => Assert.False(l.IsValid));
        reopened.Close();
    });

    [Fact]
    public void DraggingARadiusByItsValue_KeepsTheValueUnderThePointer() => ArchUnitsTests.RunSta(() =>
    {
        var part = Part();
        var hole = new Circle(5, 3, 1) { Layer = part.SourceEntities![0].Layer };
        part.SourceEntities.Add(hole);

        using var form = new DimensionTestForm();
        Show(form);
        form.LoadDrawings([part]);
        var view = Field<EntityView>(form, "entityView1");
        var item = Field<FileListControl>(form, "fileList").SelectedItem!;
        Invoke(form, "OnEntityActionRequested", null, new EntityActionEventArgs(EntityAction.AddRadiusDimension, [hole]));

        // A press just past the value is empty space: it grabs nothing.
        var label = LabelInControl(view, 0);
        var outside = new Point((int)label.Right + 4, (int)(label.Top + label.Height / 2));
        Mouse(view, "OnMouseDown", outside);
        Assert.Null(typeof(EntityView).GetField("draggedDimension", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(view));
        Mouse(view, "OnMouseUp", outside);
        var before = item.Dimensions[0].Offset;

        // Grab the value 5 px right of its center and drag it to straight left of the hole.
        var grip = new Point((int)(label.Left + label.Width / 2) + 5, (int)(label.Top + label.Height / 2));
        var release = view.PointWorldToControl(new Vector(1.5, 3));
        Mouse(view, "OnMouseDown", grip);
        Mouse(view, "OnMouseMove", release);
        Mouse(view, "OnMouseUp", release);

        var moved = LabelInControl(view, 0);
        Assert.InRange(moved.Left + moved.Width / 2 + 5 - release.X, -2, 2);
        Assert.InRange(moved.Top + moved.Height / 2 - release.Y, -2, 2);
        Assert.InRange(view.DimensionLayouts[0].ArrowPoint.X, 3.99, 4.01);
        Assert.NotEqual(before, item.Dimensions[0].Offset);
        form.Close();
    });

    // The dimension's value box in control coordinates, as the view draws it.
    private static RectangleF LabelInControl(EntityView view, int index)
    {
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var g = typeof(EntityView).GetMethod("MeasureGraphics", flags)!.Invoke(view, null);
        var box = (RectangleF)typeof(EntityView).GetMethod("DimensionLabelAt", flags)!
            .Invoke(view, [g, view.DimensionLayouts[index]])!;
        var corner = view.PointGraphToWorld(box.Location);
        var control = view.PointWorldToControl(corner);
        return new RectangleF(control.X, control.Y, box.Width, box.Height);
    }

    [Fact]
    public void DisplayOnlyCircle_ExplainsHowToDimensionIt() => ArchUnitsTests.RunSta(() =>
    {
        var part = Part();
        var hole = new Circle(5, 3, 1) { Layer = part.SourceEntities![0].Layer };
        part.SourceEntities.Add(hole);

        using var form = new DimensionTestForm();
        Show(form);
        form.LoadDrawings([part]);
        Invoke(form, "OnEntityActionRequested", null, new EntityActionEventArgs(EntityAction.Display, [hole]));

        Invoke(form, "OnEntityActionRequested", null, new EntityActionEventArgs(EntityAction.AddRadiusDimension, [hole]));

        Assert.Contains("Cut or Etch", Assert.Single(form.Messages));
        Assert.Empty(Field<FileListControl>(form, "fileList").SelectedItem!.Dimensions);
        form.Close();
    });

    [Fact]
    public void DimensionButton_ClicksAddDimensions_ThatDragDeleteAndSurviveReopening() => ArchUnitsTests.RunSta(() =>
    {
        var part = Part();
        var hole = new Circle(4, 3, 1) { Layer = part.SourceEntities![0].Layer };
        part.SourceEntities.Add(hole);

        using var form = new DimensionTestForm();
        Show(form);
        form.LoadDrawings([part]);
        var view = Field<EntityView>(form, "entityView1");
        var button = Field<CheckBox>(form, "btnDimension");
        var item = Field<FileListControl>(form, "fileList").SelectedItem!;
        button.Checked = true;
        Assert.True(view.IsDimensioning);

        Application.DoEvents(); // Loading a drawing queues its filters, which would drop a pick.

        // Left edge to the hole's center, then the bottom edge's length, then the diameter.
        Click(view, 0, 1.5);
        Click(view, 4, 3);
        Click(view, 2, 7);
        Click(view, 2, 0);
        Click(view, 5, -1);
        Click(view, 5, 3);
        Click(view, 7, 4.5);

        Assert.Equal(new[] { 4.0, 10.0, 2.0 }, view.DimensionLayouts.Select(l => System.Math.Round(l.Value, 9)));
        Assert.Equal(new[] { DimensionKind.Aligned, DimensionKind.Aligned, DimensionKind.Diameter },
            item.Dimensions.Select(d => d.Kind));
        Assert.Empty(view.SelectedEntities);

        // Dimensioning the same edge again moves its dimension.
        Click(view, 2, 0);
        Click(view, 5, -2);
        Assert.Equal(3, item.Dimensions.Count);
        Assert.InRange(view.DimensionLayouts[1].LineStart.Y, -2.1, -1.9);

        // Still in the mode, drag the length back up by its line.
        Mouse(view, "OnMouseDown", view.PointWorldToControl(new Vector(2, -2)));
        Mouse(view, "OnMouseMove", view.PointWorldToControl(new Vector(2, -1)));
        Mouse(view, "OnMouseUp", view.PointWorldToControl(new Vector(2, -1)));
        Assert.InRange(view.DimensionLayouts[1].LineStart.Y, -1.1, -0.9);
        Assert.Equal(1, view.SelectedDimensionIndex);

        Key(view, Keys.Delete);
        Assert.Equal(2, item.Dimensions.Count);
        Assert.Empty(item.ExcludedEntityIds);

        // The first Escape drops the pick, the second ends the mode.
        Click(view, 2, 0);
        Key(view, Keys.Escape);
        Assert.True(button.Checked);
        Key(view, Keys.Escape);
        Assert.False(button.Checked);
        Assert.False(view.IsDimensioning);

        var saved = Assert.Single(form.GetDrawings());
        form.Close();

        using var reopened = new DimensionTestForm();
        Show(reopened);
        reopened.LoadDrawings([saved]);
        Assert.Equal(new[] { 4.0, 2.0 }, Field<EntityView>(reopened, "entityView1").DimensionLayouts
            .Select(l => System.Math.Round(l.Value, 9)));
        reopened.Close();
    });

    [Fact]
    public void DimensionButton_AHoleThenAnEdge_MeasuresFromItsCenterOrTheSideClicked() => ArchUnitsTests.RunSta(() =>
    {
        var part = Part();
        part.SourceEntities!.Add(new Circle(4, 3, 1) { Layer = part.SourceEntities[0].Layer });
        using var form = new DimensionTestForm();
        Show(form);
        form.LoadDrawings([part]);
        var view = Field<EntityView>(form, "entityView1");
        Field<CheckBox>(form, "btnDimension").Checked = true;
        Application.DoEvents(); // Loading a drawing queues its filters, which would drop a pick.

        // Between the hole's sides, then right at its far side.
        Click(view, 4 + System.Math.Sqrt(0.5), 3 + System.Math.Sqrt(0.5));
        Click(view, 0, 1.5);
        Click(view, 2, 7);
        Click(view, 5, 3);
        Click(view, 0, 1.5);
        Click(view, 2, 8);

        Assert.Equal(new[] { 4.0, 5.0 }, view.DimensionLayouts.Select(l => System.Math.Round(l.Value, 9)));
        var stored = Field<FileListControl>(form, "fileList").SelectedItem!.Dimensions;
        Assert.All(stored, d => Assert.Equal(DimensionKind.Aligned, d.Kind));
        Assert.Equal(DimensionAnchor.Center, stored[0].Anchor);
        form.Close();
    });

    [Fact]
    public void DimensionButton_AndTheOtherPickModes_TurnEachOtherOff() => ArchUnitsTests.RunSta(() =>
    {
        using var form = new DimensionTestForm();
        Show(form);
        form.LoadDrawings([Part()]);
        var view = Field<EntityView>(form, "entityView1");
        var button = Field<CheckBox>(form, "btnDimension");

        button.Checked = true;
        Invoke(form, "OnAddBendLineClicked", null, EventArgs.Empty);
        Assert.False(button.Checked);
        Assert.False(view.IsDimensioning);
        Assert.True(view.IsPickingBendLine);

        button.Checked = true;
        Assert.True(view.IsDimensioning);
        Assert.False(view.IsPickingBendLine);
        form.Close();
    });

    [Fact]
    public void ANarrowWindow_WrapsTheBottomBar_SoEveryControlCanBeReached() => ArchUnitsTests.RunSta(() =>
    {
        using var form = new DimensionTestForm();
        Show(form);
        form.LoadDrawings([Part()]);
        Application.DoEvents();

        var bar = Field<FlowLayoutPanel>(form, "detailBar");
        Assert.All(bar.Controls.Cast<Control>().Where(c => c.Visible),
            c => Assert.True(bar.ClientRectangle.Contains(c.Bounds), $"{c.Name} {c.Bounds} in {bar.Size}"));
        form.Close();
    });

    private static void Click(EntityView view, double x, double y)
    {
        var at = view.PointWorldToControl(new Vector(x, y));
        Mouse(view, "OnMouseMove", at);
        Mouse(view, "OnMouseDown", at);
        Mouse(view, "OnMouseClick", at);
        Mouse(view, "OnMouseUp", at);
    }

    private static void Key(EntityView view, Keys key) =>
        typeof(Control).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(view, [new KeyEventArgs(key)]);

    private static Drawing Part()
    {
        var entities = new List<Entity>
        {
            new Line(0, 0, 10, 0), new Line(10, 0, 10, 6), new Line(10, 6, 0, 6), new Line(0, 6, 0, 0),
        };
        var layer = new Layer("0") { IsVisible = true };
        foreach (var e in entities)
            e.Layer = layer;
        return CadImporter.BuildDrawing(new CadImportResult { Entities = entities, Name = "dimensioned" }, entities,
            new List<Bend>(), 1, null, null);
    }

    private static T Field<T>(object owner, string name) =>
        TestReflection.Field<T>(owner.GetType().BaseType!, owner, name);

    private static void Invoke(CadConverterForm form, string name, params object?[] args) =>
        typeof(CadConverterForm).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form, args);

    private sealed class DimensionTestForm : CadConverterForm
    {
        public List<string> Messages { get; } = new();

        internal override void ShowDimensionMessage(string message) => Messages.Add(message);
    }
}
