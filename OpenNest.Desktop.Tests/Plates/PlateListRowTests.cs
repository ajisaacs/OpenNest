using OpenNest.Geometry;

namespace OpenNest.Desktop.Tests.Plates;

public class PlateListRowTests
{
    [Fact]
    public void APlateWithParts_ShowsItsNumberSizePartsAndUtilization()
    {
        var nest = TestNests.OneSquare();
        nest.Plates[0].Quantity = 3;
        nest.Plates.Add(new Plate(new Size(48, 96)));

        var rows = PlateListRow.For(nest.Plates);

        Assert.Equal("Plate 1", rows[0].Name);
        Assert.Equal(nest.Plates[0].Size.ToString(4), rows[0].Size);
        Assert.Equal("1 part", rows[0].Parts);
        Assert.Equal($"{nest.Plates[0].Utilization():P0} utilized", rows[0].Utilization);
        Assert.Equal("×3", rows[0].Quantity);
    }

    [Fact]
    public void TheTrailingEmptyPlate_IsTheNewPlate()
    {
        var nest = TestNests.OneSquare();
        nest.Plates.Add(new Plate(new Size(48, 96)));

        var row = PlateListRow.For(nest.Plates, 1);

        Assert.Equal("New plate", row.Name);
        Assert.Equal("Empty", row.Parts);
        Assert.Equal("", row.Utilization);
        Assert.Equal("", row.Quantity);
    }

    [Fact]
    public void AnEmptyPlateBeforeTheEnd_IsNumbered()
    {
        var nest = TestNests.OneSquare();
        nest.Plates.Insert(0, new Plate(new Size(48, 96)));

        var row = PlateListRow.For(nest.Plates, 0);

        Assert.Equal("Plate 1", row.Name);
        Assert.Equal("0 parts", row.Parts);
    }

    [Theory]
    [InlineData(0, true, 3, 0)]
    [InlineData(0, false, 3, 1)]
    [InlineData(2, false, 3, 3)]
    [InlineData(3, true, 3, 3)] // the new-plate row
    [InlineData(-1, false, 3, 3)] // below the rows
    public void DropSlot_IsBeforeOrAfterTheRowUnderThePointer(int row, bool upper, int movable, int expected) =>
        Assert.Equal(expected, PlateListRow.DropSlot(row, upper, movable));

    [Theory]
    [InlineData(0, 3, 2)]
    [InlineData(2, 0, 0)]
    [InlineData(1, 1, 1)]
    public void DropTarget_AccountsForTheDraggedPlatesOwnPlace(int from, int slot, int expected) =>
        Assert.Equal(expected, PlateListRow.DropTarget(from, slot));
}
