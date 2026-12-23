using System.Runtime.CompilerServices;

using OpenNest.Mcp;
using OpenNest.Mcp.Tools;

namespace OpenNest.FrontEnd.Tests;

[Collection("FrontEndRegistry")]
public class McpRepeatReservationLifecycleTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "opennest-mcp-reservations-" + Guid.NewGuid());

    public McpRepeatReservationLifecycleTests() => Directory.CreateDirectory(directory);
    public void Dispose() => Directory.Delete(directory, true);

    private static NestSession Session(int plateCount = 2)
    {
        var session = new NestSession { Nest = new Nest("reservations") };
        var input = new InputTools(session);
        input.CreateDrawing("A", "rectangle", 2, 2);
        input.CreateDrawing("B", "rectangle", 2, 2);
        var setup = new SetupTools(session);
        for (var i = 0; i < plateCount; i++)
            setup.CreatePlate(3, 3, partSpacing: 0.25);
        return session;
    }

    private static string Repeat(NestSession session, int index = 0, string name = "A", int quantity = 2) =>
        new NestingTools(session).AutoNestJob(index, McpItems.Of((name, quantity)), "Rectangles", noNewPlates: true);

    private static int Index(NestSession session, Plate plate) =>
        session.AllPlates().FindIndex(p => ReferenceEquals(p, plate));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClearingOwnerAllowsCompleteRenestWithoutCreatingOrDeletingSheets(bool noNew)
    {
        var session = Session();
        var original = session.AllPlates().ToArray();
        var tools = new NestingTools(session);
        var first = tools.AutoNestJob(0, McpItems.Of(("A", 2)), "Rectangles", noNewPlates: noNew,
            sheets: noNew ? null : [new SheetStockInput { Width = 3, Length = 3, Quantity = 2 }]);
        Assert.Contains("2 sheet(s) placed in 1 layout(s)", first);
        Assert.Equal(2, original[0].Quantity);
        Assert.Empty(original[1].Parts);
        Assert.Contains("removed 1 parts", new SetupTools(session).ClearPlate(0));
        Assert.Equal(0, session.GetDrawing("A").Quantity.Nested);

        Assert.Contains("2 sheet(s) placed in 1 layout(s)", Repeat(session));
        Assert.Equal(original, session.AllPlates());
        Assert.Single(original[0].Parts);
        Assert.Equal(2, original[0].Quantity);
        Assert.Empty(original[1].Parts);
        Assert.Equal(2, session.GetDrawing("A").Quantity.Nested);
    }

    [Fact]
    public void LoweringARepeatedLayoutsQuantityFreesTheSheetsItNoLongerUses()
    {
        var session = Session(3);
        Assert.Contains("3 sheet(s) placed in 1 layout(s)", Repeat(session, quantity: 3));

        new SetupTools(session).UpdatePlate(0, quantity: 2);

        Assert.False(session.TryGetUnconsumedPlate(1, out _, out _));
        Assert.True(session.TryGetUnconsumedPlate(2, out _, out _));
        Assert.Contains("Parts placed: 1", new NestingTools(session).AutoNestPlate(2, McpItems.Of(("B", 1)), "Rectangles"));
        new SetupTools(session).UpdatePlate(0, quantity: 1);
        Assert.True(session.TryGetUnconsumedPlate(1, out _, out _));
    }

    [Fact]
    public void ClearingPlaceholderDoesNotReleasePopulatedOwnersPhysicalStock()
    {
        var session = Session(3);
        Assert.Contains("2 sheet(s) placed in 1 layout(s)", Repeat(session));
        var owner = session.GetPlate(0);
        var part = Assert.Single(owner.Parts);
        var setup = new SetupTools(session);
        Assert.Contains("removed 0 parts", setup.ClearPlate(1));
        var tools = new NestingTools(session);
        // Every tool that places parts or takes stock refuses the consumed entry in the same words.
        const string consumed = "Error: this empty entry was consumed by a repeated layout; select or create an "
            + "unused stock plate. Nothing committed.";
        Assert.Equal(consumed, Repeat(session, 1, "B", 1));
        Assert.Equal(consumed, tools.FillPlate(1, "B", 1));
        Assert.Equal(consumed, tools.FillPlate(1, "B", 1, area: new FillAreaInput { Width = 3, Length = 3 }));
        Assert.Equal(consumed, tools.FillPlate(1, "B", 1, remnants: true));
        Assert.Equal(consumed, tools.PackPlate(1, McpItems.Of(("B", 1))));
        Assert.Equal(consumed, tools.AutoNestPlate(1, McpItems.Of(("B", 1)), allowInvalid: true));
        Assert.False(session.TryGetUnconsumedPlate(1, out var refused, out var refusal));
        Assert.Null(refused);
        Assert.Equal(consumed, refusal);
        // The entry is still a plate: tools that only read or clear it find it.
        Assert.True(session.TryGetPlate(1, out var entry, out var none));
        Assert.Same(session.GetPlate(1), entry);
        Assert.Null(none);
        Assert.Contains("Nothing committed", Repeat(session, 2, "B"));
        Assert.Same(part, Assert.Single(owner.Parts));
        Assert.Equal(2, session.GetDrawing("A").Quantity.Nested);
        Assert.Equal(0, session.GetDrawing("B").Quantity.Nested);
        Assert.All(session.AllPlates().Skip(1), plate => Assert.Empty(plate.Parts));
    }

    [Fact]
    public void ClearingOneOwnerDoesNotFreeAnotherPopulatedLayoutsReservation()
    {
        var session = Session(5);
        Assert.Contains("Whole job complete", Repeat(session));
        Assert.Contains("Whole job complete", Repeat(session, 2, "B"));
        var otherOwner = session.GetPlate(2);
        var otherPart = Assert.Single(otherOwner.Parts);
        var otherPlaceholder = session.GetPlate(3);
        new SetupTools(session).ClearPlate(0);

        Assert.Contains("consumed", Repeat(session, 3, "B", 3));
        Assert.Contains("3 sheet(s) placed in 1 layout(s)", Repeat(session, quantity: 3));
        Assert.Same(otherPart, Assert.Single(otherOwner.Parts));
        Assert.Equal(2, otherOwner.Quantity);
        Assert.Empty(otherPlaceholder.Parts);
        Assert.Contains("consumed", new NestingTools(session).FillPlate(Index(session, otherPlaceholder), "A", 1));
        Assert.Equal(5, session.AllPlates().Count);
        Assert.Equal(3, session.GetDrawing("A").Quantity.Nested);
        Assert.Equal(2, session.GetDrawing("B").Quantity.Nested);
    }

    [Fact]
    public void DeletingPlaceholderDoesNotReleaseItsOwnersOtherCopiesOrAnotherOwner()
    {
        var session = Session(5);
        Assert.Contains("Whole job complete", Repeat(session, quantity: 3));
        Assert.Contains("Whole job complete", Repeat(session, 3, "B"));
        var original = session.AllPlates().ToArray();
        var setup = new SetupTools(session);
        Assert.Contains("occupied", setup.DeletePlate(0));
        Assert.Contains("Deleted plate 1", setup.DeletePlate(1));
        Assert.Equal(new[] { original[0], original[2], original[3], original[4] }, session.AllPlates());
        Assert.Contains("consumed", Repeat(session, 1, "A", 4));
        Assert.Contains("consumed", Repeat(session, 3, "B", 3));
        Assert.Equal(3, original[0].Quantity);
        Assert.Equal(2, original[3].Quantity);
        Assert.Single(original[0].Parts);
        Assert.Single(original[3].Parts);
    }

    [Fact]
    public void RemovingAnOwnerFromTheNestReleasesOnlyItsReservation()
    {
        var session = Session(4);
        Assert.Contains("Whole job complete", Repeat(session));
        Assert.Contains("Whole job complete", Repeat(session, 2, "B"));
        var removed = session.GetPlate(0);
        var freed = session.GetPlate(1);
        var otherOwner = session.GetPlate(2);
        var otherPlaceholder = session.GetPlate(3);
        // The nest's plates are publicly mutable: removed here without the delete tool.
        Assert.True(session.Nest.Plates.Remove(removed));

        Assert.Contains("consumed", Repeat(session, Index(session, otherPlaceholder), "B", 3));
        Assert.Contains("Parts added: 1", new NestingTools(session).FillPlate(Index(session, freed), "A", 1));
        Assert.Single(freed.Parts);
        Assert.Single(otherOwner.Parts);
        Assert.Equal(2, otherOwner.Quantity);
        Assert.Empty(otherPlaceholder.Parts);
        Assert.Equal(3, session.AllPlates().Count);
    }

    [Fact]
    public void DirectlyClearedThenDeletedOwnerReleasesCopiesWithoutCorruptingOtherOwner()
    {
        var session = Session(4);
        Assert.Contains("Whole job complete", Repeat(session));
        Assert.Contains("Whole job complete", Repeat(session, 2, "B"));
        var freed = session.GetPlate(1);
        var otherPlaceholder = session.GetPlate(3);
        session.GetPlate(0).Parts.Clear();
        Assert.Contains("Deleted plate 0", new SetupTools(session).DeletePlate(0));
        Assert.Contains("consumed", Repeat(session, Index(session, otherPlaceholder), "B", 3));
        Assert.Contains("1 sheet(s) placed in 1 layout(s)", Repeat(session, Index(session, freed), quantity: 1));
        Assert.Single(freed.Parts);
        Assert.Empty(otherPlaceholder.Parts);
    }

    [Fact]
    public async Task LoadingReplacementReplacesTheWholeSessionAndReleasesItsReservations()
    {
        var session = Session(4);
        Assert.Contains("Whole job complete", Repeat(session));
        Assert.Contains("Whole job complete", Repeat(session, 2, "B"));
        var owner = session.GetPlate(0);
        var placeholder = session.GetPlate(1);
        var path = ReplacementFile();

        var loaded = await new InputTools(session).LoadNest(path);

        Assert.Contains("Loaded nest", loaded);
        Assert.Contains("2 drawing(s) and 4 plate(s)", loaded);
        // Only the file's nest is in the session: no created plate or drawing outlives the load.
        var only = Assert.Single(session.AllPlates());
        Assert.NotSame(owner, only);
        Assert.Null(session.GetDrawing("A"));
        Assert.Equal("LoadedOnly", Assert.Single(session.AllDrawings()).Name);
        // The replaced nest's reservations went with it: its placeholder is ordinary empty stock again.
        session.Nest.Plates.Add(placeholder);
        Assert.Contains("Parts added: 1", new NestingTools(session).FillPlate(Index(session, placeholder), "LoadedOnly", 1));
        Assert.Single(placeholder.Parts);
        Assert.Single(owner.Parts);
    }

    private string ReplacementFile()
    {
        var replacement = Session(1);
        replacement.Nest.Drawings.Clear();
        new InputTools(replacement).CreateDrawing("LoadedOnly", "rectangle", 2, 2);
        Assert.Contains("Whole job complete", Repeat(replacement, name: "LoadedOnly", quantity: 1));
        var path = Path.Combine(directory, "replacement.nest");
        Assert.Contains("Saved nest", new InputTools(replacement).SaveNest(path));
        return path;
    }

    [Fact]
    public void RemovingPlaceholderFromTheNestDoesNotReleaseOwnersRemainingReservation()
    {
        var session = Session(3);
        Assert.Contains("Whole job complete", Repeat(session, quantity: 3));
        var owner = session.GetPlate(0);
        var remaining = session.GetPlate(2);
        var removed = RemovePlaceholder(session);
        Assert.Contains("consumed", Repeat(session, Index(session, remaining), "B", 1));
        Assert.Single(owner.Parts);
        Assert.Equal(3, owner.Quantity);
        Assert.Empty(remaining.Parts);
        AssertCollected(removed);
        GC.KeepAlive(session);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RemovePlaceholder(NestSession session)
    {
        var placeholder = session.GetPlate(1);
        Assert.True(session.Nest.Plates.Remove(placeholder));
        return new WeakReference(placeholder);
    }

    [Fact]
    public void DeletedPlaceholderReferencesAreNotRetainedWhileSiblingReservationStaysBlocked()
    {
        var session = Session(3);
        Assert.Contains("Whole job complete", Repeat(session, quantity: 3));
        var deleted = DeletePlaceholder(session);
        Assert.Contains("consumed", Repeat(session, 1, "B", 1));
        AssertCollected(deleted);
        GC.KeepAlive(session);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference DeletePlaceholder(NestSession session)
    {
        var placeholder = session.GetPlate(1);
        Assert.Contains("Deleted plate 1", new SetupTools(session).DeletePlate(1));
        return new WeakReference(placeholder);
    }

    [Fact]
    public void RepeatedLoadedNestReplacementDoesNotRetainOldOwnersOrPlaceholders()
    {
        var session = new NestSession();
        var path = ReplacementFile();
        var oldPlates = ReplaceLoadedReservations(session, path);
        Assert.All(oldPlates, AssertCollected);
        GC.KeepAlive(session);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<WeakReference> ReplaceLoadedReservations(NestSession session, string path)
    {
        var oldPlates = new List<WeakReference>();
        for (var i = 0; i < 8; i++)
        {
            session.Nest = Session().Nest;
            Assert.Contains("Whole job complete", Repeat(session));
            oldPlates.AddRange(session.AllPlates().Select(p => new WeakReference(p)));
            // A file is read before load_nest returns, so nothing is left running to hold a plate.
            Assert.Contains("Loaded nest", new InputTools(session).LoadNest(path).GetAwaiter().GetResult());
        }
        return oldPlates;
    }

    private static void AssertCollected(WeakReference reference)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(reference.IsAlive, "Session retained a plate outside its live reservation ownership.");
    }
}
