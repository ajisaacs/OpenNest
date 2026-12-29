using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using OpenNest.Geometry;
using OpenNest.Posts.CincinnatiCIFiber;
using OpenNest.Tests.Cincinnati;

namespace OpenNest.Tests.CincinnatiCIFiber;

/// <summary>
/// Posts nests with the CI Fiber post and replays the G-code to see where the machine
/// actually cuts: absolute G0-G3 with spaceless X/Y and I/J incremental from the arc start,
/// and G41/G42 selection. Each G0 starts a contour (its pierce).
/// </summary>
internal static class CIFiberReplay
{
    internal static string Post(Nest nest, CIFiberPostConfig? config = null)
    {
        using var ms = new MemoryStream();
        new CIFiberPostProcessor(config ?? new CIFiberPostConfig { ConfigurationName = "CI FIBER 8K" }).Post(nest, ms);
        return Encoding.UTF8.GetString(ms.ToArray()).Replace("\r", "");
    }

    internal sealed class Result
    {
        public List<Vector> Pierces { get; } = new();

        /// <summary>Every cutting move with its contour (1-based), arc center and compensation.</summary>
        public List<CincinnatiReplay.CutMove> Moves { get; } = new();
    }

    private static readonly Regex Word = new(@"([GXYIJ])(-?\d*\.?\d+)", RegexOptions.Compiled);

    /// <summary>Every arc must end on its own radius, or the machine alarms.</summary>
    internal static Result Run(string output)
    {
        var run = new Result();
        var position = Vector.Zero;
        string? compensation = null;
        bool? programMetric = null, metric = null;

        foreach (var raw in output.Split('\n'))
        {
            var line = raw.Trim();
            if (line is "V.E.UNIT = 0" or "V.E.UNIT = 1")
                programMetric = metric = line.EndsWith('0');
            if (line.Length == 0 || line.StartsWith('(') || line.StartsWith('/') || line.StartsWith('N')
                || line.StartsWith('L') || line.StartsWith('V') || line.StartsWith('$') || line.StartsWith('P'))
                continue;

            if (line is "G90 G70" or "G90 G71")
            {
                metric = line.EndsWith("G71");
                continue;
            }

            var words = Word.Matches(line).ToDictionary(m => m.Groups[1].Value, m => double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
            if (!line.StartsWith('G') || !words.TryGetValue("G", out var g))
                continue;

            if (g is 41 or 42 && !words.ContainsKey("X"))
            {
                compensation = "G" + (int)g;
                continue;
            }
            if (!words.ContainsKey("X"))
                continue;

            Assert.Equal(programMetric, metric); // moves are in the program's units

            var target = new Vector(words["X"], words["Y"]);
            if (g == 0)
            {
                run.Pierces.Add(target);
                compensation = null;
            }
            else
            {
                Vector? center = null;
                if (g is 2 or 3)
                {
                    center = position + new Vector(words["I"], words["J"]);
                    Assert.True(
                        System.Math.Abs(target.DistanceTo(center.Value) - position.DistanceTo(center.Value)) < 1e-3,
                        $"Arc ends off its radius: {line}");
                }
                run.Moves.Add(new CincinnatiReplay.CutMove(run.Pierces.Count, position, target, center, g == 2, compensation));
            }
            position = target;
        }

        return run;
    }
}
