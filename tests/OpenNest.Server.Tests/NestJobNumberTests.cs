using OpenNest.Data;
using static OpenNest.Server.Tests.TestDatabase;

namespace OpenNest.Server.Tests;

public sealed class NestJobNumberTests
{
    [Fact]
    public void JobNumber_RoundTripsThroughInsertUpdateAndHistory()
    {
        using var factory = new ServerFactory();
        using var database = new NestDatabase(factory.DatabasePath, pooling: false);
        var id = Guid.NewGuid();

        var created = database.Insert(id, Record("Job", "1001-88R"), [1]);
        Assert.Equal("1001-88R", created.JobNumber);

        var unchanged = database.UpdateMetadata(id, Record("Job", "1001-88R"), created.Revision)!;
        Assert.Equal(created.Revision, unchanged.Revision);

        var updated = database.UpdateMetadata(id, Record("Job", "1001-88R,1002-02"), created.Revision)!;
        Assert.Equal("1001-88R, 1002-02", updated.JobNumber);
        Assert.Equal(created.Revision + 1, updated.Revision);

        var history = database.History(id, 0, 10)!;
        Assert.Equal(["1001-88R, 1002-02", "1001-88R"], history.Items.Select(r => r.JobNumber));
    }

    [Fact]
    public void Query_SearchesAndSortsByJobNumber()
    {
        using var factory = new ServerFactory();
        using var database = new NestDatabase(factory.DatabasePath, pooling: false);
        database.Insert(Guid.NewGuid(), Record("A", "1002-02"), [1]);
        database.Insert(Guid.NewGuid(), Record("B", "1001-88R, 4156"), [1]);
        database.Insert(Guid.NewGuid(), Record("C", ""), [1]);

        var found = database.Query(new NestQuery { Search = "4156" });
        Assert.Equal("B", Assert.Single(found.Items).Name);

        var sorted = database.Query(new NestQuery { Sort = NestSortField.JobNumber, Descending = false });
        Assert.Equal(["C", "B", "A"], sorted.Items.Select(r => r.Name));
    }

    [Fact]
    public void Version20Database_GainsBlankJobNumbersAndKeepsRecords()
    {
        using var factory = new ServerFactory();
        var id = Guid.NewGuid();
        using (var database = new NestDatabase(factory.DatabasePath, pooling: false))
            database.Insert(id, Record("Legacy", "1001-88R"), [1]);
        Execute(factory.DatabasePath, """
            ALTER TABLE nests DROP COLUMN jobNumber;
            ALTER TABLE nest_revisions DROP COLUMN jobNumber;
            PRAGMA user_version=20;
            """);

        using var upgraded = new NestDatabase(factory.DatabasePath, pooling: false);

        var record = upgraded.Get(id)!;
        Assert.Equal("Acme", record.Customer);
        Assert.Equal("", record.JobNumber);
        Assert.Equal("", Assert.Single(upgraded.History(id, 0, 10)!.Items).JobNumber);
        Assert.Equal(21L, Scalar(factory.DatabasePath, "PRAGMA user_version"));
    }

    private static NestRecord Record(string name, string jobNumber) => new()
    {
        Name = name,
        Customer = "Acme",
        JobNumber = jobNumber,
        Material = "Mild Steel",
        Thickness = 0.135,
        DateCreated = new DateTime(2026, 1, 1),
        DateModified = new DateTime(2026, 1, 2),
    };
}
