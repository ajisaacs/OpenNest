using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.IO;

namespace OpenNest.Desktop.Tests;

/// <summary>Reading library drawings for Print Labels. Made-up data only.</summary>
public class LibraryLabelExportTests
{
    private static readonly MaterialConfig Steel = new() { Name = "Steel", Grade = "A36", Density = 0.2836 };

    [Fact]
    public async Task LoadAsync_ReadsEachRevisionInOrderAndKeepsTheProblems()
    {
        var library = new FakeLibrary();
        var first = library.Add(Record("SYN-PLATE", 0.25), DrawingPackage.Write(new Drawing("old name", PlateExportTests.Square(4)), Units.Inches));
        var gone = Record("SYN-GONE", 0.25);
        var broken = library.Add(Record("SYN-BROKEN", 0.25), [1, 2, 3]);
        var done = new List<int>();

        var sources = await LibraryLabelExport.LoadAsync(library, [first, gone, broken], [],
            new SynchronousProgress(done.Add));

        Assert.Equal(["SYN-PLATE", "SYN-GONE", "SYN-BROKEN"], sources.Select(source => source.Record.Name));
        var item = sources[0].Item;
        Assert.NotNull(item);
        // The library's name wins over the one inside the package.
        Assert.Equal("SYN-PLATE", item.Drawing.Name);
        Assert.Equal(1, item.Quantity);
        Assert.Equal("Acme", item.Customer);
        Assert.Null(sources[1].Item);
        Assert.Contains("no longer on the server", sources[1].Problem);
        Assert.Null(sources[2].Item);
        Assert.Contains("unreadable", sources[2].Problem);
        Assert.Equal([1, 2, 3], done);
    }

    [Fact]
    public void ToItem_NamesTheThicknessAndFindsTheDensity()
    {
        var item = LibraryLabelExport.ToItem(Record("SYN-PLATE", 0.1345), new Drawing("SYN-PLATE", PlateExportTests.Square(4)),
            Units.Inches, [], [Steel]);

        Assert.Equal("10 ga (0.1345\") Steel A36", item.Material);
        Assert.Equal(0.1345, item.Thickness);
        Assert.Equal(0.2836, item.Density);
    }

    [Fact]
    public void ToItem_WeighsInTheDrawingsOwnUnits()
    {
        // A record kept in inches whose package geometry is in millimeters.
        var item = LibraryLabelExport.ToItem(Record("SYN-PLATE", 0.25), new Drawing("SYN-PLATE", PlateExportTests.Square(100)),
            Units.Millimeters, [], [Steel]);

        Assert.Equal(Units.Millimeters, item.Units);
        Assert.Equal(6.35, item.Thickness, 9);
        Assert.Contains("0.25\"", item.Material);
    }

    private static DrawingLibraryRecord Record(string name, double thickness) => new()
    {
        Id = Guid.NewGuid(),
        Revision = 1,
        Name = name,
        Customer = "Acme",
        MaterialName = "Steel",
        MaterialGrade = "A36",
        Thickness = thickness,
        Units = Units.Inches,
    };

    private sealed class SynchronousProgress(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }

    private sealed class FakeLibrary : IDrawingLibrary
    {
        private readonly Dictionary<(Guid, int), byte[]> packages = new();

        public DrawingLibraryRecord Add(DrawingLibraryRecord record, byte[] package)
        {
            packages[(record.Id, record.Revision)] = package;
            return record;
        }

        public Task<DrawingLibraryPage> QueryAsync(DrawingLibraryQuery query, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<byte[]?> GetRevisionPackageAsync(Guid id, int revision, CancellationToken cancellationToken = default) =>
            Task.FromResult(packages.TryGetValue((id, revision), out var package) ? package : null);
    }
}

/// <summary>The Drawing Library's label queue. Made-up data only.</summary>
public class LibraryLabelQueueTests
{
    [Fact]
    public void AddKeepsOrderAndQuantitiesAndTakesTheNewerRevision()
    {
        var queue = new LibraryLabelQueue();
        var changes = 0;
        queue.Changed += (_, _) => changes++;
        var first = new DrawingLibraryRecord { Id = Guid.NewGuid(), Revision = 1, Name = "SYN-1" };
        var second = new DrawingLibraryRecord { Id = Guid.NewGuid(), Revision = 1, Name = "SYN-2" };

        Assert.Equal(2, queue.Add([first, second]));
        queue.SetQuantities([(first.Id, 12)]);
        var newer = new DrawingLibraryRecord { Id = first.Id, Revision = 2, Name = "SYN-1" };
        Assert.Equal(0, queue.Add([newer], 5));

        Assert.Equal(["SYN-1", "SYN-2"], queue.Entries.Select(entry => entry.Record.Name));
        Assert.Equal((2, 12L), (queue.Entries[0].Record.Revision, queue.Entries[0].Quantity));
        Assert.Equal(1L, queue.Entries[1].Quantity);

        queue.Remove([first.Id]);
        Assert.Equal("SYN-2", Assert.Single(queue.Entries).Record.Name);
        queue.Clear();
        Assert.Equal(0, queue.Count);
        Assert.Equal(5, changes);
    }
}
