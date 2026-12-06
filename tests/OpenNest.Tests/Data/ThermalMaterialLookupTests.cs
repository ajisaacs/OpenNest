using OpenNest.CNC.Thermal;
using OpenNest.Data;

namespace OpenNest.Tests.Data;

public class ThermalMaterialLookupTests
{
    private static MaterialConfig Entry(string grade, double conductivity = 0, double specificHeat = 0, double density = 0) =>
        new()
        {
            Name = "Aluminum",
            Grade = grade,
            ThermalConductivity = conductivity,
            SpecificHeat = specificHeat,
            Density = density,
        };

    [Fact]
    public void UnsetValues_KeepThePreset()
    {
        var result = ThermalMaterialLookup.Resolve("Aluminum", "5052", null, [Entry("5052")]);

        Assert.Equal(ThermalMaterial.Aluminum, result);
    }

    [Fact]
    public void ConfiguredValues_ReplaceThePreset_WithDensityInSiUnits()
    {
        var result = ThermalMaterialLookup.Resolve("aluminum", "5052", null, [Entry("5052", 138, 880, 0.097)]);

        Assert.Equal(138, result.Conductivity);
        Assert.Equal(880, result.SpecificHeat);
        Assert.Equal(2684.95, result.Density, 2);
    }

    [Fact]
    public void NestMachine_ComesBeforeOtherMachines_ValueByValue()
    {
        var machine = new MachineConfig { Materials = [Entry("5052", conductivity: 138)] };

        var result = ThermalMaterialLookup.Resolve("Aluminum", "5052", machine, [Entry("5052", 150, 900)]);

        Assert.Equal(138, result.Conductivity);
        Assert.Equal(900, result.SpecificHeat);
    }

    [Fact]
    public void AnotherGradesValues_AreNotBorrowed()
    {
        var result = ThermalMaterialLookup.Resolve("Aluminum", "6061", null, [Entry("5052", 138)]);

        Assert.Equal(ThermalMaterial.Aluminum.Conductivity, result.Conductivity);
    }

    [Fact]
    public void BlankGrade_TakesAGradeOfTheName()
    {
        var result = ThermalMaterialLookup.Resolve("Aluminum", "", null, [Entry("5052", 138)]);

        Assert.Equal(138, result.Conductivity);
    }
}
