using System;
using System.Collections.Generic;
using System.Drawing;

namespace OpenNest.Desktop.Rendering;

/// <summary>One snowflake in screen pixels; <see cref="Alpha"/> is its opacity out of 255.</summary>
public readonly record struct Snowflake(float X, float Y, float Radius, int Alpha)
{
    public RectangleF Bounds => new(X - Radius, Y - Radius, Radius * 2, Radius * 2);
}

/// <summary>
/// The drifting snow a scheme with <see cref="ColorScheme.Snowfall"/> shows behind the plate.
/// Where every flake is follows from the time alone, so a repaint between frames moves nothing.
/// </summary>
public static class Snowfall
{
    private const int MaxFlakes = 320;
    private const float PixelsPerFlake = 6000;
    private const float MaxRadius = 3.4f;

    private readonly record struct Seed(float Across, float Down, float Depth, float Phase);

    private static readonly Seed[] seeds = CreateSeeds();

    /// <summary>The flakes over a view of <paramref name="size"/> pixels, evenly dense at any size.</summary>
    public static IEnumerable<Snowflake> At(double seconds, Size size)
    {
        if (size.Width <= 0 || size.Height <= 0)
            yield break;

        var count = System.Math.Clamp((int)((float)size.Width * size.Height / PixelsPerFlake), 1, MaxFlakes);
        for (var i = 0; i < count; i++)
            yield return Place(seeds[i], seconds, size);
    }

    // Nearer flakes (depth 1) are larger, brighter and faster than far ones (depth 0).
    private static Snowflake Place(Seed seed, double seconds, Size size)
    {
        var speed = 14 + 22 * seed.Depth;
        var sway = 10 * System.Math.Sin(seconds * 0.6 + seed.Phase);

        // Flakes wrap only once wholly out of view, above and below.
        var fall = size.Height + 2 * MaxRadius;
        var y = (seed.Down * fall + seconds * speed) % fall - MaxRadius;

        return new Snowflake((float)(seed.Across * size.Width + sway), (float)y,
            1.4f + (MaxRadius - 1.4f) * seed.Depth, (int)(100 + 100 * seed.Depth));
    }

    private static Seed[] CreateSeeds()
    {
        var random = new Random(1225);
        var created = new Seed[MaxFlakes];
        for (var i = 0; i < created.Length; i++)
            created[i] = new Seed(random.NextSingle(), random.NextSingle(), random.NextSingle(),
                random.NextSingle() * 2 * MathF.PI);
        return created;
    }
}
