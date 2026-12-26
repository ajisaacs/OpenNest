using OpenNest.Data;

namespace OpenNest.Tests.Data;

public class PreviousJobsTests
{
    [Fact]
    public void Remember_ListsCustomersSortedAndSingleJobsLastUsedFirst()
    {
        var customers = PreviousJobs.RememberCustomer("", "Zenith");
        customers = PreviousJobs.RememberCustomer(customers, " Acme ");
        customers = PreviousJobs.RememberCustomer(customers, "ZENITH");
        customers = PreviousJobs.RememberCustomer(customers, " ");
        var jobs = PreviousJobs.RememberJobNumbers(null, "Acme", "1001-88R, 1002-02");
        jobs = PreviousJobs.RememberJobNumbers(jobs, "Acme", "1003,1002-02");

        var previous = PreviousJobs.FromSettings(customers, jobs);

        Assert.Equal(["Acme", "ZENITH"], previous.Customers);
        Assert.Equal(["1003", "1002-02", "1001-88R"], previous.JobNumbersFor("Acme"));
    }

    [Fact]
    public void JobNumbers_AreOnlyTheCustomers_OrEveryonesWithNoCustomer()
    {
        var jobs = PreviousJobs.RememberJobNumbers("1000", "Acme", "1001-88R, 1002-02");
        jobs = PreviousJobs.RememberJobNumbers(jobs, "Zenith", "1002-02, 1003");

        var previous = PreviousJobs.FromSettings("", jobs);

        Assert.Equal(["1001-88R", "1002-02"], previous.JobNumbersFor(" ACME"));
        Assert.Equal(["1002-02", "1003"], previous.JobNumbersFor("Zenith"));
        Assert.Empty(previous.JobNumbersFor("Zen"));
        // 1000 was stored by the first build, which kept no customer with it.
        Assert.Equal(["1002-02", "1003", "1001-88R", "1000"], previous.JobNumbersFor(""));
    }

    [Fact]
    public void Remember_DropsTheOldestPastTheLimit()
    {
        var jobs = "";
        for (var number = 0; number <= PreviousJobs.MaxRemembered; number++)
            jobs = PreviousJobs.RememberJobNumbers(jobs, "Acme", $"J{number}");

        var listed = PreviousJobs.FromSettings("", jobs).JobNumbersFor("Acme");

        Assert.Equal(PreviousJobs.MaxRemembered, listed.Count);
        Assert.Equal($"J{PreviousJobs.MaxRemembered}", listed[0]);
        Assert.DoesNotContain("J0", listed);
    }

    [Fact]
    public async Task SavedNests_AreReadPageByPage_AheadOfTheRemembered()
    {
        var records = Enumerable.Range(0, NestQuery.MaxLimit + 1)
            .Select(i => new NestRecord { Customer = "Acme", JobNumber = $"{2000 - i}" })
            .ToList();
        var repository = new Repository(records);

        var previous = await PreviousJobs.FromSettings("acme\nZenith", "2000\tacme\n1001-88R\tacme\n1003\tZenith").WithSavedNestsAsync(() => repository);

        Assert.Equal(["Acme", "Zenith"], previous.Customers);
        Assert.Equal(records.Select(r => r.JobNumber).Append("1001-88R"), previous.JobNumbersFor("Acme"));
        Assert.Equal(["1003"], previous.JobNumbersFor("Zenith"));
        Assert.Equal([0, NestQuery.MaxLimit], repository.Queries.Select(q => q.Offset));
        Assert.All(repository.Queries, q => Assert.Equal((NestSortField.SavedAt, true), (q.Sort, q.Descending)));
    }

    [Fact]
    public async Task SavedNests_StopAtTheLimit()
    {
        var repository = new Repository(Enumerable.Repeat(new NestRecord(), PreviousJobs.MaxNests + 1).ToList());

        await PreviousJobs.FromSettings("", "").WithSavedNestsAsync(() => repository);

        Assert.Equal(PreviousJobs.MaxNests / NestQuery.MaxLimit, repository.Queries.Count);
    }

    [Fact]
    public async Task FileModeOrAnUnreachableServer_KeepsTheRemembered()
    {
        var remembered = PreviousJobs.FromSettings("Acme", "1001-88R");

        Assert.Same(remembered, await remembered.WithSavedNestsAsync(() => null));
        Assert.Same(remembered, await remembered.WithSavedNestsAsync(() => throw new ArgumentException("bad address")));
        Assert.Same(remembered, await remembered.WithSavedNestsAsync(
            () => new Repository([]) { Failure = new HttpRequestException("offline") }));
    }

    private sealed class Repository(List<NestRecord> records) : INestRepository
    {
        public List<NestQuery> Queries { get; } = [];
        public Exception? Failure { get; init; }

        public Task<NestPage> QueryAsync(NestQuery query, CancellationToken cancellationToken = default)
        {
            if (Failure != null)
                throw Failure;
            Assert.Null(query.GetValidationError());
            Queries.Add(query);
            return Task.FromResult(new NestPage
            {
                Items = records.Skip(query.Offset).Take(query.Limit).ToList(),
                Total = records.Count,
                Offset = query.Offset,
                Limit = query.Limit,
            });
        }

        public Task<IReadOnlyList<NestRecord>> ListAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<NestRecord?> GetMetadataAsync(Guid id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<byte[]?> GetFileAsync(Guid id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<NestRecord> UploadAsync(byte[] file, NestRecord record, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<NestRecord> UpdateFileAsync(Guid id, byte[] file, NestRecord record, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<NestRecord> UpdateMetadataAsync(Guid id, NestRecord record, CancellationToken ct = default) => throw new NotSupportedException();
        public Task DeleteAsync(Guid id, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
