using OpenNest.CNC.CuttingPlanning;
using OpenNest.Undo;

namespace OpenNest.Desktop.Tests;

public class NestWorkflowTests
{
    private static NestWorkflowStep Step(Nest nest, NestWorkflowStepKind kind) =>
        NestWorkflow.Of(nest).Single(step => step.Kind == kind);

    [Fact]
    public void Steps_ComeInWorkflowOrder()
    {
        var kinds = NestWorkflow.Of(TestNests.OneSquare()).Select(step => step.Kind);

        Assert.Equal(
            [NestWorkflowStepKind.Nest, NestWorkflowStepKind.Plan, NestWorkflowStepKind.Post],
            kinds);
    }

    [Fact]
    public void Nesting_CountsRequiredParts_AndIgnoresExtras()
    {
        var nest = new Nest { Name = "nesting" };
        var drawing = TestNests.OneSquare().Drawings.Single();
        drawing.Quantity.Required = 4;
        nest.Drawings.Add(drawing);
        var plate = nest.CreatePlate();
        plate.Parts.Add(new Part(drawing));

        var step = Step(nest, NestWorkflowStepKind.Nest);
        Assert.Equal((1, 4, 25), (step.Done, step.Total, step.Percent));
        Assert.Contains("1 drawing is short", step.ToolTip);

        drawing.Quantity.Required = 1;
        plate.Parts.Add(new Part(drawing));
        step = Step(nest, NestWorkflowStepKind.Nest);
        Assert.Equal((1, 1, 100), (step.Done, step.Total, step.Percent));
        Assert.True(step.IsComplete);
    }

    [Fact]
    public void Posting_CountsPlatesUntilTheirLayoutChanges()
    {
        var nest = TestNests.OneSquare();
        Assert.Equal(0, Step(nest, NestWorkflowStepKind.Post).Percent);

        NestWorkflow.MarkPosted(nest);
        var posted = Step(nest, NestWorkflowStepKind.Post);
        Assert.True(posted.IsComplete);
        Assert.False(posted.NeedsAttention);

        nest.Plates[0].Parts[0].Offset(1, 0);
        var changed = Step(nest, NestWorkflowStepKind.Post);
        Assert.Equal(0, changed.Done);
        Assert.True(changed.NeedsAttention);
        Assert.Contains("changed since posting", changed.ToolTip);
    }

    [Fact]
    public void EmptyPlates_AreNotCounted()
    {
        var nest = TestNests.OneSquare();
        nest.Plates.Add(new Plate(new Geometry.Size(48, 96)));
        NestWorkflow.MarkPosted(nest);

        Assert.Equal(1, Step(nest, NestWorkflowStepKind.Post).Total);
        Assert.Null(nest.Plates[1].PostedLayout);
    }

    [Fact]
    public void Posting_MarksTheNestUnsavedWithoutAnUndoStep_UntilItIsSaved()
    {
        var document = new Document { Nest = TestNests.OneSquare() };
        var recorder = new NestUndoRecorder(document);
        recorder.Reset();

        Assert.True(NestWorkflow.MarkPosted(document.Nest));
        recorder.MarkChangedOutsideHistory();

        Assert.True(recorder.HasUnsavedChanges);
        Assert.False(recorder.CanUndo);

        recorder.MarkSaved();
        Assert.False(recorder.HasUnsavedChanges);

        // Posting the same layouts again changes no stamp, so there is nothing to save.
        Assert.False(NestWorkflow.MarkPosted(document.Nest));
    }

    [Fact]
    public void Undo_KeepsAPostedLayoutPosted()
    {
        var document = new Document { Nest = TestNests.OneSquare() };
        var recorder = new NestUndoRecorder(document);
        recorder.Reset();
        recorder.RecordChange("Move", () => document.Nest.Plates[0].Parts[0].Offset(5, 0));
        recorder.Undo();

        // Posted at the original layout, after the history copy was taken.
        NestWorkflow.MarkPosted(document.Nest);
        recorder.Redo();
        Assert.False(document.Nest.Plates[0].IsPosted);

        recorder.Undo();
        Assert.True(document.Nest.Plates[0].IsPosted);
    }

    /// <summary>
    /// A library revision leaves the layout fingerprint alone, so the posted state must follow the
    /// revision through the history: each one is posted only if its own outline was.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UndoAndRedoOfALibraryUpdate_KeepEachRevisionsOwnPostedState(bool repost)
    {
        var id = Guid.NewGuid();
        DrawingLibraryLink Link(int revision) => new("http://library.test:8090", id, revision, CutType.Laser, 0.125,
            "Mild Steel", "A36", Units.Inches, "", "");
        var document = new Document { Nest = TestNests.OneSquare() };
        document.Nest.Drawings.Single().Library = Link(1);
        var recorder = new NestUndoRecorder(document);
        recorder.Reset();
        NestWorkflow.MarkPosted(document.Nest);

        recorder.RecordChange("Update Drawings", () =>
        {
            var plate = document.Nest.Plates[0];
            document.Nest.Drawings.Single().Library = Link(2);
            plate.PostedLayout = CuttingPlanStamp.Supersede(plate.PostedLayout);
        });
        Assert.False(document.Nest.Plates[0].IsPosted);

        recorder.Undo();
        Assert.True(document.Nest.Plates[0].IsPosted);
        recorder.Redo();
        Assert.False(document.Nest.Plates[0].IsPosted);

        if (!repost)
            return;
        // The new revision is posted; its stamp says nothing about the old one's NC file.
        NestWorkflow.MarkPosted(document.Nest);
        recorder.Undo();
        Assert.False(document.Nest.Plates[0].IsPosted);
    }
}
