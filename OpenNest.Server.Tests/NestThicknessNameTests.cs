using OpenNest.Data;
using static OpenNest.Server.Tests.TestDatabase;

namespace OpenNest.Server.Tests;

public sealed class NestThicknessNameTests
{
    [Fact]
    public void ThicknessName_RoundTripsThroughInsertUpdateAndHistory()
    {
        using var factory = new ServerFactory();
        using var database = new NestDatabase(factory.DatabasePath, pooling: false);
        var id = Guid.NewGuid();

        var created = database.Insert(id, Record("Job", "10 ga"), [1]);
        Assert.Equal("10 ga", created.ThicknessName);

        var unchanged = database.UpdateMetadata(id, Record("Job", "10 ga"), created.Revision)!;
        Assert.Equal(created.Revision, unchanged.Revision);

        var updated = database.UpdateMetadata(id, Record("Job", "10 gauge"), created.Revision)!;
        Assert.Equal("10 gauge", updated.ThicknessName);
        Assert.Equal(created.Revision + 1, updated.Revision);

        var history = database.History(id, 0, 10)!;
        Assert.Equal(["10 gauge", "10 ga"], history.Items.Select(r => r.ThicknessName));
    }

    [Fact]
    public void Query_SearchesThicknessNames()
    {
        using var factory = new ServerFactory();
        using var database = new NestDatabase(factory.DatabasePath, pooling: false);
        database.Insert(Guid.NewGuid(), Record("A", "10 ga"), [1]);
        database.Insert(Guid.NewGuid(), Record("B", "16 ga"), [1]);

        var found = database.Query(new NestQuery { Search = "16 ga" });

        Assert.Equal("B", Assert.Single(found.Items).Name);
    }

    [Fact]
    public void Version19Database_GainsBlankThicknessNamesAndKeepsRecords()
    {
        using var factory = new ServerFactory();
        var id = Guid.NewGuid();
        using (var database = new NestDatabase(factory.DatabasePath, pooling: false))
            database.Insert(id, Record("Legacy", "10 ga"), [1]);
        Execute(factory.DatabasePath, """
            ALTER TABLE nests DROP COLUMN thicknessName;
            ALTER TABLE nest_revisions DROP COLUMN thicknessName;
            PRAGMA user_version=19;
            """);

        using var upgraded = new NestDatabase(factory.DatabasePath, pooling: false);

        var record = upgraded.Get(id)!;
        Assert.Equal(0.135, record.Thickness);
        Assert.Equal("", record.ThicknessName);
        Assert.Equal("", Assert.Single(upgraded.History(id, 0, 10)!.Items).ThicknessName);
        Assert.Equal(20L, Scalar(factory.DatabasePath, "PRAGMA user_version"));
    }

    private static NestRecord Record(string name, string thicknessName) => new()
    {
        Name = name,
        Material = "Mild Steel",
        Thickness = 0.135,
        ThicknessName = thicknessName,
        DateCreated = new DateTime(2026, 1, 1),
        DateModified = new DateTime(2026, 1, 2),
    };
}
