using System.Drawing;
using System.Windows.Forms;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Controls;
using OpenNest.Engine.CuttingPlanning;
using OpenNest.Forms;
using OpenNest.Geometry;
using OpenNest.Shapes;

namespace OpenNest.WinForms.Tests.Forms;

/// <summary>
/// The Progress panel's plan and post steps and the Plates list tag follow Plan Cutting's stamp
/// and the post stamp: done after Apply or a post, out of date after a recorded move, done again
/// after Undo.
/// </summary>
public class PlanStatusIndicatorTests
{
    [Fact]
    public void ProgressPanel_PlanStep_FollowsAppliedMovedAndUndone() => RunSta(() =>
    {
        using var form = new EditNestForm(PlannedNest());
        form.PlateView.SetOverlapAutoCheck(null);
        Assert.Same(form.ProgressPanel, Assert.Single(form.Controls.Find("progressPanel", true)));

        var plan = PlanStep(form);
        Assert.True(plan.IsComplete);
        Assert.Equal(100, plan.Percent);

        form.RecordChange("Move", () => form.PlateView.Plate.Parts[0].Offset(1, 0));
        plan = PlanStep(form);
        Assert.Equal(0, plan.Percent);
        Assert.True(plan.NeedsAttention);
        Assert.Contains("out of date: run Plan Cutting again", plan.ToolTip);

        form.Undo();
        Assert.True(PlanStep(form).IsComplete);

        form.Redo();
        Assert.True(PlanStep(form).NeedsAttention);
    });

    [Fact]
    public void ProgressPanel_PlanStep_IsEmptyForAnUnplannedPlate() => RunSta(() =>
    {
        using var form = new EditNestForm(Nest(plan: false));
        form.PlateView.SetOverlapAutoCheck(null);

        var plan = PlanStep(form);
        Assert.Equal((0, 1), (plan.Done, plan.Total));
        Assert.False(plan.NeedsAttention);
    });

    [Fact]
    public void ProgressPanel_PostStep_FollowsAPostAndALaterMove() => RunSta(() =>
    {
        using var form = new EditNestForm(PlannedNest());
        form.PlateView.SetOverlapAutoCheck(null);

        Assert.False(form.HasUnsavedChanges);
        Assert.True(OpenNest.Desktop.NestWorkflow.MarkPosted(form.Nest));
        form.NotePosted();
        Assert.True(Step(form, OpenNest.Desktop.NestWorkflowStepKind.Post).IsComplete);
        Assert.True(form.HasUnsavedChanges);
        Assert.EndsWith(" *", form.Text);

        form.RecordChange("Move", () => form.PlateView.Plate.Parts[0].Offset(1, 0));
        Assert.True(Step(form, OpenNest.Desktop.NestWorkflowStepKind.Post).NeedsAttention);

        form.Undo();
        Assert.True(Step(form, OpenNest.Desktop.NestWorkflowStepKind.Post).IsComplete);
    });

    [Fact]
    public void PlateList_TagsPlannedPlates_AndTheirTooltipsSaySo() => RunSta(() =>
    {
        using var form = new EditNestForm(PlannedNest());
        form.PlateView.SetOverlapAutoCheck(null);
        var plates = Assert.IsType<PlateListBox>(Assert.Single(form.Controls.Find("platesListView", true)));

        Assert.Equal("Planned", plates.GetPlanBadge(0));
        Assert.StartsWith("Plan: ready.", plates.GetToolTipText(0));
        Assert.Equal("", plates.GetPlanBadge(plates.Items.Count - 1));

        form.RecordChange("Move", () => form.PlateView.Plate.Parts[0].Offset(1, 0));
        Assert.Equal("Out of date", plates.GetPlanBadge(0));
        Assert.StartsWith("Plan: out of date.", plates.GetToolTipText(0));
    });

    [Fact]
    public void RemoveLeadIns_ClearsThePlan_AndUndoBringsItBack() => RunSta(() =>
    {
        using var form = new EditNestForm(PlannedNest());
        form.PlateView.SetOverlapAutoCheck(null);
        var plates = Assert.IsType<PlateListBox>(Assert.Single(form.Controls.Find("platesListView", true)));

        form.RemoveLeadIns_Click(form, EventArgs.Empty);
        Assert.Null(form.PlateView.Plate.CuttingPlan);
        Assert.Equal(0, PlanStep(form).Done);
        Assert.Equal("", plates.GetPlanBadge(0));

        form.Undo();
        Assert.True(PlanStep(form).IsComplete);
        Assert.Equal("Planned", plates.GetPlanBadge(0));
    });

    private static Nest PlannedNest() => Nest(plan: true);

    private static Nest Nest(bool plan)
    {
        var nest = new Nest("plan status");
        var drawing = new RectangleShape { Name = "SYN", Length = 10, Width = 5 }.GetDrawing();
        nest.Drawings.Add(drawing);
        var plate = nest.CreatePlate();
        plate.Size = new OpenNest.Geometry.Size(60, 120);
        for (var i = 0; i < 2; i++)
        {
            var part = new Part(drawing);
            part.Offset(new Vector(5 + 20 * i, 5));
            plate.Parts.Add(part);
        }
        if (plan)
        {
            var proposal = CuttingPlanBatch.Capture([plate], Parameters(), preservePartOrder: false).Plan();
            Assert.Equal(CuttingCommitStatus.Applied, proposal.Apply().Status);
        }
        return nest;
    }

    private static CuttingParameters Parameters() => new()
    {
        ExternalLeadIn = new LineLeadIn { Length = 0.3, ApproachAngle = 45 },
        InternalLeadIn = new LineLeadIn { Length = 0.3, ApproachAngle = 45 },
        ExternalLeadOut = new NoLeadOut(),
        InternalLeadOut = new NoLeadOut(),
        PierceClearance = 0.05,
    };

    private static OpenNest.Desktop.NestWorkflowStep PlanStep(EditNestForm form) =>
        Step(form, OpenNest.Desktop.NestWorkflowStepKind.Plan);

    /// <summary>The panel's step after its pending refresh, which a test has no message loop to run.</summary>
    private static OpenNest.Desktop.NestWorkflowStep Step(EditNestForm form, OpenNest.Desktop.NestWorkflowStepKind kind)
    {
        form.ProgressPanel.RefreshNow();
        return form.ProgressPanel.Steps.Single(step => step.Kind == kind);
    }

    private static void RunSta(System.Action testBody) =>
        StaTestThread.Run(testBody, TimeSpan.FromSeconds(60), "The plan status STA test did not complete.");
}
