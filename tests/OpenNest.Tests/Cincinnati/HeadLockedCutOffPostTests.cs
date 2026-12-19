using System.Text;
using OpenNest.CutOffs;
using OpenNest.Diagnostics;
using OpenNest.Geometry;
using OpenNest.Posts.Cincinnati;
using OpenNest.Posts.CincinnatiCIFiber;

namespace OpenNest.Tests.Cincinnati;

/// <summary>
/// Both Cincinnati posts write the configured head-height lock and unlock blocks around a
/// cut-off's overcut past the far sheet edge, and refuse the nest when the blocks are not set.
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
    public void CiFiberPost_FromTheFarEdge_LocksAroundTheOvercutAndUnlocksBeforeCuttingBack()
    {
        var lines = CiFiberLines(Nest(farEdgeFirst: true));

        var locked = lines.IndexOf(LockCode);
        var unlocked = lines.IndexOf(UnlockCode);
        Assert.True(locked > 0 && unlocked > locked, string.Join("\n", lines));
        AssertLine(lines, lines[locked + 1], "G1X40Y61.5");
        AssertLine(lines, lines[unlocked + 1], "G1X40Y0");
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
    public void CiFiberPost_FromTheFarEdgeWithoutLockCodes_Refuses()
    {
        var post = new CIFiberPostProcessor(new CIFiberPostConfig());

        Assert.Throws<InvalidOperationException>(() => post.Post(Nest(farEdgeFirst: true), new MemoryStream()));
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

    private static List<string> CiFiberLines(Nest nest)
    {
        var post = new CIFiberPostProcessor(new CIFiberPostConfig
        {
            HeadHeightLockCode = LockCode,
            HeadHeightUnlockCode = UnlockCode,
        });
        using var stream = new MemoryStream();
        post.Post(nest, stream);
        return Lines(stream);
    }

    // A posted line holds the expected move (a kerf-compensation code may come first).
    private static void AssertLine(List<string> lines, string line, string move) =>
        Assert.True(line.Contains(move), $"Expected '{move}' in '{line}':\n" + string.Join("\n", lines));

    private static List<string> Lines(MemoryStream stream) =>
        Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n").Split('\n').Select(l => l.Trim()).ToList();
}
