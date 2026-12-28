using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using OpenNest.Controls;
using OpenNest.Forms;
using OpenNest.Geometry;
using OpenNest.IO;
using static OpenNest.WinForms.Tests.FormTesting;

namespace OpenNest.WinForms.Tests.Forms;

/// <summary>
/// A file's text turned to geometry is engraved where, and turned the way, the view shows it.
/// The font's only letter, L, is a unit tall and half as wide.
/// </summary>
public class CadConverterTextEngravingTests
{
    private static readonly Vector Anchor = new(5, 5);

    // "LLLL" is 3.5 long: each letter starts 1 after the last, and the L is half as wide.
    [Theory]
    [InlineData(0, 5, 5, 8.5, 6)]
    [InlineData(90, 4, 5, 5, 8.5)]
    [InlineData(180, 1.5, 4, 5, 5)]
    [InlineData(270, 5, 1.5, 6, 5)]
    public void Text_IsEngravedTurnedAsDrawn(
        double degrees, double left, double bottom, double right, double top) =>
        AssertBox(
            Engrave(Text(degrees, StringAlignment.Near, StringAlignment.Far)),
            left, bottom, right, top);

    // Reading up, the text runs along Y and its height lies to the left of it.
    [Theory]
    [InlineData(StringAlignment.Near, StringAlignment.Near, 5, 5)]
    [InlineData(StringAlignment.Center, StringAlignment.Center, 4.5, 3.25)]
    [InlineData(StringAlignment.Far, StringAlignment.Far, 4, 1.5)]
    public void TurnedText_KeepsItsAlignmentAboutItsPosition(
        StringAlignment horizontal, StringAlignment vertical, double left, double bottom) =>
        AssertBox(
            Engrave(Text(90, horizontal, vertical)), left, bottom, left + 1, bottom + 3.5);

    // A line starts five thirds of the height below the last. "LLLL" is 3.5 long and "L" 0.5.
    [Theory]
    [InlineData(StringAlignment.Near, StringAlignment.Near, 5, 5, 5)]
    [InlineData(StringAlignment.Center, StringAlignment.Center, 3.25, 4.75, 5 + 4 / 3.0)]
    [InlineData(StringAlignment.Far, StringAlignment.Far, 1.5, 4.5, 5 + 8 / 3.0)]
    public void EachLine_IsEngravedBelowTheLastAndAlignedByItself(
        StringAlignment horizontal, StringAlignment vertical,
        double firstLeft, double secondLeft, double top)
    {
        var text = Text(0, horizontal, vertical);
        text.Value = "LLLL\nL";

        var engraved = Engrave(text).ToLookup(line => line.BoundingBox.Bottom > top - 1.5);

        AssertBox(engraved[true], firstLeft, top - 1, firstLeft + 3.5, top);
        AssertBox(engraved[false], secondLeft, top - 8 / 3.0, secondLeft + 0.5, top - 5 / 3.0);
    }

    // The text's far end, or its middle when centered, and the same distance the other way.
    [Theory]
    [InlineData(0, StringAlignment.Near, 7, 5.3, 3, 5.3)]
    [InlineData(90, StringAlignment.Near, 4.7, 7, 7, 5.3)]
    [InlineData(180, StringAlignment.Near, 3, 4.7, 7, 5.3)]
    [InlineData(0, StringAlignment.Far, 3, 5.3, 7, 5.3)]
    [InlineData(0, StringAlignment.Center, 4, 5.3, 8, 5.3)]
    public void RightClick_FindsTextWhereItIsDrawn(
        double degrees, StringAlignment horizontal,
        double onX, double onY, double offX, double offY) =>
        ArchUnitsTests.RunSta(() =>
        {
            using var view = SheetView();
            var text = Text(degrees, horizontal, StringAlignment.Far);
            view.Texts = [text];

            Assert.Same(text, TextAt(view, new Vector(onX, onY)));
            Assert.Null(TextAt(view, new Vector(offX, offY)));
        });

    [Theory]
    [InlineData(StringAlignment.Near, 5.3, 2.8, 5.3, 1.3)]
    [InlineData(StringAlignment.Far, 5.3, 7.2, 5.3, 4)]
    public void RightClick_FindsEveryLine(
        StringAlignment vertical, double onX, double onY, double offX, double offY) =>
        ArchUnitsTests.RunSta(() =>
        {
            using var view = SheetView();
            var text = Text(0, StringAlignment.Near, vertical);
            text.Value = "LLLL\nL";
            view.Texts = [text];

            Assert.Same(text, TextAt(view, new Vector(onX, onY)));
            Assert.Null(TextAt(view, new Vector(offX, offY)));

            // No wider than its longest line.
            Assert.Null(TextAt(view, new Vector(8.5, onY)));
        });

    private static EntityView SheetView()
    {
        var view = new EntityView { Size = new System.Drawing.Size(500, 500) };
        view.Entities.Add(new Line(new Vector(0, 0), new Vector(10, 0)));
        view.Entities.Add(new Line(new Vector(0, 10), new Vector(10, 10)));
        view.CreateControl();
        view.ZoomToFit();
        return view;
    }

    private static CadText Text(
        double degrees, StringAlignment horizontal, StringAlignment vertical) => new()
        {
            Position = Anchor,
            Value = "LLLL",
            Height = 1,
            Rotation = OpenNest.Math.Angle.ToRadians(degrees),
            HAlign = horizontal,
            VAlign = vertical,
        };

    private static object? TextAt(EntityView view, Vector point) =>
        typeof(EntityView)
            .GetMethod("HitTestText", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(view, [view.PointWorldToControl(point)]);

    // Converts the text on a plain 10 x 10 part and returns what was added.
    private static List<Entity> Engrave(CadText text)
    {
        List<Entity> added = [];
        ArchUnitsTests.RunSta(() =>
        {
            using var form = new CadConverterForm();
            Show(form);
            form.LoadDrawings([Square()]);
            Field("cachedChrFont").SetValue(form, Font());
            var item = ((FileListControl)Field("fileList").GetValue(form)!).SelectedItem!;
            item.Texts.Add(text);

            typeof(CadConverterForm)
                .GetMethod(
                    "OnTextConvertRequested", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(form, [null, text]);

            Assert.Empty(item.Texts);
            added = item.Entities.Where(e => e.Layer.Name == "ENGRAVE").ToList();
            form.Close();
        });
        return added;
    }

    private static void AssertBox(
        IEnumerable<Entity> engraved, double left, double bottom, double right, double top)
    {
        var box = engraved.GetBoundingBox();
        Assert.Equal(left, box.Left, 6);
        Assert.Equal(bottom, box.Bottom, 6);
        Assert.Equal(right, box.Right, 6);
        Assert.Equal(top, box.Top, 6);
    }

    private static FieldInfo Field(string name) =>
        typeof(CadConverterForm).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static Drawing Square()
    {
        var layer = new Layer("0") { IsVisible = true };
        var entities = new List<Entity>
        {
            new Line(0, 0, 10, 0), new Line(10, 0, 10, 10),
            new Line(10, 10, 0, 10), new Line(0, 10, 0, 0),
        };
        entities.ForEach(e => e.Layer = layer);
        var square = new CadImportResult { Entities = entities, Name = "square" };
        return CadImporter.BuildDrawing(square, entities, [], 1, null, null);
    }

    // A made-up font file: a name, a table of one letter and that letter's one stroke.
    private static ChrFont Font()
    {
        const int glyph = 0x60;
        var data = new byte[glyph + 92 + 3 * 6];
        Encoding.Unicode.GetBytes("Test").CopyTo(data, 0);
        data[0x40] = (byte)'L';
        data[0x42] = glyph;

        void Write(int offset, int value) =>
            (data[offset], data[offset + 1]) = ((byte)(value >> 8), (byte)value);
        Write(glyph + 30, 5000);
        Write(glyph + 44, 5000);
        var stroke = new[] { (1, 0, 5000), (1, 0, 0), (5, 2500, 0) };
        for (var i = 0; i < stroke.Length; i++)
        {
            var (kind, x, y) = stroke[i];
            Write(glyph + 92 + i * 6, kind);
            Write(glyph + 94 + i * 6, x);
            Write(glyph + 96 + i * 6, y);
        }

        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, data);
            return ChrFont.Read(path);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
