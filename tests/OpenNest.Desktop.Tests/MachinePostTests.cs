using OpenNest.Data;

namespace OpenNest.Desktop.Tests;

/// <summary>The post a nest's machine is posted with, and the question asked for any other.</summary>
public class MachinePostTests
{
    // Not classes of their own: PostProcessorLoaderTests loads this assembly as a plug-in.
    private static readonly IPostProcessor Post = new PostProcessorLoaderTests.MaterialPost();
    private static readonly string Key = SharedSettingsSource.PostKey(Post);

    private static MachineConfig Machine(string? post) => new() { Name = "Laser", PostProcessor = post };

    private static MachinePost Find(MachineConfig machine, params IPostProcessor[] posts) =>
        MachinePost.Find(new NestMachine(machine.Id, machine.Name), machine, posts);

    [Fact]
    public void TheMachinesPostIsFoundByItsTypeName_AndNeedsNoQuestion()
    {
        var found = Find(Machine(Key), Post);

        Assert.Same(Post, found.Post);
        Assert.Null(found.Problem);
        Assert.Null(found.MismatchQuestion(Post));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void AMachineWithoutAPost_SaysWhereToSetIt_AndTakesAnyPost(string? stored)
    {
        var found = Find(Machine(stored), Post);

        Assert.Null(found.Post);
        Assert.Contains("Laser has no post", found.Problem);
        Assert.Contains("Tools > Machine Configuration", found.Problem);
        Assert.Null(found.MismatchQuestion(Post));
    }

    [Fact]
    public void APostThatIsNotInstalled_IsNamed_AndAnyOtherIsAsked()
    {
        var found = Find(Machine("Acme.Posts.RouterPost"), Post);

        Assert.Null(found.Post);
        Assert.Contains("RouterPost, is not installed", found.Problem);
        var question = found.MismatchQuestion(Post);
        Assert.Contains("Laser, which posts with RouterPost", question);
        Assert.Contains($"Post it with {Post.Name} anyway?", question);
    }

    [Fact]
    public void ANestWithNoMachine_OrOneNotOnFile_HasNoPostAndNoQuestion()
    {
        var none = MachinePost.Find(null, null, new[] { Post });
        var missing = MachinePost.Find(new NestMachine(Guid.NewGuid(), "Router"), null, new[] { Post });

        Assert.Contains("no machine", none.Problem);
        Assert.Contains("Router is not on file", missing.Problem);
        Assert.All(new[] { none, missing }, found =>
        {
            Assert.Null(found.Post);
            Assert.Null(found.MismatchQuestion(Post));
        });
    }

    [Fact]
    public void AHiddenMachinePostIsAddedToTheList_AndAShownOneIsNotRepeated()
    {
        var found = Find(Machine(Key), Post);

        Assert.Equal(new[] { Post }, found.AddTo(Array.Empty<IPostProcessor>()));
        Assert.Equal(new[] { Post }, found.AddTo(new[] { Post }));
        Assert.Empty(Find(Machine(null), Post).AddTo(Array.Empty<IPostProcessor>()));
    }
}
