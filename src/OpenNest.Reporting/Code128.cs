using System.Collections.Immutable;

namespace OpenNest.Reporting;

/// <summary>
/// Code 128 symbols for printable ASCII: subset B, switching to subset C for runs of four or more
/// digits (two digits per symbol). PDFsharp has no barcodes, so the writer draws the bars itself.
/// </summary>
public static class Code128
{
    public const int StartB = 104;
    public const int StartC = 105;
    public const int CodeB = 100;
    public const int CodeC = 99;
    public const int Stop = 106;

    /// <summary>Clear space each side of the bars, in modules, so a scanner finds the start.</summary>
    public const int QuietZone = 10;

    // Bar, space, bar, space, bar, space widths in modules for each symbol value; the stop symbol
    // has a final bar. Every symbol is 11 modules wide, the stop 13.
    private static readonly string[] Patterns =
    [
        "212222", "222122", "222221", "121223", "121322", "131222", "122213", "122312", "132212", "221213",
        "221312", "231212", "112232", "122132", "122231", "113222", "123122", "123221", "223211", "221132",
        "221231", "213212", "223112", "312131", "311222", "321122", "321221", "312212", "322112", "322211",
        "212123", "212321", "232121", "111323", "131123", "131321", "112313", "132113", "132311", "211313",
        "231113", "231311", "112133", "112331", "132131", "113123", "113321", "133121", "313121", "211331",
        "231131", "213113", "213311", "213131", "311123", "311321", "331121", "312113", "312311", "332111",
        "314111", "221411", "431111", "111224", "111422", "121124", "121421", "141122", "141221", "112214",
        "112412", "122114", "122411", "142112", "142211", "241211", "221114", "413111", "241112", "134111",
        "111242", "121142", "121241", "114212", "124112", "124211", "411212", "421112", "421211", "212141",
        "214121", "412121", "111143", "111341", "131141", "114113", "114311", "411113", "411311", "113141",
        "114131", "311141", "411131", "211412", "211214", "211232", "2331112",
    ];

    /// <summary>The module widths of a symbol value: bars at even indexes, spaces at odd ones.</summary>
    public static ReadOnlySpan<char> Pattern(int value) => Patterns[value];

    /// <summary>True when every character is printable ASCII (space to tilde) and there is at least one.</summary>
    public static bool CanEncode(string? text) =>
        !string.IsNullOrEmpty(text) && text.All(c => c is >= ' ' and <= '~');

    /// <summary>
    /// The symbol values for <paramref name="text"/>, start to stop, checksum included. Throws
    /// <see cref="ArgumentException"/> for text <see cref="CanEncode"/> refuses.
    /// </summary>
    public static ImmutableArray<int> Encode(string text)
    {
        if (!CanEncode(text))
            throw new ArgumentException("Code 128 here encodes printable ASCII text only (space to tilde).", nameof(text));
        var values = new List<int>();
        var subset = 0; // 0 none yet, 'B' or 'C'
        var index = 0;
        while (index < text.Length)
        {
            var run = DigitRun(text, index);
            if (run >= 4)
            {
                // An odd run leaves its first digit in subset B, so the rest pair up.
                if (run % 2 == 1)
                {
                    Switch(values, ref subset, 'B');
                    values.Add(text[index] - ' ');
                    index++;
                    run--;
                }
                Switch(values, ref subset, 'C');
                for (var end = index + run; index < end; index += 2)
                    values.Add((text[index] - '0') * 10 + (text[index + 1] - '0'));
                continue;
            }
            Switch(values, ref subset, 'B');
            values.Add(text[index] - ' ');
            index++;
        }
        values.Add(Checksum(values));
        values.Add(Stop);
        return [.. values];
    }

    /// <summary>The start value plus each later value times its position, modulo 103.</summary>
    public static int Checksum(IReadOnlyList<int> values)
    {
        var sum = values[0];
        for (var position = 1; position < values.Count; position++)
            sum += values[position] * position;
        return sum % 103;
    }

    /// <summary>The width of encoded symbols in modules, quiet zones excluded.</summary>
    public static int Modules(ImmutableArray<int> values) =>
        values.Sum(value => Patterns[value].Sum(width => width - '0'));

    /// <summary>The bars of encoded symbols as (start, width) runs in modules from the first bar.</summary>
    public static IEnumerable<(int Start, int Width)> Bars(ImmutableArray<int> values)
    {
        var position = 0;
        foreach (var value in values)
        {
            var pattern = Patterns[value];
            for (var element = 0; element < pattern.Length; element++)
            {
                var width = pattern[element] - '0';
                if (element % 2 == 0)
                    yield return (position, width);
                position += width;
            }
        }
    }

    private static void Switch(List<int> values, ref int subset, char wanted)
    {
        if (subset == wanted)
            return;
        values.Add(subset == 0
            ? wanted == 'C' ? StartC : StartB
            : wanted == 'C' ? CodeC : CodeB);
        subset = wanted;
    }

    private static int DigitRun(string text, int index)
    {
        var end = index;
        while (end < text.Length && char.IsAsciiDigit(text[end]))
            end++;
        return end - index;
    }
}
