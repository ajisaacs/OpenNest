using OpenNest.CNC;
using OpenNest.Diagnostics;
using OpenNest.Engine.Fill;
using OpenNest.Engine.Jobs.Placement;
using OpenNest.Engine.Tests.Jobs;
using OpenNest.Geometry;

namespace OpenNest.Engine.Tests;

/// <summary>
/// Fill in the pocket two interlocked L brackets leave: the largest box in it stops short of
/// the brackets' rounded inside corners, so a fill of the box alone holds 6 of the 1 x 1.78
/// parts. Dropping the box's parts past the corner and filling the room left beside them holds 8.
/// </summary>
public class PocketFillTests
{
    private const double PartLength = 1.778816348;

    [Fact]
    public void FillsThePocketBesideTheBoxBetweenTwoBrackets()
    {
        var (plate, part) = BracketPair();
        var box = PocketBox(plate);

        var parts = Fill(plate, part, box);

        Assert.Equal(8, parts.Count);
        Assert.Empty(LayoutFindings(plate, parts));
    }

    [Fact]
    public void LeavesAFillAwayFromOtherPartsAsTheBoxFillPlacedIt()
    {
        // The same box with no brackets around it: no pocket, so the fill is the box's own.
        var (bracketPlate, part) = BracketPair();
        var box = PocketBox(bracketPlate);
        var plate = new Plate(new Size(60, 60)) { PartSpacing = 0.25 };
        var far = new Drawing("Far", TestDrawingFactory.Rectangle(1, 1));
        plate.Parts.Add(new Part(far, new Vector(50, 50)));

        var parts = Fill(plate, part, box);
        var plain = PlateFillService.FillGroup("Lattice", plate, new List<Part> { part }, box, null,
            CancellationToken.None);
        Compactor.Settle(plain, box, plate.PartSpacing);

        Assert.Equal(plain.Count, parts.Count);
        Assert.All(parts.Zip(plain), pair =>
        {
            Assert.Equal(0, pair.First.Location.DistanceTo(pair.Second.Location), 12);
            Assert.Equal(pair.Second.Rotation, pair.First.Rotation, 12);
        });
    }

    private static List<Part> Fill(Plate plate, Part part, Box box) =>
        PlateFillService.FillGroup("Lattice", plate, new List<Part> { part }, null, box,
            result => Compactor.Settle(result, box, plate.PartSpacing), null,
            CancellationToken.None).Parts;

    /// <summary>The desktop Fill's box: the larger of the two at a point in the pocket.</summary>
    private static Box PocketBox(Plate plate)
    {
        var finder = new FreeAreaFinder(plate);
        var point = new Vector(4.75, 6.15);
        var upFirst = finder.LargestBox(point, sidewaysFirst: false);
        var sidewaysFirst = finder.LargestBox(point, sidewaysFirst: true);
        return sidewaysFirst.Area() > upFirst.Area() ? sidewaysFirst : upFirst;
    }

    /// <summary>
    /// A 10 x 12.5 sheet holding two 9 x 9 L brackets (2.5 legs, inside corner rounded at
    /// radius 1), the second turned half a turn so their legs close a 3.5 x 6.3 pocket at the
    /// 0.25 spacing, and the part to fill it with.
    /// </summary>
    private static (Plate Plate, Part Part) BracketPair()
    {
        var plate = new Plate(new Size(12.5, 10)) { PartSpacing = 0.25 };
        plate.EdgeSpacing = new Spacing(0.25, 0.25, 0.25, 0.25);
        var bracket = new Drawing("Bracket", Bracket());
        plate.Parts.Add(PlacedAt(new Part(bracket), 0, new Vector(0.25, 0.25)));
        plate.Parts.Add(PlacedAt(new Part(bracket), System.Math.PI, new Vector(0.25, 3.05)));
        var angle = new Drawing("Angle", TestDrawingFactory.Rectangle(1, PartLength));
        return (plate, new Part(angle));
    }

    private static Part PlacedAt(Part part, double rotation, Vector corner)
    {
        if (rotation != 0)
            part.Rotate(rotation);
        part.Offset(corner - part.BoundingBox.Location);
        return part;
    }

    private static Program Bracket()
    {
        var program = new Program();
        program.MoveTo(0, 0);
        program.LineTo(9, 0);
        program.LineTo(9, 2.5);
        program.LineTo(3.5, 2.5);
        program.ArcTo(2.5, 3.5, 3.5, 3.5, RotationType.CW);
        program.LineTo(2.5, 9);
        program.LineTo(0, 9);
        program.LineTo(0, 0);
        return program;
    }

    private static List<PostVerificationFinding> LayoutFindings(Plate plate, List<Part> parts)
    {
        var nest = new Nest();
        nest.Plates.Add(plate);
        plate.Parts.AddRange(parts);
        return PostVerificationAnalyzer.Analyze(nest).Findings
            .Where(finding => finding.Kind is PostVerificationKind.PartSpacing
                or PostVerificationKind.Overlap or PostVerificationKind.OffPlate
                or PostVerificationKind.EdgeSpacing)
            .ToList();
    }
}
