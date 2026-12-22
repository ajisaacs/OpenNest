using OpenNest.CNC;
using OpenNest.CNC.Thermal;
using OpenNest.Geometry;

namespace OpenNest.Tests.CNC;

public class PlateHeatHottestCellTests
{
    [Fact]
    public void ADroppedSlugsPeakIsNotTheHottestCell()
    {
        var heat = PiercedInTheSlug();
        Assert.Equal(-1, heat.HottestCell(heat.Peaks));

        heat.RunToEnd();

        var hottest = heat.HottestCell(heat.Peaks);
        Assert.True(hottest >= 0);
        Assert.False(heat.IsRemoved(hottest));

        var cells = Enumerable.Range(0, heat.Peaks.Length).ToArray();
        var peaks = heat.Peaks.ToArray();
        Assert.Equal(cells.Where(cell => !heat.IsRemoved(cell)).Max(cell => peaks[cell]), peaks[hottest]);
        Assert.True(cells.Where(heat.IsRemoved).Max(cell => peaks[cell]) > peaks[hottest]);
    }

    private static PlateHeatSimulation PiercedInTheSlug()
    {
        var plate = new Plate(48, 96);
        plate.Parts.Add(new Part(new Drawing("part", FrameWithLeadIn()), new Vector(8, 8)));
        var simulation = CutSimulation.Build(plate, new CutParameters
        {
            Feedrate = 100,
            RapidTravelRate = 600,
            PierceTime = TimeSpan.FromSeconds(3),
            Units = Units.Inches,
        });
        return new PlateHeatSimulation(plate, simulation, new ThermalParameters
        {
            Material = ThermalMaterial.MildSteel,
            Thickness = 0.25,
            Units = Units.Inches,
            CellSize = 0.5,
        });
    }

    // A 10 in square with a 6 in hole pierced in the middle of its slug, then the perimeter.
    private static Program FrameWithLeadIn()
    {
        var program = new Program();
        program.Codes.Add(new RapidMove(5, 5));
        program.Codes.Add(new LinearMove(2, 2) { Layer = LayerType.Leadin });
        program.Codes.Add(new LinearMove(8, 2));
        program.Codes.Add(new LinearMove(8, 8));
        program.Codes.Add(new LinearMove(2, 8));
        program.Codes.Add(new LinearMove(2, 2));
        program.Codes.Add(new RapidMove(0, 0));
        program.Codes.Add(new LinearMove(0, 10));
        program.Codes.Add(new LinearMove(10, 10));
        program.Codes.Add(new LinearMove(10, 0));
        program.Codes.Add(new LinearMove(0, 0));
        return program;
    }
}
