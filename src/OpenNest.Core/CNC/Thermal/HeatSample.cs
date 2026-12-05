namespace OpenNest.CNC.Thermal
{
    /// <summary>
    /// Heat from a moment of cutting: the cell under the torch, and the torch's position between
    /// cell centers (<see cref="X"/> and <see cref="Y"/>, 0 to 1, from column
    /// <see cref="Left"/> and row <see cref="Lower"/>).
    /// </summary>
    internal readonly record struct HeatSample(int Cell, int Left, int Lower, float X, float Y, float Rise);
}
