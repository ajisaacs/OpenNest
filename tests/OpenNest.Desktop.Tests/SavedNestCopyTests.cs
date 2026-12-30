using OpenNest.CNC.CuttingPlanning;
using OpenNest.Data;
using OpenNest.IO;

namespace OpenNest.Desktop.Tests;

/// <summary>Open Nest > Duplicate: a saved nest copied to a new record on the nest server.</summary>
public sealed class SavedNestCopyTests
{
    private const string Server = "http://nest-server:5000";
    private static readonly DateTime Now = new(2026, 11, 13, 9, 30, 0);

    private readonly MemoryRepository repository = new();

    [Theory]
    [InlineData(NestStatus.HasBeenCut)]
    [InlineData(NestStatus.ToBeCut)]
    [InlineData(NestStatus.Draft)]
    public async Task TheCopyIsANewQuoteWithTheSameLayout_AndTheOriginalIsUntouched(NestStatus status)
    {
        var source = repository.Add(CodedNest(), status);
        var archive = repository.Files[source.Id].ToArray();

        var copy = await SavedNestCopy.ReadAsync(repository, source.Id, Server);
        var saved = await copy.SaveAsync(repository, "N26-0002", "Operator", Now);

        Assert.NotEqual(source.Id, saved.Id);
        Assert.Equal(2, repository.Records.Count);
        Assert.Equal(("N26-0002", "Operator", Now), (saved.Name, saved.MadeBy, saved.DateCreated));
        Assert.Equal(NestStatus.Quote, saved.Status);
        var nest = repository.Read(saved.Id);
        Assert.Equal(("N26-0002", "Operator", Now), (nest.Name, nest.MadeBy, nest.DateCreated));
        Assert.Equal(NestStatus.Quote, nest.Status);
        var plate = Assert.Single(nest.Plates);
        Assert.Equal(2, plate.Quantity);
        Assert.Equal(2, plate.Parts.Count);
        Assert.Equal(2, Assert.Single(nest.Drawings).Quantity.Required);

        Assert.Equal(archive, repository.Files[source.Id]);
        Assert.Equal((status, "N26-0001", 1), (source.Status, source.Name, source.Revision));
    }

    [Fact]
    public async Task TheCopyTakesTheSavedNestInformation_NotTheOlderArchives()
    {
        // Editing a nest's information can save it without rewriting the archive.
        var source = repository.Add(CodedNest(), NestStatus.Quote);
        source.Customer = "Acme";
        source.JobNumber = "1001-88R";
        source.Comments = "Rush";

        var copy = await SavedNestCopy.ReadAsync(repository, source.Id, Server);
        var saved = await copy.SaveAsync(repository, "Copy", "Operator", Now);

        Assert.Equal("N26-0001", copy.SourceName);
        Assert.Equal(("Acme", "1001-88R", "Rush"), (saved.Customer, saved.JobNumber, saved.Comments));
        var nest = repository.Read(saved.Id);
        Assert.Equal(("Acme", "1001-88R", "Rush"), (nest.Customer, nest.JobNumber, nest.Notes));
    }

    [Fact]
    public async Task LedgerItemCodesStayWithTheOriginal()
    {
        var source = repository.Add(CodedNest(), NestStatus.Quote);
        Assert.Equal(2, repository.Read(source.Id).Plates[0].StockItemCodes.Count);

        var copy = await SavedNestCopy.ReadAsync(repository, source.Id, Server);
        var saved = await copy.SaveAsync(repository, "Copy", "Operator", Now);

        Assert.Empty(repository.Read(saved.Id).Plates[0].StockItemCodes);
        Assert.Equal(2, repository.Read(source.Id).Plates[0].StockItemCodes.Count);
    }

    [Fact]
    public async Task TheCopyIsNotPosted_ThoughTheOriginalWas()
    {
        var original = CodedNest();
        original.Plates[0].PostedLayout = CuttingPlanStamp.PostedFingerprintOf(original.Plates[0]);
        var source = repository.Add(original, NestStatus.HasBeenCut);
        Assert.True(repository.Read(source.Id).Plates[0].IsPosted);

        var copy = await SavedNestCopy.ReadAsync(repository, source.Id, Server);
        var saved = await copy.SaveAsync(repository, "Copy", "Operator", Now);

        Assert.Null(repository.Read(saved.Id).Plates[0].PostedLayout);
    }

    [Fact]
    public async Task TheCopyOfASupersededNest_DropsTheNoteThatItWasMerged()
    {
        var source = repository.Add(CodedNest(), NestStatus.Superseded);
        source.Comments = "Rush\r\n" + NestStatuses.MergedIntoNote("N26-0009") + "\nCheck grain";

        var copy = await SavedNestCopy.ReadAsync(repository, source.Id, Server);
        var saved = await copy.SaveAsync(repository, "Copy", "Operator", Now);

        Assert.Equal("Rush\r\nCheck grain", saved.Comments);
    }

    [Fact]
    public async Task ATimeoutTheServerHasNoRecordOf_IsNotCalledUnsaved()
    {
        // The server may still store an upload after the lookup.
        var source = repository.Add(CodedNest(), NestStatus.Quote);
        var copy = await SavedNestCopy.ReadAsync(repository, source.Id, Server);
        repository.UploadFailure = new TaskCanceledException("timed out");

        var error = await Assert.ThrowsAsync<IOException>(
            () => copy.SaveAsync(repository, "Copy", "Operator", Now));

        Assert.Contains("may or may not", error.Message);
        Assert.DoesNotContain("Nothing was saved", error.Message);
    }

    [Fact]
    public async Task AnUploadWhoseReplyWasLost_IsFoundInsteadOfReportedAsFailed()
    {
        var source = repository.Add(CodedNest(), NestStatus.Quote);
        var copy = await SavedNestCopy.ReadAsync(repository, source.Id, Server);
        repository.LoseReply = true;

        var saved = await copy.SaveAsync(repository, "Copy", "Operator", Now);

        Assert.Equal("Copy", saved.Name);
        Assert.Equal(2, repository.Records.Count);
    }

    [Fact]
    public async Task ARefusedUpload_SaysNothingWasSaved()
    {
        var source = repository.Add(CodedNest(), NestStatus.Quote);
        var copy = await SavedNestCopy.ReadAsync(repository, source.Id, Server);
        repository.UploadFailure = new IOException("HTTP 507: the disk is full");

        var error = await Assert.ThrowsAsync<IOException>(() => copy.SaveAsync(repository, "Copy", "Operator", Now));

        Assert.StartsWith("Nothing was saved.", error.Message);
        Assert.Single(repository.Records);
    }

    [Fact]
    public async Task WhenTheServerCannotSay_TheErrorAsksToRefreshFirst()
    {
        var source = repository.Add(CodedNest(), NestStatus.Quote);
        var copy = await SavedNestCopy.ReadAsync(repository, source.Id, Server);
        repository.LoseReply = true;
        repository.OfflineAfterUpload = true;

        var error = await Assert.ThrowsAsync<IOException>(() => copy.SaveAsync(repository, "Copy", "Operator", Now));

        Assert.Contains("may or may not", error.Message);
        Assert.Contains("Refresh", error.Message);
    }

    private static Nest CodedNest()
    {
        var nest = TestNests.TwoSquares();
        nest.Name = "N26-0001";
        nest.DateCreated = new DateTime(2026, 1, 2);
        nest.MadeBy = "Someone else";
        nest.Plates[0].Quantity = 2;
        nest.Plates[0].StockItemCodes = new[] { "S-0001", "S-0002" };
        return nest;
    }

    private sealed class MemoryRepository : INestRepository
    {
        private bool offline;

        public Dictionary<Guid, NestRecord> Records { get; } = new();
        public Dictionary<Guid, byte[]> Files { get; } = new();
        public bool LoseReply { get; set; }
        public Exception? UploadFailure { get; set; }
        public bool OfflineAfterUpload { get; set; }

        public NestRecord Add(Nest nest, NestStatus status)
        {
            nest.Status = status;
            var file = new Document { Nest = nest }.Serialize();
            var record = NestRecordFactory.FromNest(nest, Guid.NewGuid(), file.Length);
            record.Revision = 1;
            Records[record.Id] = record;
            Files[record.Id] = file;
            return record;
        }

        public Nest Read(Guid id) => new NestReader(new MemoryStream(Files[id])).Read();

        public Task<NestRecord?> GetMetadataAsync(Guid id, CancellationToken cancellationToken = default) =>
            offline
                ? throw new HttpRequestException("offline")
                : Task.FromResult(Records.GetValueOrDefault(id));

        public Task<byte[]?> GetFileAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(Files.GetValueOrDefault(id));

        public Task<byte[]?> GetRevisionFileAsync(Guid id, int revisionNumber, CancellationToken cancellationToken = default) =>
            GetFileAsync(id, cancellationToken);

        public Task<NestRecord> UploadAsync(byte[] nestFile, NestRecord record, CancellationToken cancellationToken = default)
        {
            if (UploadFailure != null)
                throw UploadFailure;
            record.Revision = 1;
            Records.Add(record.Id, record);
            Files.Add(record.Id, nestFile);
            offline = OfflineAfterUpload;
            return LoseReply ? throw new HttpRequestException("connection reset") : Task.FromResult(record);
        }

        public Task<IReadOnlyList<NestRecord>> ListAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NestPage> QueryAsync(NestQuery query, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NestRecord> UpdateFileAsync(Guid id, byte[] nestFile, NestRecord record, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NestRecord> UpdateMetadataAsync(Guid id, NestRecord record, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task DeleteAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
