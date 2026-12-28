using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using OpenNest.CNC;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Engine;
using OpenNest.Engine.Sequencing;
using OpenNest.Geometry;
using OpenNest.IO;
using OpenNest.Posts.CincinnatiCIFiber;

namespace OpenNest.Tests.CincinnatiCIFiber;

/// <summary>
/// Regression against a real machine program: posts a nest reconstructed from
/// a Cincinnati sample NC (same part and layout) and compares contour counts,
/// macro counts and perimeter geometry with that NC. The sample is a customer
/// production part, so the fixture stays outside the repository and is not
/// named here.
///
/// Each placed part in the fixture carries the sample's own pierce, lead-in
/// and cut moves as its saved cutting program (not locked). Posting those
/// saved programs must reproduce the sample move for move; the other tests
/// replace them with OpenNest's own lead-ins first.
///
/// Configure the fixture in tests/OpenNest.Tests/test-config.json (gitignored):
///   { "CIFiberSampleNcPath": "<path to the sample>.nc",
///     "CIFiberReconstructedNestPath": "<path to the reconstructed>.nest" }
/// Both must exist for the test to run; otherwise it skips.
/// </summary>
public class CIFiberSampleRegressionTests
{
    private const int ExpectedParts = 109;
    private const int ExpectedContours = 2071;

    // The sample cuts its holes, all small, with the slow condition (L2) and its perimeters with
    // the fast one (L4). The post picks by size, and its default limits must agree.
    private const int ExpectedSlow = 1962;
    private const int ExpectedFast = 109;

    private static (string Nc, string Nest)? ResolveFixture()
    {
        var nc = TestConfig.GetExistingPath("CIFiberSampleNcPath");
        var nest = TestConfig.GetExistingPath("CIFiberReconstructedNestPath");
        return nc != null && nest != null ? (nc, nest) : null;
    }

    private static Nest LoadAndLeadIn(string nestPath)
    {
        var reader = new NestReader(nestPath);
        var nest = reader.Read();

        var plate = nest.Plates[0];
        plate.CuttingParameters = new CuttingParameters
        {
            // OpenNest's own short perpendicular linear leads; circles take the
            // internal lead. TF5200 13.2.4.1 requires a LINEAR
            // first motion block after G41/G42, so holes must have linear
            // leads. (The sample itself pierces holes at their center and
            // uses 0.125 in perimeter leads; see the saved-lead-in test.)
            InternalLeadIn = new LineLeadIn { Length = 0.075, ApproachAngle = 90 },
            ExternalLeadIn = new LineLeadIn { Length = 0.075, ApproachAngle = 90 },
            PierceClearance = 0.02,
        };

        TestLeadIns.Apply(plate);
        return nest;
    }

    private static string PostNest(Nest nest)
    {
        var post = new CIFiberPostProcessor(
            // The sample is one sheet, however often the nest cuts it.
            new CIFiberPostConfig { ConfigurationName = "CI FIBER 8K", PostedAccuracy = 3, OneProgramPerSheet = true }
        )
        {
            // The program's header shows when it was posted: two posts of a test must agree.
            Clock = () => new System.DateTime(2026, 1, 1),
        };
        using var ms = new MemoryStream();
        post.Post(nest, ms);
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static Dictionary<string, int> CountMacroLines(string nc, string macro)
    {
        var needle = $"/L \"{macro}\"";
        return new Dictionary<string, int>
        {
            [macro] = Regex.Matches(nc, Regex.Escape(needle)).Count,
        };
    }

    private static List<(double X, double Y)> ParseG1Points(string nc)
    {
        var result = new List<(double, double)>();
        foreach (Match m in Regex.Matches(nc, @"G1X(-?[\d.]+)Y(-?[\d.]+)"))
        {
            result.Add(
                (
                    double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
                    double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)
                )
            );
        }
        return result;
    }

    /// <summary>
    /// The program body from the restart label through the last part: every
    /// line except the per-part source-path comment, which names the
    /// original CAM part file.
    /// </summary>
    private static List<string> ProgramBody(string nc)
    {
        var lines = nc.Replace("\r\n", "\n").Split('\n').ToList();
        var start = lines.IndexOf("N0:");
        var end = lines.LastIndexOf("( PART END )");
        Assert.True(start >= 0 && end > start, "No N0: ... ( PART END ) body found");
        return lines
            .Skip(start)
            .Take(end - start + 1)
            .Where(line => !line.StartsWith("( PART:", StringComparison.Ordinal))
            .ToList();
    }

    [SkippableFact]
    public void Post_ReconstructedNest_SavedSampleLeadIns_ReproduceSampleProgram()
    {
        var fixture = ResolveFixture();
        Skip.If(fixture == null, "CI Fiber fixtures not configured in test-config.json");

        // Post the saved programs as they are: no lead-in assignment.
        var reader = new NestReader(fixture.Value.Nest);
        var nest = reader.Read();
        Assert.Empty(reader.Warnings);
        Assert.All(nest.Plates.SelectMany(plate => plate.Parts), part => Assert.True(part.HasManualLeadIns));

        var expected = ProgramBody(File.ReadAllText(fixture.Value.Nc));
        var actual = ProgramBody(PostNest(nest));

        // Pierce points, L2/L4 condition, G41/G42 side, lead-ins and every cut
        // move line up with the machine program exactly.
        Assert.Equal(expected.Count, actual.Count);
        for (var i = 0; i < expected.Count; i++)
            Assert.True(
                expected[i] == actual[i],
                $"Line {i} after N0: differs: sample '{expected[i]}', posted '{actual[i]}'"
            );
    }

    [SkippableFact]
    public void Post_ReconstructedNest_IsIdenticalAfterSavedLeadInsReload()
    {
        var fixture = ResolveFixture();
        Skip.If(fixture == null, "CI Fiber fixtures not configured in test-config.json");
        var nest = LoadAndLeadIn(fixture.Value.Nest);
        var expected = PostNest(nest);
        using var stream = new MemoryStream();
        new NestWriter(nest).Write(stream);
        stream.Position = 0;
        var reader = new NestReader(stream);
        var restored = reader.Read();

        Assert.Empty(reader.Warnings);
        Assert.All(restored.Plates.SelectMany(plate => plate.Parts), part => Assert.True(part.HasManualLeadIns));
        Assert.Equal(expected, PostNest(restored));
    }

    [SkippableFact]
    public void Post_ReconstructedNest_MatchesSampleCounts()
    {
        var fixture = ResolveFixture();
        Skip.If(fixture == null, "CI Fiber fixtures not configured in test-config.json");

        var nest = LoadAndLeadIn(fixture.Value.Nest);
        var output = PostNest(nest).Replace("\r\n", "\n");
        var sample = File.ReadAllText(fixture.Value.Nc).Replace("\r\n", "\n");

        // Parts
        var partCount = Regex.Matches(output, @"^\( Part #\d+ \)$", RegexOptions.Multiline).Count;
        Assert.Equal(ExpectedParts, partCount);

        // Contour labels (skip the N0: restart label)
        var labels = Regex
            .Matches(output, @"^N(\d+):$", RegexOptions.Multiline)
            .Select(m => int.Parse(m.Groups[1].Value))
            .ToList();
        Assert.Equal(
            ExpectedContours,
            labels.Where(n => n != 0).Count()
        );
        Assert.Equal(
            Enumerable.Range(1, ExpectedContours),
            labels.Where(n => n != 0)
        );

        // Macro counts. Sample: L0 = contours + 1 tail; the posted file uses
        // the same one-per-contour + tail pattern.
        Assert.Equal(ExpectedContours + 1, CountMacroLines(output, "L0")["L0"]);
        Assert.Equal(ExpectedContours, CountMacroLines(output, "L6")["L6"]);
        Assert.Equal(ExpectedContours, CountMacroLines(output, "ZHSOFF")["ZHSOFF"]);

        // The size limits split the contours as the sample does: one large
        // perimeter per part, and every hole small.
        Assert.Equal(ExpectedFast, Regex.Matches(output, @"^/L ""L4""$", RegexOptions.Multiline).Count);
        Assert.Equal(ExpectedSlow, Regex.Matches(output, @"^/L ""L2""$", RegexOptions.Multiline).Count);

        // Sample cross-check: same counts as the real machine program.
        Assert.Equal(
            ExpectedContours + 1,
            CountMacroLines(sample, "L0")["L0"]
        );
        Assert.Equal(
            ExpectedSlow,
            CountMacroLines(sample, "L2")["L2"]
        );
        Assert.Equal(
            ExpectedFast,
            CountMacroLines(sample, "L4")["L4"]
        );
    }

    [SkippableFact]
    public void Post_ReconstructedNest_PerimeterGeometryMatchesSample()
    {
        var fixture = ResolveFixture();
        Skip.If(fixture == null, "CI Fiber fixtures not configured in test-config.json");

        var nest = LoadAndLeadIn(fixture.Value.Nest);
        var output = PostNest(nest).Replace("\r\n", "\n");
        var sample = File.ReadAllText(fixture.Value.Nc).Replace("\r\n", "\n");

        // Compare every exterior (L4) contour's CUT endpoints. Each perimeter
        // is the same closed loop; the lead-in/contour start point may differ
        // from the original CAM's, so per contour drop one occurrence of the
        // start point (the lead-in end, which the closed loop re-targets on
        // closure) and compare the remaining vertex multisets.
        var samplePts = ExtractExteriorContourCutPoints(sample);
        var postedPts = ExtractExteriorContourCutPoints(output);

        Assert.NotEmpty(samplePts);
        Assert.Equal(samplePts.Count, postedPts.Count);

        var sampleKeys = MultisetKeys(samplePts);
        var postedKeys = MultisetKeys(postedPts);
        Assert.Equal(sampleKeys.Count, postedKeys.Count);

        foreach (var (key, count) in sampleKeys)
            Assert.True(
                postedKeys.TryGetValue(key, out var postedCount) && postedCount == count,
                $"Vertex {key} x{count} missing from posted output (found {postedKeys.GetValueOrDefault(key)})"
            );
    }

    /// <summary>Round to 0.001 and count occurrences (tolerance-bucketed multiset).</summary>
    private static Dictionary<(long, long), int> MultisetKeys(List<(double X, double Y)> pts)
    {
        var keys = new Dictionary<(long, long), int>();
        foreach (var (x, y) in pts)
        {
            var key = (
                (long)System.Math.Round(x * 1000),
                (long)System.Math.Round(y * 1000)
            );
            keys[key] = keys.GetValueOrDefault(key) + 1;
        }
        return keys;
    }

    /// <summary>
    /// For each contour that used the L4 (exterior) lead-in macro, its cut
    /// endpoints (after /L "L6"), minus one occurrence of the contour start
    /// point (the lead-in target, which a closed loop re-hits on closure).
    /// The result is a rotation-invariant vertex multiset of every perimeter.
    /// </summary>
    private static List<(double X, double Y)> ExtractExteriorContourCutPoints(string nc)
    {
        var all = new List<(double, double)>();
        var inExterior = false;
        var cutOn = false;
        List<(double X, double Y)> current = null;
        (double X, double Y)? start = null;

        void FinishContour()
        {
            if (current != null && current.Count > 0)
            {
                var pts = current;
                if (start.HasValue)
                {
                    var idx = pts.FindIndex(
                        p =>
                            System.Math.Abs(p.X - start.Value.X) < 1e-4
                            && System.Math.Abs(p.Y - start.Value.Y) < 1e-4
                    );
                    if (idx >= 0)
                        pts.RemoveAt(idx);
                }
                all.AddRange(pts);
            }
            current = null;
            start = null;
        }

        (double, double)? ParsePoint(string line)
        {
            var m = Regex.Match(line, @"^G[0-3]X(-?[\d.]+)Y(-?[\d.]+)");
            if (!m.Success)
                return null;
            return (
                double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
                double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)
            );
        }

        foreach (var raw in nc.Split('\n'))
        {
            var line = raw.TrimEnd('\r');

            if (line == "/L \"L4\"")
            {
                FinishContour();
                inExterior = true;
                cutOn = false;
                current = new List<(double, double)>();
                continue;
            }
            if (line == "/L \"L2\"")
            {
                FinishContour();
                inExterior = false;
                cutOn = false;
                continue;
            }
            if (line == "/L \"L6\"")
            {
                cutOn = inExterior;
                continue;
            }
            if (line == "/L \"ZHSOFF\"")
            {
                FinishContour();
                inExterior = false;
                cutOn = false;
                continue;
            }

            if (!inExterior || current == null)
                continue;

            var pt = ParsePoint(line);
            if (pt == null)
                continue;

            if (cutOn)
                current.Add(pt.Value);
            else if (start == null)
                start = pt; // the linear lead-in move before L6
        }

        FinishContour();
        return all;
    }
}
