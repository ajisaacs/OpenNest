using OpenNest.CNC;

namespace OpenNest.Engine.Tests.NestingEngines;

public static class Shapes
{
    public static Program Polyline(params (double X, double Y)[] points)
    {
        var program = new Program();
        program.Codes.Add(new RapidMove(points[0].X, points[0].Y));
        foreach (var (x, y) in points.Skip(1))
            program.Codes.Add(new LinearMove(x, y));
        program.Codes.Add(new LinearMove(points[0].X, points[0].Y));
        return program;
    }

    public static Program Rectangle(double w, double h) => Polyline((0, 0), (w, 0), (w, h), (0, h));

    public static Program Triangle(double w, double h) => Polyline((0, 0), (w, 0), (w * 0.3, h));

    public static Program LShape(double w, double h, double t) => Polyline((0, 0), (w, 0), (w, t), (t, t), (t, h), (0, h));

    public static Program Disc(double r)
    {
        var program = new Program();
        program.Codes.Add(new RapidMove(r, 0));
        program.Codes.Add(new ArcMove(-r, 0, 0, 0, RotationType.CCW));
        program.Codes.Add(new ArcMove(r, 0, 0, 0, RotationType.CCW));
        return program;
    }

    /// <summary>Stadium: two semicircular ends joined by straight sides, offset from the origin.</summary>
    public static Program Obround(double length, double width)
    {
        var r = width / 2;
        var program = new Program();
        program.Codes.Add(new RapidMove(1 + r, 1));
        program.Codes.Add(new LinearMove(1 + length - r, 1));
        program.Codes.Add(new ArcMove(1 + length - r, 1 + width, 1 + length - r, 1 + r, RotationType.CCW));
        program.Codes.Add(new LinearMove(1 + r, 1 + width));
        program.Codes.Add(new ArcMove(1 + r, 1, 1 + r, 1 + r, RotationType.CCW));
        return program;
    }

    /// <summary>Rectangle with every corner rounded to radius <paramref name="r"/>.</summary>
    public static Program RoundedRectangle(double w, double h, double r)
    {
        var program = new Program();
        program.Codes.Add(new RapidMove(r, 0));
        program.Codes.Add(new LinearMove(w - r, 0));
        program.Codes.Add(new ArcMove(w, r, w - r, r, RotationType.CCW));
        program.Codes.Add(new LinearMove(w, h - r));
        program.Codes.Add(new ArcMove(w - r, h, w - r, h - r, RotationType.CCW));
        program.Codes.Add(new LinearMove(r, h));
        program.Codes.Add(new ArcMove(0, h - r, r, h - r, RotationType.CCW));
        program.Codes.Add(new LinearMove(0, r));
        program.Codes.Add(new ArcMove(r, 0, r, r, RotationType.CCW));
        return program;
    }

    /// <summary>Round head of radius <paramref name="head"/> on a stem <paramref name="stem"/>
    /// wide and <paramref name="length"/> long, the stem's foot centered on the origin.</summary>
    public static Program Lollipop(double head, double stem, double length)
    {
        var half = stem / 2;
        var rise = System.Math.Sqrt(head * head - half * half);
        var program = new Program();
        program.Codes.Add(new RapidMove(-half, 0));
        program.Codes.Add(new LinearMove(half, 0));
        program.Codes.Add(new LinearMove(half, length));
        program.Codes.Add(new ArcMove(-half, length, 0, length + rise, RotationType.CCW));
        program.Codes.Add(new LinearMove(-half, 0));
        return program;
    }

    /// <summary>Disc of radius <paramref name="r"/> cut off straight <paramref name="depth"/>
    /// below its center, with <paramref name="holes"/> holes of radius 0.2 in a row across the
    /// center.</summary>
    public static Program CutDisc(double r, double depth, int holes = 0)
    {
        var half = System.Math.Sqrt(r * r - depth * depth);
        var program = new Program();
        for (var i = 0; i < holes; i++)
        {
            var x = (i - (holes - 1) / 2.0) * 0.6;
            program.Codes.Add(new RapidMove(x + 0.2, 0));
            program.Codes.Add(new ArcMove(x + 0.2, 0, x, 0, RotationType.CCW));
        }
        program.Codes.Add(new RapidMove(-half, -depth));
        program.Codes.Add(new LinearMove(half, -depth));
        program.Codes.Add(new ArcMove(-half, -depth, 0, 0, RotationType.CCW));
        return program;
    }

    public static Program NotchedPartWithEtch()
    {
        var p = new Program();
        p.MoveTo(0, 0); p.LineTo(10, 0); p.LineTo(10, 4); p.LineTo(8, 4); p.LineTo(8, 6);
        p.LineTo(10, 6); p.LineTo(10, 10); p.LineTo(0, 10); p.LineTo(0, 0);
        p.MoveTo(7.5, 5);
        p.Codes.Add(new LinearMove(9, 5) { Layer = LayerType.Scribe });
        return p;
    }

    public static Program Ring(double outerDiameter, double innerDiameter) =>
        new OpenNest.Shapes.RingShape { OuterDiameter = outerDiameter, InnerDiameter = innerDiameter }.GetDrawing().Program;
}
