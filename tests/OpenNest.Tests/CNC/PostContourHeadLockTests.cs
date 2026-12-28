using OpenNest.CNC;
using OpenNest.CNC.Posting;
using OpenNest.Geometry;

namespace OpenNest.Tests.CNC;

/// <summary>
/// Which cuts of a contour are made with the head height locked, and what is left of the contour
/// for a post that writes no lock: the rule the posts and their read-back checks share.
/// </summary>
public class PostContourHeadLockTests
{
    [Fact]
    public void AContourWithNoLockChanges_HasNoLockedCut()
    {
        var contour = ContourOfFourCuts();

        Assert.Equal(new[] { false, false, false, false }, Locked(contour));
        Assert.Equal(contour.Cuts, contour.UnlockedCuts());
    }

    [Fact]
    public void CutsFromALockToItsUnlockAreLocked()
    {
        var contour = ContourOfFourCuts((Before: 1, Lock: true), (Before: 3, Lock: false));

        Assert.Equal(new[] { false, true, true, false }, Locked(contour));
        Assert.Equal(new[] { contour.Cuts[0], contour.Cuts[3] }, contour.UnlockedCuts());
    }

    [Fact]
    public void ALockThatIsNeverReleased_LocksEveryCutAfterIt()
    {
        var contour = ContourOfFourCuts((Before: 0, Lock: true));

        Assert.Equal(new[] { true, true, true, true }, Locked(contour));
        Assert.Empty(contour.UnlockedCuts());
    }

    [Fact]
    public void ALockAfterTheLastCut_LocksNoCut()
    {
        var contour = ContourOfFourCuts((Before: 4, Lock: true));

        Assert.Equal(new[] { false, false, false, false }, Locked(contour));
        Assert.Equal(contour.Cuts, contour.UnlockedCuts());
    }

    private static bool[] Locked(PostContour contour) =>
        Enumerable.Range(0, contour.Cuts.Count).Select(contour.IsHeadLocked).ToArray();

    private static PostContour ContourOfFourCuts(params (int Before, bool Lock)[] headLocks)
    {
        var contour = new PostContour { Pierce = Vector.Zero };
        for (var x = 1; x <= 4; x++)
            contour.Cuts.Add(new LinearMove(new Vector(x, 0)));
        contour.HeadLocks.AddRange(headLocks);
        return contour;
    }
}
