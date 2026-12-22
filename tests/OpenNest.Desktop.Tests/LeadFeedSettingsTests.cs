using OpenNest.CNC.CuttingStrategy;
using OpenNest.Forms;

namespace OpenNest.Desktop.Tests;

public class LeadFeedSettingsTests
{
    [Fact]
    public void FourLeadFeeds_RoundTripThroughTheValues()
    {
        var values = new CuttingSettingsValues(TemperatureUnit.Celsius);
        values.Load(new CuttingParameters
        {
            ExternalLeadIn = new LineLeadIn { Length = 0.25, FeedPercent = 40 },
            ExternalLeadOut = new ArcLeadOut { Radius = 0.1, FeedPercent = 55 },
            InternalLeadIn = new ArcLeadIn { Radius = 0.2, FeedPercent = 70 },
            InternalLeadOut = new LineLeadOut { Length = 0.1, FeedPercent = 85 },
        });

        var built = values.Build();

        Assert.Equal(40, built.ExternalLeadIn.FeedPercent);
        Assert.Equal(55, built.ExternalLeadOut.FeedPercent);
        Assert.Equal(70, built.InternalLeadIn.FeedPercent);
        Assert.Equal(85, built.InternalLeadOut.FeedPercent);
        Assert.Null(values.Validate());
    }

    [Fact]
    public void Leads_DefaultToFullFeed()
    {
        var values = new CuttingSettingsValues(TemperatureUnit.Celsius);
        values.Load(new CuttingParameters());
        var built = values.Build();

        Assert.Equal(LeadFeed.Full, built.ExternalLeadIn.FeedPercent);
        Assert.Equal(LeadFeed.Full, built.ExternalLeadOut.FeedPercent);
        Assert.Equal(LeadFeed.Full, built.InternalLeadIn.FeedPercent);
        Assert.Equal(LeadFeed.Full, built.InternalLeadOut.FeedPercent);
        Assert.Equal(LeadFeed.Full,
            LeadChoices.BuildLeadIn(LeadChoices.Line, _ => null).FeedPercent);
        Assert.Equal(LeadFeed.Full,
            LeadChoices.BuildLeadOut(LeadChoices.Arc, _ => null).FeedPercent);
        Assert.Equal(10m, LeadChoices.FeedPercentSpec.Minimum);
        Assert.Equal(100m, LeadChoices.FeedPercentSpec.Maximum);
        Assert.Equal(5m, LeadChoices.FeedPercentSpec.Increment);
    }

    [Theory]
    [InlineData(0, 5, "outside lead-in")]
    [InlineData(1, 101, "outside lead-out")]
    [InlineData(2, 9.99, "hole lead-in")]
    [InlineData(3, 100.5, "hole lead-out")]
    public void FeedOutside10To100_IsRejected_NamingTheLead(int lead, double percent,
        string name)
    {
        var values = new CuttingSettingsValues(TemperatureUnit.Celsius);
        values.Load(new CuttingParameters
        {
            ExternalLeadIn = new LineLeadIn(),
            ExternalLeadOut = new LineLeadOut(),
            InternalLeadIn = new LineLeadIn(),
            InternalLeadOut = new LineLeadOut(),
        });
        switch (lead)
        {
            case 0: values.ExternalLeadIn.FeedPercent = percent; break;
            case 1: values.ExternalLeadOut.FeedPercent = percent; break;
            case 2: values.InternalLeadIn.FeedPercent = percent; break;
            default: values.InternalLeadOut.FeedPercent = percent; break;
        }

        var problem = values.Validate();

        Assert.NotNull(problem);
        Assert.StartsWith($"The {name}'s Feed % is", problem);
        Assert.EndsWith("Enter a value from 10 to 100.", problem);
    }

    [Fact]
    public void Accepting_WithAnInvalidFeed_ReturnsTheMessageAndNoParameters()
    {
        var values = new CuttingSettingsValues(TemperatureUnit.Celsius);
        values.Load(new CuttingParameters { InternalLeadIn = new ArcLeadIn { Radius = 0.2 } });
        values.InternalLeadIn.FeedPercent = 5;

        var problem = values.TryBuild(out var parameters);

        Assert.Null(parameters);
        Assert.Equal("The hole lead-in's Feed % is 5. Enter a value from 10 to 100.", problem);

        values.InternalLeadIn.FeedPercent = 62.5;
        Assert.Null(values.TryBuild(out parameters));
        Assert.Equal(62.5, parameters.InternalLeadIn.FeedPercent);
    }

    [Fact]
    public void FractionalFeed_ShowsInTheBoxAndSavesUnchanged()
    {
        // A box rounding to whole numbers would turn a stored 37.5 into 38 on OK.
        Assert.Equal(1, LeadChoices.FeedPercentSpec.Decimals);
        Assert.Equal(37.5m, LeadChoices.FeedPercentSpec.Clamp(37.5));

        var values = new CuttingSettingsValues(TemperatureUnit.Celsius);
        values.Load(new CuttingParameters
        {
            ExternalLeadIn = new LineLeadIn { Length = 0.25, FeedPercent = 37.5 },
            InternalLeadOut = new LineLeadOut { Length = 0.1, FeedPercent = 12.5 },
        });
        var box = (double)System.Math.Round(LeadChoices.FeedPercentSpec.Clamp(
            values.ExternalLeadIn.FeedPercent), LeadChoices.FeedPercentSpec.Decimals);
        values.ExternalLeadIn.FeedPercent = box;

        Assert.Null(values.Validate());
        var built = values.Build();
        Assert.Equal(37.5, built.ExternalLeadIn.FeedPercent);
        Assert.Equal(12.5, built.InternalLeadOut.FeedPercent);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(100)]
    public void FeedAtTheLimits_IsAccepted(double percent)
    {
        var values = new CuttingSettingsValues(TemperatureUnit.Celsius);
        values.Load(new CuttingParameters());
        values.InternalLeadOut.FeedPercent = percent;

        Assert.Null(values.Validate());
    }

    [Fact]
    public void EditingAnotherLeadField_KeepsTheFeed()
    {
        var leadIn = new LineLeadIn { Length = 0.25, ApproachAngle = 90, FeedPercent = 40 };
        var inFields = LeadChoices.Values(leadIn);
        Assert.Equal(40, inFields[LeadChoices.FeedPercent]);

        var edited = (LineLeadIn)LeadChoices.BuildLeadIn(LeadChoices.Line,
            key => key == "Length" ? 0.5 : inFields.TryGetValue(key, out var v) ? v : null);

        Assert.Equal(0.5, edited.Length);
        Assert.Equal(40, edited.FeedPercent);

        var leadOut = new ArcLeadOut { Radius = 0.1, FeedPercent = 65 };
        var outFields = LeadChoices.Values(leadOut);
        var editedOut = (ArcLeadOut)LeadChoices.BuildLeadOut(LeadChoices.Arc,
            key => key == "Radius" ? 0.3 : outFields.TryGetValue(key, out var v) ? v : null);

        Assert.Equal(0.3, editedOut.Radius);
        Assert.Equal(65, editedOut.FeedPercent);
    }

    [Fact]
    public void EditingTheFeed_KeepsTheShape()
    {
        var lead = new ArcLeadIn { Radius = 0.2, SweepAngle = 90 };
        var fields = LeadChoices.Values(lead);
        Assert.Equal(LeadFeed.Full, fields[LeadChoices.FeedPercent]);

        var edited = (ArcLeadIn)LeadChoices.BuildLeadIn(LeadChoices.Arc,
            key => key == LeadChoices.FeedPercent ? 35
                : fields.TryGetValue(key, out var v) ? v : null);

        Assert.Equal(35, edited.FeedPercent);
        Assert.Equal(0.2, edited.Radius);
        Assert.Equal(90, edited.SweepAngle);
    }
}
