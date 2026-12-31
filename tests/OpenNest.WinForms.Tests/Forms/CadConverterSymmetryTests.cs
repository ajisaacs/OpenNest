using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using OpenNest.Controls;
using OpenNest.Converters;
using OpenNest.Forms;
using OpenNest.Geometry;
using static OpenNest.WinForms.Tests.FormTesting;

namespace OpenNest.WinForms.Tests.Forms;

/// <summary>View > Symmetry shows the part's lines of symmetry and follows what is cut.</summary>
public class CadConverterSymmetryTests
{
    [Fact]
    public void Symmetry_ShowsWhileTicked_AndFollowsWhatIsCut() => ArchUnitsTests.RunSta(() =>
    {
        using var form = new CadConverterForm();
        Show(form);
        form.LoadDrawings([PlateWithCornerHole()]);
        Application.DoEvents();
        var view = Field<EntityView>(form, "entityView1");
        var item = Field<FileListControl>(form, "fileList").SelectedItem!;
        var menu = Field<ToolStripMenuItem>(form, "mnuShowSymmetry");
        Assert.Null(view.Symmetry);

        menu.Checked = true;
        Assert.Empty(view.Symmetry!.Lines);

        // Without the hole in its corner the plate is even both ways.
        item.ExcludedEntityIds.Add(item.Entities.OfType<Circle>().Single().Id);
        Invoke(form, "OnFilterChanged", null, EventArgs.Empty);
        Assert.Equal(2, view.Symmetry!.Lines.Count);

        using var shown = Capture(view);
        menu.Checked = false;
        Assert.Null(view.Symmetry);
        using var hidden = Capture(view);
        Assert.True(CountDifferent(shown, hidden) > 100);
        form.Close();
    });

    private static T Field<T>(CadConverterForm form, string name) =>
        TestReflection.Field<T>(typeof(CadConverterForm), form, name);

    private static void Invoke(CadConverterForm form, string name, params object?[] args) =>
        typeof(CadConverterForm).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(form, args);

    private static Bitmap Capture(Control view)
    {
        var bitmap = new Bitmap(view.Width, view.Height);
        view.DrawToBitmap(bitmap, new Rectangle(Point.Empty, view.Size));
        return bitmap;
    }

    private static int CountDifferent(Bitmap a, Bitmap b)
    {
        var count = 0;
        for (var x = 0; x < a.Width; x++)
            for (var y = 0; y < a.Height; y++)
                if (a.GetPixel(x, y) != b.GetPixel(x, y))
                    count++;
        return count;
    }

    private static Drawing PlateWithCornerHole() => new("1001 A01 PT01",
        ConvertGeometry.ToProgram(new List<Entity>
        {
            new Circle(2, 1, 0.5),
            new Line(0, 0, 10, 0),
            new Line(10, 0, 10, 6),
            new Line(10, 6, 0, 6),
            new Line(0, 6, 0, 0),
        }));
}
