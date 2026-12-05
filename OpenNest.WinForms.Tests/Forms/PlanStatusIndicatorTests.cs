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
/// The status bar's plan label and the Plates list tag follow Plan Cutting's stamp: ready after
/// Apply, out of date after a recorded move, ready again after Undo.
/// </summary>
public class PlanStatusIndicatorTests
{
    [Fact]
    public void StatusBarLabel_FollowsAppliedMovedAndUndone() => RunSta(() =>
    {
        using var form = new EditNestForm(PlannedNest());
        form.PlateView.SetOverlapAutoCheck(null);
        var plan = MainStatusBar.CreatePlanLabel();
        using var labels = new Labels();
        var bar = labels.Bar(plan);
        Assert.False(plan.Available);

        bar.Bind(form);
        Assert.True(plan.Available);
        Assert.Equal("Plan: ready", plan.Text);
        Assert.Equal(Color.DarkGreen, plan.ForeColor);

        form.RecordChange("Move", () => form.PlateView.Plate.Parts[0].Offset(1, 0));
        Assert.Equal("Plan: out of date", plan.Text);
        Assert.Equal(Color.DarkRed, plan.ForeColor);
        Assert.Contains("Run Plan Cutting again", plan.ToolTipText);

        form.Undo();
        Assert.Equal("Plan: ready", plan.Text);

        form.Redo();
        Assert.Equal("Plan: out of date", plan.Text);

        bar.Unbind();
        bar.UpdatePlan();
        Assert.False(plan.Available);
    });

    [Fact]
    public void StatusBarLabel_ShowsNoneForAnUnplannedPlate() => RunSta(() =>
    {
        using var form = new EditNestForm(Nest(plan: false));
        form.PlateView.SetOverlapAutoCheck(null);
        var plan = MainStatusBar.CreatePlanLabel();
        using var labels = new Labels();

        labels.Bar(plan).Bind(form);

        Assert.Equal("Plan: none", plan.Text);
        Assert.Equal("Plan Cutting has not been applied to this plate.", plan.ToolTipText);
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
        var plan = MainStatusBar.CreatePlanLabel();
        using var labels = new Labels();
        labels.Bar(plan).Bind(form);
        var plates = Assert.IsType<PlateListBox>(Assert.Single(form.Controls.Find("platesListView", true)));

        form.RemoveLeadIns_Click(form, EventArgs.Empty);
        Assert.Null(form.PlateView.Plate.CuttingPlan);
        Assert.Equal("Plan: none", plan.Text);
        Assert.Equal("", plates.GetPlanBadge(0));

        form.Undo();
        Assert.Equal("Plan: ready", plan.Text);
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

    /// <summary>Throwaway labels for the bar's other fields.</summary>
    private sealed class Labels : IDisposable
    {
        private readonly List<ToolStripStatusLabel> all = [];

        public MainStatusBar Bar(ToolStripStatusLabel plan) =>
            new(New(), New(), New(), New(), New(), New(), plan: plan);

        private ToolStripStatusLabel New()
        {
            var label = new ToolStripStatusLabel();
            all.Add(label);
            return label;
        }

        public void Dispose() => all.ForEach(label => label.Dispose());
    }

    private static void RunSta(System.Action testBody) =>
        StaTestThread.Run(testBody, TimeSpan.FromSeconds(60), "The plan status STA test did not complete.");
}
