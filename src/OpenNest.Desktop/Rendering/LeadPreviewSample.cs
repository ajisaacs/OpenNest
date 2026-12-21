using OpenNest.CNC;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Geometry;

namespace OpenNest.Desktop.Rendering;

/// <summary>
/// The sample part both lead previews draw (WinForms <c>LeadPreview</c>, Avalonia's Cutting
/// Settings dialog): a rectangle with one round hole, each contour with the leads the cutting
/// settings would give it at its point. The part is sized from how far the leads reach, so they
/// stay readable whatever their size. Each toolkit measures the lead paths it draws and passes
/// their reach to <see cref="For"/>.
/// </summary>
/// <param name="HoleCenter">The hole's center; the part's lower left corner is the origin.</param>
/// <param name="OutsidePoint">Where the outside leads meet the perimeter (its right edge).</param>
/// <param name="HolePoint">Where the hole's leads meet it (its rightmost point).</param>
public sealed record LeadPreviewSample(double Width, double Height, Vector HoleCenter,
    double HoleRadius,
    Vector OutsidePoint, Vector HolePoint)
{
    /// <summary>Perimeters run CW and holes CCW, as most parts are drawn.</summary>
    public static readonly RotationType OutsideTurn =
        ContourCuttingStrategy.LeadTurn(ContourType.External, RotationType.CW);

    public static readonly RotationType HoleTurn =
        ContourCuttingStrategy.LeadTurn(ContourType.Internal, RotationType.CCW);

    /// <summary>The direction the outside leads leave their point: +X, out of the right
    /// edge.</summary>
    public const double OutsideNormal = 0;

    /// <summary>The direction the hole's leads leave their point: -X, into the hole.</summary>
    public const double HoleNormal = System.Math.PI;

    /// <summary>
    /// The sample sized for leads reaching <paramref name="outsideReach"/> from the perimeter and
    /// <paramref name="holeReach"/> from the hole: the hole holds its own leads with room to
    /// spare, and the part holds the hole.
    /// </summary>
    public static LeadPreviewSample For(double outsideReach, double holeReach)
    {
        var unit = System.Math.Max(System.Math.Max(outsideReach, holeReach), 0.1);
        var holeRadius = System.Math.Max(holeReach * 1.4, unit * 0.6);
        var height = 2 * holeRadius + 2 * unit;
        var width = height * 1.6;
        var holeCenter = new Vector(width * 0.4, height / 2);
        return new LeadPreviewSample(width, height, holeCenter, holeRadius,
            new Vector(width, height / 2), new Vector(holeCenter.X + holeRadius, holeCenter.Y));
    }

    /// <summary>
    /// A contour's leads at <paramref name="point"/> as a program: the lead-in, then the lead-out
    /// leaving from where the cut ends, back at the lead-in's contour point.
    /// </summary>
    public static Program LeadProgram(LeadIn leadIn, LeadOut leadOut, Vector point, double normal,
        RotationType turn)
    {
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(point));
        if (leadIn != null)
            program.Codes.AddRange(leadIn.Generate(point, normal, turn));
        program.Codes.Add(new RapidMove(point));
        if (leadOut != null)
            program.Codes.AddRange(leadOut.Generate(point, normal, turn));
        return program;
    }

    /// <summary>Where the lead-in pierces; the contour point itself with no lead-in.</summary>
    public static Vector Pierce(LeadIn leadIn, Vector point, double normal, RotationType turn) =>
        leadIn?.GetPiercePoint(point, normal, turn) ?? point;

    /// <summary>How far a box (around leads drawn at the origin) reaches from the origin.</summary>
    public static double Reach(double left, double top, double right, double bottom) =>
        System.Math.Max(
            System.Math.Max(System.Math.Abs(left), System.Math.Abs(right)),
            System.Math.Max(System.Math.Abs(top), System.Math.Abs(bottom)));
}
