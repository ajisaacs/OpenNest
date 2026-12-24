using System.Net;
using OpenNest.Data;
using OpenNest.Geometry;
using OpenNest.IO.Tests;
using OpenNest.Shapes;
using static OpenNest.Server.Tests.TestDatabase;

namespace OpenNest.Server.Tests;

/// <summary>
/// <c>GET /api/nests/query?part=</c> finds nests by the drawings in their current archive, from
/// part counts stored at each archive write.
/// </summary>
public sealed class NestPartSearchTests : IDisposable
{
    private readonly ServerFactory factory = new();
    private readonly HttpClient client;
    private readonly RemoteNestRepository repository;

    public NestPartSearchTests()
    {
        client = factory.CreateClient();
        repository = new RemoteNestRepository(client, client.BaseAddress!.ToString());
    }

    public void Dispose()
    {
        repository.Dispose();
        client.Dispose();
        factory.Dispose();
    }

    [Fact]
    public async Task Part_FindsEveryNestHoldingIt_WithItsCounts()
    {
        var first = await SaveAsync(Nest("N26-0001", 3, ("1001 A01 PT01", 5, 2), ("1001 A01 PT02", 1, 1)));
        var second = await SaveAsync(Nest("N26-0002", 1, ("1001 A01 PT01", 4, 0)));
        await SaveAsync(Nest("N26-0003", 1, ("1001 A02 PT01", 1, 1)));

        var page = await QueryAsync(" a01 pt01 ");

        Assert.Equal(2, page.Total);
        Assert.Equal([first.Id, second.Id], page.Items.Select(r => r.Id));
        Assert.Equal([first.Id, second.Id], page.PartMatches!.Select(m => m.NestId));
        // Two on a plate cut three times; the second nest lists the drawing but nests none.
        Assert.Equal([("1001 A01 PT01", 5, 6)], Counts(page, 0));
        Assert.Equal([("1001 A01 PT01", 4, 0)], Counts(page, 1));
        Assert.Equal(0, (await repository.QueryAsync(new NestQuery { Search = "1001 A01" })).Total);
    }

    [Fact]
    public async Task Part_CombinesWithTheOtherFilters_AndPages()
    {
        for (var index = 1; index <= 5; index++)
            await SaveAsync(Nest($"N26-000{index}", 1, ("1001 A01 PT01", 1, 1)));
        await SaveAsync(Nest("Other", 1, ("1001 A01 PT01", 1, 1)));

        var page = await repository.QueryAsync(new NestQuery
        {
            Search = "N26",
            Part = "PT01",
            Sort = NestSortField.Name,
            Descending = false,
            Offset = 3,
            Limit = 1,
        });

        Assert.Equal(5, page.Total);
        Assert.Equal("N26-0004", Assert.Single(page.Items).Name);
        Assert.Equal(page.Items[0].Id, Assert.Single(page.PartMatches!).NestId);
        Assert.Equal(0, (await repository.QueryAsync(new NestQuery { Part = "PT01", Status = NestStatus.HasBeenCut })).Total);
    }

    [Theory]
    [InlineData("50%", "Plate 50% off")]
    [InlineData("A_1", "A_1")]
    [InlineData(@"C:\", @"C:\part")]
    public async Task Part_TreatsWildcardsAsLiteralText(string part, string expected)
    {
        await SaveAsync(Nest("N26-0001", 1, ("Plate 50% off", 1, 1), ("Plate 500", 1, 1), ("A_1", 1, 1), ("AB1", 1, 1), (@"C:\part", 1, 1), ("C:part", 1, 1)));

        var page = await QueryAsync(part);

        Assert.Equal([expected], Counts(page, 0).Select(p => p.Name));
    }

    [Fact]
    public async Task DrawingsSharingAName_AreAddedTogether()
    {
        // The desktop keeps names unique within a nest, but an uploaded archive need not.
        var nest = Nest("N26-0001", 1, ("SYN-A", 2, 1), ("SYN-B", 3, 2));
        var archive = NestApiTests.Archive(nest);
        var json = NestArchiveJson.NestJson(archive);
        foreach (var drawing in json["drawings"]!.AsArray())
            drawing!["name"] = "SYN-A";
        await repository.UploadAsync(NestArchiveJson.ReplaceNestJson(archive, json), Record(Guid.NewGuid(), nest));

        Assert.Equal([("SYN-A", 5, 3)], Counts(await QueryAsync("SYN-A"), 0));
    }

    [Fact]
    public async Task SavingRestoringAndDeleting_KeepThePartsCurrent()
    {
        var saved = await SaveAsync(Nest("N26-0001", 1, ("OLD", 1, 1)));
        var changed = Nest("N26-0001", 1, ("NEW", 1, 1));
        var updated = await repository.UpdateFileAsync(saved.Id, NestApiTests.Archive(changed), Record(saved.Id, changed), saved.Revision);
        Assert.Equal((0, 1), await TotalsAsync());

        var restored = await repository.RestoreAsync(saved.Id, 1, updated.Revision);
        Assert.Equal((1, 0), await TotalsAsync());

        await repository.DeleteAsync(saved.Id, restored.Revision);
        Assert.Equal((0, 0), await TotalsAsync());
        var gone = await repository.QueryDeletedAsync(new NestQuery { Part = "OLD" });
        Assert.Equal([("OLD", 1, 1)], Counts(gone, 0));

        async Task<(int Old, int New)> TotalsAsync() => ((await QueryAsync("OLD")).Total, (await QueryAsync("NEW")).Total);
    }

    [Theory]
    [InlineData("part=%00")]
    [InlineData("part=PT01%00x")]
    [InlineData("part=a&part=b")]
    public async Task InvalidPart_IsABadRequest(string query)
    {
        using var response = await client.GetAsync("/api/nests/query?" + query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task OverLongPart_IsRefusedByServerAndClient()
    {
        var part = new string('x', NestQuery.MaxSearchLength + 1);

        using var response = await client.GetAsync("/api/nests/query?part=" + part);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await Assert.ThrowsAsync<ArgumentException>(() => QueryAsync(part));
    }

    [Fact]
    public async Task WithoutAPart_TheResponseIsUnchanged()
    {
        await SaveAsync(Nest("N26-0001", 1, ("SYN-A", 1, 1)));

        Assert.DoesNotContain("partMatches", await client.GetStringAsync("/api/nests/query"));
        Assert.DoesNotContain("partMatches", await client.GetStringAsync("/api/nests/query?part=%20"));
        Assert.Contains("partMatches", await client.GetStringAsync("/api/nests/query?part=none"));
    }

    [Fact]
    public void V23Upgrade_ReadsThePartsOfEveryStoredNest()
    {
        using var old = new ServerFactory();
        var kept = Guid.NewGuid();
        var deleted = Guid.NewGuid();
        using (var database = new NestDatabase(old.DatabasePath, pooling: false))
        {
            var nest = Nest("Kept", 2, ("SYN-A", 2, 1));
            database.Insert(kept, Record(kept, nest), NestApiTests.Archive(nest));
            var record = database.Insert(deleted, Record(deleted, nest), NestApiTests.Archive(nest));
            database.SetDeleted(deleted, true, record.Revision);
            database.Insert(Guid.NewGuid(), new NestRecord { Name = "Unreadable" }, [1]);
        }
        Execute(old.DatabasePath, "DROP TABLE nest_parts; PRAGMA user_version=23;");

        using (var database = new NestDatabase(old.DatabasePath, pooling: false))
        {
            var query = new NestQuery { Part = "SYN-A" };
            Assert.Equal(kept, Assert.Single(database.Query(query).Items).Id);
            Assert.Equal([("SYN-A", 2, 2)], Counts(database.Query(query), 0));
            Assert.Equal(deleted, Assert.Single(database.Query(query, deleted: true).Items).Id);
            Assert.Equal(2, database.Query(new NestQuery()).Total);
        }
        Assert.Equal(24L, Scalar(old.DatabasePath, "PRAGMA user_version"));
    }

    private Task<NestPage> QueryAsync(string part) =>
        repository.QueryAsync(new NestQuery { Part = part, Sort = NestSortField.Name, Descending = false });

    private static (string Name, int Required, int Nested)[] Counts(NestPage page, int index) =>
        page.PartMatches![index].Parts.Select(p => (p.Name, p.Required, p.Nested)).ToArray();

    private Task<NestRecord> SaveAsync(Nest nest) =>
        repository.UploadAsync(NestApiTests.Archive(nest), Record(Guid.NewGuid(), nest));

    /// <summary>One plate cut <paramref name="plateQuantity"/> times holding the given copies of each part.</summary>
    private static Nest Nest(string name, int plateQuantity, params (string Name, int Required, int OnPlate)[] parts)
    {
        var nest = new Nest(name) { Status = NestStatus.Draft };
        var plate = new Plate(new Size(48, 96)) { Quantity = plateQuantity };
        foreach (var (partName, required, onPlate) in parts)
        {
            var drawing = new RectangleShape { Name = partName, Length = 2, Width = 2 }.GetDrawing();
            drawing.Quantity.Required = required;
            nest.Drawings.Add(drawing);
            for (var copy = 0; copy < onPlate; copy++)
                plate.Parts.Add(new Part(drawing, new Vector(3 * plate.Parts.Count, 1)));
        }
        nest.Plates.Add(plate);
        return nest;
    }

    private static NestRecord Record(Guid id, Nest nest) => new() { Id = id, Name = nest.Name, Status = nest.Status };
}
