using System.Net;
using System.Net.Http.Json;
using System.Text;
using OpenNest.Data;
using OpenNest.Desktop.Packaging;
using static OpenNest.Server.Tests.TestDatabase;

namespace OpenNest.Server.Tests;

/// <summary>
/// Past packages: the server's table and routes, and <see cref="ExportedPackageLog"/> over them
/// and this PC's files, including a server that is down, too old or refuses a package.
/// </summary>
public sealed class ExportedPackageTests : IDisposable
{
    private static readonly DateTimeOffset At = new(2026, 12, 11, 9, 30, 0, TimeSpan.FromHours(-5));

    private readonly ServerFactory factory = new();
    private readonly HttpClient client;
    private readonly string url;
    private readonly ExportedPackageFiles files;
    private readonly NestStorageSettings storage;

    public ExportedPackageTests()
    {
        client = factory.CreateClient();
        url = client.BaseAddress!.ToString().TrimEnd('/');
        files = new ExportedPackageFiles(Path.Combine(factory.DirectoryPath, "kept"));
        storage = new NestStorageSettings { Mode = NestStorageMode.Database, ServerUrl = url };
    }

    public void Dispose()
    {
        client.Dispose();
        factory.Dispose();
    }

    private static ExportedPackage Package(string name = "RFQ1211", DateTimeOffset? at = null, params string[] originals) => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        ExportedAt = at ?? At,
        ExportedBy = "Synthetic operator",
        ReplacementCustomer = "",
        Parts = (originals.Length > 0 ? originals : ["1001 A01 PT01", "1001 A01 PT02"]).Select((original, i) => new ExportedPackagePart
        {
            Name = $"{name}-{i + 1:00}",
            OriginalName = original,
            Customer = "Acme",
            Nests = "N26-0001, N26-0002",
            Material = "Steel A36",
            Thickness = "0.375\" (3/8)",
            Quantity = i + 1,
        }).ToList(),
    };

    private RemoteExportedPackages Remote() => new(client, url);

    private ExportedPackageLog Log(HttpMessageHandler? handler = null) => new(() => storage, files, "Synthetic operator",
        server => handler == null ? Remote() : new RemoteExportedPackages(new HttpClient(handler, false), server));

    [Fact]
    public void V21Upgrade_AddsEmptyTables()
    {
        using var fresh = new ServerFactory();
        using (new NestDatabase(fresh.DatabasePath, pooling: false)) { }
        Execute(fresh.DatabasePath, "DROP TABLE exported_package_parts; DROP TABLE exported_packages; PRAGMA user_version=21;");

        using var upgraded = new NestDatabase(fresh.DatabasePath, pooling: false);

        Assert.Equal(24L, Scalar(fresh.DatabasePath, "PRAGMA user_version"));
        Assert.Empty(upgraded.SearchExportedPackages("", 10).Items);
    }

    [Fact]
    public async Task Save_RoundTripsEveryField_AndAResendKeepsTheFirst()
    {
        var package = Package();
        using var remote = Remote();

        await remote.SaveAsync(package);
        package.Parts[0].OriginalName = "Changed";
        await remote.SaveAsync(package);

        var page = await remote.SearchAsync("");
        var read = Assert.Single(page.Items);
        Assert.Equal(1, page.Total);
        Assert.Equal((package.Id, "RFQ1211", At, "Synthetic operator", ""),
            (read.Id, read.Name, read.ExportedAt, read.ExportedBy, read.ReplacementCustomer));
        var part = read.Parts[0];
        Assert.Equal(("RFQ1211-01", "1001 A01 PT01", "Acme", "N26-0001, N26-0002", "Steel A36", "0.375\" (3/8)", 1),
            (part.Name, part.OriginalName, part.Customer, part.Nests, part.Material, part.Thickness, part.Quantity));
        Assert.Equal("RFQ1211-02", read.Parts[1].Name);

        // A kept customer stays apart from a removed one.
        var kept = Package("Kept");
        kept.ReplacementCustomer = null;
        await remote.SaveAsync(kept);
        Assert.Null(Assert.Single((await remote.SearchAsync("Kept")).Items).ReplacementCustomer);
    }

    [Theory]
    [InlineData("rfq1211-02", 1)]
    [InlineData("a09 pt", 1)]
    [InlineData("acme", 2)]
    [InlineData("N26-0002", 2)]
    [InlineData("  RFQ12 ", 2)]
    [InlineData("%", 0)]
    [InlineData("1001_A01", 0)]
    [InlineData("missing", 0)]
    public async Task Search_FindsEitherName_CustomerOrNest_TheSameOnServerAndPC(string search, int expected)
    {
        var packages = new[] { Package(), Package("RFQ1212", At.AddDays(1), "1001 A09 PT01") };
        using var remote = Remote();
        foreach (var package in packages)
            await remote.SaveAsync(package);

        Assert.Equal(expected, (await remote.SearchAsync(search)).Total);
        Assert.Equal(expected, packages.Count(p => p.Matches(search)));
    }

    [Fact]
    public async Task Search_GivesTheNewestFirst_UpToTheLimit_AndNamesTheirLatestUse()
    {
        using var remote = Remote();
        await remote.SaveAsync(Package("RFQ1211", At));
        await remote.SaveAsync(Package("RFQ1212", At.AddDays(1)));
        await remote.SaveAsync(Package("rfq1211", At.AddDays(365)));

        var page = await remote.SearchAsync("", limit: 2);

        Assert.Equal(["rfq1211", "RFQ1212"], page.Items.Select(p => p.Name));
        Assert.Equal(3, page.Total);
        var names = await remote.NamesAsync();
        Assert.Equal([("rfq1211", At.AddDays(365)), ("RFQ1212", At.AddDays(1))], names.Select(n => (n.Name, n.ExportedAt)));
    }

    [Fact]
    public async Task InvalidRequests_AreRefused_AndStoreNothing()
    {
        var blank = Package(" ");
        var empty = Package();
        empty.Parts.Clear();
        var noId = Package();
        noId.Id = Guid.Empty;
        foreach (var bad in new[] { blank, empty, noId })
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("api/exported-packages", bad)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("api/exported-packages",
            new StringContent("{\"surprise\":1}", Encoding.UTF8, "application/json"))).StatusCode);
        foreach (var query in new[] { "limit=0", "limit=x", "limit=201", "other=1", "search=a&search=b" })
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("api/exported-packages?" + query)).StatusCode);

        using var remote = Remote();
        Assert.Empty((await remote.SearchAsync("")).Items);
    }

    [Fact]
    public async Task Log_InDatabaseMode_KeepsThePackageOnTheServerOnly()
    {
        Assert.Null(await Log().RecordAsync(Package()));

        Assert.Empty(files.List());
        var found = await Log().SearchAsync("1001 A01 PT02");
        Assert.Null(found.Problem);
        Assert.Equal("RFQ1211-02", Assert.Single(found.Packages).Parts[1].Name);
    }

    [Fact]
    public async Task Log_InFileMode_KeepsThePackageHere_AndNeverSendsItLater()
    {
        storage.Mode = NestStorageMode.File;
        Assert.Null(await Log().RecordAsync(Package()));
        Assert.Null(Assert.Single(files.List()).PendingServer);

        storage.Mode = NestStorageMode.Database;
        var found = await Log().SearchAsync("rfq1211-01");

        Assert.Equal(1, found.Total);
        Assert.Single(found.Packages);
        using var remote = Remote();
        Assert.Empty((await remote.SearchAsync("")).Items);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Log_KeepsWhatTheServerCannotTake_AndSendsItOnceItCan(HttpStatusCode? answer)
    {
        var down = new StubHandler(answer);
        var package = Package();

        Assert.Contains("kept on this PC and will be sent", await Log(down).RecordAsync(package));

        var offline = await Log(down).SearchAsync("");
        Assert.NotNull(offline.Problem);
        Assert.Equal(package.Id, Assert.Single(offline.Packages).Id);
        Assert.Equal("RFQ1211", Assert.Single(await Log(down).NamesAsync()).Name);

        var online = await Log().SearchAsync("");
        Assert.Null(online.Problem);
        Assert.Equal((1, package.Id), (online.Total, Assert.Single(online.Packages).Id));
        Assert.Empty(files.List());
    }

    [Fact]
    public async Task Log_FindsAPackageTheServerRefuses_AndSaysItWaits()
    {
        var package = Package("Refused");
        package.Parts[0].OriginalName = "1001\0PT01";

        Assert.Contains("kept on this PC", await Log().RecordAsync(package));
        Assert.Null(await Log().RecordAsync(Package()));

        var found = await Log().SearchAsync("");
        Assert.Equal((2, 1), (found.Total, found.Waiting));
        Assert.Null(found.Problem);
        Assert.Contains(found.Packages, p => p.Id == package.Id);
    }

    [Fact]
    public async Task Log_KeepsItsCopy_WhenASuccessIsNotTheServersOwn()
    {
        // As a proxy's redirect to the list, or its sign-in page, would answer.
        var message = await Log(new StubHandler(HttpStatusCode.OK)).RecordAsync(Package());

        Assert.Contains("did not confirm", message);
        Assert.Single(files.List());
    }

    [Fact]
    public async Task Log_APendingPackageThatCannotBeSent_FailsNeitherTheNewOneNorASearch()
    {
        files.Save(Package("Stuck"), url);
        var first = true;
        var log = new ExportedPackageLog(() => storage, files, "", server =>
        {
            // The new package and the query get through; the stuck one's connection never does.
            var sends = first;
            first = false;
            return sends ? Remote() : new RemoteExportedPackages(new HttpClient(new StubHandler(null), false), server);
        });
        Assert.Null(await log.RecordAsync(Package()));

        var found = await Log().SearchAsync("RFQ1211");
        Assert.Null(found.Problem);
        Assert.Equal((1, 1), (found.Total, found.Waiting));
    }

    [Fact]
    public async Task Server_TakesAPackageOfThousandsOfParts()
    {
        var package = Package("Large", null, Enumerable.Range(1, 8000).Select(i => $"1001 A01 PT{i}").ToArray());
        package.Parts[0].Nests = string.Join(", ", Enumerable.Range(1, 1000).Select(i => $"N26-{i:0000}"));

        Assert.Null(await Log().RecordAsync(package));

        Assert.Equal(8000, Assert.Single((await Log().SearchAsync("N26-1000")).Packages).Parts.Count);
    }

    [Fact]
    public async Task Log_SendsAWaitingPackageOnlyToItsOwnServer()
    {
        files.Save(Package("Other"), "http://other.test");
        files.Save(Package("Mine"), url);

        Assert.Null(await Log().RecordAsync(Package()));

        Assert.Equal("Other", Assert.Single(files.List()).Package.Name);
        using var remote = Remote();
        Assert.Equal(2, (await remote.SearchAsync("")).Total);
    }

    [Fact]
    public async Task Log_ThatCanSaveNowhere_SaysToKeepTheFile()
    {
        // A file where the folder should be.
        var blocked = Path.Combine(factory.DirectoryPath, "blocked");
        File.WriteAllText(blocked, "");
        var log = new ExportedPackageLog(() => storage, new ExportedPackageFiles(blocked), "Synthetic operator",
            server => new RemoteExportedPackages(new HttpClient(new StubHandler(null), false), server));

        Assert.Contains("keep the Original Names file", await log.RecordAsync(Package()));
        storage.Mode = NestStorageMode.File;
        Assert.Contains("keep the Original Names file", await log.RecordAsync(Package()));
    }

    [Fact]
    public void Files_SkipADamagedOne()
    {
        files.Save(Package(), null);
        File.WriteAllText(Path.Combine(factory.DirectoryPath, "kept", "damaged.json"), "{");

        Assert.Single(files.List());
    }

    [Fact]
    public void UsedNameWarning_NamesTheLatestUse()
    {
        var used = new[]
        {
            new ExportedPackageName { Name = "RFQ1211", ExportedAt = At },
            new ExportedPackageName { Name = "RFQ1211", ExportedAt = At.AddDays(400) },
        };

        Assert.Contains(At.AddDays(400).ToLocalTime().ToString("d"), ExportedPackageLog.UsedNameWarning(used, " rfq1211 "));
        Assert.Null(ExportedPackageLog.UsedNameWarning(used, "RFQ1212"));
    }

    // Answers everything with one status, or fails to connect.
    private sealed class StubHandler(HttpStatusCode? answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            answer is { } status
                ? Task.FromResult(new HttpResponseMessage(status))
                : throw new HttpRequestException("No connection.");
    }
}
