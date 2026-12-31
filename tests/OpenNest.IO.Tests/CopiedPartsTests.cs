using OpenNest.CNC;
using OpenNest.CutOffs;
using OpenNest.Geometry;

namespace OpenNest.IO.Tests;

/// <summary>Parts copied from one nest paste into another with exact copies of their drawings.</summary>
public class CopiedPartsTests
{
    private const double Kerf = 0.012;

    private static Drawing Rectangle(string name, double length = 6)
    {
        var program = new Program();
        program.Codes.Add(new RapidMove(0, 0));
        program.Codes.Add(new LinearMove(length, 0));
        program.Codes.Add(new LinearMove(length, 12));
        program.Codes.Add(new LinearMove(0, 12));
        program.Codes.Add(new LinearMove(0, 0));
        return new Drawing(name, program);
    }

    private static (Nest Nest, Plate Plate, Drawing Drawing) Source()
    {
        var nest = new Nest("N26-0001") { Units = Units.Inches, Thickness = 0.1196 };
        var drawing = Rectangle("bracket");
        drawing.Quantity.Required = 7;
        drawing.Customer = "acme";
        drawing.Priority = 3;
        nest.Drawings.Add(drawing);
        var plate = nest.CreatePlate();
        plate.Size = new Geometry.Size(48, 96);
        var rotated = new Part(drawing, new Vector(20, 30));
        rotated.Rotate(OpenNest.Math.Angle.HalfPI);
        plate.Parts.Add(new Part(drawing, new Vector(1, 1)));
        plate.Parts.Add(rotated);
        return (nest, plate, drawing);
    }

    private static Nest Target(Units units = Units.Inches)
    {
        var nest = new Nest("N26-0002") { Units = units, Thickness = 0.12 };
        nest.Drawings.Add(Rectangle("other", 9));
        var plate = nest.CreatePlate();
        plate.Size = new Geometry.Size(48, 96);
        return nest;
    }

    [Theory]
    [InlineData("Floor Plate", TreadSide.Up, TreadSide.Down, "up where it was copied and down in this nest")]
    [InlineData("Floor Plate", TreadSide.Up, TreadSide.NotSet, "up where it was copied and not set in this nest")]
    [InlineData("Floor Plate", TreadSide.NotSet, TreadSide.Down, null)]
    [InlineData("Floor Plate", TreadSide.Up, TreadSide.Up, null)]
    [InlineData("A36", TreadSide.Up, TreadSide.Down, null)]
    public void OnTreadPlate_ADrawingWithItsTreadOnAnotherSideIsRefused(
        string grade, TreadSide copiedSide, TreadSide side, string? refusal)
    {
        var (source, plate, drawing) = Source();
        drawing.TreadSide = copiedSide;
        var copied = CopiedParts.Capture(source, plate, plate.Parts)!;
        var target = Target();
        target.Material = new Material("Mild Steel", grade);
        var existing = Rectangle("bracket");
        existing.TreadSide = side;
        target.Drawings.Add(existing);

        var paste = copied.PlanPaste(target);

        Assert.Equal(refusal != null, paste.IsRefused);
        if (refusal != null)
            Assert.Contains(refusal, paste.Refusal);
    }

    [Fact]
    public void PasteIntoAnotherNest_AddsAnExactCopyOfTheDrawing_AndPlacesThePartsWhereTheyWere()
    {
        var (source, plate, drawing) = Source();
        var copied = CopiedParts.Capture(source, plate, plate.Parts)!;
        var target = Target();

        var paste = copied.PlanPaste(target);
        var placed = paste.PlaceInPlace(target.Plates[0]);

        Assert.False(paste.IsRefused);
        var copy = Assert.Single(paste.AddedDrawings);
        Assert.NotSame(drawing, copy);
        Assert.Contains(copy, target.Drawings);
        Assert.Equal("bracket", copy.Name);
        Assert.Equal("acme", copy.Customer);
        Assert.Equal(3, copy.Priority);
        Assert.Equal(7, copy.Quantity.Required);
        Assert.Equal(2, copy.Quantity.Nested);
        Assert.Equal(2, drawing.Quantity.Nested);
        Assert.Equal(plate.Parts.Select(p => (p.Location, p.Rotation, p.BoundingBox.Width, p.BoundingBox.Length)),
            placed.Select(p => (p.Location, p.Rotation, p.BoundingBox.Width, p.BoundingBox.Length)));
        Assert.All(placed, p => Assert.Same(copy, p.BaseDrawing));
        Assert.Equal(placed, target.Plates[0].Parts);
    }

    [Fact]
    public void ASecondPasteUsesTheDrawingTheFirstAdded()
    {
        var (source, plate, _) = Source();
        var copied = CopiedParts.Capture(source, plate, plate.Parts)!;
        var target = Target();
        copied.PlanPaste(target).PlaceInPlace(target.Plates[0]);
        var added = target.Drawings.Single(d => d.Name == "bracket");

        var second = copied.PlanPaste(target);

        Assert.Empty(second.AddedDrawings);
        Assert.Same(added, Assert.Single(second.MatchedDrawings));
        Assert.All(second.Parts, p => Assert.Same(added, p.BaseDrawing));
        Assert.Equal(7, added.Quantity.Required);
    }

    [Fact]
    public void TheSameDrawingInTheTarget_IsUsed_WhateverItsQuantityAndSettings()
    {
        var (source, plate, _) = Source();
        var copied = CopiedParts.Capture(source, plate, plate.Parts)!;
        var target = Target();
        var own = Rectangle("bracket");
        own.Quantity.Required = 2;
        own.Priority = 0;
        target.Drawings.Add(own);

        var paste = copied.PlanPaste(target);

        Assert.Empty(paste.AddedDrawings);
        Assert.Same(own, Assert.Single(paste.MatchedDrawings));
        Assert.All(paste.Parts, p => Assert.Same(own, p.BaseDrawing));
        Assert.Equal(2, own.Quantity.Required);
    }

    [Fact]
    public void ADifferentDrawingWithTheSameName_RefusesThePaste()
    {
        var (source, plate, _) = Source();
        var copied = CopiedParts.Capture(source, plate, plate.Parts)!;
        var target = Target();
        target.Drawings.Add(Rectangle("bracket", 8));
        var before = target.Drawings.Count;

        var paste = copied.PlanPaste(target);

        Assert.True(paste.IsRefused);
        Assert.Contains("'bracket'", paste.Refusal);
        Assert.Empty(paste.Parts);
        Assert.Throws<InvalidOperationException>(paste.AddDrawings);
        Assert.Equal(before, target.Drawings.Count);
    }

    [Fact]
    public void OtherUnits_RefuseThePaste()
    {
        var (source, plate, _) = Source();
        var copied = CopiedParts.Capture(source, plate, plate.Parts)!;

        var paste = copied.PlanPaste(Target(Units.Millimeters));

        Assert.True(paste.IsRefused);
        Assert.Contains("millimeters", paste.Refusal);
    }

    [Fact]
    public void EditsToTheSourceAfterCopying_DoNotReachThePaste()
    {
        var (source, plate, drawing) = Source();
        var copied = CopiedParts.Capture(source, plate, plate.Parts)!;
        drawing.Quantity.Required = 99;
        drawing.Customer = "changed";
        plate.Parts[0].Offset(10, 10);

        var paste = copied.PlanPaste(Target());

        var copy = Assert.Single(paste.AddedDrawings);
        Assert.Equal(7, copy.Quantity.Required);
        Assert.Equal("acme", copy.Customer);
        Assert.Equal(new Vector(1, 1), paste.Parts[0].Location);
    }

    [Fact]
    public void PartStateAndCommonLinesComeAlong_AndCutOffsStayBehind()
    {
        var nest = new Nest("source") { Units = Units.Inches };
        var drawing = Rectangle("rect");
        nest.Drawings.Add(drawing);
        var plate = nest.CreatePlate();
        plate.Size = new Geometry.Size(60, 60);
        var left = new Part(drawing, new Vector(1, 1)) { LeadInsLocked = true, DrawingPinsOff = true };
        var right = new Part(drawing, new Vector(7 + Kerf, 1));
        plate.Parts.Add(left);
        plate.Parts.Add(right);
        plate.CutOffs.Add(new CutOff(new Vector(40, 0), CutOffAxis.Vertical));
        plate.RegenerateCutOffs(new CutOffSettings());
        plate.JoinCommonLine(new[] { left, right }, Kerf);
        Assert.Contains(plate.Parts, p => p.BaseDrawing.IsCutOff);

        var copied = CopiedParts.Capture(nest, plate, plate.Parts)!;
        var target = Target();
        var placed = copied.PlanPaste(target).PlaceInPlace(target.Plates[0]);

        Assert.Equal(2, copied.Count);
        Assert.Equal(new[] { "rect" }, copied.DrawingNames);
        Assert.True(placed[0].LeadInsLocked);
        Assert.True(placed[0].DrawingPinsOff);
        var group = Assert.Single(target.Plates[0].CommonLines);
        Assert.Equal(Kerf, group.Kerf);
        Assert.Equal(placed, group.Members);
        Assert.DoesNotContain(target.Drawings, d => d.IsCutOff);
    }

    [Fact]
    public void OnlyCutOffsSelected_CopiesNothing()
    {
        var nest = new Nest("source") { Units = Units.Inches };
        var plate = nest.CreatePlate();
        plate.Size = new Geometry.Size(60, 60);
        plate.CutOffs.Add(new CutOff(new Vector(40, 0), CutOffAxis.Vertical));
        plate.RegenerateCutOffs(new CutOffSettings());

        Assert.Null(CopiedParts.Capture(nest, plate, plate.Parts));
    }
}
