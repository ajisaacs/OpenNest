using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;
using ACadSharp.XData;
using CSMath;
using OpenNest.Dimensions;
using OpenNest.Geometry;
using CadArc = ACadSharp.Entities.Arc;
using CadCircle = ACadSharp.Entities.Circle;
using CadLine = ACadSharp.Entities.Line;

namespace OpenNest.IO.Tests;

/// <summary>
/// The dimensions a customer drawing carries are read on import and compared with the geometry
/// they sit on, while the imported geometry stays exactly what it was.
/// </summary>
public class SourceDimensionImportTests
{
    // A 10 x 4 plate with a 1.5 diameter hole.
    private static CadDocument Plate()
    {
        var doc = new CadDocument();
        var points = new[] { new XYZ(0, 0, 0), new XYZ(10, 0, 0), new XYZ(10, 4, 0), new XYZ(0, 4, 0) };
        for (var i = 0; i < points.Length; i++)
            doc.Entities.Add(new CadLine(points[i], points[(i + 1) % points.Length]));
        doc.Entities.Add(new CadCircle { Center = new XYZ(3, 2, 0), Radius = 0.75 });
        return doc;
    }

    private static DimensionLinear Width(string text) => new()
    {
        FirstPoint = new XYZ(0, 0, 0),
        SecondPoint = new XYZ(10, 0, 0),
        DefinitionPoint = new XYZ(10, -1, 0),
        Text = text,
    };

    private static DimensionLinear Height(string text) => new()
    {
        FirstPoint = new XYZ(10, 0, 0),
        SecondPoint = new XYZ(10, 4, 0),
        DefinitionPoint = new XYZ(11, 4, 0),
        Rotation = System.Math.PI / 2,
        Text = text,
    };

    private static DimensionDiameter Hole(string text) => new()
    {
        DefinitionPoint = new XYZ(3.75, 2, 0),
        AngleVertex = new XYZ(2.25, 2, 0),
        Text = text,
    };

    // Measures the hole's center from the plate's lower left corner.
    private static DimensionOrdinate HoleOrdinate(bool measuresX, string text) => new()
    {
        DefinitionPoint = new XYZ(0, 0, 0),
        FeatureLocation = new XYZ(3, 2, 0),
        LeaderEndpoint = measuresX ? new XYZ(3, 5, 0) : new XYZ(-1, 2, 0),
        IsOrdinateTypeX = measuresX,
        Text = text,
    };

    // The 0 of the set measured up from the plate's corner: it shows where the set starts.
    private static DimensionOrdinate ZeroAtTheCorner() => new()
    {
        DefinitionPoint = new XYZ(0, 0, 0),
        FeatureLocation = new XYZ(0, 0, 0),
        LeaderEndpoint = new XYZ(-1, 0, 0),
        IsOrdinateTypeX = false,
        Text = "0",
    };

    private static CadImportResult ImportFile(CadDocument doc)
    {
        var path = Path.Combine(Path.GetTempPath(), $"opennest-source-dims-{Guid.NewGuid()}.dxf");
        try
        {
            DxfWriter.Write(path, doc, false);
            return CadImporter.Import(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // The DXF writer leaves out the text typed over a dimension, so the geometry goes through a
    // file and the dimensions are read from the document that still has their text.
    private static CadImportResult Import(CadDocument doc)
    {
        var result = ImportFile(doc);
        result.SourceDimensions = DxfDimensions.Read(doc);
        return result;
    }

    [Fact]
    public void ImportReadsTheDimensionsOfAFile()
    {
        var doc = Plate();
        doc.Entities.Add(Width(null));
        doc.Entities.Add(Height(null));
        doc.Entities.Add(Hole(null));

        var result = ImportFile(doc);

        Assert.Equal(3, result.SourceDimensions.Count);
        Assert.Equal(3, result.CheckDimensions().Verified);
        Assert.Equal(0, result.CheckDimensions().Differing);
    }

    [Fact]
    public void ImportReadsEachDimensionWithItsTypedText()
    {
        var doc = Plate();
        doc.Entities.Add(Width("10.25"));
        doc.Entities.Add(Height(null));
        doc.Entities.Add(Hole("%%c1.50 TYP"));

        var dimensions = Import(doc).SourceDimensions;

        Assert.Equal(3, dimensions.Count);
        var width = Assert.Single(dimensions, d => d.Text == "10.25");
        Assert.Equal(SourceDimensionKind.Linear, width.Kind);
        Assert.Equal(10, width.First.DistanceTo(width.Second), 9);
        Assert.Null(width.Space);
        var height = Assert.Single(dimensions, d => !d.IsTyped);
        Assert.Equal(System.Math.PI / 2, height.Direction, 9);
        var hole = Assert.Single(dimensions, d => d.Kind == SourceDimensionKind.Diameter);
        Assert.Equal(0, hole.First.DistanceTo(new Geometry.Vector(3, 2)), 9);
        Assert.Equal(0.75, hole.First.DistanceTo(hole.Second), 9);
    }

    // A sheet whose border starts at 0,0, around a 12 x 8 plate with a rounded corner and a hole.
    private static CadDocument SheetWithARoundedPlate()
    {
        var doc = new CadDocument();
        AddOutline(doc, new(0, 0, 0), new(34, 0, 0), new(34, 22, 0), new(0, 22, 0));
        AddOutline(doc, new(24, 1, 0), new(33, 1, 0), new(33, 3, 0), new(24, 3, 0));
        doc.Entities.Add(new CadLine(new XYZ(4, 8, 0), new XYZ(16, 8, 0)));
        doc.Entities.Add(new CadLine(new XYZ(16, 8, 0), new XYZ(16, 15, 0)));
        doc.Entities.Add(new CadArc
        {
            Center = new XYZ(15, 15, 0),
            Radius = 1,
            StartAngle = 0,
            EndAngle = System.Math.PI / 2,
        });
        doc.Entities.Add(new CadLine(new XYZ(15, 16, 0), new XYZ(4, 16, 0)));
        doc.Entities.Add(new CadLine(new XYZ(4, 16, 0), new XYZ(4, 8, 0)));
        doc.Entities.Add(new CadCircle { Center = new XYZ(7, 12, 0), Radius = 1 });
        return doc;
    }

    private static void AddOutline(CadDocument doc, params XYZ[] points)
    {
        for (var i = 0; i < points.Length; i++)
            doc.Entities.Add(new CadLine(points[i], points[(i + 1) % points.Length]));
    }

    private static DimensionRadius CornerRadius(XYZ onTheArc) => new()
    {
        DefinitionPoint = new XYZ(15, 15, 0),
        AngleVertex = onTheArc,
    };

    private static DrawingViews Views(CadImportResult result) =>
        DrawingViews.Find(
            result.Entities,
            result.SourceDimensions.SelectMany(dimension => dimension.ModelPoints).ToList());

    [Fact]
    public void RadiusWithNoPointOnTheArc_DoesNotMakeTheSheetThePart()
    {
        var doc = SheetWithARoundedPlate();
        doc.Entities.Add(CornerRadius(XYZ.Zero));

        var result = ImportFile(doc);

        var part = Views(result).Proposed;
        Assert.Equal(12, part.Bounds.Length, 9);
        Assert.Equal(8, part.Bounds.Width, 9);
        Assert.Equal(1, result.CheckDimensions().NotVerified);
    }

    [Fact]
    public void RadiusWithAPointOnTheArc_KeepsIt()
    {
        var doc = SheetWithARoundedPlate();
        doc.Entities.Add(CornerRadius(new XYZ(16, 15, 0)));

        var result = ImportFile(doc);

        var radius = Assert.Single(result.SourceDimensions);
        Assert.Equal(0, radius.Second.DistanceTo(new Vector(16, 15)), 9);
        Assert.Equal(1, result.CheckDimensions().Verified);
    }

    [Fact]
    public void CheckDimensions_FlagsOnlyTheValueTheGeometryDoesNotMeasure()
    {
        var doc = Plate();
        doc.Entities.Add(Width("10.25"));
        doc.Entities.Add(Height("4.00"));
        doc.Entities.Add(Hole("%%c1.50 TYP"));

        var result = Import(doc).CheckDimensions();

        Assert.Equal(3, result.Verified);
        var differing = Assert.Single(result.Findings, f => f.IsDiscrepancy);
        Assert.Equal("10.25", differing.Says);
        Assert.Equal(10, differing.Measured.Value, 9);
    }

    [Fact]
    public void StyleScale_IsReadFromTheDimensionStyle()
    {
        var doc = Plate();
        var half = new DimensionStyle("HALF") { LinearScaleFactor = 2 };
        doc.DimensionStyles.Add(half);
        var width = Width("20.00");
        width.Style = half;
        doc.Entities.Add(width);

        var result = Import(doc);

        Assert.Equal(2, Assert.Single(result.SourceDimensions).Scale, 9);
        var check = result.CheckDimensions();
        Assert.Equal(DimensionStatus.Matches, Assert.Single(check.Findings).Status);
        Assert.Equal("1:2", Assert.Single(check.Scales).Label);
    }

    [Fact]
    public void ScaleFactorSetOnTheDimensionItself_OverridesItsStyles()
    {
        var doc = Plate();
        var width = Width("20.00");
        doc.Entities.Add(width);
        // DIMTIH (73) is listed before DIMLFAC (144), whose code is also DIMTIH's value here.
        width.ExtendedData.Add(
            doc.AppIds["ACAD"],
            new ExtendedDataRecord[]
            {
                new ExtendedDataString("DSTYLE"),
                new ExtendedDataControlString(false),
                new ExtendedDataInteger16(73),
                new ExtendedDataInteger16(144),
                new ExtendedDataInteger16(144),
                new ExtendedDataReal(2),
                new ExtendedDataControlString(true),
            });

        var dimension = Assert.Single(DxfDimensions.Read(doc));

        Assert.Equal(2, dimension.Scale, 9);
    }

    [Fact]
    public void DrawnText_HoldsEveryPieceOfTheValue_AndSharesItsHandleWithTheDrawing()
    {
        var doc = Plate();
        var width = Width(null);
        width.Block = new BlockRecord("*D1");
        width.Block.Entities.Add(new MText { Value = "254.0" });
        width.Block.Entities.Add(new MText { Value = "10.00" });
        doc.Entities.Add(width);

        var dimension = Assert.Single(DxfDimensions.Read(doc));

        Assert.Equal("254.0 10.00", dimension.DrawnText);
        Assert.Equal(
            "254.0 10.00", Assert.Single(DimensionCheck.Run([dimension], []).Findings).Says);
        Assert.NotEqual(0ul, dimension.Handle);
        Assert.Equal(
            dimension.Handle, Assert.Single(DxfDimensionDrawings.Read(doc)).Handle);
    }

    [Fact]
    public void DimensionInsideABlock_IsReadWithItsBlockAndNotVerified()
    {
        var doc = Plate();
        var detail = new BlockRecord("DETAIL-A");
        detail.Entities.Add(Width("12.00"));
        doc.BlockRecords.Add(detail);
        doc.Entities.Add(new Insert(detail));

        var result = Import(doc);

        Assert.Equal("DETAIL-A", Assert.Single(result.SourceDimensions).Space);
        var finding = Assert.Single(result.CheckDimensions().Findings);
        Assert.Equal(DimensionStatus.NotVerified, finding.Status);
        Assert.Equal(DimensionCheck.NotImported("DETAIL-A"), finding.Reason);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, System.Math.PI / 2)]
    public void Ordinate_IsReadFromItsDatumToItsFeatureAlongItsAxis(bool measuresX, double along)
    {
        var doc = Plate();
        doc.Entities.Add(HoleOrdinate(measuresX, null));

        var ordinate = Assert.Single(Import(doc).SourceDimensions);

        Assert.Equal(SourceDimensionKind.Ordinate, ordinate.Kind);
        Assert.Equal(0, ordinate.First.DistanceTo(new Geometry.Vector(0, 0)), 9);
        Assert.Equal(0, ordinate.Second.DistanceTo(new Geometry.Vector(3, 2)), 9);
        Assert.Equal(along, ordinate.Direction, 9);
    }

    [Fact]
    public void CheckDimensions_FlagsOnlyTheOrdinateTheGeometryDoesNotMeasure()
    {
        var doc = Plate();
        doc.Entities.Add(HoleOrdinate(true, "3.00"));
        doc.Entities.Add(HoleOrdinate(false, "2.25"));
        doc.Entities.Add(ZeroAtTheCorner());

        var result = Import(doc).CheckDimensions();

        Assert.Equal(3, result.Verified);
        var differing = Assert.Single(result.Findings, f => f.IsDiscrepancy);
        Assert.Equal("2.25", differing.Says);
        Assert.Equal(2, differing.Measured.Value, 9);
    }

    [Fact]
    public void OrdinateDrawnWithTheAxesTurned_IsNotVerified()
    {
        var doc = Plate();
        var turned = HoleOrdinate(true, "9.99");
        turned.HorizontalDirection = System.Math.PI / 6;
        doc.Entities.Add(turned);

        var finding = Assert.Single(Import(doc).CheckDimensions().Findings);

        Assert.Equal(DimensionStatus.NotVerified, finding.Status);
        Assert.Equal(DimensionCheck.TurnedAxes, finding.Reason);
    }

    [Fact]
    public void DimensionsChangeNothingTheImportBuilds()
    {
        var plain = ImportFile(Plate());
        var doc = Plate();
        doc.Entities.Add(Width(null));
        doc.Entities.Add(Hole(null));
        var dimensioned = ImportFile(doc);

        Assert.Empty(plain.SourceDimensions);
        Assert.Equal(2, dimensioned.SourceDimensions.Count);
        Assert.Equal(0, plain.CheckDimensions().Verified);
        Assert.Equal(plain.Entities.Count, dimensioned.Entities.Count);
        Assert.Equal(plain.RawEntities.Count, dimensioned.RawEntities.Count);
        Assert.Equal(plain.Bounds.Width, dimensioned.Bounds.Width, 9);
        Assert.Equal(plain.Bounds.Length, dimensioned.Bounds.Length, 9);
        Assert.Empty(dimensioned.Warnings);
    }
}
