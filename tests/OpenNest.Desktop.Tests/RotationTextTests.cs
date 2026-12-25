namespace OpenNest.Desktop.Tests;

public class RotationTextTests
{
    [Theory]
    [InlineData(0, 0, 0, false, "Any")]
    [InlineData(0, 90, 0, true, "Any")]
    [InlineData(0, 90, 90, false, "0–90° by 90°")]
    [InlineData(0, 270, 90, true, "0–270° by 90°, +180°")]
    [InlineData(45, 45, 90, false, "45° only")]
    [InlineData(0, 45, 90, false, "0° only")]
    [InlineData(90, 0, 15, false, "Not valid")]
    public void ShortSaysWhichRotationsAreAllowed(double start, double end, double step, bool allow180, string expected) =>
        Assert.Equal(expected, RotationText.Short(start, end, step, allow180));
}
