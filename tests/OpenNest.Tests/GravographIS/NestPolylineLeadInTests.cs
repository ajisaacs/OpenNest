using System.Linq;
using OpenNest.CNC;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Geometry;
using OpenNest.Math;
using OpenNest.Posts.GravographIS;

namespace OpenNest.Tests.GravographIS;

/// <summary>What the Gravograph post cuts of a part with lead-ins applied.</summary>
public class NestPolylineLeadInTests
{
    /// <summary>A 10 x 6 plate at (20, 30) with a hole of radius 1 at its (3, 3).</summary>
    private static Nest NestWithHole()
    {
        var program = new Program();
        program.Codes.Add(new RapidMove(new Vector(4, 3)));
        program.Codes.Add(new ArcMove(new Vector(4, 3), new Vector(3, 3), RotationType.CW));
        program.Codes.Add(new RapidMove(new Vector(0, 0)));
        foreach (var corner in new[]
        {
            new Vector(10, 0), new Vector(10, 6), new Vector(0, 6), new Vector(0, 0),
        })
            program.Codes.Add(new LinearMove(corner));
        var drawing = new Drawing("holed", program);
        var nest = new Nest { Name = "engraved" };
        nest.Drawings.Add(drawing);
        var plate = new Plate(new Size(100, 100));
        plate.Parts.Add(new Part(drawing, new Vector(20, 30)));
        nest.Plates.Add(plate);
        return nest;
    }

    private static void ApplyLeads(Nest nest) =>
        nest.Plates[0].Parts[0].ApplyLeadIns(new CuttingParameters
        {
            ExternalLeadIn = new LineLeadIn { Length = 0.15, ApproachAngle = 60 },
            InternalLeadIn = new LineLeadIn { Length = 0.15, ApproachAngle = 60 },
        }, Vector.Zero);

    private static double CutLength(Nest nest)
    {
        var post = new GravographISPostProcessor();
        return post.BuildPasses(post.Extractor.ExtractLayered(nest))
            .SelectMany(pass => pass.Polylines)
            .Sum(line => line.Zip(line.Skip(1), (a, b) => a.DistanceTo(b)).Sum());
    }

    [Fact]
    public void A_part_with_lead_ins_is_cut_whole()
    {
        var nest = NestWithHole();
        var clean = CutLength(nest);
        Assert.InRange(clean, 32 + 2 * System.Math.PI - 0.05, 32 + 2 * System.Math.PI);

        ApplyLeads(nest);

        // The outline and the hole, and a 0.15 lead-in into each.
        Assert.Equal(clean + 0.3, CutLength(nest), 2);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Turned_parts_and_shared_hole_programs_keep_every_cut(int quarterTurns)
    {
        var nest = NestWithHole();
        var plate = nest.Plates[0];
        ApplyLeads(nest);
        var expected = CutLength(nest);
        var hole = new Vector(23, 33);
        var part = plate.Parts[0];
        part.Rotate(quarterTurns * Angle.HalfPI, hole);

        Assert.Equal(expected, CutLength(nest), 6);
        Assert.Contains(new GravographISPostProcessor().Extractor.ExtractLayered(nest),
            l => l.Points.Count > 8
                && l.Points.All(p => System.Math.Abs(p.DistanceTo(hole) - 1) < 1e-6));
    }

    [Fact]
    public void A_hole_with_a_lead_in_is_cut_in_its_place()
    {
        var nest = NestWithHole();
        ApplyLeads(nest);

        var lines = new GravographISPostProcessor().Extractor.ExtractLayered(nest);

        // The hole is at (23, 33) on the plate; its points lie on or, for the lead-in, inside it.
        var hole = lines.Where(l => l.Points.All(p => p.DistanceTo(new Vector(23, 33)) < 1.001))
            .ToList();
        Assert.NotEmpty(hole);
        Assert.Contains(hole.SelectMany(l => l.Points),
            p => System.Math.Abs(p.DistanceTo(new Vector(23, 33)) - 1) < 1e-6);
    }

    [Fact]
    public void Cuts_that_run_into_and_out_of_a_sub_program_keep_their_places()
    {
        var hole = new Program();
        hole.Codes.Add(new RapidMove(new Vector(1, 0)));
        hole.Codes.Add(new LinearMove(new Vector(1, 2)));
        var program = new Program();
        program.Codes.Add(new RapidMove(new Vector(0, 0)));
        program.Codes.Add(new LinearMove(new Vector(3, 0)));
        program.Codes.Add(new SubProgramCall { Id = 1, Program = hole, Offset = new Vector(5, 5) });
        program.Codes.Add(new LinearMove(new Vector(9, 7)));
        var part = new Part(new Drawing("called", program), new Vector(20, 30));

        var lines = new NestPolylineExtractor().ExtractPart(part);

        Assert.Equal(3, lines.Count);
        Assert.Equal(new[] { new Vector(20, 30), new Vector(23, 30) }, lines[0]);
        Assert.Equal(new[] { new Vector(26, 35), new Vector(26, 37) }, lines[1]);
        Assert.Equal(new[] { new Vector(26, 37), new Vector(29, 37) }, lines[2]);
    }
}
