using OpenNest.Data;

namespace OpenNest.Tests.Data;

public class RecentNestsTests : IDisposable
{
    private const string Server = "http://nests.example:8090";
    private static readonly DateTime Start = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
    private static readonly byte[] Picture = [1, 2, 3];

    private readonly string _directory = Path.Combine(
        Path.GetTempPath(), "OpenNestTests", Guid.NewGuid().ToString());
    private readonly RecentNests _recent;

    public RecentNestsTests() => _recent = new RecentNests(_directory);

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void List_IsEmptyAndCreatesNothingBeforeTheFirstNest()
    {
        Assert.Empty(_recent.List());
        Assert.False(Directory.Exists(_directory));
    }

    [Fact]
    public void Add_KeepsFilesAndServerNestsLatestFirst()
    {
        var id = Guid.NewGuid();
        _recent.Add(FileNest("N26-0001", minute: 0), Picture);
        _recent.Add(RecentNest.ForServer(id, Server + "/", "N26-0002", Start.AddMinutes(1)), null);

        var nests = new RecentNests(_directory).List();

        Assert.Equal(new[] { "N26-0002", "N26-0001" }, nests.Select(nest => nest.Name));
        Assert.Equal((id, Server), (nests[0].ServerId, nests[0].ServerUrl));
        Assert.Equal(PathOf("N26-0001"), nests[1].FilePath);
        Assert.Equal(Start, nests[1].UsedAt);
        Assert.Null(_recent.ReadPicture(nests[0]));
        Assert.Equal(Picture, _recent.ReadPicture(nests[1]));
    }

    [Fact]
    public void Add_TheSameNestAgainMovesItFirstWithItsNewNameAndPicture()
    {
        var id = Guid.NewGuid();
        _recent.Add(RecentNest.ForServer(id, Server, "old name", Start), Picture);
        _recent.Add(FileNest("N26-0001", minute: 1), Picture);
        _recent.Add(
            RecentNest.ForServer(id, Server.ToUpperInvariant(), "new name", Start.AddMinutes(2)), [9]);

        var nests = _recent.List();

        Assert.Equal(new[] { "new name", "N26-0001" }, nests.Select(nest => nest.Name));
        Assert.Equal(new byte[] { 9 }, _recent.ReadPicture(nests[0]));
    }

    [Fact]
    public void Add_WithoutAPictureDropsTheOutdatedOne()
    {
        _recent.Add(FileNest("N26-0001", minute: 0), Picture);
        _recent.Add(FileNest("N26-0001", minute: 1), null);

        Assert.Null(_recent.ReadPicture(Assert.Single(_recent.List())));
    }

    [Fact]
    public void Add_PastTheLimitDropsTheOldestNestAndItsPicture()
    {
        for (var i = 0; i <= RecentNests.MaxNests; i++)
            _recent.Add(FileNest($"nest {i}", minute: i), Picture);

        var nests = _recent.List();

        Assert.Equal(RecentNests.MaxNests, nests.Count);
        Assert.Equal("nest 1", nests[^1].Name);
        Assert.Equal(RecentNests.MaxNests, Directory.GetFiles(_directory, "*.png").Length);
    }

    [Fact]
    public void Remove_TakesOnlyThatNestOffTheListAndLeavesItsFile()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(PathOf("N26-0001"), "nest");
        _recent.Add(FileNest("N26-0001", minute: 0), Picture);
        _recent.Add(FileNest("N26-0002", minute: 1), Picture);

        _recent.Remove(FileNest("N26-0001", minute: 5));

        Assert.Equal("N26-0002", Assert.Single(_recent.List()).Name);
        Assert.Single(Directory.GetFiles(_directory, "*.png"));
        Assert.True(File.Exists(PathOf("N26-0001")));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("{}")]
    [InlineData("[null, {}, {\"serverId\": \"6f1c2f0e-6f0b-4f43-9b39-0f8f6c9f1a11\"}]")]
    public void List_SkipsWhatADamagedListCannotNameAndAddRepairsIt(string content)
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "recent.json"), content);

        Assert.Empty(_recent.List());

        _recent.Add(FileNest("N26-0001", minute: 0), null);
        Assert.Single(_recent.List());
    }

    [Fact]
    public void Add_ToAFolderThatCannotBeWrittenDoesNotThrow()
    {
        Directory.CreateDirectory(_directory);
        var file = Path.Combine(_directory, "a file");
        File.WriteAllText(file, "");
        var blocked = new RecentNests(file);

        blocked.Add(FileNest("N26-0001", minute: 0), Picture);
        blocked.Remove(FileNest("N26-0001", minute: 0));

        Assert.Empty(blocked.List());
    }

    [Theory]
    [InlineData(NestStorageMode.Database, Server + "/", true)]
    [InlineData(NestStorageMode.Database, "http://other.example:8090", false)]
    [InlineData(NestStorageMode.File, Server, false)]
    public void OpensWith_AServerNestNeedsItsServerButAFileAlwaysOpens(
        NestStorageMode mode, string serverUrl, bool serverNestOpens)
    {
        var storage = new NestStorageSettings { Mode = mode, ServerUrl = serverUrl };
        var onServer = RecentNest.ForServer(Guid.NewGuid(), Server, "N26-0001", Start);

        Assert.Equal(serverNestOpens, onServer.OpensWith(storage));
        Assert.True(FileNest("N26-0001", minute: 0).OpensWith(storage));
    }

    private RecentNest FileNest(string name, int minute) =>
        RecentNest.ForFile(PathOf(name), Start.AddMinutes(minute));

    private string PathOf(string name) => Path.Combine(_directory, name + ".nest");
}
