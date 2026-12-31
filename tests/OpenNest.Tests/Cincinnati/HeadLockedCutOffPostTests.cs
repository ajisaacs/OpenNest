using System.Text;
using OpenNest.CutOffs;
using OpenNest.Diagnostics;
using OpenNest.Geometry;
using OpenNest.Posts.Cincinnati;
using OpenNest.Posts.CincinnatiCIFiber;

namespace OpenNest.Tests.Cincinnati;

/// <summary>
/// Both Cincinnati posts write the configured head-height lock and unlock blocks around a
/// cut-off's overcut past the far sheet edge. Without the blocks both leave the overcut out; for a
/// cut-off started at that edge the CL post refuses the nest and the CI Fiber post cuts it the other way.
/// </summary>
public class HeadLockedCutOffPostTests
{
    private const string LockCode = "M210 (LOCK HEAD)";
    private const string UnlockCode = "M211 (UNLOCK HEAD)";

    [Fact]
    public void ClPost_TowardTheFarEdge_LocksAroundTheOvercut()
    {
        var lines = ClLines(Nest(farEdgeFirst: false));

        var locked = lines.IndexOf(LockCode);
        Assert.True(locked > 0, string.Join("\n", lines));
        AssertLine(lines, lines[locked - 1], "G1 X40 Y#110"); // The nominal far edge: the sheet width.
        AssertLine(lines, lines[locked + 1], "G1 X40 Y61.5");
        Assert.Equal(UnlockCode, lines[locked + 2]);
    }

    [Fact]
    public void ClPost_FromTheFarEdge_KeepsTheHeadDownForTheRapidBack()
    {
        var lines = ClLines(Nest(farEdgeFirst: true));

        var locked = lines.IndexOf(LockCode);
        var unlocked = lines.IndexOf(UnlockCode);
        Assert.True(locked > 0 && unlocked > locked, string.Join("\n", lines));
        AssertLine(lines, lines[locked + 1], "G1 X40 Y61.5");
        var between = lines.GetRange(locked, unlocked - locked);
        // No head raise while the head is locked; the rapid back returns to the nominal edge.
        Assert.DoesNotContain(between, line => line.Contains("M47"));
        Assert.Contains(between, line => line.Contains("G0 X40 Y#110"));
        AssertLine(lines, lines[unlocked + 1], "G1 X40 Y0");
    }

    [Fact]
    public void ClPost_WithoutLockCodes_StopsAtTheNominalFarEdge()
    {
        using var stream = new MemoryStream();
        var post = new CincinnatiPostProcessor(new CincinnatiPostConfig { RequireLibraries = false });

        post.Post(Nest(farEdgeFirst: false), stream);
        var lines = Lines(stream);

        Assert.Contains(lines, line => line.Contains("G1 X40 Y#110")); // Cut to the nominal far edge.
        Assert.DoesNotContain(lines, line => line.Contains("Y61.5")); // Nothing past it.
        Assert.DoesNotContain(lines, line => line.Contains("M210") || line.Contains("M211"));
    }

    [Fact]
    public void ClPost_FromTheFarEdgeWithoutLockCodes_RefusesBeforeWriting()
    {
        using var stream = new MemoryStream();
        var post = new CincinnatiPostProcessor(new CincinnatiPostConfig { RequireLibraries = false });

        var refusal = Assert.Throws<InvalidOperationException>(() => post.Post(Nest(farEdgeFirst: true), stream));

        Assert.Contains("head-height lock", refusal.Message);
        Assert.Equal(0, stream.Length);
    }

    [Fact]
    public void CiFiberPost_TowardTheFarEdge_LocksShortOfItAndEndsTheCutLocked()
    {
        var lines = CiFiberLines(Nest(farEdgeFirst: false));

        // Past the edge there is no sheet under the nozzle, so following is never turned on there.
        AssertBlock(lines, "G1X40Y59.6", LockCode, "G1X40Y61.5", "/L \"ZHSOFF\"");
        Assert.DoesNotContain(UnlockCode, lines);
    }

    [Fact]
    public void CiFiberPost_FromTheFarEdge_PiercesShortOfItAndUnlocksBackOverTheSheet()
    {
        var lines = CiFiberLines(Nest(farEdgeFirst: true));

        AssertBlock(lines, LockCode, "G1X40Y61.5", "/L \"ZHSOFF\"");
        AssertBlock(lines, UnlockCode, "G1X40Y0", "/L \"ZHSOFF\"");
        Assert.Equal(["G0X40Y59.6", "G0X40Y59.6"], lines.Where(line => line.StartsWith("G0X")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CiFiberPost_CutShorterThanTheLockDistance_IsCutOnceLockedFromItsNearEnd(bool farEdgeFirst)
    {
        var lines = CiFiberLines(Nest(farEdgeFirst), lockDistance: 75);

        AssertBlock(lines, LockCode, "G1X40Y61.5", "/L \"ZHSOFF\"");
        Assert.Equal("G0X40Y0", Assert.Single(lines, line => line.StartsWith("G0X")));
        Assert.DoesNotContain(UnlockCode, lines);
    }

    [Fact]
    public void CiFiberPost_LockDistanceIsInInchesInAMetricNest()
    {
        var nest = Nest(farEdgeFirst: false);
        nest.Units = Units.Millimeters;

        AssertBlock(CiFiberLines(nest), "G1X40Y49.84", LockCode, "G1X40Y61.5");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CiFiberPost_LocksInsideALowFarEdge(bool farEdgeFirst)
    {
        var nest = Nest(farEdgeFirst);
        var plate = nest.Plates[0];
        plate.Quadrant = 3;
        plate.CutOffs[0].Position = new Vector(-40, 0);
        plate.RegenerateCutOffs(new CutOffSettings());

        var lines = CiFiberLines(nest);

        var locked = lines.IndexOf(LockCode);
        Assert.Equal("G1X-40Y-61.5", lines[locked + 1]);
        Assert.Contains(lines, line => line.EndsWith("X-40Y-59.6"));
        Assert.DoesNotContain(lines, line => line.EndsWith("Y-60"));
    }

    [Theory]
    [InlineData("L16", "L15")] // as the other macros are entered
    [InlineData(" l16 ", "l15")]
    [InlineData("/L \"L16\"", "/L \"L15\"")]
    public void CiFiberPost_WritesAndReadsBackTheControlsOwnLockMacros(string lockCode, string unlockCode)
    {
        var config = new CIFiberPostConfig { HeadHeightLockCode = lockCode, HeadHeightUnlockCode = unlockCode };
        using var stream = new MemoryStream();

        new CIFiberPostProcessor(config).Post(Nest(farEdgeFirst: false), stream);

        AssertBlock(Lines(stream), "/L \"L4\"", "/L \"L6\"", "G1X40Y59.6", "/L \"L16\"", "G1X40Y61.5", "/L \"ZHSOFF\"");
    }

    [Theory]
    [InlineData(false, "G1X40Y59.6", "G1X40Y60")]
    [InlineData(true, "G0X40Y59.6", "G0X40Y60")]
    public void CiFiberReadBack_RefusesALockAtTheEdge(bool farEdgeFirst, string lockPoint, string edge)
    {
        var nest = Nest(farEdgeFirst);
        var config = CiFiberConfig();
        var writer = new StringWriter();
        new CIFiberProgramWriter(config).Write(nest, writer);
        var program = writer.ToString();
        var check = new CIFiberReadBackCheck(config);
        check.EnsureMatches(nest, [nest.Plates[0]], program);

        Assert.Throws<InvalidOperationException>(() =>
            check.EnsureMatches(nest, [nest.Plates[0]], program.Replace(lockPoint, edge)));
        Assert.Throws<InvalidOperationException>(() =>
            check.EnsureMatches(nest, [nest.Plates[0]], program.Replace(LockCode, "").Replace(UnlockCode, "")));
    }

    [Fact]
    public void CiFiberPost_WithoutLockCodes_StopsAtTheNominalFarEdge()
    {
        var post = new CIFiberPostProcessor(new CIFiberPostConfig());
        using var stream = new MemoryStream();

        post.Post(Nest(farEdgeFirst: false), stream);
        var lines = Lines(stream);

        Assert.DoesNotContain(lines, line => line.Contains("Y61.5"));
        Assert.DoesNotContain(lines, line => line.Contains("M210") || line.Contains("M211"));
    }

    [Fact]
    public void CiFiberPost_FromTheFarEdgeWithoutLockCodes_CutsTowardTheFarEdgeInstead()
    {
        var post = new CIFiberPostProcessor(new CIFiberPostConfig { HeadRaiseCode = "M212" });
        using var stream = new MemoryStream();

        post.Post(Nest(farEdgeFirst: true), stream);
        var lines = Lines(stream);

        var rapid = lines.IndexOf("G0X40Y0");
        Assert.True(rapid > 0, string.Join("\n", lines));
        Assert.Equal("M212", lines[rapid - 1]); // Not the planned rapid, so the head is raised.
        Assert.Contains("G1X40Y60", lines);
        Assert.DoesNotContain(lines, line => line.Contains("Y61.5"));
        Assert.Single(lines, line => line.StartsWith("G0X"));
    }

    [Fact]
    public void CiFiberPost_WithoutLockCodes_RefusesToReverseTowardALowFarEdge()
    {
        // Overtravel ends the planned cut past the origin-side edge, where a reversed one would pierce.
        var nest = Nest(farEdgeFirst: true);
        var plate = nest.Plates[0];
        plate.Quadrant = 3;
        plate.CutOffs[0].Position = new Vector(-40, 0);
        plate.RegenerateCutOffs(new CutOffSettings { Overtravel = 0.75 });

        Assert.Throws<InvalidOperationException>(() =>
            new CIFiberPostProcessor(new CIFiberPostConfig()).Post(nest, new MemoryStream()));
    }

    [Fact]
    public void CiFiberPost_RaisesTheHeadLeavingAReversedCutOff()
    {
        var nest = Nest(farEdgeFirst: true);
        var plate = nest.Plates[0];
        plate.CutOffs.Add(new CutOff(new Vector(80, 0), CutOffAxis.Vertical));
        plate.RegenerateCutOffs(new CutOffSettings());
        using var stream = new MemoryStream();

        new CIFiberPostProcessor(new CIFiberPostConfig { HeadRaiseCode = "M212" }).Post(nest, stream);
        var lines = Lines(stream);

        Assert.Equal("M212", lines[lines.IndexOf("G0X40Y0") - 1]);
        Assert.Equal("M212", lines[lines.IndexOf("G0X80Y0") - 1]);
    }

    [Fact]
    public void CiFiberReadBack_RefusesAFarEdgeStartWithoutLockCodes()
    {
        var nest = Nest(farEdgeFirst: true);
        var toward = new StringWriter();
        new CIFiberProgramWriter(new CIFiberPostConfig()).Write(nest, toward);
        var check = new CIFiberReadBackCheck(new CIFiberPostConfig());
        check.EnsureMatches(nest, [nest.Plates[0]], toward.ToString());

        var fromFar = toward.ToString().Replace("G0X40Y0", "G0X40Y60").Replace("G1X40Y60", "G1X40Y0");

        Assert.Throws<InvalidOperationException>(() => check.EnsureMatches(nest, [nest.Plates[0]], fromFar));
    }

    [Fact]
    public void Verification_WarnsThatTheCiFiberPostReversesAFarEdgeStart()
    {
        var report = PostVerificationAnalyzer.AnalyzeForPost(
            Nest(farEdgeFirst: true), new CIFiberPostProcessor(new CIFiberPostConfig()));

        var finding = Assert.Single(report.Findings, f => f.Kind == PostVerificationKind.HeadLockSkipped);
        Assert.Contains("cuts it toward the far edge", finding.Message);
        Assert.False(report.CanPost(false));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CiFiberReadBack_LeavesTheLockedOvercutOut_NeverPostsItUnlocked(bool farEdgeFirst)
    {
        var config = new CIFiberPostConfig { HeadHeightLockCode = LockCode, HeadHeightUnlockCode = UnlockCode };
        var posted = string.Join("\n", CiFiberLines(Nest(farEdgeFirst)));

        var read = new CIFiberPostProcessor(config).Read(new StringReader(posted), "locked.cnc");

        var cuts = read.Sheets.Single().Cuts.ToList();
        Assert.Contains(cuts, cut => cut.HeadHeightLocked);
        Assert.All(cuts.Where(cut => cut.Moves.Any(move => move.EndPoint.Y > 60)), cut => Assert.True(cut.HeadHeightLocked));

        var built = OpenNest.CNC.Reading.PostedNestBuilder.Build(read);
        Assert.Contains(built.Warnings, warning => warning.Message.Contains("head height locked"));
        using var stream = new MemoryStream();
        new CIFiberPostProcessor(config).Post(built.Nest, stream);
        var reposted = Lines(stream);
        Assert.DoesNotContain(reposted, line => line.Contains("Y61.5"));
        Assert.DoesNotContain(reposted, line => line.Contains("M210") || line.Contains("M211"));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void Verification_WarnsOncePerCutOffWhoseOvercutIsSkipped(bool withCodes, int skipped)
    {
        var post = withCodes
            ? new CincinnatiPostProcessor(new CincinnatiPostConfig
            {
                RequireLibraries = false,
                HeadHeightLockCode = LockCode,
                HeadHeightUnlockCode = UnlockCode,
            })
            : new CincinnatiPostProcessor(new CincinnatiPostConfig { RequireLibraries = false });

        var report = PostVerificationAnalyzer.AnalyzeForPost(Nest(farEdgeFirst: false), post);

        Assert.Equal(skipped, report.Findings.Count(f => f.Kind == PostVerificationKind.HeadLockSkipped));
        Assert.False(report.CanPost(false) && skipped > 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CiFiberPost_SegmentAsLongAsTheLockDistance_Posts(bool farEdgeFirst)
    {
        // 60 - 59.6 is not exactly 0.4 in floating point.
        var nest = Nest(farEdgeFirst);
        nest.Plates[0].CutOffs[0].StartLimit = 59.6;
        nest.Plates[0].RegenerateCutOffs(new CutOffSettings { MinSegmentLength = 0 });

        AssertBlock(CiFiberLines(nest), LockCode, "G1X40Y61.5", "/L \"ZHSOFF\"");
    }

    [Theory]
    [InlineData(false, "G1X40Y61.5\n", "G1X40Y61.5\n" + UnlockCode + "\n")] // Unlocked past the edge.
    [InlineData(false, LockCode, UnlockCode)]
    [InlineData(false, LockCode + "\nG1X40Y61.5", "G1X40Y61.5\n" + LockCode)]
    [InlineData(true, UnlockCode, LockCode)]
    [InlineData(true, UnlockCode + "\n", "")]
    // Unlocked before the rapid back, while the head is still past the edge.
    [InlineData(true, "V.E.R3=2\nG0X40Y59.6\n/L \"L4\"\n/L \"L6\"\n" + UnlockCode,
        "V.E.R3=2\n" + UnlockCode + "\nG0X40Y59.6\n/L \"L4\"\n/L \"L6\"")]
    // The pierce macro starts height following again, which undoes a lock before it.
    [InlineData(true, "V.E.R3=1\nG0X40Y59.6\n/L \"L4\"\n/L \"L6\"\n" + LockCode,
        "V.E.R3=1\nG0X40Y59.6\n" + LockCode + "\n/L \"L4\"\n/L \"L6\"")]
    public void CiFiberReadBack_RefusesALockOrUnlockInTheWrongPlace(bool farEdgeFirst, string written, string edited)
    {
        var nest = Nest(farEdgeFirst);
        var writer = new StringWriter();
        new CIFiberProgramWriter(CiFiberConfig()).Write(nest, writer);
        var program = writer.ToString().Replace("\r\n", "\n");
        var check = new CIFiberReadBackCheck(CiFiberConfig());
        check.EnsureMatches(nest, [nest.Plates[0]], program);
        Assert.Contains(written, program);

        Assert.Throws<InvalidOperationException>(() =>
            check.EnsureMatches(nest, [nest.Plates[0]], program.Replace(written, edited)));
    }

    [Theory]
    [InlineData(LockCode, UnlockCode)]
    [InlineData(LockCode + "\nG1X40Y61.5", "G1X40Y61.5\n" + LockCode)]
    public void CiFiberReadBack_ChecksTheLockOnEveryRepeatOfASheet(string written, string edited)
    {
        var nest = Nest(farEdgeFirst: false);
        nest.Plates[0].Quantity = 2;
        var config = CiFiberConfig();
        config.OneProgramPerSheet = false;
        var writer = new StringWriter();
        new CIFiberProgramWriter(config).Write(nest, writer);
        var program = writer.ToString().Replace("\r\n", "\n");
        var check = new CIFiberReadBackCheck(config);
        check.EnsureMatches(nest, [nest.Plates[0]], program);
        var second = program.LastIndexOf(written);
        Assert.True(second > program.IndexOf(written));

        Assert.Throws<InvalidOperationException>(() => check.EnsureMatches(nest, [nest.Plates[0]],
            program[..second] + edited + program[(second + written.Length)..]));
    }

    [Fact]
    public void CiFiberPost_RaisesTheHeadAroundAShortFarEdgeStartCutTheOtherWay()
    {
        var nest = Nest(farEdgeFirst: true);
        nest.Plates[0].CutOffs.Add(new CutOff(new Vector(80, 0), CutOffAxis.Vertical));
        nest.Plates[0].RegenerateCutOffs(new CutOffSettings());

        var lines = CiFiberLines(nest, lockDistance: 75, headRaise: "M212");

        Assert.Equal("M212", lines[lines.IndexOf("G0X40Y0") - 1]);
        Assert.Equal("M212", lines[lines.IndexOf("G0X80Y0") - 1]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CiFiberPost_KeepsThePlannedRaiseBeforeALockedCutOff(bool farEdgeFirst)
    {
        var nest = Nest(farEdgeFirst);
        nest.Plates[0].CutOffs[0].SafetyRaises = [true];
        nest.Plates[0].RegenerateCutOffs(new CutOffSettings());

        var lines = CiFiberLines(nest, headRaise: "M212");

        Assert.Equal("M212", lines[lines.FindIndex(line => line.StartsWith("G0X")) - 1]);
    }

    [Fact]
    public void CiFiberConfig_NegativeLockDistanceIsZero() =>
        Assert.Equal(0, CIFiberPostConfig.FromJson("{\"HeadHeightLockDistance\":-0.5}").HeadHeightLockDistance);

    private static Nest Nest(bool farEdgeFirst)
    {
        var nest = new Nest("HEADLOCK");
        var plate = new Plate(60, 120);
        nest.Plates.Add(plate);
        plate.CutOffs.Add(new CutOff(new Vector(40, 0), CutOffAxis.Vertical)
        {
            HeadLockOvercut = 1.5,
            FarEdgeFirst = farEdgeFirst,
        });
        plate.RegenerateCutOffs(new CutOffSettings());
        return nest;
    }

    private static List<string> ClLines(Nest nest)
    {
        var post = new CincinnatiPostProcessor(new CincinnatiPostConfig
        {
            RequireLibraries = false,
            HeadHeightLockCode = LockCode,
            HeadHeightUnlockCode = UnlockCode,
        });
        using var stream = new MemoryStream();
        post.Post(nest, stream);
        return Lines(stream);
    }

    private static CIFiberPostConfig CiFiberConfig() =>
        new() { HeadHeightLockCode = LockCode, HeadHeightUnlockCode = UnlockCode };

    private static List<string> CiFiberLines(Nest nest, double? lockDistance = null, string headRaise = "")
    {
        var config = CiFiberConfig();
        config.HeadHeightLockDistance = lockDistance ?? config.HeadHeightLockDistance;
        config.HeadRaiseCode = headRaise;
        using var stream = new MemoryStream();
        new CIFiberPostProcessor(config).Post(nest, stream);
        return Lines(stream);
    }

    // The lines appear together, in this order.
    private static void AssertBlock(List<string> lines, params string[] block) =>
        Assert.True(Enumerable.Range(0, lines.Count).Any(i => lines.Skip(i).Take(block.Length).SequenceEqual(block)),
            $"Expected '{string.Join(" | ", block)}' in:\n" + string.Join("\n", lines));

    // A posted line holds the expected move (a kerf-compensation code may come first).
    private static void AssertLine(List<string> lines, string line, string move) =>
        Assert.True(line.Contains(move), $"Expected '{move}' in '{line}':\n" + string.Join("\n", lines));

    private static List<string> Lines(MemoryStream stream) =>
        Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n").Split('\n').Select(l => l.Trim()).ToList();
}
