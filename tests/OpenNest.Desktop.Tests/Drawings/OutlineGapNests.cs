using OpenNest.CNC;

namespace OpenNest.Desktop.Tests.Drawings;

internal static class OutlineGapNests
{
    /// <summary>A 10 x 10 square whose last cut stops <paramref name="gap"/> short of its start.</summary>
    public static Program OpenSquare(double gap)
    {
        var program = new Program();
        program.MoveTo(0, 0);
        program.LineTo(10, 0);
        program.LineTo(10, 10);
        program.LineTo(0, 10);
        program.LineTo(0, gap);
        program.Mode = Mode.Incremental;
        return program;
    }

    /// <summary>Gives <paramref name="drawing"/> and its placed parts an open outline.</summary>
    public static void Open(Nest nest, Drawing drawing, double gap)
    {
        drawing.Program = OpenSquare(gap);
        foreach (var part in nest.Plates.SelectMany(plate => plate.Parts).Where(part => part.BaseDrawing == drawing))
            part.Update();
    }
}
