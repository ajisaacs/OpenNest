using System.Reflection;
using System.Windows.Forms;
using ACadSharp;
using ACadSharp.IO;
using CSMath;
using OpenNest.Bending;
using OpenNest.Controls;
using OpenNest.Forms;
using OpenNest.Geometry;
using OpenNest.IO;
using static OpenNest.WinForms.Tests.FormTesting;

namespace OpenNest.WinForms.Tests.Forms;

/// <summary>
/// Layers unticked in the CAD Converter belong to the file they were unticked for. Files can share
/// a <see cref="Layer"/> object, so its visibility cannot say which files it is hidden in.
/// </summary>
public class CadConverterLayerFilterTests
{
    private const string Etch = "ETCH";

    [Fact]
    public void UntickingEtchOnOneFile_KeepsTheBendMarksOfTheOther() => WithForm(form =>
    {
        form.LoadDrawings([Bent("a"), Bent("b")]);
        Application.DoEvents();
        Untick(form, Etch);

        Assert.Equal([("a", 0), ("b", 2)], MarksCut(form));
    });

    // Shown, filtered, then left: what was unticked stays off while another file is on screen.
    [Fact]
    public void UntickedLayer_StaysOff_WhileAnotherFileIsShown() => WithForm(form =>
    {
        form.LoadDrawings([Bent("a"), Bent("b")]);
        Application.DoEvents();
        Untick(form, Etch);
        Select(form, 1);
        Assert.True(IsTicked(form, Etch));
        Assert.Equal([("a", 0), ("b", 2)], MarksCut(form));

        Select(form, 0);
        Assert.False(IsTicked(form, Etch));
        Assert.Equal([("a", 0), ("b", 2)], MarksCut(form));
    });

    // A nest's reader makes its layers hidden, which says nothing about the drawing.
    [Fact]
    public void ReopenedDrawingNeverShown_KeepsItsMarks() => WithForm(form =>
    {
        form.LoadDrawings([Reopened(Bent("a")), Reopened(Bent("b"))]);
        Application.DoEvents();

        Assert.Equal([("a", 2), ("b", 2)], MarksCut(form));
    });

    // Every drawing read from a nest shares one layer 0.
    [Fact]
    public void UntickingLayerZero_LeavesTheOtherReopenedDrawingAlone() => WithForm(form =>
    {
        form.LoadDrawings([Reopened(Bent("a")), Reopened(Bent("b"))]);
        Application.DoEvents();
        Untick(form, "0");

        var other = Assert.Single(form.GetDrawings(), d => d.Name == "b");
        Assert.Empty(other.SuppressedEntityIds);
    });

    [Fact]
    public void SeparatedParts_FilterTheirOwnLayers() => WithForm(form =>
    {
        var entities = Square(0).Concat(Square(10)).ToList();
        form.LoadDrawings([CadImporter.BuildDrawing(
            new CadImportResult { Entities = entities, Name = "pair" }, entities, [], 1, null, null)]);
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (form.CurrentBodies is not { Count: 2 } && DateTime.UtcNow < deadline)
            Application.DoEvents();
        Assert.True(form.SeparateParts(null));
        Application.DoEvents();
        Untick(form, "0");

        Assert.Empty(Assert.Single(form.GetDrawings()).SuppressedEntityIds);
    });

    // A DXF gives every entity a layer object of its own.
    [Fact]
    public void ExcludingTheFirstEntityOfALayer_LeavesTheLayerTicked() => WithForm(form =>
    {
        var first = Bent("a");
        foreach (var entity in first.SourceEntities)
            entity.Layer = new Layer(entity.Layer.Name) { IsVisible = true };
        form.LoadDrawings([first, Bent("b")]);
        Application.DoEvents();
        var item = Files(form).SelectedItem!;
        item.ExcludedEntityIds.Add(item.Entities[0].Id);
        Invoke(form, "OnFilterChanged", form, EventArgs.Empty);

        Select(form, 1);
        Select(form, 0);

        Assert.True(IsTicked(form, "0"));
        Assert.Equal([false, true, true, true, true, true], item.Entities.Select(e => e.IsVisible));
    });

    // Removing one bend makes the marks of the other again.
    [Theory]
    [InlineData]
    [InlineData(1)]
    [InlineData(1, 0)]
    public void BendMarksMadeWhileEtchIsUnticked_StayOff(params int[] thenShown) => WithForm(form =>
    {
        form.LoadDrawings([Bent("a", 3, 6), Bent("b")]);
        Application.DoEvents();
        Untick(form, Etch);
        Invoke(form, "OnBendLineRemoved", form, 0);
        foreach (var file in thenShown)
            Select(form, file);

        Assert.Equal([("a", 0), ("b", 2)], MarksCut(form));
    });

    // The drawing's own label is on ETCH, and only a flip gives its down bend marks.
    [Fact]
    public void Flip_KeepsEtchUnticked_WhenOnlyTheDrawingsOwnMarksAreThere() => WithForm(form =>
    {
        var label = new Line(5, 1, 7, 1) { Layer = new Layer(Etch) { IsVisible = true } };
        form.LoadDrawings([Bent("a", BendDirection.Down, [label])]);
        Application.DoEvents();
        Untick(form, Etch);

        Assert.True(form.TransformDrawing(OpenNest.Converters.DrawingTransform.Flip(new Vector(5, 3))));
        Application.DoEvents();

        Assert.Equal(BendDirection.Up, Files(form).SelectedItem!.Bends[0].Direction);
        Assert.False(IsTicked(form, Etch));
        Assert.Equal([("a", 0)], MarksCut(form));
    });

    // As a down bend it has no marks, and ETCH leaves the list with the last of them.
    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 2)]
    public void BendChangedToDownAndBack_KeepsEtchAsItWas(bool untick, int marks) => WithForm(form =>
    {
        form.LoadDrawings([Bent("a")]);
        Application.DoEvents();
        if (untick)
            Untick(form, Etch);
        var item = Files(form).SelectedItem!;
        foreach (var direction in new[] { BendDirection.Down, BendDirection.Up })
        {
            item.Bends[0].Direction = direction;
            Invoke(form, "UpdateBendEtch", item);
            Field<FilterPanel>(form, "filterPanel").LoadItem(item.Entities, item.Bends);
            Application.DoEvents();
        }

        Assert.Equal(!untick, IsTicked(form, Etch));
        Assert.Equal([("a", marks)], MarksCut(form));
    });

    // The second file is never shown. Its own layer is off in CAD, and the first file's filter is
    // not its own.
    [Fact]
    public void ImportedFileNeverShown_KeepsWhatItsOwnLayersSay() => WithForm(form =>
    {
        form.LoadDrawings([Bent("a")]);
        Application.DoEvents();
        Untick(form, Etch);
        Untick(form, "0");
        var path = Path.Combine(Path.GetTempPath(), $"OpenNestLayers-{Guid.NewGuid():N}.dxf");
        try
        {
            DxfWriter.Write(path, SquareWithALayerOff(), false);
            form.AddFile(path);
        }
        finally
        {
            File.Delete(path);
        }
        Application.DoEvents();

        var imported = Assert.Single(form.GetDrawings());
        Assert.Equal(5, imported.SourceEntities.Count);
        Assert.Equal(
            imported.SourceEntities.OfType<Circle>().Select(c => c.Id), imported.SuppressedEntityIds);
    });

    private static CadDocument SquareWithALayerOff()
    {
        var document = new CadDocument();
        var corners = new[] { new XYZ(0, 0, 0), new XYZ(4, 0, 0), new XYZ(4, 4, 0), new XYZ(0, 4, 0) };
        for (var i = 0; i < 4; i++)
            document.Entities.Add(new ACadSharp.Entities.Line(corners[i], corners[(i + 1) % 4]));
        document.Entities.Add(new ACadSharp.Entities.Circle
        {
            Center = new XYZ(2, 2, 0),
            Radius = 1,
            Layer = new ACadSharp.Tables.Layer("REFERENCE") { IsOn = false },
        });
        return document;
    }

    // A 10 x 6 plate with an up bend, etched at both ends, at each x.
    private static Drawing Bent(string name, params double[] at) =>
        Bent(name, BendDirection.Up, [], at);

    private static Drawing Bent(
        string name, BendDirection direction, Entity[] others, params double[] at)
    {
        var entities = Rectangle(0, 10, 6);
        entities.AddRange(others);
        var bends = (at.Length == 0 ? [3] : at)
            .Select(x => new Bend
            {
                StartPoint = new Vector(x, 0),
                EndPoint = new Vector(x, 6),
                Direction = direction,
                Angle = 90,
            })
            .ToList();
        Bend.UpdateEtchEntities(entities, bends);
        // As a drawing made in this session holds them, whatever an earlier test hid.
        entities.ForEach(e => e.Layer.IsVisible = true);
        return CadImporter.BuildDrawing(
            new CadImportResult { Entities = entities, Name = name }, entities, bends, 1, null, null);
    }

    private static Drawing Reopened(Drawing drawing)
    {
        var nest = new Nest("layers");
        nest.Drawings.Add(drawing);
        using var stream = new MemoryStream();
        new NestWriter(nest).Write(stream);
        return new NestReader(new MemoryStream(stream.ToArray())).Read().Drawings.Single();
    }

    private static List<Entity> Square(double left) => Rectangle(left, left + 4, 4);

    private static readonly Layer Outline = new("0") { IsVisible = true };

    private static List<Entity> Rectangle(double left, double right, double top)
    {
        List<Entity> sides =
        [
            new Line(left, 0, right, 0), new Line(right, 0, right, top),
            new Line(right, top, left, top), new Line(left, top, left, 0),
        ];
        sides.ForEach(side => side.Layer = Outline);
        return sides;
    }

    // How many bend marks each accepted drawing cuts.
    private static List<(string, int)> MarksCut(CadConverterForm form) =>
        form.GetDrawings()
            .Select(d => (d.Name, d.SourceEntities.Count(e =>
                e.Layer.Name == Etch && !d.SuppressedEntityIds.Contains(e.Id))))
            .ToList();

    private static void WithForm(Action<CadConverterForm> test) => ArchUnitsTests.RunSta(() =>
    {
        Outline.IsVisible = true;
        using var form = new CadConverterForm();
        Show(form);
        test(form);
        form.DialogResult = DialogResult.Cancel;
        form.Close();
    });

    private static FileListControl Files(CadConverterForm form) =>
        Field<FileListControl>(form, "fileList");

    // As a click on the row does.
    private static void Select(CadConverterForm form, int index)
    {
        var files = Files(form);
        typeof(FileListControl).GetField("selectedIndex", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(files, index);
        Invoke(form, "OnFileSelected", files, index);
        Application.DoEvents();
    }

    private static CheckedListBox Layers(CadConverterForm form) =>
        (CheckedListBox)typeof(FilterPanel)
            .GetField("layersList", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(Field<FilterPanel>(form, "filterPanel"))!;

    private static void Untick(CadConverterForm form, string layer)
    {
        Layers(form).SetItemChecked(Layers(form).Items.IndexOf(layer), false);
        Application.DoEvents();
    }

    private static bool IsTicked(CadConverterForm form, string layer) =>
        Layers(form).GetItemChecked(Layers(form).Items.IndexOf(layer));

    private static T Field<T>(CadConverterForm owner, string name) =>
        (T)typeof(CadConverterForm).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(owner)!;

    private static void Invoke(CadConverterForm form, string name, params object[] args) =>
        typeof(CadConverterForm)
            .GetMethod(name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(form, args);
}
