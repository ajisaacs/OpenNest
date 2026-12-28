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
/// Extract Part on a full drawing: a 34 x 22 sheet with a double border, a 9 x 2 title cell,
/// a dimensioned 12 x 8 plate with a hole and a dimensioned 12 x 0.25 edge view of it.
/// </summary>
public class CadConverterExtractTests
{
    private static readonly Box PlateOutline = new(4, 10, 12, 8);
    private static readonly Box BareOutline = new(0, 0, 12, 8);
    private static readonly Box EdgeOutline = new(4, 6, 12, 0.25);

    [Fact]
    public void FullDrawing_OffersExtractPart() => ArchUnitsTests.RunSta(() =>
        WithDrawing(Sheet(), SheetDimensions(), (form, item) =>
        {
            Assert.True(form.CanExtract);
            Assert.True(Button(form, "btnExtract").Visible);
            Assert.False(Button(form, "btnKeepPart").Visible);
            Assert.False(Button(form, "btnCancelExtract").Visible);
            Assert.Equal(3, form.CurrentViews!.Views.Count);
            Assert.Equal(2, form.CurrentViews.Frames.Count);
            Assert.Equal(96, form.CurrentViews.Proposed!.Area, 6);
        }));

    [Fact]
    public void Fixes_KeepTheirPlaces_WhicheverIsFoundFirst() => ArchUnitsTests.RunSta(() =>
        WithDrawing(Sheet(), SheetDimensions(), (form, item) =>
        {
            PumpUntil(() => Field<Button>(form, "btnSeparate").Visible, "the parts search");

            string[] inOrder =
                ["extractGroup", "separateGroup", "fixDivider", "btnDimension", "btnHoleTable", "btnTools"];
            var places = inOrder.Select(name => Field<Control>(form, name).Left).ToList();
            Assert.Equal(places.Order(), places);
            Assert.Equal(places.Count, places.Distinct().Count());

            // A preview leaves one decision on the bar.
            Assert.True(form.BeginExtract());
            Assert.False(Field<Control>(form, "separateGroup").Visible);
            Assert.True(form.BeginSeparate());
            Assert.False(form.IsExtracting);
            Assert.False(Field<Control>(form, "extractGroup").Visible);
        }));

    [Fact]
    public void PlateWithNoHoles_IsOffered_WhenTheBorderHasATitleBlock() =>
        ArchUnitsTests.RunSta(() =>
            WithDrawing(SolidPlateSheet(), PlateDimensions(PlateOutline), (form, item) =>
            {
                // Nothing but the title block's text tells this border from a plate.
                Assert.False(form.CanExtract);

                item.Texts = TitleBlockTexts();
                form.RefreshExtractable(item);
                WaitForViews(form);

                Assert.True(form.CanExtract);
                Assert.Equal(96, form.CurrentViews!.Proposed!.Area, 6);
            }));

    [Fact]
    public void BendNotesInACorner_AreNotATitleBlock() => ArchUnitsTests.RunSta(() =>
        WithDrawing(SolidPlateSheet(), PlateDimensions(PlateOutline), (form, item) =>
        {
            item.Texts = TitleBlockTexts();
            item.Bends = item.Texts
                .Select(text => new Bend
                {
                    StartPoint = text.Position,
                    EndPoint = text.Position + new Vector(1, 0),
                    NoteText = text.Value,
                    SourceNoteHandle = text.SourceHandle,
                })
                .ToList();
            form.RefreshExtractable(item);
            WaitForViews(form);

            Assert.False(form.CanExtract);
        }));

    [Fact]
    public void BareDimensionedPlate_OffersNothing() => ArchUnitsTests.RunSta(() =>
        WithDrawing(PlateWithHole(BareOutline), PlateDimensions(BareOutline), (form, item) =>
        {
            Assert.NotNull(form.CurrentViews!.Proposed);
            Assert.False(form.CanExtract);
            Assert.False(Button(form, "btnExtract").Visible);
            Assert.False(form.BeginExtract());
        }));

    [Fact]
    public void Preview_ColorsThePart_AndChangesNothing() => ArchUnitsTests.RunSta(() =>
        WithDrawing(Sheet(), SheetDimensions(), (form, item) =>
        {
            var entities = item.Entities.ToList();
            var view = Field<EntityView>(form, "entityView1");

            Assert.True(form.BeginExtract());

            Assert.Empty(item.ExcludedEntityIds);
            Assert.Equal(entities, item.Entities);
            Assert.All(entities, e => Assert.True(e.IsVisible));
            var shown = view.PartPreview!;
            Assert.All(entities, e => Assert.Equal(
                In(PlateOutline, e) ? HoleTableForm.ColorFor(0) : System.Drawing.Color.LightGray,
                shown.Colors[e.Id]));
            var label = Assert.Single(shown.Labels);
            Assert.Equal("Part", label.Name);
            Assert.Equal(new Vector(10, 18), label.Anchor);
            Assert.False(Button(form, "btnExtract").Visible);
            Assert.True(Button(form, "btnKeepPart").Visible);
            Assert.True(Button(form, "btnCancelExtract").Visible);
        }));

    [Fact]
    public void KeepPart_ExcludesEverythingOutsideThePlate() => ArchUnitsTests.RunSta(() =>
        WithDrawing(Sheet(), SheetDimensions(), (form, item) =>
        {
            var count = item.Entities.Count;
            Assert.True(form.BeginExtract());

            Assert.True(form.KeepPart());

            Assert.Equal(IdsOutside(PlateOutline, item), item.ExcludedEntityIds);
            Assert.Equal(count, item.Entities.Count);
            var kept = item.Entities.Where(e => e.IsVisible).ToList();
            Assert.Equal(5, kept.Count);
            Assert.Single(kept.OfType<Circle>());
            Assert.Null(Field<EntityView>(form, "entityView1").PartPreview);

            WaitForViews(form);
            Assert.False(form.IsExtracting);
            Assert.False(form.CanExtract);
            Assert.False(Button(form, "btnExtract").Visible);
            Assert.False(Button(form, "btnKeepPart").Visible);
        }));

    [Fact]
    public void KeepPart_LeavesAloneWhatIsAlreadyHidden() => ArchUnitsTests.RunSta(() =>
        WithDrawing(Sheet(), SheetDimensions(), (form, item) =>
        {
            // As a layer filter hides it: not shown, so not Keep Part's to exclude.
            var hidden = item.Entities.OfType<Line>()
                .First(l => !In(PlateOutline, l) && !In(EdgeOutline, l));
            hidden.IsVisible = false;
            Assert.True(form.BeginExtract());

            Assert.True(form.KeepPart());

            Assert.DoesNotContain(hidden.Id, item.ExcludedEntityIds);
            Assert.NotEmpty(item.ExcludedEntityIds);
        }));

    [Fact]
    public void IncludingAgain_BringsBackWhatKeepPartExcluded() => ArchUnitsTests.RunSta(() =>
        WithDrawing(Sheet(), SheetDimensions(), (form, item) =>
        {
            Assert.True(form.BeginExtract());
            Assert.True(form.KeepPart());
            WaitForViews(form);
            var excluded = item.Entities.Where(e => item.ExcludedEntityIds.Contains(e.Id)).ToList();

            Invoke(form, "OnEntityActionRequested", form,
                new EntityActionEventArgs(EntityAction.Include, excluded));
            WaitForViews(form);

            Assert.Empty(item.ExcludedEntityIds);
            Assert.All(item.Entities, e => Assert.True(e.IsVisible));
            Assert.True(form.CanExtract);
            Assert.True(Button(form, "btnExtract").Visible);
        }));

    [Fact]
    public void PickingTheEdgeView_KeepsTheEdgeView() => ArchUnitsTests.RunSta(() =>
        WithDrawing(Sheet(), SheetDimensions(), (form, item) =>
        {
            var view = Field<EntityView>(form, "entityView1");
            var border = item.Entities.OfType<Line>()
                .First(l => !In(PlateOutline, l) && !In(EdgeOutline, l));
            var plateEdge = item.Entities.OfType<Line>().First(l => In(PlateOutline, l));
            var edgeLine = item.Entities.OfType<Line>().First(l => In(EdgeOutline, l));
            Assert.False(form.PickView(edgeLine));
            Assert.True(form.BeginExtract());

            // A border belongs to no view and the plate is already picked.
            Assert.False(form.PickView(border));
            Assert.False(form.PickView(plateEdge));
            Assert.True(form.PickView(edgeLine));

            Assert.Equal(3, form.PickedView!.Area, 6);
            Assert.Equal(HoleTableForm.ColorFor(0), view.PartPreview!.Colors[edgeLine.Id]);
            Assert.Equal(System.Drawing.Color.LightGray, view.PartPreview.Colors[plateEdge.Id]);
            Assert.Empty(item.ExcludedEntityIds);

            Assert.True(form.KeepPart());

            Assert.Equal(IdsOutside(EdgeOutline, item), item.ExcludedEntityIds);
            Assert.Equal(4, item.Entities.Count(e => e.IsVisible));
            WaitForViews(form);
            Assert.False(form.CanExtract);
        }));

    [Fact]
    public void Cancel_LeavesTheItemAsItWas() => ArchUnitsTests.RunSta(() =>
        WithDrawing(Sheet(), SheetDimensions(), (form, item) =>
        {
            var entities = item.Entities.ToList();
            Assert.True(form.BeginExtract());
            Assert.True(form.PickView(item.Entities.OfType<Line>().First(l => In(EdgeOutline, l))));

            form.CancelExtract();

            Assert.Empty(item.ExcludedEntityIds);
            Assert.Equal(entities, item.Entities);
            Assert.All(entities, e => Assert.True(e.IsVisible));
            Assert.Null(Field<EntityView>(form, "entityView1").PartPreview);
            Assert.False(form.IsExtracting);
            Assert.False(form.KeepPart());
            Assert.True(form.CanExtract);
            Assert.True(Button(form, "btnExtract").Visible);
            Assert.False(Button(form, "btnKeepPart").Visible);
        }));

    private static void WithDrawing(
        List<Entity> entities,
        List<SourceDimension> dimensions,
        Action<CadConverterForm, FileListItem> test)
    {
        using var form = new CadConverterForm();
        Show(form);
        form.LoadDrawings([Part(entities)]);
        var item = Field<FileListControl>(form, "fileList").SelectedItem!;
        item.DimensionFindings = DimensionCheck.Run(dimensions, item.Entities);
        form.RefreshExtractable(item);
        WaitForViews(form);
        test(form, item);
        form.Close();
    }

    // Loading an item posts a filter change that restarts the search; wait until the latest
    // search has finished and no newer one has started.
    private static void WaitForViews(CadConverterForm form)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            var search = form.ViewsSearch;
            while (!search.IsCompleted && DateTime.UtcNow < deadline)
                Application.DoEvents();
            Application.DoEvents();
            if (search.IsCompleted && search == form.ViewsSearch)
                return;
        }
        Assert.Fail("The views search did not finish.");
    }

    private static List<Entity> Sheet()
    {
        var entities = new List<Entity>();
        entities.AddRange(Rectangle(new Box(0, 0, 34, 22)));
        entities.AddRange(Rectangle(new Box(0.5, 0.5, 33, 21)));
        entities.AddRange(Rectangle(new Box(24, 1, 9, 2)));
        entities.AddRange(PlateWithHole(PlateOutline));
        entities.AddRange(Rectangle(EdgeOutline));
        return OnLayer(entities);
    }

    private static List<Entity> SolidPlateSheet() =>
        OnLayer([
            .. Rectangle(new Box(0, 0, 34, 22)),
            .. Rectangle(new Box(24, 1, 9, 2)),
            .. Rectangle(PlateOutline),
        ]);

    private static List<CadText> TitleBlockTexts() =>
        Enumerable.Range(0, 5)
            .Select(i => new CadText
            {
                SourceHandle = (ulong)(i + 1),
                Position = new Vector(24 + i, 1.5),
                Value = "UP 90",
                Height = 0.125,
            })
            .ToList();

    private static List<Entity> PlateWithHole(Box plate)
    {
        var entities = Rectangle(plate);
        entities.Add(new Circle(plate.Center.X, plate.Center.Y, 1));
        return OnLayer(entities);
    }

    private static List<Entity> Rectangle(Box box) =>
    [
        new Line(box.Left, box.Bottom, box.Right, box.Bottom),
        new Line(box.Right, box.Bottom, box.Right, box.Top),
        new Line(box.Right, box.Top, box.Left, box.Top),
        new Line(box.Left, box.Top, box.Left, box.Bottom),
    ];

    private static List<Entity> OnLayer(List<Entity> entities)
    {
        var layer = new Layer("0") { IsVisible = true };
        foreach (var entity in entities)
            entity.Layer = layer;
        return entities;
    }

    private static List<SourceDimension> SheetDimensions() =>
        [.. PlateDimensions(PlateOutline), .. Measuring(EdgeOutline, "12.00", "0.25")];

    private static List<SourceDimension> PlateDimensions(Box plate) =>
        Measuring(plate, "12.00", "8.00");

    // A width along the bottom edge and a height up the right edge.
    private static List<SourceDimension> Measuring(Box box, string width, string height) =>
    [
        Linear(
            new Vector(box.Left, box.Bottom), new Vector(box.Right, box.Bottom), 0, width),
        Linear(
            new Vector(box.Right, box.Bottom), new Vector(box.Right, box.Top),
            System.Math.PI / 2, height),
    ];

    private static SourceDimension Linear(
        Vector first, Vector second, double direction, string text) =>
        new()
        {
            Kind = SourceDimensionKind.Linear,
            First = first,
            Second = second,
            Direction = direction,
            Text = text,
        };

    private static Drawing Part(List<Entity> entities) =>
        CadImporter.BuildDrawing(
            new CadImportResult { Entities = entities, Name = "1001-88R" },
            entities, new List<Bend>(), 1, null, null);

    private static HashSet<Guid> IdsOutside(Box view, FileListItem item) =>
        item.Entities.Where(e => !In(view, e)).Select(e => e.Id).ToHashSet();

    // Whether the entity lies within the box, edges included.
    private static bool In(Box box, Entity entity)
    {
        const double slack = 1e-6;
        var bounds = entity.BoundingBox;
        return bounds.Left >= box.Left - slack && bounds.Right <= box.Right + slack
            && bounds.Bottom >= box.Bottom - slack && bounds.Top <= box.Top + slack;
    }

    private static Button Button(CadConverterForm form, string name) =>
        Field<Button>(form, name);

    private static T Field<T>(object owner, string name) =>
        (T)typeof(CadConverterForm)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(owner)!;

    private static void Invoke(CadConverterForm form, string name, params object?[] args) =>
        typeof(CadConverterForm)
            .GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(form, args);
}
