using System.Reflection;
using System.Windows.Forms;
using OpenNest.Bending;
using OpenNest.Breakoffs;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Controls;
using OpenNest.Converters;
using OpenNest.Dimensions;
using OpenNest.Forms;
using OpenNest.Geometry;
using OpenNest.IO;
using static OpenNest.WinForms.Tests.FormTesting;

namespace OpenNest.WinForms.Tests.Forms;

/// <summary>
/// The CAD Converter's Scale and Flip, on a 10 x 6 plate from (0, 0) with a hole near its left
/// edge and an up bend at x = 3.
/// </summary>
public class CadConverterTransformTests
{
    private static readonly Layer Outline = new("0") { IsVisible = true };

    [Fact]
    public void Flip_TurnsThePartOver_AndTheMenuShowsIt() => WithPart((form, item, drawing) =>
    {
        Assert.False(FlipIsChecked(form));
        Click(form, "mnuFlip");

        Assert.True(FlipIsChecked(form));
        Assert.StartsWith("flipped", FileListControl.DetailText(item));
        var bend = Assert.Single(item.Bends);
        Assert.Equal((BendDirection.Down, "DOWN 90"), (bend.Direction, bend.NoteText));
        Assert.Equal(7, bend.StartPoint.X, 9);
        Assert.DoesNotContain(item.Entities, e => Bend.IsEtchOf(e, item.Bends));
        Assert.Equal(new Vector(8, 3), Hole(item.Entities).Center);
        Assert.Same(Field<EntityView>(form, "entityView1").Bends, item.Bends);
        Assert.Contains(Hole(item.Entities), Field<EntityView>(form, "entityView1").Entities);

        var flipped = Assert.Single(form.GetDrawings());
        Assert.True(flipped.IsFlipped);
        Assert.Equal(new Vector(8, 3), Hole(flipped.SourceEntities).Center);
        // The nest's own drawing is untouched until the converter is accepted.
        Assert.False(drawing.IsFlipped);
        Assert.Equal(new Vector(2, 3), Hole(drawing.SourceEntities).Center);
        Assert.Equal(BendDirection.Up, drawing.Bends[0].Direction);
    });

    [Fact]
    public void TreadSide_IsPickedInTheMenu_AndFlipSwapsIt() => WithPart((form, item, drawing) =>
    {
        Assert.False(FlipIsChecked(form));
        Assert.True(Field<ToolStripMenuItem>(form, "mnuTreadNotSet").Checked);
        Click(form, "mnuFlip");
        Assert.Equal(TreadSide.NotSet, item.TreadSide);

        Click(form, "mnuTreadDown");
        FlipIsChecked(form);
        Assert.True(Field<ToolStripMenuItem>(form, "mnuTreadDown").Checked);
        Assert.False(Field<ToolStripMenuItem>(form, "mnuTreadNotSet").Checked);
        Assert.StartsWith("flipped — tread down — ", FileListControl.DetailText(item));

        Click(form, "mnuFlip");
        Assert.Equal(TreadSide.Up, item.TreadSide);
        Assert.Equal(TreadSide.Up, Assert.Single(form.GetDrawings()).TreadSide);
        Assert.Equal(TreadSide.NotSet, drawing.TreadSide);
    });

    [Fact]
    public void FlippingBack_RestoresThePart_AndItsBendEtch() => WithPart((form, item, _) =>
    {
        var etched = item.Entities.Count(e => Bend.IsEtchOf(e, item.Bends));
        Assert.Equal(2, etched);
        Click(form, "mnuFlip");
        Click(form, "mnuFlip");

        Assert.False(item.IsFlipped);
        Assert.DoesNotContain("flipped", FileListControl.DetailText(item));
        Assert.Equal((BendDirection.Up, "UP 90"), (item.Bends[0].Direction, item.Bends[0].NoteText));
        Assert.Equal(etched, item.Entities.Count(e => Bend.IsEtchOf(e, item.Bends)));
        Assert.Equal(2, Hole(item.Entities).Center.X, 9);
    });

    [Fact]
    public void Flip_KeepsWhatWasExcluded_AndTheCutPin() => WithPart((form, item, drawing) =>
    {
        var hole = Hole(item.Entities);
        item.ExcludedEntityIds.Add(hole.Id);
        hole.IsVisible = false;
        Click(form, "mnuFlip");

        Assert.False(Hole(item.Entities).IsVisible);
        var flipped = Assert.Single(form.GetDrawings());
        Assert.Contains(hole.Id, flipped.SuppressedEntityIds);
        Assert.Equal(new Vector(6, 0), Assert.Single(flipped.CutPins).Point);
        Assert.Equal(new Vector(4, 0), Assert.Single(drawing.CutPins).Point);
    });

    // Left out by hand, or with the ETCH layer: flipped to a down bend and back, or resized.
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void BendEtch_TheUserLeftOut_StaysOut(bool byHand, bool flip) => WithPart((form, item, _) =>
    {
        var marks = item.Entities.Where(e => Bend.IsEtchOf(e, item.Bends)).ToList();
        if (byHand)
            item.ExcludedEntityIds.Add(marks[0].Id);
        else
            UntickLayer(form, "ETCH");
        Invoke(form, "OnFilterChanged", form, EventArgs.Empty);

        if (flip)
        {
            Click(form, "mnuFlip");
            Application.DoEvents();
            Click(form, "mnuFlip");
        }
        else
            Assert.True(form.TransformDrawing(DrawingTransform.Scale(2, new Vector(0, 0))));

        var made = item.Entities.Where(e => Bend.IsEtchOf(e, item.Bends)).ToList();
        Assert.Equal(marks.Select(e => e.Id), made.Select(e => e.Id));
        Assert.Equal(new[] { false, byHand }, made.Select(e => e.Layer.IsVisible && e.IsVisible));
    });

    // A bend under 3 long has one mark, and two once it is longer.
    [Fact]
    public void AnExcludedBendMark_StaysOut_WhenTheBendGetsASecond() => WithPart((form, item, _) =>
    {
        Assert.True(form.TransformDrawing(DrawingTransform.Scale(0.25, new Vector(0, 0))));
        item.Bends[0].EtchIds = item.Bends[0].EtchIds.Take(1).ToList();
        var mark = Assert.Single(item.Entities, e => Bend.IsEtchOf(e, item.Bends));
        item.ExcludedEntityIds.Add(mark.Id);
        Invoke(form, "OnFilterChanged", form, EventArgs.Empty);

        Assert.True(form.TransformDrawing(DrawingTransform.Scale(4, new Vector(0, 0))));
        Application.DoEvents();
        var made = item.Entities.Where(e => Bend.IsEtchOf(e, item.Bends)).ToList();
        Assert.Equal(2, made.Count);
        Assert.All(made, e => Assert.False(e.IsVisible));
    });

    [Fact]
    public void AFile_SaysNothingAboutCutPins() => WithPart((form, item, drawing) =>
    {
        Assert.Same(drawing.CutPins, form.CutPinsOf("plate"));
        item.CutPins = null;
        Click(form, "mnuFlip");
        Assert.Null(form.CutPinsOf("plate"));
        Assert.Empty(Assert.Single(form.GetDrawings()).CutPins);
    });

    // A nest drawing holding two pinned parts: each takes its own pin when they separate, and
    // flipping one moves only its own.
    [Fact]
    public void SeparatedParts_TakeTheirOwnCutPins() => ArchUnitsTests.RunSta(() =>
    {
        using var form = new AnsweringForm();
        Show(form);
        var entities = Square(0).Concat(Square(10)).ToList();
        var drawing = CadImporter.BuildDrawing(
            new CadImportResult { Entities = entities, Name = "pair" }, entities, [], 1, null, null);
        drawing.CutPins = [Pin(1), Pin(11)];
        form.LoadDrawings([drawing]);
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (form.CurrentBodies is not { Count: 2 } && DateTime.UtcNow < deadline)
            Application.DoEvents();
        Assert.True(form.SeparateParts(null));
        Application.DoEvents();
        Click(form, "mnuFlip");

        var points = form.GetDrawings().Select(d => Assert.Single(d.CutPins).Point.X).Order().ToList();
        Assert.Equal(new[] { 3.0, 11.0 }, points.Select(x => System.Math.Round(x, 9)));
        form.DialogResult = DialogResult.Cancel;
        form.Close();
    });

    [Fact]
    public void ABreakoffTooSmallForItsTabs_IsSaid() => WithPart((form, item, _) =>
    {
        var join = new Line(8, 0, 8, 6) { Layer = Outline };
        item.Entities.Add(join);
        item.Breakoffs.Add(new Breakoff { EdgeIds = [join.Id], TabCenters = [0.03125, 3, 5.96875] });

        Assert.True(form.TransformDrawing(DrawingTransform.Scale(0.5, new Vector(0, 0))));
        Assert.Empty(form.Messages);
        Assert.True(form.TransformDrawing(DrawingTransform.Scale(0.02, new Vector(0, 0))));
        Assert.StartsWith("Breakoff 1 no longer has room", Assert.Single(form.Messages));
    });

    [Fact]
    public void Flip_SaysWhatHappensToEtchedMarks_OnlyWhenThereAreSome() => WithPart((form, item, _) =>
    {
        Click(form, "mnuFlip");
        Click(form, "mnuFlip");
        Assert.Empty(form.Messages);

        item.EntityRoles[Hole(item.Entities).Id] = EntityRole.Etch;
        Click(form, "mnuFlip");
        Assert.Contains("1 etched line ", Assert.Single(form.Messages));
        Click(form, "mnuFlip");
        Assert.Single(form.Messages);
    });

    [Fact]
    public void Scale_ToTheSizeTheDimensionsSay_ClearsTheCheck() => WithPart((form, item, _) =>
    {
        // Drawn at half size: 20 x 12 with a 1.00 hole, typed.
        item.DimensionFindings = DimensionCheck.Run(
            [
                Linear(new Vector(0, 0), new Vector(10, 0), 0, "20.00"),
                Linear(new Vector(10, 0), new Vector(10, 6), System.Math.PI / 2, "12.00"),
                Linear(new Vector(0, 6), new Vector(10, 6), 0, "20.00"),
            ],
            item.Entities);
        item.FileDimensions =
        [
            new FileDimension
            {
                Finding = item.DimensionFindings.Findings[1],
                MeasuredPoint = new Vector(10, 0),
                Lines = [new Line(11, 0, 11, 6)],
                Texts = [new CadText { Value = "12.00", Position = new Vector(11, 3), Height = 0.25 }],
            },
        ];
        Invoke(form, "RefreshDimensionCheck");
        Assert.Equal("Check Dims (1)", Field<Button>(form, "btnDimensionCheck").Text);

        // The dialog opens on the scale the dimensions show.
        form.OnScale = dialog =>
        {
            Assert.Equal((2.0, false), (dialog.Choice.Factor, dialog.Choice.IsUnits));
            return true;
        };
        Click(form, "mnuScale");

        Assert.Equal("Check Dims...", Field<Button>(form, "btnDimensionCheck").Text);
        Assert.Equal((20, 12), (item.Bounds.Length, item.Bounds.Width));
        Assert.Equal(new Vector(4, 6), Hole(item.Entities).Center);
        Assert.Equal(1, Hole(item.Entities).Radius, 9);
        var shown = Assert.Single(Field<EntityView>(form, "entityView1").FileDimensions);
        Assert.Same(item.DimensionFindings.Findings[1], shown.Finding);
        Assert.Equal((new Vector(22, 6), 0.5), (shown.Texts[0].Position, shown.Texts[0].Height));
        Assert.Equal(20, Assert.Single(form.GetDrawings()).Program.BoundingBox().Length, 6);
    });

    [Fact]
    public void Scale_CancelledOrRefused_ChangesNothing() => WithPart((form, item, _) =>
    {
        var entities = item.Entities;
        form.OnScale = _ => false;
        Click(form, "mnuScale");
        Assert.Same(entities, item.Entities);

        // Accepting is not possible without a factor.
        form.OnScale = dialog =>
        {
            Assert.Null(dialog.Choice);
            return true;
        };
        Click(form, "mnuScale");
        Assert.Same(entities, item.Entities);
    });

    [Fact]
    public void ProgramEdits_AreAskedAboutFirst() => WithPart((form, item, _) =>
    {
        var editor = Field<ProgramEditorControl>(form, "programEditor");
        Invoke(form, "LoadProgramTab");
        typeof(ProgramEditorControl).GetField("isDirty", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(editor, true);

        form.Confirms = false;
        Click(form, "mnuFlip");
        Assert.False(item.IsFlipped);
        Assert.True(editor.IsDirty);

        form.Confirms = true;
        Click(form, "mnuFlip");
        Assert.True(item.IsFlipped);
        Assert.False(editor.IsDirty);
    });

    [Fact]
    public void ScaleDialog_TakesATypedFactor_AndRefusesOneThatIsNone() => ArchUnitsTests.RunSta(() =>
    {
        using var dialog = new ScaleDrawingForm(new Box(0, 0, 10, 6), DimensionCheckResult.None, Units.Inches);
        dialog.Show();
        Application.DoEvents();
        var box = All<TextBox>(dialog).Single();
        var accept = (Button)dialog.AcceptButton!;
        string NewSize() => All<Label>(dialog).Last().Text;
        Assert.False(accept.Enabled);

        box.Text = "1/4";
        Assert.True(accept.Enabled);
        Assert.Equal((0.25, false), (dialog.Choice!.Factor, dialog.Choice.IsUnits));
        Assert.Equal("New size: 1.500 x 2.500 in", NewSize());
        box.Text = "0";
        Assert.False(accept.Enabled);

        All<RadioButton>(dialog).First().Checked = true;
        Assert.True(accept.Enabled);
        Assert.True(dialog.Choice!.IsUnits);
        Assert.Equal("New size: 0.236 x 0.394 in", NewSize());
        dialog.Close();
    });

    // The place a text covers is mirrored, and it never reads backward or upside down.
    [Theory]
    [InlineData(0, System.Drawing.StringAlignment.Near, System.Drawing.StringAlignment.Far, 0)]
    [InlineData(30, System.Drawing.StringAlignment.Near, System.Drawing.StringAlignment.Near, -30)]
    [InlineData(-30, System.Drawing.StringAlignment.Center, System.Drawing.StringAlignment.Center, 30)]
    [InlineData(90, System.Drawing.StringAlignment.Near, System.Drawing.StringAlignment.Far, 90)]
    [InlineData(90, System.Drawing.StringAlignment.Far, System.Drawing.StringAlignment.Center, 90)]
    public void FlippedText_CoversTheMirroredPlace_AndStillReads(
        double degrees, System.Drawing.StringAlignment horizontal, System.Drawing.StringAlignment vertical,
        double expected)
    {
        var text = new CadText
        {
            Value = "NOTE",
            Position = new Vector(5, 5),
            Height = 1,
            Rotation = degrees * System.Math.PI / 180,
            HAlign = horizontal,
            VAlign = vertical,
        };
        var flipped = text.Moved(DrawingTransform.Flip(new Vector(8, 0)));

        Assert.Equal(expected, flipped.Rotation * 180 / System.Math.PI, 6);
        var mirrored = Corners(text).Select(p => new Vector(16 - p.X, p.Y)).ToList();
        Assert.All(Corners(flipped), corner => Assert.Contains(mirrored, p => p.DistanceTo(corner) < 1e-9));
        Assert.Equal(new Vector(5, 5), text.Position);
    }

    // The corners of a text 4 wide and as tall as its height, placed as the view places one.
    private static List<Vector> Corners(CadText text)
    {
        var left = -4 * CadText.ShareBefore(text.HAlign);
        var top = text.Height * CadText.ShareBefore(text.VAlign);
        return new[]
            {
                new Vector(left, top), new Vector(left + 4, top),
                new Vector(left, top - text.Height), new Vector(left + 4, top - text.Height),
            }
            .Select(corner => corner.Rotate(text.Rotation) + text.Position)
            .ToList();
    }

    private static ContourCutPin Pin(double x) =>
        new(new Vector(x, 0), new LineLeadIn { Length = 0.25 }, new NoLeadOut());

    private static IEnumerable<Entity> Square(double left)
    {
        Entity[] sides =
        [
            new Line(left, 0, left + 4, 0), new Line(left + 4, 0, left + 4, 4),
            new Line(left + 4, 4, left, 4), new Line(left, 4, left, 0),
        ];
        foreach (var side in sides)
            side.Layer = Outline;
        return sides;
    }

    private static Circle Hole(IEnumerable<Entity> entities) => entities.OfType<Circle>().Single();

    private static SourceDimension Linear(Vector first, Vector second, double direction, string text) => new()
    {
        Kind = SourceDimensionKind.Linear,
        First = first,
        Second = second,
        Direction = direction,
        Text = text,
    };

    private static Drawing Part()
    {
        var entities = new List<Entity>
        {
            new Line(0, 0, 10, 0), new Line(10, 0, 10, 6), new Line(10, 6, 0, 6), new Line(0, 6, 0, 0),
            new Circle(2, 3, 0.5),
        };
        foreach (var entity in entities)
            entity.Layer = Outline;
        var bends = new List<Bend>
        {
            new()
            {
                StartPoint = new Vector(3, 0), EndPoint = new Vector(3, 6),
                Direction = BendDirection.Up, Angle = 90, NoteText = "UP 90",
            },
        };
        Bend.UpdateEtchEntities(entities, bends);
        var drawing = CadImporter.BuildDrawing(
            new CadImportResult { Entities = entities, Name = "plate" }, entities, bends, 1, null, null);
        drawing.CutPins = [Pin(4)];
        return drawing;
    }

    private static void WithPart(Action<AnsweringForm, FileListItem, Drawing> test) =>
        ArchUnitsTests.RunSta(() =>
        {
            using var form = new AnsweringForm();
            Show(form);
            var drawing = Part();
            form.LoadDrawings([drawing]);
            Application.DoEvents();
            test(form, Field<FileListControl>(form, "fileList").SelectedItem!, drawing);
            form.DialogResult = DialogResult.Cancel;
            form.Close();
        });

    private sealed class AnsweringForm : CadConverterForm
    {
        public Func<ScaleDrawingForm, bool> OnScale { get; set; } = _ => false;

        public bool Confirms { get; set; } = true;

        public List<string> Messages { get; } = [];

        internal override bool AskScale(ScaleDrawingForm dialog) => OnScale(dialog);

        internal override bool ConfirmTransform(string message) => Confirms;

        internal override void ShowTransformMessage(string message) => Messages.Add(message);
    }

    private static void Click(CadConverterForm form, string name) =>
        Field<ToolStripMenuItem>(form, name).PerformClick();

    private static void UntickLayer(CadConverterForm form, string name)
    {
        var layers = (CheckedListBox)typeof(FilterPanel)
            .GetField("layersList", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(Field<FilterPanel>(form, "filterPanel"))!;
        layers.SetItemChecked(layers.Items.IndexOf(name), false);
        Application.DoEvents();
    }

    private static bool FlipIsChecked(CadConverterForm form)
    {
        typeof(CadConverterForm).GetMethod("OnToolsMenuOpening", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(form, [form, new System.ComponentModel.CancelEventArgs()]);
        return Field<ToolStripMenuItem>(form, "mnuFlip").Checked;
    }

    private static T Field<T>(CadConverterForm owner, string name) =>
        (T)typeof(CadConverterForm).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    private static void Invoke(CadConverterForm form, string name, params object[] args) =>
        typeof(CadConverterForm).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form, args);
}
