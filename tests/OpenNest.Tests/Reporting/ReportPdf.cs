using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PdfSharp.Pdf;

namespace OpenNest.Tests.Reporting;

/// <summary>PDF inspection for report tests: PDFsharp for structure, Poppler for text.</summary>
public static class ReportPdf
{
    public static (int, int) EffectiveSize(PdfPage page)
    {
        var box = page.MediaBox;
        var width = (int)System.Math.Round(box.Width);
        var height = (int)System.Math.Round(box.Height);
        return page.Rotate % 180 == 0 ? (width, height) : (height, width);
    }

    public static IEnumerable<string> ContentStreams(PdfPage page)
    {
        foreach (var item in page.Contents.Elements)
        {
            var dictionary = (item as PdfSharp.Pdf.Advanced.PdfReference)?.Value as PdfDictionary
                ?? item as PdfDictionary;
            if (dictionary?.Stream != null)
                yield return Encoding.Latin1.GetString(dictionary.Stream.UnfilteredValue);
        }
    }

    /// <summary>Visual-row text of one page; bbox coordinates avoid platform-specific -layout order.</summary>
    public static string Text(string path, int page) =>
        LayoutPage(Run("-bbox", "-f", Page(page), "-l", Page(page), path, "-"));

    /// <summary>Every page's visual-row text, in order.</summary>
    public static string[] Pages(string path)
    {
        var html = Run("-bbox", path, "-");
        return Regex.Matches(html, @"<page\b[^>]*>.*?</page>", RegexOptions.Singleline)
            .Select(match => LayoutPage(match.Value)).ToArray();
    }

    private static string LayoutPage(string html)
    {
        var rows = new List<(double Top, List<(double Left, string Text)> Words)>();
        foreach (var word in ParseWords(html).OrderBy(word => word.Top).ThenBy(word => word.Left))
        {
            if (rows.Count == 0 || System.Math.Abs(word.Top - rows[^1].Top) > 1.5)
                rows.Add((word.Top, []));
            rows[^1].Words.Add((word.Left, word.Text));
        }
        return string.Join("\n", rows.Select(row => string.Join(" ", row.Words.OrderBy(word => word.Left).Select(word => word.Text)))) + "\n";
    }

    /// <summary>Summary-page card grid geometry, as laid out by <c>NestPdfWriter</c>.</summary>
    public const double CardLeft = 36, CardGap = 8;

    /// <summary>One card's width: 129 four to a row, 266 two to a row.</summary>
    public static double CardWidth(int cardsPerRow) =>
        (540 - (cardsPerRow - 1) * CardGap) / cardsPerRow;

    /// <summary>
    /// Each summary part card's text, lines joined by '\n', in reading order (page, row, column).
    /// A card ends with its "Plates" line, or its last weight line in a report with one plate or
    /// none; header, footer and the weight note are excluded.
    /// </summary>
    /// <param name="cardsPerRow">Two with up to six drawings, where that adds no page.</param>
    public static List<string> PartCards(string path, int cardsPerRow = 4)
    {
        var cardWidth = CardWidth(cardsPerRow);
        var html = Run("-bbox", path, "-");
        var cards = new List<(int Page, double Top, int Column, string Text)>();
        var started = false;
        var pages = Regex.Matches(html, @"<page\b[^>]*>.*?</page>", RegexOptions.Singleline).Select(match => match.Value).ToList();
        for (var page = 0; page < pages.Count; page++)
        {
            if (LayoutPage(pages[page]).Contains("Plate 1 of "))
                break;
            var words = ParseWords(pages[page]);
            var rows = Rows(words);
            // Cards start below the "Parts" heading; long notes can push it past the first page.
            var parts = rows.FindIndex(row => Join(row.Words) == "Parts");
            if (!started && parts < 0)
                continue;
            started = true;
            var top = parts >= 0 ? rows[parts].Top : 0;
            var excluded = rows.Where(row => Join(row.Words) is var text
                    && (text.StartsWith("Weights need", StringComparison.Ordinal)
                        || text.StartsWith("Nest report:", StringComparison.Ordinal)
                        || Regex.IsMatch(text, @"^(Generated \S+ \S+ )?Page \d+ of \d+$")))
                .Select(row => row.Top).ToList();
            for (var column = 0; column < cardsPerRow; column++)
            {
                var left = CardLeft + column * (cardWidth + CardGap);
                var inside = words.Where(word => word.Left >= left - 1
                    && word.Right <= left + cardWidth + 1
                    && word.Top > top + 1
                    && !excluded.Any(row => System.Math.Abs(row - word.Top) <= 1.5)).ToList();
                var lines = new List<string>();
                var start = 0.0;
                var cardRows = Rows(inside);
                for (var index = 0; index < cardRows.Count; index++)
                {
                    var row = cardRows[index];
                    if (lines.Count == 0)
                        start = row.Top;
                    // Poppler reads the narrow spaces around a count's slash as a space or as none.
                    var text = Regex.Replace(Join(row.Words), @"(\d) ?/ ?(\d)", "$1 / $2");
                    lines.Add(text);
                    var next = index + 1 < cardRows.Count ? Join(cardRows[index + 1].Words) : "";
                    if (text.StartsWith("Plates ", StringComparison.Ordinal)
                        || (text.StartsWith("Weight (", StringComparison.Ordinal)
                            && !next.StartsWith("Weight (total) ", StringComparison.Ordinal)
                            && !next.StartsWith("Plates ", StringComparison.Ordinal)))
                    {
                        cards.Add((page, start, column, string.Join("\n", lines)));
                        lines.Clear();
                    }
                }
                Assert.Empty(lines);
            }
        }
        return cards.OrderBy(card => card.Page).ThenBy(card => System.Math.Round(card.Top)).ThenBy(card => card.Column)
            .Select(card => card.Text).ToList();
    }

    private static List<(double Top, List<(double Left, double Top, double Right, double Bottom, string Text)> Words)> Rows(
        IEnumerable<(double Left, double Top, double Right, double Bottom, string Text)> words)
    {
        var rows = new List<(double Top, List<(double Left, double Top, double Right, double Bottom, string Text)> Words)>();
        foreach (var word in words.OrderBy(word => word.Top).ThenBy(word => word.Left))
        {
            if (rows.Count == 0 || System.Math.Abs(word.Top - rows[^1].Top) > 1.5)
                rows.Add((word.Top, []));
            rows[^1].Words.Add(word);
        }
        return rows;
    }

    private static string Join(IEnumerable<(double Left, double Top, double Right, double Bottom, string Text)> words) =>
        string.Join(" ", words.OrderBy(word => word.Left).Select(word => word.Text));

    /// <summary>Words with page-space boxes (points, Y down).</summary>
    public static List<(double Left, double Top, double Right, double Bottom, string Text)> Words(string path, int page) =>
        ParseWords(Run("-bbox", "-f", Page(page), "-l", Page(page), path, "-"));

    private static List<(double Left, double Top, double Right, double Bottom, string Text)> ParseWords(string xml)
    {
        return Regex.Matches(xml, "<word xMin=\"([\\d.]+)\" yMin=\"([\\d.]+)\" xMax=\"([\\d.]+)\" yMax=\"([\\d.]+)\">([^<]*)</word>")
            .Select(match => (Number(match.Groups[1].Value), Number(match.Groups[2].Value), Number(match.Groups[3].Value),
                Number(match.Groups[4].Value), System.Net.WebUtility.HtmlDecode(match.Groups[5].Value)))
            .ToList();
    }

    private static string Page(int page) => page.ToString(CultureInfo.InvariantCulture);

    private static double Number(string value) => double.Parse(value, CultureInfo.InvariantCulture);

    /// <summary>Names the pdftotext to run, instead of the first on PATH that accepts -bbox.</summary>
    public const string ToolVariable = "OPENNEST_PDFTOTEXT";

    private static readonly Lazy<(string Tool, string Problem)> PdfToText = new(FindPdfToText);

    /// <summary>
    /// The pdftotext the text assertions run. PATH can hold more than one: Git for Windows
    /// ships Xpdf's, which has no -bbox, and a shell that puts Git first hides Poppler's.
    /// So the search takes the first that offers -bbox rather than the first it meets.
    /// </summary>
    private static (string Tool, string Problem) FindPdfToText()
    {
        var named = Environment.GetEnvironmentVariable(ToolVariable);
        if (!string.IsNullOrWhiteSpace(named))
            return (named, null);

        var name = OperatingSystem.IsWindows() ? "pdftotext.exe" : "pdftotext";
        var found = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(folder => Path.Combine(folder.Trim('"'), name))
            .Where(File.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var tool = FirstWithBbox(found, Help);
        if (tool != null)
            return (tool, null);

        return found.Count == 0
            ? (null, null)
            : (null, $"No pdftotext on PATH accepts -bbox (found {string.Join(", ", found)}). "
                + $"Install Poppler, or name its pdftotext in {ToolVariable}.");
    }

    /// <summary>The first candidate whose help text offers -bbox, or null when none does.</summary>
    internal static string FirstWithBbox(IEnumerable<string> candidates, Func<string, string> help) =>
        candidates.FirstOrDefault(candidate => Regex.IsMatch(help(candidate), @"(?m)^\s*-bbox(?![\w-])"));

    /// <summary>What a pdftotext prints for -h, on either stream; empty when it cannot run.</summary>
    private static string Help(string tool)
    {
        try
        {
            var info = new ProcessStartInfo(tool)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            info.ArgumentList.Add("-h");
            using var process = Process.Start(info)!;
            var error = process.StandardError.ReadToEndAsync();
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            return output + error.Result;
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return string.Empty;
        }
    }

    private static string Run(params string[] arguments)
    {
        var (tool, problem) = PdfToText.Value;
        Assert.True(problem == null, problem);
        Skip.If(tool == null, "pdftotext (poppler-utils) is not installed.");

        // pdftotext writes UTF-8 by default, whatever the console's code page.
        var info = new ProcessStartInfo(tool)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (var argument in arguments)
            info.ArgumentList.Add(argument);
        Process process;
        try
        {
            process = Process.Start(info)!;
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            // Only a pdftotext named in the variable gets here: one found on PATH exists.
            Assert.Fail($"{tool} ({ToolVariable}) cannot start: {exception.Message}");
            throw;
        }
        using (process)
        {
            var text = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            Assert.Equal(0, process.ExitCode);
            return text;
        }
    }
}
