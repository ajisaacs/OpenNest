using System.Collections.Generic;
using OpenNest.CNC;
using OpenNest.Engine.Jobs;
using OpenNest.Engine.Jobs.Placement;
using OpenNest.Geometry;

namespace OpenNest.Engine.Tests.Fill;

/// <summary>
/// Plain rectangles as converted files hold them: entered partway along a side, in relative
/// moves. Adding the moves up bends that side in the last digits where the cut starts, and the
/// spacing outline grew a full circle there, so copies were set too close or on each other.
/// </summary>
public class SidesInPiecesFillTests
{
    // Each start, then each move, relative to the last.
    public static TheoryData<double, double, double, double[]> Rectangles() => new()
    {
        { 0.25, 21.25, 48, [-1.4285, -0.5056, -0.03, 0, 0, 8.341, 4.326, 0, 0, -8.341, -4.296, 0] },
        { 0.125, 21.25, 48, [-1.098, 0.0305, 0, -1.1686, -8.61, 0, 0, 4.027, 8.61, 0, 0, -2.8584] },
        { 0.3, 24, 48, [0.4492, 0.8937, 0, -4.6441, -4.993, 0, 0, 5.186, 4.993, 0, 0, -0.5419] },
    };

    private static int Fill(Drawing drawing, double spacing, double width, double length)
    {
        var plate = new Plate(new Size(width, length)) { PartSpacing = spacing };

        var parts = PlateFillService.FillItem(
            PlateFillService.DefaultStrategy, plate, new NestItem { Drawing = drawing },
            plate.WorkArea(), null, default);

        Assert.Empty(NestLayoutCheck.Validate(
            new() { (plate, parts) },
            new Dictionary<Drawing, (string, int)> { [drawing] = (drawing.Name, parts.Count) }));
        return parts.Count;
    }

    [Theory]
    [MemberData(nameof(Rectangles))]
    public void ARectangleEnteredMidSide_FillsLikeOneEnteredAtACorner(
        double spacing, double width, double length, double[] moves)
    {
        var midSide = new Program(Mode.Incremental);
        midSide.Codes.Add(new RapidMove(new Vector(moves[0], moves[1])));
        for (var i = 2; i < moves.Length; i += 2)
            midSide.Codes.Add(new LinearMove(new Vector(moves[i], moves[i + 1])));
        var bounds = midSide.BoundingBox();
        var corner = new Program();
        corner.MoveTo(0, 0);
        corner.LineTo(bounds.Length, 0);
        corner.LineTo(bounds.Length, bounds.Width);
        corner.LineTo(0, bounds.Width);
        corner.LineTo(0, 0);

        Assert.Equal(
            Fill(new Drawing("corner", corner), spacing, width, length),
            Fill(new Drawing("mid-side", midSide), spacing, width, length));
    }
}
