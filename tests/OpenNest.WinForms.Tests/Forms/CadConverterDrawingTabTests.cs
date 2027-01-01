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
using Arc = OpenNest.Geometry.Arc;
using Circle = OpenNest.Geometry.Circle;
using Entity = OpenNest.Geometry.Entity;
using Layer = OpenNest.Geometry.Layer;
using Line = OpenNest.Geometry.Line;

namespace OpenNest.WinForms.Tests.Forms;

/// <summary>
/// The Drawing tab shows a file as it came in, and the Part tab the view picked on it. The sheet
/// is 34 x 22 with a double border, a 9 x 2 title cell, a 12 x 8 plate with a hole and a bend,
/// and a 12 x 0.25 edge view of it.
/// </summary>
public class CadConverterDrawingTabTests
{
    private static readonly Box Plate = new(4, 10, 12, 8);
    private static readonly Box Edge = new(4, 6, 12, 0.25);

    [Fact]
    public void AFullDrawing_OpensOnTheDrawing_WithThePartColored() => WithSheet((form, item) =>
    {
        Assert.Equal("Drawing", Tab(form));
        Assert.Equal(96, form.PickedView!.Area, 6);
        var colors = SourceView(form).PartPreview!.Colors;
        Assert.All(item.Source.Entities, e => Assert.Equal(
            In(Plate, e) ? HoleTableForm.ColorFor(0) : System.Drawing.Color.LightGray,
            colors[e.Id]));
        // Until one is picked, the part is the whole drawing.
        Assert.Equal(item.Source.Entities.Count, item.Entities.Count);
    });

    [Fact]
    public void TheTabs_RunDrawingPartProgram_AlongTheBottom() => WithSheet((form, _) =>
    {
        var tabs = Field<TabControl>(form, "viewTabs");
        Assert.Equal(["Drawing", "Part", "Program"], tabs.TabPages.Cast<TabPage>().Select(t => t.Text));
        Assert.Equal(TabAlignment.Bottom, tabs.Alignment);
    });

    [Fact]
    public void UseThisPart_PutsOnlyTheViewOnThePartTab() => WithSheet((form, item) =>
    {
        Field<Button>(form, "btnUsePart").PerformClick();

        Assert.Equal("Part", Tab(form));
        Assert.Equal(5, item.Entities.Count);
        Assert.All(item.Entities, e => Assert.True(In(Plate, e)));
        Assert.Equal(item.Entities, Field<EntityView>(form, "entityView1").Entities);
        Assert.Single(item.Bends);
        Assert.Equal(2, item.DimensionFindings.Findings.Count);
        var drawing = Assert.Single(form.GetDrawings());
        Assert.Equal(12, drawing.Program.BoundingBox().Length, 6);
    });

    [Fact]
    public void ClickingAnotherView_PicksIt() => WithSheet((form, item) =>
    {
        var border = item.Source.Entities.First(e => !In(Plate, e) && !In(Edge, e));
        Assert.False(form.PickView(border));
        Assert.True(form.PickView(item.Source.Entities.First(e => In(Edge, e))));
        Assert.True(form.UsePart());

        Assert.Equal(4, item.Entities.Count);
        Assert.Empty(item.Bends);
        Assert.Equal(0.25, item.Bounds.Width, 6);
    });

    [Fact]
    public void AFlatPattern_OpensOnThePart() => WithFile(
        Rectangle(Plate), [Across(Plate)], [], (form, item) =>
        {
            Assert.Equal("Part", Tab(form));
            Assert.Equal(4, item.Entities.Count);
        });

    [Fact]
    public void ADrawingFromANest_HasNoDrawingTab() => WithSheet((form, _) =>
    {
        var list = Field<FileListControl>(form, "fileList");
        var entities = Rectangle(Plate);
        form.LoadDrawings([CadImporter.BuildDrawing(
            new CadImportResult { Entities = entities, Name = "zz" }, entities, [], 1, null, null)]);

        list.ProcessArrowKey(Keys.Down);
        WaitForViews(form);
        Assert.Equal(["Part", "Program"], Tabs(form));
        Assert.Equal("Part", Tab(form));

        list.ProcessArrowKey(Keys.Up);
        WaitForViews(form);
        Assert.Equal(["Drawing", "Part", "Program"], Tabs(form));
        Assert.Equal("Drawing", Tab(form));
    });

    [Fact]
    public void APartDrawnToAScale_IsMadeFullSize_AndTheDrawingIsNot() => WithSheet(2, 2, (form, item) =>
    {
        Assert.True(form.UsePart());

        Assert.Equal((24.0, 16.0), (System.Math.Round(item.Bounds.Length, 6), System.Math.Round(item.Bounds.Width, 6)));
        Assert.Equal(0, item.DimensionFindings.Issues);
        Assert.Equal("Scaled 2x: drawing is 1:2", Field<Label>(form, "lblScaleNote").Text);
        Assert.StartsWith("scaled 2x", FileListControl.DetailText(item));
        Assert.False(item.IsPartEdited);
        Assert.Equal(12, item.Source.Entities.Where(e => In(Plate, e)).GetBoundingBox().Length, 6);

        // Back to the size it is drawn, which the check flags again.
        using var dialog = new ScaleDrawingForm(
            item.Bounds, item.DimensionFindings, Units.Inches, item.AppliedScale);
        var undo = dialog.Controls[0].Controls.OfType<RadioButton>()
            .Single(radio => radio.Text == "The size it is drawn in the file");
        Assert.False(undo.Checked);
        undo.Checked = true;
        form.TransformDrawing(Converters.DrawingTransform.Scale(dialog.Choice!.Factor, Vector.Zero));
        Assert.Equal(12, item.Bounds.Length, 6);
        Assert.Equal("", Field<Label>(form, "lblScaleNote").Text);
        Assert.Equal(1, item.DimensionFindings.Issues);
    });

    [Fact]
    public void AViewAtAnotherScale_DoesNotSetTheParts() => WithSheet(2, 4, (form, item) =>
    {
        Assert.Equal(1, item.AppliedScale);
        Assert.Equal(2, item.DimensionFindings.Scales.Count);

        Assert.True(form.UsePart());

        Assert.Equal(2, item.AppliedScale);
        Assert.Equal(0, item.DimensionFindings.Issues);
    });

    [Fact]
    public void NothingDoneToThePart_ChangesTheDrawing() => WithSheet(2, 2, (form, item) =>
    {
        var before = Snapshot(item.Source);
        // First with the whole drawing as the part, then with the view.
        for (var pass = 0; pass < 2; pass++)
        {
            form.TransformDrawing(Converters.DrawingTransform.Flip(item.Bounds.Center));
            item.Bends[0].Angle = 45;
            item.Entities[0].Offset(3, 3);
            item.Entities.ForEach(e => e.Layer.IsVisible = false);
            item.Entities.RemoveAt(1);
            Assert.Equal(before, Snapshot(item.Source));
            Assert.True(form.UsePart());
        }

        Assert.Equal(5, item.Entities.Count);
        Assert.False(item.IsFlipped);
        Assert.Equal(90, Assert.Single(item.Bends).Angle);
        Assert.All(item.Entities, e => Assert.True(e.IsVisible && e.Layer.IsVisible));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PickingAgain_AsksBeforeLosingChanges(bool answer) => WithSheet((form, item) =>
    {
        form.Answer = answer;
        Assert.True(form.UsePart());
        Assert.True(form.UsePart());
        Assert.Equal(0, form.Asked);

        form.TransformDrawing(Converters.DrawingTransform.Flip(item.Bounds.Center));
        Assert.Equal(answer, form.UsePart());

        Assert.Equal(1, form.Asked);
        Assert.Equal(!answer, item.IsFlipped);
    });

    [Fact]
    public void ABendChange_CountsAsAChange() => WithSheet((form, item) =>
    {
        Assert.True(form.UsePart());
        item.Bends[0].Angle = 45;
        Assert.True(item.IsPartEdited);
    });

    [Fact]
    public void APickedPart_StaysPicked_WhenItsFileIsShownAgain() => WithSheet((form, item) =>
    {
        Assert.True(form.PickView(item.Source.Entities.First(e => In(Edge, e))));
        Assert.True(form.UsePart());

        form.ShowDrawing(item);
        WaitForViews(form);

        Assert.Equal("Part", Tab(form));
        Assert.Equal(3, form.PickedView!.Area, 6);
    });

    [Fact]
    public void SeparatedParts_KeepTheirDrawing_AndOpenOnThePart() => WithFile(
        [.. Rectangle(Plate), .. Rectangle(Edge)], [Across(Plate)], [], (form, item) =>
        {
            Assert.Equal("Drawing", Tab(form));
            PumpUntil(() => form.CurrentBodies is { Count: 2 }, "the parts search");
            Assert.True(form.SeparateParts(null));
            WaitForViews(form);

            var parts = Field<FileListControl>(form, "fileList").Items;
            Assert.Equal(2, parts.Count);
            Assert.All(parts, part => Assert.Same(item.Source, part.Source));
            Assert.Equal("Part", Tab(form));
        });

    [Fact]
    public void APartInABlock_IsProposed_AndUsed() => WithFile(
        Rectangle(Edge), [Across(Plate)],
        [new BlockPart("PLATE", [.. Rectangle(Plate), Hole()]), new BlockPart("TABLE", Rectangle(new Box(22, 16, 5, 3)))],
        (form, item) =>
        {
            Assert.Equal("Drawing", Tab(form));
            Assert.True(form.PickedView!.FromBlock);
            Assert.Equal(13, SourceView(form).Entities.Count);
            Assert.Equal(4, item.Entities.Count);

            Assert.True(form.UsePart());

            Assert.Equal(5, item.Entities.Count);
            Assert.All(item.Entities, e => Assert.True(In(Plate, e)));
        });

    // Nothing says what size the plate is; its detail's dimension speaks for the detail.
    [Fact]
    public void AnUndimensionedPart_IsNotScaledByItsDetail() => WithFile(
        [.. Rectangle(Plate), .. Rectangle(new Box(22, 8, 2, 2))],
        [Across(new Box(22, 8, 2, 2), 0.5)], [], (form, item) =>
        {
            Assert.Equal(1, item.AppliedScale);
            Assert.Equal(1, item.DimensionFindings.Issues);

            Assert.True(form.PickView(item.Source.Entities.First(e => In(Plate, e)))
                || form.PickedView!.Area > 90);
            Assert.True(form.UsePart());
            Assert.Equal(1, item.AppliedScale);
            Assert.Equal(12, item.Bounds.Length, 6);
        });

    [Fact]
    public void AFlatPatternAtHalfSize_IsMadeFullSize_WhenItsFileIsAdded() => WithFile(
        [.. Rectangle(Plate), Hole()], [Across(Plate, 2)], [], (form, item) =>
        {
            Assert.Equal("Part", Tab(form));
            Assert.Equal(2, item.AppliedScale);
            Assert.Equal(24, item.Bounds.Length, 6);
            Assert.False(item.IsPartEdited);
        });

    // Import leaves the hole out, so the plate must not be taken for the whole drawing.
    [Fact]
    public void AHoleInABlock_IsOfferedWithItsPlate() => WithFile(
        Rectangle(Plate), [Across(Plate)], [new BlockPart("HOLE", [Hole()])], (form, item) =>
        {
            Assert.Equal("Drawing", Tab(form));
            Assert.Equal(4, item.Entities.Count);

            Assert.True(form.UsePart());
            Assert.Single(item.Entities.OfType<Circle>());
        });

    // The drawing and a block insert both draw the hole; cut twice, it would be ruined.
    [Fact]
    public void ABlockDrawnOverAHole_IsNotCutTwice() => WithFile(
        [.. Rectangle(Plate), Hole()], [Across(Plate)], [new BlockPart("MARK", [Hole()])],
        (form, item) =>
        {
            Assert.Equal("Part", Tab(form));

            Assert.True(form.UsePart());

            Assert.Single(item.Entities.OfType<Circle>());
            Assert.Equal(5, item.Entities.Count);
        });

    // A weld nut drawn on its hole is gray, and stays off the part.
    [Fact]
    public void ANutDrawnOnAHole_IsNotThePart() => WithFile(
        [.. Rectangle(Plate), Hole(), .. Rectangle(Edge)], [Across(Plate)],
        [
            new BlockPart("NUT",
            [
                .. Rectangle(new Box(Plate.Center.X - 2, Plate.Center.Y - 2, 4, 4)),
                .. OnLayer(new Circle(Plate.Center.X, Plate.Center.Y, 0.8)),
            ]),
        ],
        (form, item) =>
        {
            var colors = SourceView(form).PartPreview!.Colors;
            Assert.All(
                item.Source.Entities.TakeLast(5),
                e => Assert.Equal(System.Drawing.Color.LightGray, colors[e.Id]));
            Assert.StartsWith(
                "Hardware on its holes is gray and won't be cut.",
                Field<Label>(form, "lblPickHint").Text);

            Assert.True(form.UsePart());

            Assert.Equal(1, Assert.Single(item.Entities.OfType<Circle>()).Radius, 6);
            Assert.Equal(5, item.Entities.Count);
        });

    // The drawing marks the hole's place and the block cuts it: both are wanted.
    [Fact]
    public void AMarkUnderABlocksHole_DoesNotReplaceTheHole()
    {
        var mark = Hole();
        mark.Layer = new Layer("ETCH") { IsVisible = true };
        WithFile(
            [.. Rectangle(Plate), mark], [Across(Plate)], [new BlockPart("HOLE", [Hole()])],
            (form, item) =>
            {
                Assert.Equal("Drawing", Tab(form));

                Assert.True(form.UsePart());

                Assert.Equal(2, item.Entities.OfType<Circle>().Count());
                Assert.Single(
                    item.Entities.OfType<Circle>(), c => !SpecialLayers.IsMark(c.Layer));
            });
    }

    [Fact]
    public void AnOutlineAlsoInABlock_IsNotCutTwice() => WithFile(
        [.. Rectangle(Plate), .. Rectangle(Edge)], [Across(Plate)],
        [new BlockPart("PLATE", [.. Rectangle(Plate), Hole()])], (form, item) =>
        {
            Assert.True(form.UsePart());
            Assert.Equal(5, item.Entities.Count);
        });

    // Ordinates do not point at a view, but there is only one.
    [Fact]
    public void AHalfSizeFlatPattern_WithOnlyOrdinates_IsMadeFullSize() => WithFile(
        Rectangle(Plate),
        [
            new SourceDimension
            {
                Kind = SourceDimensionKind.Ordinate,
                First = new Vector(4, 10),
                Second = new Vector(16, 10),
                Scale = 2,
            },
        ],
        [], (_, item) => Assert.Equal(2, item.AppliedScale));

    [Fact]
    public void AChangeOfUnits_IsAskedAbout_BeforeThePartStartsOver() => WithSheet((form, item) =>
    {
        Assert.True(form.UsePart());
        form.TransformDrawing(Converters.DrawingTransform.ConvertUnits(1 / 25.4, Vector.Zero));
        form.Answer = false;

        Assert.False(form.UsePart());

        Assert.Equal(1, form.Asked);
        Assert.Equal(12 / 25.4, item.Bounds.Length, 6);
    });

    // The bend's middle, at (8, 14), is over the window.
    [Fact]
    public void ABendAcrossAWindow_StaysOnThePart() => WithFile(
        [.. Rectangle(Plate), .. Rectangle(new Box(7, 12, 2, 4)), .. Rectangle(Edge)],
        [Across(Plate)], [], (form, item) =>
        {
            Assert.True(form.UsePart());
            Assert.Single(item.Bends);
        });

    [Fact]
    public void ABendAcrossANotch_StaysOnThePart() => WithFile(
        [
            .. OnLayer(
                new Line(4, 10, 16, 10), new Line(16, 10, 16, 18), new Line(16, 18, 4, 18),
                new Line(4, 18, 4, 16), new Line(4, 16, 9, 16), new Line(9, 16, 9, 12),
                new Line(9, 12, 4, 12), new Line(4, 12, 4, 10)),
            .. Rectangle(Edge),
        ],
        [Across(Plate)], [], (form, item) =>
        {
            Assert.False(DrawingViews.Holds(form.PickedView!, new Vector(8, 14)));
            Assert.True(form.UsePart());
            Assert.Single(item.Bends);
        });

    // As CAD often draws it: a little past both edges, with its middle over the notch.
    [Fact]
    public void ABendPastBothEdges_AcrossANotch_StaysOnThePart() => WithFile(
        [
            .. OnLayer(
                new Line(4, 10.1, 16, 10.1), new Line(16, 10.1, 16, 17.9),
                new Line(16, 17.9, 4, 17.9), new Line(4, 17.9, 4, 16), new Line(4, 16, 9, 16),
                new Line(9, 16, 9, 12), new Line(9, 12, 4, 12), new Line(4, 12, 4, 10.1)),
            .. Rectangle(Edge),
        ],
        [Across(new Box(4, 10.1, 12, 7.8))], [], (form, item) =>
        {
            Assert.All(
                new[] { 10.0, 14, 18 },
                y => Assert.False(DrawingViews.Holds(form.PickedView!, new Vector(8, y))));
            Assert.True(form.UsePart());
            Assert.Single(item.Bends);
        });

    // The file's bend ends on this view's top edge, and lies on the view above it.
    [Fact]
    public void ANeighborsBendEndingOnThePart_IsNotThePart() => WithFile(
        [.. Rectangle(new Box(4, 4, 12, 6)), .. Rectangle(new Box(5, 10, 8, 8))],
        [Across(new Box(4, 4, 12, 6))], [], (form, item) =>
        {
            form.PickView(item.Source.Entities[0]);
            Assert.True(form.UsePart());
            Assert.Equal(12, item.Bounds.Length, 6);
            Assert.Empty(item.Bends);
        });

    [Fact]
    public void ABendOnAnotherLine_CountsAsAChange() => WithSheet((form, item) =>
    {
        Assert.True(form.UsePart());
        item.Bends[0].StartPoint += new Vector(1, 0);
        Assert.True(item.IsPartEdited);
    });

    [Fact]
    public void AFile_IsSearchedOnce() => WithSheet((_, item) =>
    {
        var source = new DrawingSource(item, []);
        var found = new DrawingViews[8];
        Parallel.For(0, found.Length, i => found[i] = source.FindViews());
        Assert.All(found, views => Assert.Same(found[0], views));
    });

    [Fact]
    public void AFileDrawnOnlyInABlock_IsListed_AndItsBlockCanBeUsed() => ArchUnitsTests.RunSta(() =>
    {
        var path = Path.Combine(Path.GetTempPath(), $"opennest-block-only-{Guid.NewGuid()}.dxf");
        try
        {
            DxfWriter.Write(path, BlockOnlyDocument(), false);
            using var form = new QuietForm();
            Show(form);
            form.AddFile(path);
            WaitForViews(form);

            var item = Assert.Single(Field<FileListControl>(form, "fileList").Items);
            Assert.Empty(item.Entities);
            Assert.StartsWith(
                "The drawing has no closed outline of its own", Assert.Single(form.Warnings));
            Assert.True(form.UsePart());

            Assert.Equal(5, item.Entities.Count);
            Assert.Equal("8 x 12", Field<Label>(form, "lblDimensions").Text);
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
        public bool Answer { get; set; } = true;

        public int Asked { get; private set; }

        public List<string> Warnings { get; } = [];

        public string? Notice { get; private set; }

        internal override void ReportCornerNotice(string message) => Notice = message;

        internal override bool ConfirmNewPart(string message)
        {
            Asked++;
            return Answer;
        }

        internal override bool AskBendSettings(BendLineDialog dialog) => true;

        internal override void ReportImportWarnings(string file, IReadOnlyList<string> warnings) =>
            Warnings.AddRange(warnings);
    }

    // The sheet with a fold line across the plate, one inside it that touches nothing, and a slot.
    private static void WithInsideLines(Action<QuietForm, FileListItem, Entity[]> test)
    {
        var lines = OnLayer(new Line(13, 10, 13, 18), new Line(6, 12, 7, 13));
        foreach (var line in lines)
            line.Layer = new Layer("HIDDEN") { IsVisible = true };
        WithFile(
            [
                .. Rectangle(new Box(0, 0, 34, 22)), .. Rectangle(new Box(24, 1, 9, 2)),
                .. Rectangle(Plate), .. Rectangle(new Box(5, 15, 2, 1)), .. lines,
                .. Rectangle(Edge),
            ],
            [Across(Plate), Up(Plate, 1)],
            [],
            (form, item) => test(form, item, [.. lines]));
    }

    [Fact]
    public void OpenLinesInside_AreGray_AndNotCut() => WithInsideLines((form, item, lines) =>
    {
        var colors = SourceView(form).PartPreview!.Colors;
        Assert.All(lines, line => Assert.Equal(System.Drawing.Color.LightGray, colors[line.Id]));
        Assert.StartsWith(
            "2 open lines inside are gray and won't be cut. ",
            Field<Label>(form, "lblPickHint").Text);

        Assert.True(form.UsePart());
        Application.DoEvents();

        Assert.Equal(10, item.Entities.Count);
        Assert.Equal(lines.Select(line => line.Id).ToHashSet(), item.ExcludedEntityIds);
        Assert.Equal("2 open lines left out", Field<Label>(form, "lblLeftOut").Text);
        Assert.False(item.IsPartEdited);
        var drawing = Assert.Single(form.GetDrawings());
        Assert.Equal(item.ExcludedEntityIds, drawing.SuppressedEntityIds);
        Assert.Empty(OutlineGaps.Find(drawing, Units.Inches));
        Assert.Equal(94, drawing.Area, 6);
    });

    [Fact]
    public void ALineLeftOut_CanBeIncluded() => WithInsideLines((form, item, lines) =>
    {
        Assert.True(form.UsePart());
        Application.DoEvents();
        var line = item.Entities.Single(entity => entity.Id == lines[1].Id);

        typeof(CadConverterForm)
            .GetMethod("OnEntityActionRequested", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(form, [form, new EntityActionEventArgs(EntityAction.Include, [line])]);

        Assert.True(line.IsVisible);
        Assert.Equal("1 open line left out", Field<Label>(form, "lblLeftOut").Text);
        Assert.True(item.IsPartEdited);
        Assert.Single(OutlineGaps.Find(Assert.Single(form.GetDrawings()), Units.Inches));
    });

    // A bend line import did not know is among the lines left out, drawn gray.
    [Fact]
    public void ALineLeftOut_CanBeMadeABendLine() => WithInsideLines((form, item, lines) =>
    {
        Assert.True(form.UsePart());
        Application.DoEvents();
        var line = Assert.IsType<Line>(item.Entities.Single(entity => entity.Id == lines[0].Id));
        var bends = item.Bends.Count;
        var view = Field<EntityView>(form, "entityView1");
        view.IsPickingBendLine = true;

        Click(view, line.MidPoint);

        Assert.Equal(bends + 1, item.Bends.Count);
        Assert.Same(line, item.Bends[^1].SourceEntity);
        Assert.False(line.IsVisible);
        Assert.Equal("1 open line left out", Field<Label>(form, "lblLeftOut").Text);
        Assert.Empty(OutlineGaps.Find(Assert.Single(form.GetDrawings()), Units.Inches));

        // It is a bend already, so it is not offered again.
        view.IsPickingBendLine = true;
        Click(view, line.MidPoint);
        Assert.Equal(bends + 1, item.Bends.Count);

        // Removing the bend leaves the line out of the cut, as before.
        typeof(CadConverterForm)
            .GetMethod("OnBendLineRemoved", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(form, [form, bends]);
        Assert.False(line.IsVisible);
        Assert.Equal("2 open lines left out", Field<Label>(form, "lblLeftOut").Text);
        Assert.Empty(OutlineGaps.Find(Assert.Single(form.GetDrawings()), Units.Inches));
    });

    private static void Click(EntityView view, Vector at)
    {
        var point = System.Drawing.Point.Round(view.PointWorldToControl(at));
        typeof(EntityView)
            .GetMethod("OnMouseClick", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(view, [new MouseEventArgs(MouseButtons.Left, 1, point.X, point.Y, 0)]);
    }

    // All that is on their layer is left out, which must not hide the layer and them with it.
    [Fact]
    public void LinesLeftOut_StayInSight() => WithInsideLines((form, item, _) =>
    {
        Assert.True(form.UsePart());
        Application.DoEvents();
        var entities = Rectangle(Plate);
        var other = new CadImportResult { Entities = entities, Name = "zz" };
        form.LoadDrawings([CadImporter.BuildDrawing(other, entities, [], 1, null, null)]);
        var list = Field<FileListControl>(form, "fileList");
        list.ProcessArrowKey(Keys.Down);
        WaitForViews(form);
        Assert.Equal("", Field<Label>(form, "lblLeftOut").Text);
        list.ProcessArrowKey(Keys.Up);
        WaitForViews(form);

        Assert.All(
            item.Entities.Where(entity => item.LeftOutIds.Contains(entity.Id)),
            entity => Assert.Equal((true, false), (entity.Layer.IsVisible, entity.IsVisible)));
        Assert.Equal("2 open lines left out", Field<Label>(form, "lblLeftOut").Text);
        Assert.False(item.IsPartEdited);
    });

    // The bend's own line is hidden, but not excluded.
    [Fact]
    public void LinesLeftOut_StayInSight_BesideABendLine() => WithInsideLines((form, item, _) =>
    {
        Assert.True(form.UsePart());
        var bendLine = OnLayer(new Line(8, 10, 8, 18))[0];
        bendLine.Layer = new Layer("HIDDEN") { IsVisible = true };
        item.Entities.Add(bendLine);
        item.Bends[0].SourceEntity = bendLine;
        item.SuppressedEntityIds = item.ExcludedEntityIds.ToHashSet();

        typeof(CadConverterForm)
            .GetMethod("LoadItem", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(form, [item]);

        Assert.All(
            item.Entities.Where(entity => entity.Layer.Name == "HIDDEN"),
            entity => Assert.Equal((true, false), (entity.Layer.IsVisible, entity.IsVisible)));
    });

    private static void WithSheet(Action<QuietForm, FileListItem> test) => WithSheet(1, 1, test);

    // The factors the dimensions on the plate and on the edge view state.
    private static void WithSheet(
        double plate, double edge, Action<QuietForm, FileListItem> test) =>
        WithFile(
            [
                .. Rectangle(new Box(0, 0, 34, 22)), .. Rectangle(new Box(0.5, 0.5, 33, 21)),
                .. Rectangle(new Box(24, 1, 9, 2)),
                .. Rectangle(Plate), Hole(),
                .. Rectangle(Edge),
            ],
            [Across(Plate, plate), Up(Plate, plate), Across(Edge, edge), Up(Edge, edge)],
            [],
            test);

    private const double Pi = System.Math.PI;

    // An L of 72 sq in. whose edges run on past the arcs, all the way to two corners: one of
    // radius 2 at (16, 18), and one of radius 1 where the L goes in, at (10, 14).
    private static void WithCornersDrawnBothWays(Action<QuietForm, FileListItem, Arc[]> test)
    {
        var outer = new Arc(new Vector(14, 16), 2, 0, Pi / 2);
        var inner = new Arc(new Vector(9, 15), 1, Pi * 3 / 2, 0);
        WithFile(
            [
                .. OnLayer(
                    new Line(4, 10, 16, 10), new Line(16, 10, 16, 18), new Line(16, 18, 10, 18),
                    new Line(10, 18, 10, 14), new Line(10, 14, 4, 14), new Line(4, 14, 4, 10),
                    outer, inner),
                .. Rectangle(Edge),
            ],
            [Across(Plate)], [], (form, item) =>
            {
                Assert.True(form.UsePart());
                test(form, item, item.Entities.OfType<Arc>().ToArray());
            });
    }

    private const double Sharp = 72;
    private const double Rounded = 72 - 4 * (1 - Pi / 4) + (1 - Pi / 4);

    private static double CutArea(QuietForm form) => Assert.Single(form.GetDrawings()).Area;

    private static void Ask(QuietForm form, EntityAction action, params Entity[] entities) =>
        typeof(CadConverterForm)
            .GetMethod("OnEntityActionRequested", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(form, [form, new EntityActionEventArgs(action, entities)]);

    private static string[] CornerMenu(QuietForm form, params Entity[] selection)
    {
        using var menu = new ContextMenuStrip();
        typeof(EntityView)
            .GetMethod("AddCornerItems", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(Field<EntityView>(form, "entityView1"), [menu, selection.ToList()]);
        return menu.Items.OfType<ToolStripMenuItem>().Select(item => item.Text!).ToArray();
    }

    [Fact]
    public void TheArcsOfCornersDrawnSharpToo_AreOnThePart_ButNotCut() =>
        WithCornersDrawnBothWays((form, item, arcs) =>
        {
            Assert.Equal(2, arcs.Length);
            Assert.All(arcs, arc => Assert.Contains(arc.Id, item.LeftOutIds));
            Assert.Equal(Sharp, CutArea(form), 4);
            Assert.False(item.IsPartEdited);
        });

    [Fact]
    public void CornersCanBeMadeRounded_AndSharpAgain() =>
        WithCornersDrawnBothWays((form, item, arcs) =>
        {
            var source = Snapshot(item.Source);
            Assert.Equal(["Use Rounded Corners"], CornerMenu(form, arcs));
            Assert.Empty(CornerMenu(form, item.Entities.OfType<Line>().First()));

            Ask(form, EntityAction.UseRoundedCorner, arcs);

            Assert.Equal(Rounded, CutArea(form), 3);
            Assert.Equal("", Field<Label>(form, "lblLeftOut").Text);
            Assert.True(item.IsPartEdited);
            Assert.Equal(["Use Sharp Corner"], CornerMenu(form, arcs[0]));

            Ask(form, EntityAction.UseSharpCorner, arcs);

            Assert.Equal(Sharp, CutArea(form), 4);
            Assert.Equal(["Use Rounded Corners"], CornerMenu(form, arcs));
            Assert.Equal(source, Snapshot(item.Source));
        });

    // The edges may be a nest's own, which keeps them unless the window is accepted.
    [Fact]
    public void MakingACornerRounded_LeavesTheEdgesItHad() =>
        WithCornersDrawnBothWays((form, item, arcs) =>
        {
            var edges = item.Entities.OfType<Line>().ToList();
            var lengths = edges.Select(edge => edge.Length).ToList();

            Ask(form, EntityAction.UseRoundedCorner, arcs);

            Assert.Equal(lengths, edges.Select(edge => edge.Length));
            Assert.Equal(edges.Select(e => e.Id), item.Entities.OfType<Line>().Select(e => e.Id));
        });

    [Fact]
    public void ACornerUnderABreakoff_IsNotChanged() =>
        WithCornersDrawnBothWays((form, item, arcs) =>
        {
            item.Breakoffs.Add(new Breakoffs.Breakoff
            {
                EdgeIds = [item.Entities.OfType<Line>().First(line => line.BoundingBox.Right > 15.9
                    && line.BoundingBox.Top > 17.9).Id],
            });
            var outer = arcs.Single(arc => arc.Radius > 1.5);

            Ask(form, EntityAction.UseRoundedCorner, outer);

            Assert.StartsWith("A breakoff or tabbed cutout uses this corner", form.Notice);
            Assert.Contains(outer.Id, item.ExcludedEntityIds);
            Assert.False(item.HasChangedCorners);
        });

    [Theory]
    [InlineData(EntityAction.Etch)]
    [InlineData(EntityAction.Display)]
    public void AnArcThatWasNotCut_IsCutOnceItsCornerIsRounded(EntityAction action) =>
        WithCornersDrawnBothWays((form, _, arcs) =>
        {
            Ask(form, action, arcs);

            Ask(form, EntityAction.UseRoundedCorner, arcs);

            Assert.Equal(Rounded, CutArea(form), 3);
        });

    [Fact]
    public void ACornerSimplifyRounded_IsNotMadeSharp() =>
        WithCornersDrawnBothWays((form, item, arcs) =>
        {
            Ask(form, EntityAction.UseRoundedCorner, arcs);
            item.OriginalEntities = [.. item.Entities.Except(arcs)];

            Ask(form, EntityAction.UseSharpCorner, arcs);

            Assert.StartsWith("Simplify made this arc", form.Notice);
            Assert.Equal(Rounded, CutArea(form), 3);
        });

    // Simplify starts again from the geometry it kept.
    [Fact]
    public void ACornerMadeRounded_StaysRoundedInWhatSimplifyStartsFrom() =>
        WithCornersDrawnBothWays((form, item, arcs) =>
        {
            item.OriginalEntities = [.. item.Entities];

            Ask(form, EntityAction.UseRoundedCorner, arcs);

            Assert.Equal(item.Entities, item.OriginalEntities);
        });

    private static void WithFile(
        List<Entity> entities,
        List<SourceDimension> dimensions,
        List<BlockPart> blocks,
        Action<QuietForm, FileListItem> test) => ArchUnitsTests.RunSta(() =>
    {
        using var form = new QuietForm();
        Show(form);
        var item = new FileListItem
        {
            Name = "1001-88R",
            Entities = entities,
            EntityCount = entities.Count,
            Bounds = entities.GetBoundingBox(),
            Bends =
            [
                new Bend
                {
                    StartPoint = new Vector(8, 10),
                    EndPoint = new Vector(8, 18),
                    Direction = BendDirection.Down,
                    Angle = 90,
                },
            ],
            DimensionFindings = DimensionCheck.Run(
                dimensions, [.. entities, .. blocks.SelectMany(block => block.Entities)]),
        };
        CadConverterForm.KeepSource(item, blocks);
        Field<FileListControl>(form, "fileList").AddItem(item);
        WaitForViews(form);
        test(form, item);
        form.Close();
    });

    private static void WaitForViews(CadConverterForm form)
    {
        Application.DoEvents();
        PumpUntil(() => form.ViewsSearch.IsCompleted, "the views search");
        Application.DoEvents();
    }

    private static List<string> Snapshot(DrawingSource source) =>
    [
        .. source.Entities.Select(e =>
            $"{e.Id} {e.BoundingBox} {e.IsVisible} {e.Layer.Name} {e.Layer.IsVisible}"),
        .. source.Bends.Select(b => $"{b.StartPoint} {b.EndPoint} {b.Direction} {b.Angle}"),
        .. source.Findings.Findings.Select(f => $"{f.Status} {f.Scale} {f.Dimension.Second}"),
    ];

    private static List<Entity> Rectangle(Box box) => OnLayer(
        new Line(box.Left, box.Bottom, box.Right, box.Bottom),
        new Line(box.Right, box.Bottom, box.Right, box.Top),
        new Line(box.Right, box.Top, box.Left, box.Top),
        new Line(box.Left, box.Top, box.Left, box.Bottom));

    private static Entity Hole() =>
        OnLayer(new Circle(Plate.Center.X, Plate.Center.Y, 1))[0];

    private static readonly Layer Shared = new("0") { IsVisible = true };

    private static List<Entity> OnLayer(params Entity[] entities)
    {
        foreach (var entity in entities)
        {
            entity.Layer = Shared;
            entity.Id = Guid.NewGuid();
        }
        return [.. entities];
    }

    private static SourceDimension Across(Box box, double scale = 1) => new()
    {
        Kind = SourceDimensionKind.Linear,
        First = new Vector(box.Left, box.Bottom),
        Second = new Vector(box.Right, box.Bottom),
        Scale = scale,
    };

    private static SourceDimension Up(Box box, double scale) => new()
    {
        Kind = SourceDimensionKind.Linear,
        First = new Vector(box.Right, box.Bottom),
        Second = new Vector(box.Right, box.Top),
        Direction = System.Math.PI / 2,
        Scale = scale,
    };

    // Whether the entity lies within the box, edges included.
    private static bool In(Box box, Entity entity)
    {
        const double slack = 1e-6;
        var bounds = entity.BoundingBox;
        return bounds.Left >= box.Left - slack && bounds.Right <= box.Right + slack
            && bounds.Bottom >= box.Bottom - slack && bounds.Top <= box.Top + slack;
    }

    private static EntityView SourceView(CadConverterForm form) =>
        Field<EntityView>(form, "sourceView");

    private static string Tab(CadConverterForm form) =>
        Field<TabControl>(form, "viewTabs").SelectedTab!.Text;

    private static IEnumerable<string> Tabs(CadConverterForm form) =>
        Field<TabControl>(form, "viewTabs").TabPages.Cast<TabPage>().Select(tab => tab.Text);

    private static T Field<T>(CadConverterForm form, string name) =>
        TestReflection.Field<T>(typeof(CadConverterForm), form, name);
}
