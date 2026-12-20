namespace OpenNest.Desktop.Tests;

public class PostProcessorVisibilityTests
{
    [Fact]
    public void ParseHidden_IgnoresCaseBlankLinesAndCarriageReturns()
    {
        var names = PostProcessorVisibility.ParseHidden("Gravograph IS8000\r\n\n  cincinnati CL-707 \n");

        Assert.Equal(2, names.Count);
        Assert.Contains("gravograph is8000", names);
        Assert.Contains("Cincinnati CL-707", names);
        Assert.Empty(PostProcessorVisibility.ParseHidden(null!));
    }

    [Fact]
    public void FormatHidden_RoundTripsNamesWithCommas()
    {
        var stored = PostProcessorVisibility.FormatHidden(new[] { "Acme, Fiber", " ", "Other" });

        Assert.Equal(new[] { "Acme, Fiber", "Other" }, PostProcessorVisibility.ParseHidden(stored).OrderBy(n => n));
    }

    // A post class of its own here would be found when PostProcessorLoaderTests loads this
    // assembly as a plug-in, so these use its MaterialPost.
    [Fact]
    public void Shown_LeavesOutHiddenPostsIgnoringCase()
    {
        var post = new PostProcessorLoaderTests.MaterialPost();
        var posts = new IPostProcessor[] { post };

        Assert.Empty(PostProcessorVisibility.Shown(posts,
            PostProcessorVisibility.ParseHidden(post.Name.ToUpperInvariant())));
        Assert.Equal(posts, PostProcessorVisibility.Shown(posts, PostProcessorVisibility.ParseHidden("Other")));
        Assert.Equal(posts, PostProcessorVisibility.Shown(posts, null!));
    }

    [Fact]
    public void SaveEdits_KeepsHiddenPostsThatAreNotLoadedNow()
    {
        var stored = PostProcessorVisibility.SaveEdits(
            new[] { ("Cincinnati CL-707", true), ("Gravograph IS8000", false) },
            "Missing Post\nCincinnati CL-707");

        Assert.Equal(new[] { "Gravograph IS8000", "Missing Post" }, stored.Split('\n'));
    }

    [Fact]
    public void SaveEdits_AllShownWithNothingStoredIsEmpty()
    {
        Assert.Equal("", PostProcessorVisibility.SaveEdits(new[] { ("A", true) }, ""));
    }
}
