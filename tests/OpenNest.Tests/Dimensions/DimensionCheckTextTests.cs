using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.Tests.Dimensions;

public class DimensionCheckTextTests
{
    private static readonly List<Entity> Edge = [new Line(0, 0, 10, 0)];

    private static DimensionCheckResult Check(params string[] texts) =>
        DimensionCheck.Run(
            texts.Select(text => new SourceDimension
            {
                Kind = SourceDimensionKind.Linear,
                First = new Vector(0, 0),
                Second = new Vector(10, 0),
                Text = text,
            }),
            Edge
        );

    [Theory]
    [InlineData("10.00", "Matches")]
    [InlineData("10.25", "Differs")]
    [InlineData("(10.25)", "Differs (reference)")]
    [InlineData("180 NTS", "Not to scale")]
    [InlineData("SEE NOTE", "Not verified: " + DimensionCheck.NotAValue)]
    public void Status_SaysWhatWasFound(string text, string status)
    {
        Assert.Equal(status, DimensionCheckText.Status(Check(text).Findings[0]));
    }

    [Fact]
    public void Status_OfADimensionDrawnToAScale_NamesTheScale()
    {
        var result = Check("5.00", "5.00", "(5.00)");

        Assert.Equal("Matches at 2:1", DimensionCheckText.Status(result.Findings[0]));
        Assert.Equal("Matches at 2:1 (reference)", DimensionCheckText.Status(result.Findings[2]));
    }

    [Fact]
    public void Differing_CountsTheDimensionsThatDiffer()
    {
        Assert.Null(DimensionCheckText.Differing(Check("10.00")));
        Assert.Equal("1 dimension differs", DimensionCheckText.Differing(Check("10.25", "10.00")));
        Assert.Equal("2 dimensions differ", DimensionCheckText.Differing(Check("10.25", "180 NTS")));
    }

    [Fact]
    public void Summary_NeverReadsAsClearWhenNothingWasVerified()
    {
        Assert.Equal(DimensionCheckText.NoDimensions, DimensionCheckText.Summary(DimensionCheckResult.None));
        Assert.Equal(
            "The file's 1 dimension could not be verified.",
            DimensionCheckText.Summary(Check("SEE NOTE")));
        Assert.Equal(
            "None of the file's 2 dimensions could be verified.",
            DimensionCheckText.Summary(Check("SEE NOTE", "11 GA.")));
    }

    [Fact]
    public void Summary_CountsEachOutcome()
    {
        Assert.StartsWith(
            "4 dimensions: 2 match, 1 differs, 1 not verified.",
            DimensionCheckText.Summary(Check("10.00", null, "10.25", "SEE NOTE")));
        Assert.StartsWith("1 dimension: 1 matches.", DimensionCheckText.Summary(Check("10.00")));
    }

    [Fact]
    public void AcceptQuestion_NamesOnlyTheDrawingsWithADifference()
    {
        Assert.Null(DimensionCheckText.AcceptQuestion([("PLATE-A", Check("10.00"))]));

        var question = DimensionCheckText.AcceptQuestion(
            [("PLATE-A", Check("10.00")), ("PLATE-B", Check("10.25", "180 NTS"))]);

        Assert.Contains("PLATE-B: 2 dimensions differ", question);
        Assert.DoesNotContain("PLATE-A", question);
        Assert.EndsWith("Accept anyway?", question);
    }
}
