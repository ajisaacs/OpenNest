using System.Reflection;
using System.Windows.Forms;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;
using CSMath;
using OpenNest.Bending;
using OpenNest.Controls;
using OpenNest.Dimensions;
using OpenNest.Forms;
using OpenNest.Geometry;
using OpenNest.IO;
using static OpenNest.WinForms.Tests.FormTesting;
using Circle = OpenNest.Geometry.Circle;
using Entity = OpenNest.Geometry.Entity;
using Layer = OpenNest.Geometry.Layer;
using Line = OpenNest.Geometry.Line;

namespace OpenNest.WinForms.Tests.Forms;

/// <summary>
/// Extract Part on a drawing whose part is a block insert: the drawing itself holds a 6 x 4
/// detail and a center line, the made-up block <c>PLATE</c> a dimensioned 12 x 8 plate with a
/// hole, and the block <c>TABLE</c> a 5 x 3 cell.
/// </summary>
public class CadConverterExtractBlockTests
{
    private static readonly Box PlateOutline = new(4, 8, 12, 8);
    private static readonly Box DetailOutline = new(22, 8, 6, 4);
    private static readonly Box TableOutline = new(22, 16, 5, 3);

    [Fact]
    public void BlockPart_IsProposed_AndNotYetInTheItem() => ArchUnitsTests.RunSta(() =>
        WithDrawing((form, item) =>
        {
            Assert.True(form.CanExtract);
            Assert.True(Button(form, "btnExtract").Visible);
            Assert.True(form.CurrentViews!.Proposed!.FromBlock);
            Assert.Equal(96, form.CurrentViews.Proposed.Area, 6);
            Assert.Equal(5, item.Entities.Count);
            Assert.Equal(item.Entities, View(form).Entities);
        }));

    [Fact]
    public void Preview_ShowsTheBlocks_AndChangesNothingInTheItem() => ArchUnitsTests.RunSta(() =>
        WithDrawing((form, item) =>
        {
            var own = item.Entities.ToList();
            var blocks = item.BlockParts.SelectMany(part => part.Entities).ToList();

            Assert.True(form.BeginExtract());

            Assert.Equal(own, item.Entities);
            Assert.Equal(2, item.BlockParts.Count);
            Assert.Equal(own.Concat(blocks), View(form).Entities);
            var shown = View(form).PartPreview!;
            Assert.All(blocks, e => Assert.Equal(
                In(PlateOutline, e) ? HoleTableForm.ColorFor(0) : System.Drawing.Color.LightGray,
                shown.Colors[e.Id]));
            Assert.All(own.Where(e => !In(PlateOutline, e)), e =>
                Assert.Equal(System.Drawing.Color.LightGray, shown.Colors[e.Id]));
        }));

    [Fact]
    public void Preview_ShowsBlockGeometryOnALayerTheFileTurnedOff() => ArchUnitsTests.RunSta(() =>
        WithDrawing((form, item) =>
        {
            var hole = item.BlockParts[0].Entities.OfType<Circle>().Single();
            hole.Layer = new Layer("HOLES") { IsVisible = false };
            hole.IsVisible = false;

            Assert.True(form.BeginExtract());

            Assert.True(hole.IsVisible);
            Assert.True(hole.Layer.IsVisible);
        }));

    [Fact]
    public void ReloadingTheViewInThePreview_KeepsTheBlocksShown() => ArchUnitsTests.RunSta(() =>
        WithDrawing((form, item) =>
        {
            var blocks = item.BlockParts.SelectMany(part => part.Entities).ToList();
            item.Bends.Add(new Bend
            {
                StartPoint = new Vector(24, 8),
                EndPoint = new Vector(24, 12),
            });
            Assert.True(form.BeginExtract());

            // Removing a bend loads the item's entities into the view again.
            typeof(CadConverterForm)
                .GetMethod("OnBendLineRemoved", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(form, [form, 0]);

            Assert.True(form.IsExtracting);
            Assert.Empty(item.Bends);
            Assert.All(blocks, entity => Assert.Contains(entity, View(form).Entities));
        }));

    [Fact]
    public void KeptBlock_SurvivesSimplifyingAgain() => ArchUnitsTests.RunSta(() =>
        WithDrawing((form, item) =>
        {
            // Once simplified, the item starts every Simplify from these.
            item.OriginalEntities = item.Entities.ToList();
            var plate = item.BlockParts[0].Entities.ToList();
            Assert.True(form.BeginExtract());

            Assert.True(form.KeepPart());

            Assert.All(plate, entity => Assert.Contains(entity, item.OriginalEntities));
        }));

    [Fact]
    public void Cancel_TakesTheBlocksOutOfTheView() => ArchUnitsTests.RunSta(() =>
        WithDrawing((form, item) =>
        {
            var own = item.Entities.ToList();
            Assert.True(form.BeginExtract());

            form.CancelExtract();

            Assert.Equal(own, item.Entities);
            Assert.Equal(own, View(form).Entities);
            Assert.Equal(2, item.BlockParts.Count);
            Assert.Empty(item.ExcludedEntityIds);
            Assert.True(form.CanExtract);
        }));

    [Fact]
    public void KeepPart_BringsInTheBlockKept_AndExcludesTheRest() => ArchUnitsTests.RunSta(() =>
        WithDrawing((form, item) =>
        {
            var own = item.Entities.ToList();
            var plate = item.BlockParts[0].Entities.ToList();
            var centerLine = own.OfType<Line>().Single(l => In(PlateOutline, l));
            Assert.True(form.BeginExtract());

            Assert.True(form.KeepPart());

            // The plate's block follows the drawing's own entities; the table's is dropped.
            Assert.Equal(own.Concat(plate), item.Entities);
            Assert.Equal(item.Entities, View(form).Entities);
            Assert.Empty(item.BlockParts);
            Assert.Equal(item.Entities.Count, item.EntityCount);
            Assert.Equal(
                own.Where(e => e != centerLine).Select(e => e.Id).ToHashSet(),
                item.ExcludedEntityIds);
            Assert.Equal(
                plate.Append(centerLine).ToHashSet(),
                item.Entities.Where(e => e.IsVisible).ToHashSet());

            WaitForViews(form);
            Assert.False(form.CanExtract);
            Assert.False(Button(form, "btnExtract").Visible);
        }));

    [Fact]
    public void KeepingAViewOfTheDrawing_DropsTheBlocks() => ArchUnitsTests.RunSta(() =>
        WithDrawing((form, item) =>
        {
            var own = item.Entities.ToList();
            Assert.True(form.BeginExtract());
            Assert.True(form.PickView(own.OfType<Line>().First(l => In(DetailOutline, l))));

            Assert.True(form.KeepPart());

            Assert.Equal(own, item.Entities);
            Assert.Equal(own, View(form).Entities);
            Assert.Empty(item.BlockParts);
            Assert.Equal(4, item.Entities.Count(e => e.IsVisible));
            WaitForViews(form);
            Assert.False(form.CanExtract);
        }));

    [Fact]
    public void KeepingTheWholeDrawing_StillDropsTheBlocks() => ArchUnitsTests.RunSta(() =>
        WithDrawing(Rectangle(DetailOutline), DetailDimensions(), (form, item) =>
        {
            // A bare part beside two blocks: nothing of the item lies outside it.
            Assert.True(form.CanExtract);
            Assert.True(form.BeginExtract());
            Assert.False(form.PickedView!.FromBlock);

            Assert.True(form.KeepPart());

            Assert.Empty(item.ExcludedEntityIds);
            Assert.Empty(item.BlockParts);
            Assert.Equal(4, item.Entities.Count);
            WaitForViews(form);
            Assert.False(form.CanExtract);
            Assert.False(Button(form, "btnExtract").Visible);
        }));

    [Fact]
    public void PlateOfTheDrawing_WithItsHoleInABlock_GetsTheHole() => ArchUnitsTests.RunSta(() =>
    {
        // Nothing is drawn outside the plate; the hole's block is all there is to bring in.
        var hole = OnLayer([new Circle(PlateOutline.Center.X, PlateOutline.Center.Y, 1)]);
        WithDrawing(
            Rectangle(PlateOutline),
            PlateDimensions(),
            [new BlockPart("HOLE", hole)],
            (form, item) =>
            {
                Assert.True(form.CanExtract);
                Assert.True(form.BeginExtract());
                Assert.False(form.PickedView!.FromBlock);

                Assert.True(form.KeepPart());

                Assert.Equal(hole[0], item.Entities.Last());
                Assert.Equal(5, item.Entities.Count(e => e.IsVisible));
                Assert.Empty(item.ExcludedEntityIds);
            });
    });

    [Fact]
    public void PickingAnotherBlock_KeepsThatBlock() => ArchUnitsTests.RunSta(() =>
        WithDrawing((form, item) =>
        {
            var table = item.BlockParts[1].Entities.ToList();
            Assert.False(form.PickView(table[0]));
            Assert.True(form.BeginExtract());

            Assert.True(form.PickView(table[0]));
            Assert.True(form.KeepPart());

            Assert.Equal(table.ToHashSet(), item.Entities.Where(e => e.IsVisible).ToHashSet());
            Assert.Equal(9, item.Entities.Count);
        }));

    [Fact]
    public void SwitchingItems_EndsThePreview_AndLeavesTheBlocksOut() => ArchUnitsTests.RunSta(() =>
        WithDrawing((form, item) =>
        {
            Assert.True(form.BeginExtract());

            form.RefreshExtractable(item);

            Assert.False(form.IsExtracting);
            Assert.Equal(item.Entities, View(form).Entities);
            Assert.Equal(2, item.BlockParts.Count);
        }));

    [Fact]
    public void FileDrawnOnlyInABlock_IsListed_AndItsBlockCanBeKept() => ArchUnitsTests.RunSta(() =>
    {
        var path = Path.Combine(Path.GetTempPath(), $"opennest-block-only-{Guid.NewGuid()}.dxf");
        try
        {
            DxfWriter.Write(path, BlockOnlyDocument(), false);
            using var form = new QuietForm();
            Show(form);

            form.AddFile(path);
            Application.DoEvents();
            WaitForViews(form);

            var item = Assert.Single(Field<FileListControl>(form, "fileList").Items);
            Assert.Empty(item.Entities);
            Assert.StartsWith(
                "The drawing has no closed outline of its own", Assert.Single(form.Warnings));
            Assert.True(form.CanExtract);
            Assert.True(form.BeginExtract());
            Assert.True(form.KeepPart());

            Assert.Equal(5, item.Entities.Count);
            Assert.All(item.Entities, e => Assert.True(e.IsVisible));
            Assert.Equal(12, item.Bounds.Length, 6);
            Assert.Equal("8 x 12", Field<Label>(form, "lblDimensions").Text);
            Assert.Equal("5 entities", Field<Label>(form, "lblEntityCount").Text);
            Assert.Empty(item.BlockParts);
            form.Close();
        }
        finally
        {
            File.Delete(path);
        }
    });

    // Model space holds nothing but one insert of a 12 x 8 plate with a hole.
    private static CadDocument BlockOnlyDocument()
    {
        var doc = new CadDocument();
        var block = new BlockRecord("PLATE");
        XYZ[] corners = [new(0, 0, 0), new(12, 0, 0), new(12, 8, 0), new(0, 8, 0)];
        for (var i = 0; i < corners.Length; i++)
            block.Entities.Add(
                new ACadSharp.Entities.Line(corners[i], corners[(i + 1) % corners.Length]));
        block.Entities.Add(
            new ACadSharp.Entities.Circle { Center = new XYZ(6, 4, 0), Radius = 1 });
        doc.BlockRecords.Add(block);
        doc.ModelSpace.Entities.Add(new Insert(block) { InsertPoint = new XYZ(4, 8, 0) });
        return doc;
    }

    private sealed class QuietForm : CadConverterForm
    {
        public List<string> Warnings { get; } = [];

        internal override void ReportImportWarnings(string file, IReadOnlyList<string> warnings) =>
            Warnings.AddRange(warnings);
    }

    private static void WithDrawing(Action<CadConverterForm, FileListItem> test) =>
        WithDrawing(Drawing(), PlateDimensions(), test);

    private static void WithDrawing(
        List<Entity> entities,
        List<SourceDimension> dimensions,
        Action<CadConverterForm, FileListItem> test) =>
        WithDrawing(
            entities,
            dimensions,
            [
                new BlockPart("PLATE", PlateWithHole()),
                new BlockPart("TABLE", Rectangle(TableOutline)),
            ],
            test);

    private static void WithDrawing(
        List<Entity> entities,
        List<SourceDimension> dimensions,
        List<BlockPart> blocks,
        Action<CadConverterForm, FileListItem> test)
    {
        using var form = new CadConverterForm();
        Show(form);
        form.LoadDrawings([Part(entities)]);
        var item = Field<FileListControl>(form, "fileList").SelectedItem!;
        item.DimensionFindings = DimensionCheck.Run(dimensions, item.Entities);
        item.BlockParts = blocks;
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

    // The detail and a center line across where the block puts the plate.
    private static List<Entity> Drawing()
    {
        var entities = Rectangle(DetailOutline);
        entities.Add(new Line(6, 12, 14, 12));
        return OnLayer(entities);
    }

    private static List<Entity> PlateWithHole()
    {
        var entities = Rectangle(PlateOutline);
        entities.Add(new Circle(PlateOutline.Center.X, PlateOutline.Center.Y, 1));
        return OnLayer(entities);
    }

    private static List<Entity> Rectangle(Box box) => OnLayer(
    [
        new Line(box.Left, box.Bottom, box.Right, box.Bottom),
        new Line(box.Right, box.Bottom, box.Right, box.Top),
        new Line(box.Right, box.Top, box.Left, box.Top),
        new Line(box.Left, box.Top, box.Left, box.Bottom),
    ]);

    private static List<Entity> OnLayer(List<Entity> entities)
    {
        var layer = new Layer("0") { IsVisible = true };
        foreach (var entity in entities)
        {
            entity.Layer = layer;
            entity.Id = Guid.NewGuid();
        }
        return entities;
    }

    private static List<SourceDimension> PlateDimensions() => [Width(PlateOutline, "12.00")];

    private static List<SourceDimension> DetailDimensions() => [Width(DetailOutline, "6.00")];

    private static SourceDimension Width(Box box, string text) =>
        new()
        {
            Kind = SourceDimensionKind.Linear,
            First = new Vector(box.Left, box.Bottom),
            Second = new Vector(box.Right, box.Bottom),
            Direction = 0,
            Text = text,
        };

    private static Drawing Part(List<Entity> entities) =>
        CadImporter.BuildDrawing(
            new CadImportResult { Entities = entities, Name = "1001-88R" },
            entities, new List<Bend>(), 1, null, null);

    // Whether the entity lies within the box, edges included.
    private static bool In(Box box, Entity entity)
    {
        const double slack = 1e-6;
        var bounds = entity.BoundingBox;
        return bounds.Left >= box.Left - slack && bounds.Right <= box.Right + slack
            && bounds.Bottom >= box.Bottom - slack && bounds.Top <= box.Top + slack;
    }

    private static EntityView View(CadConverterForm form) =>
        Field<EntityView>(form, "entityView1");

    private static Button Button(CadConverterForm form, string name) =>
        Field<Button>(form, name);

    private static T Field<T>(object owner, string name) =>
        (T)typeof(CadConverterForm)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(owner)!;
}
