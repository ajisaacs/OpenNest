using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Data;
using OpenNest.Diagnostics;
using OpenNest.Engine.CuttingPlanning;
using OpenNest.Geometry;
using OpenNest.IO;
using OpenNest.Posts.Cincinnati;

namespace OpenNest.Tests.CuttingPlanning;

/// <summary>
/// The help's "Your first nest" layout: the four sample parts Auto Nest interlocked on a 60 x 120
/// sheet over a 2 inch support grid. Plan Cutting must give it a plan that applies without warnings:
/// rapids into round holes (cut as sub-programs) that no route keeps clear raise the head at the
/// hole's call, and the 5 x 5 gussets the grid cannot hold are held by their tabs, however they
/// are turned. With a material set, the machine's arc lead-ins for that thickness stay off the
/// support tabs.
/// </summary>
public class TutorialNestPlanningTests
{
    // The tutorial's cutting settings: line leads, and new settings' support tabs.
    private const string Settings = """
        {"kerf":0.01,
         "externalLeadIn":{"type":"Line","length":0.15,"approachAngle":60},
         "externalLeadOut":{"type":"Line","length":0.1,"approachAngle":60},
         "internalLeadIn":{"type":"Line","length":0.15,"approachAngle":60},
         "internalLeadOut":{"type":"None"},
         "tabConfig":{"type":"Normal","size":0.25},
         "pierceClearance":0.0625,"pierceDiameter":0.06,
         "roundLeadInAngles":true,"leadInAngleIncrement":5}
        """;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FirstNest_PlansReady(bool supportTabs)
    {
        var nest = ReadFirstNest();
        var parameters = CuttingParametersSerializer.Deserialize(Settings);
        parameters.SupportTabs = supportTabs;
        AssertPlansReady(nest, parameters, holeLeadOuts: false);
    }

    // The CL-980's Mild Steel A36 settings, which the help's heat-map pictures plan with: arc
    // lead-ins tangent to the cut, which on a straight edge or a round perimeter reach back over
    // the support tab behind the entry, and a square lead-out.
    [Theory]
    [InlineData(0.135, 0.01, 0.09375, 0.09375)]
    [InlineData(0.1875, 0.012, 0.125, 0.125)]
    [InlineData(0.25, 0.012, 0.125, 0.125)]
    public void FirstNest_InA36_PlansReady(double thickness, double kerf, double radius, double leadOut)
    {
        var nest = ReadFirstNest();
        nest.Material = new Material("Mild Steel", "A36", 0.2836);
        nest.Thickness = thickness;
        var machine = new MachineConfig
        {
            Name = "CL-980",
            Materials =
            {
                new MaterialConfig
                {
                    Name = "Mild Steel",
                    Grade = "A36",
                    Thicknesses =
                    {
                        new ThicknessConfig
                        {
                            Value = thickness,
                            Kerf = kerf,
                            LeadIn = new LeadConfig { Type = "Arc", Length = 2 * radius, Angle = 90, Radius = radius },
                            LeadOut = new LeadConfig { Type = "Line", Length = leadOut, Angle = 90 },
                        },
                    },
                },
            },
        };
        var parameters = CuttingParametersSerializer.Deserialize(Settings);
        parameters.SupportTabs = true;
        Assert.True(MachineCuttingDefaults.ApplyTo(parameters, machine, nest));
        Assert.IsType<ArcLeadIn>(parameters.ExternalLeadIn);

        AssertPlansReady(nest, parameters, holeLeadOuts: true);
    }

    private static Nest ReadFirstNest() => new NestReader(Path.Combine(PlanningCharacterizationTests.RepositoryRoot(),
        "test-data", "help-tutorial", "first-nest.nest")).Read();

    // holeLeadOuts: the holes have lead-outs, which end in their slugs, so the rapid out of each is
    // a designed raise, marked at emission and not counted in HeadRaises.
    private static void AssertPlansReady(Nest nest, CuttingParameters parameters, bool holeLeadOuts)
    {
        var plate = nest.Plates[0];
        Assert.NotNull(plate.SupportBed);

        var proposal = CuttingPlanBatch.Capture([plate], parameters, preservePartOrder: false).Plan();

        Assert.True(proposal.CanApply, string.Join("\n", proposal.Describe("in")));
        var result = proposal.Plates[0].Result;
        Assert.False(result.IsSafestRouteFallback);
        Assert.All(result.Findings, f => Assert.Contains("raises the head", f.Message));
        var marked = result.ProposedOrder.Sum(p => p.CopyProgram().Codes.Count(HeadRaise.IsMarker));
        if (holeLeadOuts)
            Assert.True(marked >= result.HeadRaises);
        else
            Assert.Equal(result.HeadRaises, marked);

        // What Plan Cutting applies, the pre-post review must agree with: every part that needs
        // a tab has one (the round flanges' single-circle outlines included), and no rapid crosses.
        Assert.Equal(CuttingCommitStatus.Applied, proposal.Apply().Status);
        var findings = PostVerificationAnalyzer.Analyze(nest, Vector.Zero).Findings;
        Assert.DoesNotContain(findings, f => f.Kind is PostVerificationKind.PartSupport
            or PostVerificationKind.RapidCrossing or PostVerificationKind.MissingLeadIn);

        // The tutorial posts with the Cincinnati CL post, which writes a planned nest in the order
        // checked, so the review before posting is complete and finds nothing.
        var post = new CincinnatiPostProcessor(new CincinnatiPostConfig { RequireLibraries = false });
        var report = PostVerificationAnalyzer.AnalyzeForPost(nest, post);
        Assert.True(report.Findings.Count == 0, string.Join("\n", report.Findings.Select(f => f.Message)));
    }
}
