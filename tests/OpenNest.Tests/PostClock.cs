namespace OpenNest.Tests;

/// <summary>A fixed time for post headers, so two posts compared whole never differ by a clock tick.</summary>
internal static class PostClock
{
    public static DateTime Fixed() => new(2026, 12, 21, 8, 30, 0);
}
