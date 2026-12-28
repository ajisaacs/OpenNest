using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using OpenNest.Controls;
using OpenNest.Converters;
using OpenNest.Geometry;
using Program = OpenNest.CNC.Program;

namespace OpenNest.WinForms.Tests.Controls;

/// <summary>
/// Title block text has arcs a few hundredths of a pixel long on screen. GDI+ throws "Out of
/// memory" stroking one of those, or a circle that small, with a dashed pen.
/// </summary>
public class TinyArcPaintTests
{
    private static readonly Color DisplayColor = Color.FromArgb(120, 200, 220);

    public enum Dashed
    {
        Display,
        Excluded,
        SimplifierHighlight,
    }

    [Theory]
    [InlineData(Dashed.Display)]
    [InlineData(Dashed.Excluded)]
    [InlineData(Dashed.SimplifierHighlight)]
    public void ConverterPaintsTinyDashedArcsAndCircles(Dashed drawnAs) => RunSta(() =>
    {
        using var view = View(drawnAs, TinyCurves(-100));
        using var image = new Bitmap(400, 400);
        using var g = Graphics.FromImage(image);
        view.PaintTo(g);
    });

    [Fact]
    public void ConverterStillDrawsVisibleDashedCurvesRound() => RunSta(() =>
    {
        var arc = new Arc(200, -200, 100, 0, System.Math.PI);
        var circle = new Circle(200, -200, 50);
        using var view = View(Dashed.Display, [arc, circle]);
        using var image = new Bitmap(400, 400);
        using var g = Graphics.FromImage(image);
        view.PaintTo(g);

        // Graph y points down, so the arc's top is 100 px above its center.
        Assert.True(Lit(image, 200, 100), "The arc's top is missing.");
        Assert.True(Lit(image, 200, 150), "The circle's top is missing.");
        Assert.True(Lit(image, 200, 250), "The circle's bottom is missing.");
    });

    [Fact]
    public void PlatePaintsTinyDisplayOnlyArcsAndCircles() => RunSta(() =>
    {
        // Each on its own: GDI+ only fails when nothing larger is stroked with it.
        foreach (var curve in TinyCurves(20))
        {
            using var image = PaintPlate(curve);
        }
    });

    [Fact]
    public void PlateStillDrawsVisibleDisplayOnlyArcsRound() => RunSta(() =>
    {
        using var image = PaintPlate(new Arc(50, 50, 30, 0, System.Math.PI));
        var fill = image.GetPixel(50, 50).ToArgb();
        Assert.Contains(Enumerable.Range(44, 13), x => image.GetPixel(x, 80).ToArgb() != fill);
    });

    private static Bitmap PaintPlate(Entity displayOnly)
    {
        var drawing = new Drawing("Synthetic", Square(100)) { SourceEntities = [displayOnly] };
        drawing.EntityRoles[displayOnly.Id] = EntityRole.Display;
        using var view = new PlateView();
        view.Matrix = new Matrix();
        var image = new Bitmap(120, 120);
        using var g = Graphics.FromImage(image);
        LayoutPart.Create(new Part(drawing), view).Draw(g);
        return image;
    }

    // Sizes in pixels, one unit to a pixel.
    private static List<Entity> TinyCurves(double y)
    {
        var curves = new List<Entity>();
        foreach (var radius in new[] { 0.004, 0.02, 0.05, 0.1, 0.2, 0.35, 0.7, 3 })
        {
            // Whether a circle fails also depends on where it falls within a pixel.
            for (var i = 0; i < 10; i++)
                curves.Add(new Circle(20 + i * 1.13, y + i * 1.37, radius));
            foreach (var sweep in new[] { 0.01, 0.04, 0.17, 0.5, 1.6, 3.8 })
                curves.Add(new Arc(30 + radius, y + sweep, radius, 0.3, 0.3 + sweep));
        }
        return curves;
    }

    private static PaintedEntityView View(Dashed drawnAs, List<Entity> entities)
    {
        foreach (var entity in entities)
            entity.Layer = Layer.Default;
        var view = new PaintedEntityView { Size = new System.Drawing.Size(400, 400), Entities = entities };
        Assert.Equal(1f, view.ViewScale);
        switch (drawnAs)
        {
            case Dashed.Display:
                view.EntityRoles = entities.ToDictionary(e => e.Id, _ => EntityRole.Display);
                break;
            case Dashed.Excluded:
                view.ExcludedIds = entities.Select(e => e.Id).ToHashSet();
                foreach (var entity in entities)
                    entity.IsVisible = false;
                break;
            case Dashed.SimplifierHighlight:
                view.SimplifierHighlight = entities;
                view.SimplifierPreview = new Arc(0, 0, 50, 0, 1);
                break;
        }
        return view;
    }

    private static Program Square(double size)
    {
        var program = new Program();
        program.MoveTo(0, 0);
        program.LineTo(size, 0);
        program.LineTo(size, size);
        program.LineTo(0, size);
        program.LineTo(0, 0);
        return program;
    }

    // A dash gap may fall on the point itself, so look along the stroke beside it.
    private static bool Lit(Bitmap image, int x, int y) =>
        Enumerable.Range(x - 6, 13).Any(i => Enumerable.Range(y - 1, 3)
            .Any(j => IsDisplayColor(image.GetPixel(i, j))));

    private static bool IsDisplayColor(Color color) => color.ToArgb() == DisplayColor.ToArgb();

    private static void RunSta(System.Action action) =>
        StaTestThread.Run(action, TimeSpan.FromSeconds(30), "Tiny arc paint test timed out.");

    private sealed class PaintedEntityView : EntityView
    {
        public void PaintTo(Graphics g)
        {
            origin = new PointF(0, 0);
            OnPaint(new PaintEventArgs(g, new Rectangle(0, 0, 400, 400)));
        }
    }
}
