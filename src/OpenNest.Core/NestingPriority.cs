namespace OpenNest;

/// <summary>
/// A drawing's nesting priority places higher numbers first and starts at <see cref="Default"/>,
/// so a part can go after the others as easily as before them. Files, the drawing library and
/// its database store the difference from the default instead: zero there has always meant "not
/// set", so everything saved when the default was zero keeps its order beside new drawings.
/// </summary>
public static class NestingPriority
{
    /// <summary>The priority of a drawing nobody has ranked.</summary>
    public const int Default = 10;

    /// <summary>The stored value for <paramref name="priority"/>: its difference from the default.</summary>
    public static int ToStored(int priority) => Saturate((long)priority - Default);

    /// <summary>The priority a stored difference from the default stands for.</summary>
    public static int FromStored(int stored) => Saturate((long)stored + Default);

    private static int Saturate(long value) => (int)System.Math.Clamp(value, int.MinValue, int.MaxValue);
}
