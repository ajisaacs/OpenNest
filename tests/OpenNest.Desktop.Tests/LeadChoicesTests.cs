using System.Linq;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Desktop.Rendering;

namespace OpenNest.Desktop.Tests;

public class LeadChoicesTests
{
    [Fact]
    public void MachineLeads_OfferNoLineLine_NoSweep_NoKerf_AndNoCleanHoleOutside()
    {
        var outside = LeadOptions.For(machineLeads: true, ContourType.External);
        var holes = LeadOptions.For(machineLeads: true, ContourType.Internal);

        Assert.Equal(new[] { "None", "Line", "Arc", "Line + Arc" },
            LeadChoices.LeadInTypes(outside));
        Assert.Equal(new[] { "None", "Line", "Arc", "Line + Arc", "Clean Hole" },
            LeadChoices.LeadInTypes(holes));
        Assert.Equal(new[] { "Radius" }, LeadChoices.LeadInFields(LeadChoices.Arc,
            holes).Select(f => f.Key));
        Assert.Equal(new[] { "LineLength", "ArcRadius" },
            LeadChoices.LeadInFields(LeadChoices.CleanHole, holes).Select(f => f.Key));
    }

    [Fact]
    public void OtherHosts_OfferEveryType_AndEveryField()
    {
        var options = LeadOptions.For(machineLeads: false, ContourType.External);

        Assert.Equal(LeadOptions.All, options);
        Assert.Equal(6, LeadChoices.LeadInTypes(options).Count);
        Assert.Equal(new[] { "Radius", "SweepAngle" },
            LeadChoices.LeadInFields(LeadChoices.Arc, options).Select(f => f.Key));
        Assert.Equal(new[] { "LineLength", "ArcRadius", "Kerf" },
            LeadChoices.LeadInFields(LeadChoices.CleanHole, options).Select(f => f.Key));
    }

    [Fact]
    public void ALeadOfATypeNotOffered_StillShows()
    {
        var offered = LeadChoices.LeadInTypes(LeadOptions.For(true, ContourType.External));

        Assert.Equal("Line + Line", LeadChoices.Offered(offered, LeadChoices.LineLine).Last());
        Assert.Equal(offered, LeadChoices.Offered(offered, LeadChoices.Line));
    }

    [Fact]
    public void EveryLead_RoundTripsThroughItsFields()
    {
        LeadIn[] leadIns =
        [
            new LineLeadIn { Length = 0.3, ApproachAngle = 45 },
            new ArcLeadIn { Radius = 0.2, SweepAngle = 90 },
            new LineArcLeadIn { LineLength = 0.4, ArcRadius = 0.1, ApproachAngle = 120 },
            new CleanHoleLeadIn { LineLength = 0.3, ArcRadius = 0.15, Kerf = 0.01 },
            new LineLineLeadIn { Length1 = 0.2, ApproachAngle1 = 80, Length2 = 0.3,
                ApproachAngle2 = 70 },
            new NoLeadIn(),
        ];
        foreach (var leadIn in leadIns)
        {
            var values = LeadChoices.Values(leadIn);
            var built = LeadChoices.BuildLeadIn(LeadChoices.TypeOf(leadIn),
                key => values.TryGetValue(key, out var v) ? v : null);
            Assert.Equal(leadIn.GetType(), built.GetType());
            Assert.Equal(values, LeadChoices.Values(built));
        }

        LeadOut[] leadOuts = [new LineLeadOut { Length = 0.2, ApproachAngle = 30 },
            new ArcLeadOut { Radius = 0.3 }, new NoLeadOut()];
        foreach (var leadOut in leadOuts)
        {
            var values = LeadChoices.Values(leadOut);
            var built = LeadChoices.BuildLeadOut(LeadChoices.TypeOf(leadOut),
                key => values.TryGetValue(key, out var v) ? v : null);
            Assert.Equal(leadOut.GetType(), built.GetType());
            Assert.Equal(values, LeadChoices.Values(built));
        }
    }

    [Fact]
    public void AFieldTheHostHides_TakesItsDefault()
    {
        var arc = (ArcLeadIn)LeadChoices.BuildLeadIn(LeadChoices.Arc, key =>
            key == "Radius" ? 0.4 : null);
        var hole = (CleanHoleLeadIn)LeadChoices.BuildLeadIn(LeadChoices.CleanHole, _ => null);

        Assert.Equal(0.4, arc.Radius);
        Assert.Equal(ArcLeadIn.DefaultSweepAngle, arc.SweepAngle);
        Assert.Equal(0.06, hole.Kerf);
        Assert.Equal(0.25, hole.LineLength);
    }

    [Fact]
    public void Fields_LengthsTakeTheHostsUnit_AnglesDegrees()
    {
        var fields = LeadChoices.LeadInFields(LeadChoices.LineArc, LeadOptions.All);
        Assert.Equal(new[] { false, false, true }, fields.Select(f => f.IsAngle));
        Assert.Equal(135, fields[2].Default);
        var sweep = LeadChoices.LeadInFields(LeadChoices.Arc, LeadOptions.All)[1];
        Assert.Equal(new NumberSpec(1, 180, 15, 2), sweep.Spec);
    }

    [Fact]
    public void PreviewSample_HoldsItsLeadsWithRoomToSpare()
    {
        var sample = LeadPreviewSample.For(outsideReach: 0.5, holeReach: 1);

        Assert.Equal(1.4, sample.HoleRadius, 12);
        Assert.Equal(2 * 1.4 + 2, sample.Height, 12);
        Assert.Equal(sample.Height * 1.6, sample.Width, 12);
        Assert.Equal(sample.Width, sample.OutsidePoint.X, 12);
        Assert.Equal(sample.HoleCenter.X + 1.4, sample.HolePoint.X, 12);
        // No leads still give a readable part.
        Assert.Equal(0.06, LeadPreviewSample.For(0, 0).HoleRadius, 12);
        Assert.Equal(3, LeadPreviewSample.Reach(-3, 1, 2, -0.5));
    }
}
