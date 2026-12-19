using OpenNest.CNC;
using OpenNest.CommonLines;
using OpenNest.Data;
using OpenNest.Geometry;
using OpenNest.Undo;

namespace OpenNest.Desktop.Tests.Plates;

public class PlateCommandsTests
{
    /// <summary>
    /// A nest window's state: three plates with one part each, then the trailing empty plate the
    /// manager keeps, and a history started on it.
    /// </summary>
    private sealed class Env
    {
        public Env(int platesWithParts = 3)
        {
            var nest = TestNests.OneSquare();
            nest.PlateDefaults.Size = new Size(48, 96);
            var drawing = nest.Drawings.First();
            if (platesWithParts == 0)
                nest.Plates.Clear();
            else
                nest.Plates[0].Quantity = 1;
            for (var i = 1; i < platesWithParts; i++)
            {
                var plate = new Plate(new Size(48 + i, 96 + i)) { Quantity = 1 };
                plate.Parts.Add(new Part(drawing));
                nest.Plates.Add(plate);
            }
            nest.UpdateDrawingQuantities();
            Document = new Document { Nest = nest };
            Plates = new PlateManager(nest);
            Plates.EnsureSentinel();
            Undo = new NestUndoRecorder(Document);
            Undo.Reset();
        }

        public Document Document { get; }
        public Nest Nest => Document.Nest;
        public PlateManager Plates { get; }
        public NestUndoRecorder Undo { get; }

        public ChangeScope BeginChange(string label) => Undo.BeginChange(label);

        public int Steps => Undo.History.UndoCount;

        public IReadOnlyList<double> Lengths => Nest.Plates.Select(p => p.Size.Length).ToList();
    }

    private static Part Square(Drawing drawing, double x, double y) => new(drawing, new Vector(x, y));

    [Fact]
    public void RemoveCurrentPlate_IsOneRemovePlateStep_AndUndoes()
    {
        var env = new Env();
        env.Plates.LoadAt(1);

        PlateCommands.RemoveCurrentPlate(env.Plates, env.BeginChange);

        Assert.Equal([96, 98], env.Lengths.Take(2));
        Assert.Equal(3, env.Nest.Plates.Count);
        Assert.Equal("Undo Remove Plate", env.Undo.UndoText);
        env.Undo.Undo();
        Assert.Equal([96, 97, 98, 96], env.Lengths);
    }

    [Fact]
    public void RemoveCurrentPlate_WithOnePlate_RecordsNothing()
    {
        var env = new Env(platesWithParts: 0);
        Assert.Single(env.Nest.Plates);

        PlateCommands.RemoveCurrentPlate(env.Plates, env.BeginChange);

        Assert.Single(env.Nest.Plates);
        Assert.False(env.Undo.CanUndo);
    }

    [Fact]
    public void RemoveEmptyPlates_RemovesEmptyPlatesButKeepsTheTrailingOne()
    {
        var env = new Env();
        env.Nest.Plates[1].Parts.Clear();
        env.Undo.Reset();
        Assert.True(PlateCommands.HasEmptyPlatesToRemove(env.Nest));

        PlateCommands.RemoveEmptyPlates(env.Nest, env.BeginChange);

        Assert.Equal([96, 98, 96], env.Lengths);
        Assert.Empty(env.Nest.Plates[^1].Parts);
        Assert.Equal("Undo Remove Empty Plates", env.Undo.UndoText);
        Assert.False(PlateCommands.HasEmptyPlatesToRemove(env.Nest));
    }

    [Fact]
    public void RemoveEmptyPlates_KeepsAPlateWithGrainMarks_WhichDeletePlateRemoves()
    {
        var env = new Env();
        var marked = env.Nest.Plates[1];
        marked.Parts.Clear();
        marked.GrainMarkSpots.Add(new Vector(10, 10));
        env.Undo.Reset();

        Assert.False(PlateCommands.HasEmptyPlatesToRemove(env.Nest));
        PlateCommands.RemoveEmptyPlates(env.Nest, env.BeginChange);
        Assert.Same(marked, env.Nest.Plates[1]);

        env.Plates.LoadAt(1);
        Assert.True(env.Plates.CanRemoveCurrent);
        PlateCommands.RemoveCurrentPlate(env.Plates, env.BeginChange);
        Assert.DoesNotContain(marked, env.Nest.Plates);
    }

    [Fact]
    public void RemoveEmptyPlates_WithNoneToRemove_RecordsNothing()
    {
        var env = new Env();

        PlateCommands.RemoveEmptyPlates(env.Nest, env.BeginChange);

        Assert.Equal(4, env.Nest.Plates.Count);
        Assert.False(env.Undo.CanUndo);
    }

    [Fact]
    public void DuplicatePlate_InsertsACopyThatBecomesCurrent_WithItsOwnCuttingParameters()
    {
        var env = new Env();
        var source = env.Nest.Plates[0];
        source.CuttingParameters = new CNC.CuttingStrategy.CuttingParameters();
        env.Undo.Reset();

        var copy = PlateCommands.DuplicatePlate(env.Plates, 0, 1, env.BeginChange);

        Assert.NotNull(copy);
        Assert.Same(copy, env.Nest.Plates[1]);
        Assert.Equal(1, env.Plates.CurrentIndex);
        Assert.Equal(source.Parts.Count, copy.Parts.Count);
        Assert.NotSame(source.CuttingParameters, copy.CuttingParameters);
        Assert.Equal(5, env.Nest.Plates.Count);
        Assert.Equal(1, env.Steps);
        Assert.Equal("Undo Duplicate Plate", env.Undo.UndoText);
    }

    [Fact]
    public void DuplicatePlate_OfTheTrailingEmptyPlate_IsRefused()
    {
        var env = new Env();

        Assert.Null(PlateCommands.DuplicatePlate(env.Plates, 3, 0, env.BeginChange));
        Assert.False(env.Undo.CanUndo);
    }

    [Fact]
    public void MovePlate_ReordersAsOneStep_KeepingItCurrent()
    {
        var env = new Env();
        env.Plates.LoadAt(2);

        Assert.True(PlateCommands.MovePlate(env.Plates, 2, 0, env.BeginChange));

        Assert.Equal([98, 96, 97, 96], env.Lengths);
        Assert.Equal(0, env.Plates.CurrentIndex);
        Assert.Equal("Undo Move Plate", env.Undo.UndoText);
        env.Undo.Undo();
        Assert.Equal([96, 97, 98, 96], env.Lengths);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(0, 3)]
    [InlineData(3, 0)]
    [InlineData(-1, 0)]
    public void MovePlate_ThatChangesNothingOrPassesTheTrailingPlate_IsRefused(int from, int to)
    {
        var env = new Env();

        Assert.False(PlateCommands.MovePlate(env.Plates, from, to, env.BeginChange));
        Assert.False(env.Undo.CanUndo);
    }

    [Theory]
    [InlineData(2, true, 1)]
    [InlineData(2, false, 3)]
    public void StepTarget_IsOnePlaceUpOrDown(int current, bool up, int expected) =>
        Assert.Equal(expected, PlateCommands.StepTarget(current, up));

    [Theory]
    [InlineData(PlateRotation.Clockwise)]
    [InlineData(PlateRotation.CounterClockwise)]
    public void Rotate_AQuarterTurn_SwapsTheSheetsSides(PlateRotation rotation)
    {
        var env = new Env();
        var plate = env.Nest.Plates[0];

        PlateCommands.Rotate(plate, rotation, env.BeginChange);

        Assert.Equal(new Size(96, 48), plate.Size);
        Assert.Equal("Undo Rotate Plate", env.Undo.UndoText);
        env.Undo.Undo();
        Assert.Equal(new Size(48, 96), env.Nest.Plates[0].Size);
    }

    [Fact]
    public void Rotate_HalfTurn_KeepsTheSizeAndMovesTheParts()
    {
        var env = new Env();
        var plate = env.Nest.Plates[0];
        var before = plate.Parts[0].BoundingBox.Center;

        PlateCommands.Rotate(plate, PlateRotation.HalfTurn, env.BeginChange);

        Assert.Equal(new Size(48, 96), plate.Size);
        Assert.NotEqual(before, plate.Parts[0].BoundingBox.Center);
        Assert.Equal("Undo Rotate Plate", env.Undo.UndoText);
    }

    [Fact]
    public void ResizeToFit_ShrinksThePlateToItsPartsRoundedUp()
    {
        var env = new Env();
        var plate = env.Nest.Plates[0];
        plate.Parts.Add(Square(env.Nest.Drawings.First(), 20, 30));

        PlateCommands.ResizeToFit(plate, 4, env.BeginChange);

        Assert.True(plate.Size.Length < 96);
        Assert.Equal(0, plate.Size.Length % 4, 6);
        Assert.Equal(0, plate.Size.Width % 4, 6);
        Assert.Equal("Undo Resize Plate", env.Undo.UndoText);
    }

    [Fact]
    public void SetAsNestDefault_MakesThePlateTheNestDefault_AndTheTrailingPlateFollows()
    {
        var env = new Env();
        var plate = env.Nest.Plates[1];
        plate.PartSpacing = 0.375;
        env.Undo.Reset();

        PlateCommands.SetAsNestDefault(env.Nest, env.Plates, plate, env.BeginChange);

        Assert.Equal(plate.Size, env.Nest.PlateDefaults.Size);
        Assert.Equal(0.375, env.Nest.PlateDefaults.PartSpacing);
        Assert.Equal(plate.Size, env.Nest.Plates[^1].Size);
        Assert.Equal("Undo Set Nest Default Plate", env.Undo.UndoText);
    }

    [Fact]
    public void NewNestDefaults_TakeThePlateTheSavedCommonLineUsageAndTheNestsMachine()
    {
        var nest = TestNests.OneSquare();
        nest.Units = Units.Millimeters;
        var machine = Guid.NewGuid();
        nest.Machine = new NestMachine(machine, "Laser");
        var plate = nest.Plates[0];
        plate.Quadrant = 3;
        var saved = new NestDefaults { CommonLineUsage = CommonLineUsage.Whenever, MachineId = Guid.NewGuid() };

        var defaults = PlateCommands.NewNestDefaults(nest, plate, saved);

        Assert.Equal(Units.Millimeters, defaults.Units);
        Assert.Equal(plate.Size, defaults.Size);
        Assert.Equal(3, defaults.Quadrant);
        Assert.Equal(CommonLineUsage.Whenever, defaults.CommonLineUsage);
        Assert.Equal(machine, defaults.MachineId);

        nest.Machine = null;
        Assert.Equal(saved.MachineId, PlateCommands.NewNestDefaults(nest, plate, saved).MachineId);
    }

    [Fact]
    public void EditPlate_WritesTheValuesAsOneStep_AndCountsQuantitiesAgain()
    {
        var env = new Env();
        var plate = env.Nest.Plates[0];
        var values = PlateEditValues.FromPlate(plate) with { Quantity = 3, PartSpacing = 0.5 };

        PlateCommands.EditPlate(env.Nest, env.Plates, plate, values, env.BeginChange);

        Assert.Equal(3, plate.Quantity);
        Assert.Equal(0.5, plate.PartSpacing);
        // Three sheets of plate 1 and one each of plates 2 and 3.
        Assert.Equal(5, env.Nest.Drawings.First().Quantity.Nested);
        Assert.Equal("Undo Edit Plate", env.Undo.UndoText);
    }

    [Fact]
    public void EditPlate_Cancelled_RecordsNothing()
    {
        var env = new Env();

        PlateCommands.EditPlate(env.Nest, env.Plates, env.Nest.Plates[0], null, env.BeginChange);

        Assert.False(env.Undo.CanUndo);
    }

    [Fact]
    public void EditPlate_OfAnEmptyPlate_MakesItsSettingsTheNestDefaults()
    {
        var env = new Env();
        var trailing = env.Nest.Plates[^1];
        var values = PlateEditValues.FromPlate(trailing) with { Size = new Size(60, 120), Quadrant = 2 };

        PlateCommands.EditPlate(env.Nest, env.Plates, trailing, values, env.BeginChange);

        Assert.Equal(new Size(60, 120), env.Nest.PlateDefaults.Size);
        Assert.Equal(2, env.Nest.PlateDefaults.Quadrant);
    }
}
