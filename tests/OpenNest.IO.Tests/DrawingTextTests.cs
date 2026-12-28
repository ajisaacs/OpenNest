using OpenNest.IO;

namespace OpenNest.IO.Tests;

/// <summary>Texts read as CAD shows them, with nothing written on the drawing lost.</summary>
public class DrawingTextTests
{
    [Theory]
    [InlineData(@"\A1;1.38", "1.38")]
    [InlineData(@"{\Fromanj.shx;5.00\P(TYP.)}", "5.00\n(TYP.)")]
    [InlineData(@"{\fArial|b0|i0;\H1.25x;ACME\H1.0x;\P\H0.75x;Plant 2}", "ACME\nPlant 2")]
    [InlineData(@"\LFLAT PATTERN\l\P\pi0.1;UP 90", "FLAT PATTERN\nUP 90")]
    [InlineData("STEEL\r\\PSHEET", "STEEL\nSHEET")]
    [InlineData(@"BURRS\P  AND SLAG. ", "BURRS\n  AND SLAG.")]
    [InlineData(@"A\~B", "A B")]
    [InlineData("  {Plain}  ", "Plain")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void MText_LeavesOutFormattingAndKeepsItsLines(string raw, string expected) =>
        Assert.Equal(expected, DrawingText.FromMText(raw));

    // A semicolon further on does not make words after a code part of it.
    [Theory]
    [InlineData(@"SHEET 1\PSHEET 2; SHEET 3", "SHEET 1\nSHEET 2; SHEET 3")]
    [InlineData(@"{\LFLAT PATTERN\fArial|b0;\PUP}", "FLAT PATTERN\nUP")]
    [InlineData(@"\HOLES {\H0.2;4}", @"\HOLES 4")]
    public void MText_KeepsTheWordsBetweenCodes(string raw, string expected) =>
        Assert.Equal(expected, DrawingText.FromMText(raw));

    [Theory]
    [InlineData(@"\A1;11{\H1.000000x;\S5/8;}", "11 5/8")]
    [InlineData(@"\A1;8{\H0.7x;\S19/32;} WAS 6{\H0.7x;\S19/32;}", "8 19/32 WAS 6 19/32")]
    [InlineData(@"ALL RADIUS {\S1/4;}"" UNLESS NOTED", "ALL RADIUS 1/4\" UNLESS NOTED")]
    [InlineData(@"%%c{\S7#32;}", "\u00D87/32")]
    [InlineData(@"\A1;.375\S+.010^-.004;", ".375 +.010 -.004")]
    [InlineData(@"5""\S+1^-0;", "5\" +1 -0")]
    [InlineData(@"2{\H0.75x;\S5/8;}{\H0.375;\S+1\/8^-0;}", "2 5/8 +1/8 -0")]
    [InlineData(@"2\S5/8", @"2\S5/8")]
    public void MText_WritesStackedNumbersOut(string raw, string expected) =>
        Assert.Equal(expected, DrawingText.FromMText(raw));

    // The symbol font lasts until the next font or the end of its braces.
    [Theory]
    [InlineData(@"{6X \fAIGDT|b0|i0;\H0.25;n\fArial|b0|i0;.22 in}", "6X \u00D8.22 in")]
    [InlineData(@"UP 45{\fAIGDT|b0;~} in", "UP 45\u00B0 in")]
    [InlineData(@"{\Famgdt.shx;n}one", "\u00D8one")]
    public void MText_ReadsTheSymbolFont(string raw, string expected) =>
        Assert.Equal(expected, DrawingText.FromMText(raw));

    [Theory]
    [InlineData("%%c.89 %%C", "\u00D8.89 \u00D8")]
    [InlineData("45%%d %%D", "45\u00B0 \u00B0")]
    [InlineData("%%p.03 %%P", "\u00B1.03 \u00B1")]
    [InlineData("%%128.063 1%%127 %%129.5", "\u00B1.063 1\u00B0 \u00D8.5")]
    [InlineData("%%uPARTS%%U %%oLIST%%O", "PARTS LIST")]
    [InlineData("10%%% OFF", "10% OFF")]
    [InlineData("100%%065", "100A")]
    [InlineData(@"\U+22050.220 90\U+00B0", "\u00D80.220 90\u00B0")]
    [InlineData("\u2300.5", "\u00D8.5")]
    [InlineData("50%% 7 %%x %%12 %%999", "50%% 7 %%x %%12 %%999")]
    [InlineData("90%%", "90%%")]
    [InlineData(@"\U+22", @"\U+22")]
    public void SymbolCodes_AreReadInBothKindsOfText(string raw, string expected)
    {
        Assert.Equal(expected, DrawingText.FromText(raw));
        Assert.Equal(expected, DrawingText.FromMText(raw));
    }

    // A path in a title block, which a TEXT stores as it is and an MTEXT with doubled slashes.
    [Theory]
    [InlineData(@"N:\Parts\Assembly {2}\1001.dwg", false)]
    [InlineData(@"N:\\Parts\\Assembly \{2\}\\1001.dwg", true)]
    public void BackslashesOnTheDrawing_AreKept(string raw, bool isMText) =>
        Assert.Equal(
            @"N:\Parts\Assembly {2}\1001.dwg",
            isMText ? DrawingText.FromMText(raw) : DrawingText.FromText(raw));

    [Theory]
    [InlineData(@"\unterminated")]
    [InlineData(@"\H0.2 no end")]
    [InlineData(@"trailing \")]
    public void UnknownCodes_AreKept(string raw) =>
        Assert.Equal(raw, DrawingText.FromMText(raw));
}
