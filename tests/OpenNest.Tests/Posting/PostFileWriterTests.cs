using OpenNest.Desktop;

namespace OpenNest.Tests.Posting;

public sealed class PostFileWriterTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("OpenNestTests-").FullName;
    private readonly Nest nest = new("JOB");

    public void Dispose() => Directory.Delete(directory, recursive: true);

    private string Target(string name) => Path.Combine(directory, name);

    private string[] FileNames() =>
        Directory.GetFileSystemEntries(directory).Select(p => Path.GetFileName(p)).Order().ToArray();

    [Theory]
    [InlineData(1, new[] { "JOB.cnc" })]
    [InlineData(3, new[] { "JOB-1.cnc", "JOB-2.cnc", "JOB-3.cnc" })]
    public void OnlyTheWholeProgramsAreLeftInTheFolder(int sheets, string[] expected)
    {
        var written = PostFileWriter.Write(new SheetPost(sheets), nest, Target("JOB.cnc"), []);

        Assert.Equal(expected.Select(Target), written);
        Assert.Equal(expected, FileNames());
        Assert.All(expected, name => Assert.Equal($"new {name}", File.ReadAllText(Target(name))));
    }

    [Fact]
    public void NoProgramNameAppearsUntilThePostHasFinished()
    {
        string[] during = ["not run"];
        var post = new SheetPost(2) { AfterWriting = () => during = FileNames() };

        PostFileWriter.Write(post, nest, Target("JOB.cnc"), []);

        Assert.Empty(during);
    }

    [Fact]
    public void ARefusedPostLeavesTheFolderAsItWas()
    {
        File.WriteAllText(Target("JOB.cnc"), "old");
        var post = new SheetPost(1) { AfterWriting = () => throw new InvalidOperationException("refused") };

        Assert.Throws<InvalidOperationException>(
            () => PostFileWriter.Write(post, nest, Target("JOB.cnc"), [Target("JOB.cnc")]));

        Assert.Equal(["JOB.cnc"], FileNames());
        Assert.Equal("old", File.ReadAllText(Target("JOB.cnc")));
    }

    [Fact]
    public void OnlyFilesTheUserAgreedToAreReplaced()
    {
        File.WriteAllText(Target("JOB-1.cnc"), "old 1");
        File.WriteAllText(Target("JOB-2.cnc"), "old 2");

        Assert.Throws<IOException>(() =>
            PostFileWriter.Write(new SheetPost(2), nest, Target("JOB.cnc"), [Target("JOB-1.cnc")]));
        Assert.Equal(["JOB-1.cnc", "JOB-2.cnc"], FileNames());
        Assert.Equal("old 1", File.ReadAllText(Target("JOB-1.cnc")));

        PostFileWriter.Write(new SheetPost(2), nest, Target("JOB.cnc"), [Target("JOB-1.cnc"), Target("JOB-2.cnc")]);
        Assert.Equal("new JOB-1.cnc", File.ReadAllText(Target("JOB-1.cnc")));
        Assert.Equal("new JOB-2.cnc", File.ReadAllText(Target("JOB-2.cnc")));
    }

    [Fact]
    public void AMissingFolderIsNotCreated()
    {
        var missing = Target("unplugged");

        Assert.ThrowsAny<IOException>(() =>
            PostFileWriter.Write(new SheetPost(1), nest, Path.Combine(missing, "JOB.cnc"), []));

        Assert.False(Directory.Exists(missing));
    }

    [Fact]
    public void AFailurePartwayNamesTheProgramsAlreadyWritten()
    {
        // A folder in the second program's place cannot be replaced by a file.
        Directory.CreateDirectory(Target("JOB-2.cnc"));

        var error = Assert.Throws<IOException>(
            () => PostFileWriter.Write(new SheetPost(2), nest, Target("JOB.cnc"), []));

        Assert.Contains("Only 1 of 2 programs were written: JOB-1.cnc.", error.Message);
        Assert.Equal(["JOB-1.cnc", "JOB-2.cnc"], FileNames());
    }
}
