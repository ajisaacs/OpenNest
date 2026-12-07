using OpenNest.Geometry;

namespace OpenNest.Tests;

/// <summary>Checks shared by the tests that replay a post's G-code.</summary>
internal static class ReplayAssert
{
    /// <summary>
    /// Mid-line (or at an arc's start), the point just right of travel is in the part under G41
    /// and the point just left of it under G42; the other side is the kerf's.
    /// </summary>
    internal static void PartOnCompensatedSide(Cincinnati.CincinnatiReplay.CutMove move, System.Func<Vector, bool> inPart)
    {
        Vector at, travel;
        if (move.Center is { } center)
        {
            at = move.From;
            var radial = move.From - center;
            travel = move.Clockwise ? new Vector(radial.Y, -radial.X) : new Vector(-radial.Y, radial.X);
        }
        else
        {
            at = (move.From + move.To) * 0.5;
            travel = move.To - move.From;
        }

        var length = System.Math.Sqrt(travel.X * travel.X + travel.Y * travel.Y);
        var right = new Vector(travel.Y / length, -travel.X / length);
        var partSide = move.Compensation == "G41" ? right : new Vector(-right.X, -right.Y);

        Xunit.Assert.True(inPart(at + partSide * 0.01), $"Part is not on the compensated side at {at}");
        Xunit.Assert.False(inPart(at - partSide * 0.01), $"Kerf side is in the part at {at}");
    }
}
