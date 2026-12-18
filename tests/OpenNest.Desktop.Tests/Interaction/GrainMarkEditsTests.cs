using OpenNest.Desktop.Interaction;
using OpenNest.Geometry;
using OpenNest.Undo;

namespace OpenNest.Desktop.Tests.Interaction;

/// <summary>
/// Placing and removing grain marks by hand: each is one undo step under its label, and a mark
/// off the sheet, where it would never be etched, is refused.
/// </summary>
public class GrainMarkEditsTests
{
    private static NestUndoRecorder Open(out Plate plate)
    {
        var document = new Document { Nest = TestNests.OneSquare() };
        var recorder = new NestUndoRecorder(document);
        recorder.Reset();
        plate = document.Nest.Plates[0];
        return recorder;
    }

    [Fact]
    public void Add_PlacesTheMarkAsOneUndoableStep()
    {
        var recorder = Open(out var plate);
        var count = plate.GrainMarkSpots.Count;

        Assert.True(GrainMarkEdits.Add(plate, new Vector(5, 5), label => recorder.BeginChange(label)));

        Assert.Equal(new Vector(5, 5), plate.GrainMarkSpots[^1]);
        Assert.Equal("Undo " + GrainMarkEdits.AddLabel, recorder.UndoText);
        Assert.False(recorder.HasUnrecordedChange);
        recorder.Undo();
        Assert.Equal(count, recorder.Document.Nest.Plates[0].GrainMarkSpots.Count);
    }

    [Fact]
    public void Remove_TakesTheMarkOffAsOneUndoableStep()
    {
        var recorder = Open(out var plate);
        GrainMarkEdits.Add(plate, new Vector(5, 5), label => recorder.BeginChange(label));
        GrainMarkEdits.Add(plate, new Vector(6, 6), label => recorder.BeginChange(label));

        GrainMarkEdits.Remove(plate, 0, label => recorder.BeginChange(label));

        Assert.Equal(new Vector(6, 6), Assert.Single(plate.GrainMarkSpots));
        Assert.Equal("Undo " + GrainMarkEdits.RemoveLabel, recorder.UndoText);
        recorder.Undo();
        Assert.Equal(2, recorder.Document.Nest.Plates[0].GrainMarkSpots.Count);
    }

    [Fact]
    public void Add_OffTheSheet_ChangesNothing()
    {
        var recorder = Open(out var plate);
        var sheet = plate.BoundingBox(includeParts: false);

        Assert.False(GrainMarkEdits.Add(plate, new Vector(sheet.Right + 1, sheet.Bottom + 1), label => recorder.BeginChange(label)));

        Assert.Empty(plate.GrainMarkSpots);
        Assert.False(recorder.CanUndo);
    }

    [Fact]
    public void UnrecordedPlacedMark_IsCaughtByTheFingerprint()
    {
        var recorder = Open(out var plate);

        plate.GrainMarkSpots.Add(new Vector(5, 5));

        Assert.True(recorder.HasUnrecordedChange);
    }
}
