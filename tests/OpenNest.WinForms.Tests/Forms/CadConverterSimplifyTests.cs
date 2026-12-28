using System.Reflection;
using System.Windows.Forms;
using OpenNest.Bending;
using OpenNest.Controls;
using OpenNest.Forms;
using OpenNest.Geometry;
using OpenNest.IO;
using static OpenNest.WinForms.Tests.FormTesting;

namespace OpenNest.WinForms.Tests.Forms;

/// <summary>
/// The Simplify window stays open beside the CAD Converter, whose drawing can change under it.
/// "round" is a 5-radius disc of 180 short lines, which Simplify turns into arcs, and "square" a
/// 10 x 10 plate.
/// </summary>
public class CadConverterSimplifyTests
{
    [Fact]
    public void Simplify_NeverChangesAnotherFile() => WithDrawings((form, round, square) =>
    {
        var before = square.Entities.ToList();
        var simplify = OpenSimplify(form);

        Select(form, square);
        if (simplify.Visible)
            Apply(simplify);

        Assert.Equal(before, square.Entities);
        Assert.Equal(180, round.Entities.Count);
        Assert.False(simplify.Visible);
    });

    // Clicking the shown file's row again is not a switch, so what was ticked is not lost.
    [Fact]
    public void Simplify_StaysOpen_WhenItsOwnFileIsClicked() => WithDrawings((form, round, _) =>
    {
        var simplify = OpenSimplify(form);

        Select(form, round);
        Assert.True(simplify.Visible);
        Apply(simplify);

        Assert.InRange(round.Entities.Count, 1, 179);
        Assert.Contains(round.Entities, e => e is Arc);
    });

    // An up bend is etched and a down bend is not, whichever came first.
    [Fact]
    public void Apply_KeepsABendChangedWhileTheWindowIsOpen() => WithDrawings((form, round, _) =>
    {
        SetBend(form, round, BendDirection.Up);
        Assert.Equal(2, Marks(round));
        var simplify = OpenSimplify(form);
        SetBend(form, round, BendDirection.Down);
        if (simplify.Visible)
            Apply(simplify);

        Assert.Equal(0, Marks(round));
        Assert.Contains(round.Entities, e => e is Arc);
    });

    [Fact]
    public void SimplifyingAgain_KeepsABendAddedSince() => WithDrawings((form, round, _) =>
    {
        Apply(OpenSimplify(form));
        SetBend(form, round, BendDirection.Up);
        Assert.Equal(2, Marks(round));
        Apply(OpenSimplify(form));

        Assert.Equal(2, Marks(round));
        Assert.Contains(round.Entities, e => e is Arc);
    });

    // Opened and closed without applying, Simplify changes nothing, and still notices the bend go.
    [Fact]
    public void SimplifyClosedWithoutApplying_StillFollowsTheBend() => WithDrawings((form, round, _) =>
    {
        Apply(OpenSimplify(form));
        SetBend(form, round, BendDirection.Up);
        OpenSimplify(form).Close();
        Assert.Equal(2, Marks(round));
        SetBend(form, round, BendDirection.Down);
        Apply(OpenSimplify(form));

        Assert.Equal(0, Marks(round));
        Assert.Equal(0, round.Entities.Count(e => e.Layer.Name == Bend.EtchLayerName));
    });

    private static int Marks(FileListItem item) =>
        item.Entities.Count(e => Bend.IsEtchOf(e, item.Bends));

    private static void SetBend(CadConverterForm form, FileListItem item, BendDirection direction)
    {
        item.Bends.Clear();
        item.Bends.Add(new Bend
        {
            StartPoint = new Vector(0, -5),
            EndPoint = new Vector(0, 5),
            Direction = direction,
            Angle = 90,
        });
        Invoke(form, "UpdateBendEtch", item);
        Application.DoEvents();
    }

    private static SimplifierViewerForm OpenSimplify(CadConverterForm form)
    {
        Invoke(form, "OnSimplifyClick", null, EventArgs.Empty);
        Application.DoEvents();
        var window = Field<SimplifierViewerForm>(form, "simplifierViewer");
        Assert.True(window.Visible);
        return window;
    }

    private static void Apply(SimplifierViewerForm window)
    {
        TestReflection.Field<Button>(typeof(SimplifierViewerForm), window, "btnApply").PerformClick();
        Application.DoEvents();
    }

    // As a click on the row does.
    private static void Select(CadConverterForm form, FileListItem item)
    {
        var files = Field<FileListControl>(form, "fileList");
        var index = files.Items.ToList().IndexOf(item);
        typeof(FileListControl)
            .GetField("selectedIndex", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(files, index);
        Invoke(form, "OnFileSelected", files, index);
        Application.DoEvents();
    }

    private static void WithDrawings(
        Action<CadConverterForm, FileListItem, FileListItem> test) => ArchUnitsTests.RunSta(() =>
    {
        using var form = new CadConverterForm();
        Show(form);
        var rim = Enumerable.Range(0, 181)
            .Select(i => 2 * System.Math.PI * (i % 180) / 180)
            .Select(a => new Vector(5 * System.Math.Cos(a), 5 * System.Math.Sin(a)))
            .ToArray();
        Vector[] corners = [new(0, 0), new(10, 0), new(10, 10), new(0, 10), new(0, 0)];
        form.LoadDrawings([Outline("round", rim), Outline("square", corners)]);
        var items = Field<FileListControl>(form, "fileList").Items;
        var round = items.Single(i => i.Name == "round");
        Select(form, round);
        test(form, round, items.Single(i => i.Name == "square"));
        form.DialogResult = DialogResult.Cancel;
        form.Close();
    });

    private static Drawing Outline(string name, Vector[] points)
    {
        var layer = new Layer("0") { IsVisible = true };
        var entities = points
            .Zip(points.Skip(1), (a, b) => (Entity)new Line(a, b) { Layer = layer })
            .ToList();
        return CadImporter.BuildDrawing(
            new CadImportResult { Entities = entities, Name = name }, entities, [], 1, null, null);
    }

    private static T Field<T>(CadConverterForm form, string name) =>
        TestReflection.Field<T>(typeof(CadConverterForm), form, name);

    private static void Invoke(CadConverterForm form, string name, params object[] args) =>
        typeof(CadConverterForm)
            .GetMethod(name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(form, args);
}
