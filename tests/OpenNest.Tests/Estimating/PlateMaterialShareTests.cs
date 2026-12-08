using OpenNest.CNC;
using OpenNest.Estimating;
using OpenNest.Geometry;

namespace OpenNest.Tests.Estimating;

public class PlateMaterialShareTests
{
    private static Program Rectangle(double width, double height)
    {
        var program = new Program();
        program.Codes.Add(new RapidMove(0, 0));
        program.Codes.Add(new LinearMove(width, 0));
        program.Codes.Add(new LinearMove(width, height));
        program.Codes.Add(new LinearMove(0, height));
        program.Codes.Add(new LinearMove(0, 0));
        return program;
    }

    private static Program SquareWithHole()
    {
        var program = Rectangle(10, 10);
        program.Codes.Add(new RapidMove(4, 4));
        program.Codes.Add(new LinearMove(6, 4));
        program.Codes.Add(new LinearMove(6, 6));
        program.Codes.Add(new LinearMove(4, 6));
        program.Codes.Add(new LinearMove(4, 4));
        return program;
    }

    private static Program CutOffLine()
    {
        var program = new Program();
        program.Codes.Add(new RapidMove(0, 0));
        program.Codes.Add(new LinearMove(0, 30));
        return program;
    }

    [Fact]
    public void SharesFollowNetAreaAndSumToOne()
    {
        var plate = new Plate(48, 96) { Quantity = 2 };
        plate.Parts.Add(new Part(new Drawing("1001 A01 PT01", SquareWithHole()), new Vector(2, 2)));
        plate.Parts.Add(new Part(new Drawing("1001 A01 PT02", Rectangle(12, 2)), new Vector(14, 2)));
        plate.Parts.Add(new Part(new Drawing("cut-off", CutOffLine()) { IsCutOff = true }, new Vector(30, 0)));

        var share = PlateMaterialShare.From(plate);

        Assert.Equal(new[] { 0, 1 }, share.Parts.Select(p => p.PartIndex));
        Assert.Equal(96, share.Parts[0].Area, 9);
        Assert.Equal(24, share.Parts[1].Area, 9);
        Assert.Equal(0.8, share.Parts[0].Share, 12);
        Assert.Equal(0.2, share.Parts[1].Share, 12);
        Assert.Equal(1, share.Parts.Sum(p => p.Share), 12);
        Assert.Equal(120, share.PartArea, 9);
        Assert.Equal(48 * 96, share.PlateArea, 9);
        Assert.Equal(plate.Utilization(), share.Utilization);
        Assert.Equal(120.0 / (48 * 96), share.Utilization, 12);
        Assert.Equal(2, share.Quantity);
    }

    [Fact]
    public void AnEmptyPlateHasNoShares()
    {
        var share = PlateMaterialShare.From(new Plate(48, 96));

        Assert.Empty(share.Parts);
        Assert.Equal(0, share.Utilization);
    }

    [Fact]
    public void ZeroTotalAreaSplitsTheSheetEqually()
    {
        var open = new Program();
        open.Codes.Add(new RapidMove(0, 0));
        open.Codes.Add(new LinearMove(5, 0));
        var plate = new Plate(48, 96);
        plate.Parts.Add(new Part(new Drawing("1001 A01 PT01", open), new Vector(2, 2)));
        plate.Parts.Add(new Part(new Drawing("1001 A01 PT02", open.Clone() as Program), new Vector(2, 12)));

        var share = PlateMaterialShare.From(plate);

        Assert.Equal(0, share.PartArea);
        Assert.All(share.Parts, p => Assert.Equal(0.5, p.Share));
    }
}
