using OpenNest.Data;
using OpenNest.Desktop;

namespace OpenNest.Tests.Posting;

public sealed class PostDestinationTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("OpenNestTests-").FullName;
    private readonly NestMachine laser = new(Guid.NewGuid(), "Laser");
    private readonly PostFolders folders;

    public PostDestinationTests() => folders = new PostFolders(Path.Combine(directory, "post-folders.json"));

    public void Dispose() => Directory.Delete(directory, recursive: true);

    private PostDestination For(string name = "N26-0001", bool isMachinesPost = true, int sheets = 1) =>
        new(new Nest(name) { Machine = laser }, new SheetPost(sheets), folders, isMachinesPost);

    [Fact]
    public void AChosenFolderIsUsedByTheMachinesNextPost()
    {
        var first = For();
        Assert.Null(first.Folder);

        Assert.True(first.ChangeFolder(directory));

        var next = For();
        Assert.Equal(directory, next.Folder);
        Assert.Null(next.Problem());
        Assert.Equal(Path.Combine(directory, "N26-0001.cnc"), next.FilePath);
    }

    [Fact]
    public void AnotherMachinesPost_OrNoMachine_HasNoRememberedFolder()
    {
        For().ChangeFolder(directory);

        var other = For(isMachinesPost: false);
        Assert.Null(other.Machine);
        Assert.Null(other.Folder);
        Assert.Throws<InvalidOperationException>(() => other.ChangeFolder(directory));

        Assert.Null(new PostDestination(new Nest("N26-0001"), new SheetPost(1), folders, true).Folder);
    }

    [Fact]
    public void AMissingFolderIsRefused_AndNotCreated()
    {
        var missing = Path.Combine(directory, "unplugged");
        var destination = For();
        destination.ChangeFolder(missing);

        Assert.Contains(missing, destination.Problem());
        Assert.False(Directory.Exists(missing));
    }

    [Theory]
    [InlineData("1001.5", "1001.5.cnc")]
    [InlineData("A/B: 2", "A-B- 2.cnc")]
    public void TheNestNameMakesASafeFileName(string nestName, string expected) =>
        Assert.Equal(expected, For(nestName).FileName);

    [Theory]
    [InlineData("JOB", "JOB.cnc")]
    [InlineData(" JOB.CNC ", "JOB.CNC")]
    [InlineData("JOB.1", "JOB.1.cnc")]
    public void ATypedNameGetsTheExtension(string typed, string expected)
    {
        var destination = For();
        destination.ChangeFolder(directory);
        destination.FileName = typed;

        Assert.Null(destination.Problem());
        Assert.Equal(Path.Combine(directory, expected), destination.FilePath);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(".cnc")]
    [InlineData("..")]
    [InlineData("../JOB")]
    [InlineData("..\\JOB")]
    [InlineData("C:JOB")]
    public void ANameThatIsNotAFileNameIsRefused(string typed)
    {
        var destination = For();
        destination.ChangeFolder(directory);
        destination.FileName = typed;

        Assert.NotNull(destination.Problem());
    }

    [Fact]
    public void ExistingFilesAreTheProgramsThatWouldBeReplaced()
    {
        var path = Path.Combine(directory, "JOB.cnc");
        File.WriteAllText(path, "not written by a post with several sheets");
        File.WriteAllText(Path.Combine(directory, "JOB-2.cnc"), "waiting");

        Assert.Equal([path], For().ExistingFiles(path));
        Assert.Equal([Path.Combine(directory, "JOB-2.cnc")], For(sheets: 3).ExistingFiles(path));
    }
}
