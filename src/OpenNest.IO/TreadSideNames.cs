namespace OpenNest.IO
{
    /// <summary>A drawing's tread side as a <c>.nest</c> file stores it.</summary>
    internal static class TreadSideNames
    {
        public static string Format(TreadSide side) => side switch
        {
            TreadSide.Up => "up",
            TreadSide.Down => "down",
            _ => null,
        };

        public static TreadSide Parse(string name) => name?.Trim().ToLowerInvariant() switch
        {
            "up" => TreadSide.Up,
            "down" => TreadSide.Down,
            _ => TreadSide.NotSet,
        };
    }
}
