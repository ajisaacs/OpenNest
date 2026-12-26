using OpenNest.Dimensions;
using static OpenNest.IO.Tests.NestArchiveJson;

namespace OpenNest.IO.Tests;

public class DimensionPersistenceTests
{
    private static Drawing WithDimensions()
    {
        var drawing = DrawingPackageFixture.Build();
        drawing.Dimensions.Add(new DrawingDimension { Kind = DimensionKind.OverallHorizontal, Offset = -1.25 });
        drawing.Dimensions.Add(new DrawingDimension { Kind = DimensionKind.OverallVertical, Offset = 0.75 });
        return drawing;
    }

    [Fact]
    public void Dimensions_RoundTripEveryField()
    {
        var (restored, warnings) = RoundTrip(ArchiveBytes(WithDimensions()));

        Assert.Empty(warnings);
        var dimensions = Assert.Single(restored.Drawings).Dimensions;
        Assert.Equal(2, dimensions.Count);
        Assert.Equal(DimensionKind.OverallHorizontal, dimensions[0].Kind);
        Assert.Equal(-1.25, dimensions[0].Offset);
        Assert.Equal(DimensionKind.OverallVertical, dimensions[1].Kind);
        Assert.Equal(0.75, dimensions[1].Offset);
    }

    [Fact]
    public void NoDimensions_AreOmittedFromTheFile()
    {
        var archive = ArchiveBytes(DrawingPackageFixture.Build());

        Assert.False(NestJson(archive)["drawings"]![0]!.AsObject().ContainsKey("dimensions"));
        Assert.Empty(Assert.Single(RoundTrip(archive).Nest.Drawings).Dimensions);
    }

    [Theory]
    [InlineData("kind", "Radial")]
    [InlineData("kind", "0")]
    [InlineData("kind", "Aligned")]
    [InlineData("offset", 0.0)]
    public void UnreadableDimension_IsDroppedWithAWarning_AndTheRestLoad(string field, object value)
    {
        var archive = ArchiveBytes(WithDimensions());
        var json = NestJson(archive);
        json["drawings"]![0]!["dimensions"]![0]![field] = value is string text ? text : (double)value;

        var (restored, warnings) = RoundTrip(ReplaceNestJson(archive, json));

        var dimension = Assert.Single(Assert.Single(restored.Drawings).Dimensions);
        Assert.Equal(DimensionKind.OverallVertical, dimension.Kind);
        Assert.Contains(warnings, w => w.Contains("dimension 1 could not be read"));
    }

    private static Drawing WithAligned()
    {
        var drawing = DrawingPackageFixture.Build();
        drawing.Dimensions.Add(new DrawingDimension
        {
            Kind = DimensionKind.Aligned,
            EntityId = RadialId,
            Anchor = DimensionAnchor.TangentLeft,
            ToEntityId = OtherId,
            Offset = 0,
            Along = -0.5,
        });
        drawing.Dimensions.Add(new DrawingDimension
        {
            Kind = DimensionKind.Aligned,
            EntityId = RadialId,
            Offset = 1.5,
        });
        return drawing;
    }

    private static readonly Guid OtherId = Guid.Parse("0b8a1c1e-7c55-4f0e-8f0b-3d1f3c9a7e42");

    [Fact]
    public void AlignedDimensions_RoundTripWhatTheyMeasure_AndALengthOmitsItsTarget()
    {
        var archive = ArchiveBytes(WithAligned());
        var length = NestJson(archive)["drawings"]![0]!["dimensions"]![1]!.AsObject();
        Assert.False(length.ContainsKey("toEntityId"));
        Assert.False(length.ContainsKey("along"));
        Assert.False(length.ContainsKey("angle"));

        var (restored, warnings) = RoundTrip(archive);

        Assert.Empty(warnings);
        var dimensions = Assert.Single(restored.Drawings).Dimensions;
        Assert.Equal(2, dimensions.Count);
        Assert.All(WithAligned().Dimensions.Zip(dimensions), pair =>
        {
            Assert.True(pair.First.MeasuresSameAs(pair.Second));
            Assert.Equal(pair.First.Offset, pair.Second.Offset);
            Assert.Equal(pair.First.Along, pair.Second.Along);
        });
    }

    [Theory]
    [InlineData("entityId")]
    [InlineData("toEntityId")]
    [InlineData("anchor")]
    public void AlignedDimensionMissingWhatItMeasures_IsDroppedWithAWarning(string field)
    {
        var archive = ArchiveBytes(WithAligned());
        var json = NestJson(archive);
        json["drawings"]![0]!["dimensions"]![0]!.AsObject().Remove(field);

        var (restored, warnings) = RoundTrip(ReplaceNestJson(archive, json));

        Assert.Equal(DimensionAnchor.Length,
            Assert.Single(Assert.Single(restored.Drawings).Dimensions).Anchor);
        Assert.Contains(warnings, w => w.Contains("dimension 1 could not be read"));
    }

    private static Drawing WithRadial()
    {
        var drawing = DrawingPackageFixture.Build();
        drawing.Dimensions.Add(new DrawingDimension { Kind = DimensionKind.OverallHorizontal, Offset = -1.25 });
        drawing.Dimensions.Add(new DrawingDimension
        {
            Kind = DimensionKind.Diameter,
            EntityId = RadialId,
            Angle = 0.75,
            Offset = 0.5,
        });
        return drawing;
    }

    private static readonly Guid RadialId = Guid.Parse("6d6f0d55-2f5b-4e83-9d1e-5a0b8f1c2a11");

    [Fact]
    public void RadialDimensions_RoundTripTheirCurveAndAngle_AndOverallOnesOmitThem()
    {
        var archive = ArchiveBytes(WithRadial());
        var json = NestJson(archive)["drawings"]![0]!["dimensions"]!;

        Assert.False(json[0]!.AsObject().ContainsKey("entityId"));
        Assert.False(json[0]!.AsObject().ContainsKey("angle"));

        var (restored, warnings) = RoundTrip(archive);
        Assert.Empty(warnings);
        var radial = Assert.Single(restored.Drawings).Dimensions[1];
        Assert.Equal(DimensionKind.Diameter, radial.Kind);
        Assert.Equal(RadialId, radial.EntityId);
        Assert.Equal(0.75, radial.Angle);
        Assert.Equal(0.5, radial.Offset);
    }

    [Theory]
    [InlineData("entityId")]
    [InlineData("angle")]
    public void RadialDimensionWithoutItsCurveOrAngle_IsDroppedWithAWarning(string field)
    {
        var archive = ArchiveBytes(WithRadial());
        var json = NestJson(archive);
        json["drawings"]![0]!["dimensions"]![1]!.AsObject().Remove(field);

        var (restored, warnings) = RoundTrip(ReplaceNestJson(archive, json));

        var dimension = Assert.Single(Assert.Single(restored.Drawings).Dimensions);
        Assert.Equal(DimensionKind.OverallHorizontal, dimension.Kind);
        Assert.Contains(warnings, w => w.Contains("dimension 2 could not be read"));
    }
}
