using OpenNest.Data;

namespace OpenNest.Tests.Data;

public sealed class PostFoldersTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("OpenNestTests-").FullName;
    private readonly string path;

    public PostFoldersTests() => path = Path.Combine(directory, "settings", "post-folders.json");

    public void Dispose() => Directory.Delete(directory, recursive: true);

    [Fact]
    public void EachMachineKeepsItsOwnFolder()
    {
        var (laser, plasma) = (Guid.NewGuid(), Guid.NewGuid());
        var folders = new PostFolders(path);
        Assert.Null(folders.Find(laser));

        Assert.True(folders.Remember(laser, "/post/laser"));
        Assert.True(folders.Remember(plasma, "/post/plasma"));
        Assert.True(folders.Remember(laser, "/post/laser 2"));

        var reopened = new PostFolders(path);
        Assert.Equal("/post/laser 2", reopened.Find(laser));
        Assert.Equal("/post/plasma", reopened.Find(plasma));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("null")]
    public void AnUnreadableFileRemembersNothing_AndCanBeReplaced(string content)
    {
        var machine = Guid.NewGuid();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        var folders = new PostFolders(path);

        Assert.Null(folders.Find(machine));
        Assert.True(folders.Remember(machine, "/post"));
        Assert.Equal("/post", folders.Find(machine));
    }

    [Fact]
    public void AFailedSaveIsReported()
    {
        File.WriteAllText(Path.Combine(directory, "settings"), "a file where the folder should be");

        Assert.False(new PostFolders(path).Remember(Guid.NewGuid(), "/post"));
    }
}
