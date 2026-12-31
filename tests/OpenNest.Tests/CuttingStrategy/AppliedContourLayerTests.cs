using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using OpenNest.CNC;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Converters;
using OpenNest.Geometry;
using OpenNest.IO;

namespace OpenNest.Tests.CuttingStrategy;

/// <summary>Contours stay on the Cut layer when lead-ins are applied, also in files.</summary>
public class AppliedContourLayerTests
{
    /// <summary>
    /// A 10 x 6 part with a round hole, a square hole and an etched line, with lead-ins applied.
    /// </summary>
    private static Part LedPart()
    {
        var program = new Program();
        program.Codes.Add(new RapidMove(new Vector(4, 3)));
        program.Codes.Add(new ArcMove(new Vector(4, 3), new Vector(3, 3), RotationType.CW));
        AddRing(program, new Vector(6, 2), new Vector(8, 2), new Vector(8, 4), new Vector(6, 4));
        program.Codes.Add(new RapidMove(new Vector(1, 5)));
        program.Codes.Add(new LinearMove(new Vector(2, 5)) { Layer = LayerType.Scribe });
        AddRing(program, new Vector(0, 0), new Vector(10, 0), new Vector(10, 6), new Vector(0, 6));
        var part = new Part(new Drawing("holed", program), new Vector(20, 30));
        part.ApplyLeadIns(new CuttingParameters
        {
            ExternalLeadIn = new LineLeadIn { Length = 0.15, ApproachAngle = 60 },
            InternalLeadIn = new LineLeadIn { Length = 0.15, ApproachAngle = 60 },
        }, Vector.Zero);
        return part;
    }

    private static void AddRing(Program program, params Vector[] corners)
    {
        program.Codes.Add(new RapidMove(corners[0]));
        foreach (var corner in corners.Skip(1).Append(corners[0]))
            program.Codes.Add(new LinearMove(corner));
    }

    private static double Length(IEnumerable<Entity> entities, Layer layer) =>
        entities.Where(e => e.Layer == layer).Sum(e => e.Length);

    [Fact]
    public void Applying_lead_ins_keeps_the_contours_on_the_cut_layer()
    {
        var geometry = ConvertProgram.ToGeometry(LedPart().Program);

        Assert.Equal(32 + 8 + 2 * System.Math.PI, Length(geometry, SpecialLayers.Cut), 6);
        Assert.Equal(3 * 0.15, Length(geometry, SpecialLayers.Leadin), 6);
        Assert.Equal(1, Length(geometry, SpecialLayers.Scribe), 6);
        Assert.DoesNotContain(geometry, e => e.Layer == SpecialLayers.Display);
    }

    [Fact]
    public void A_file_with_contours_saved_as_display_reads_them_as_cuts()
    {
        // As every version from March to December 2026 saved a part with lead-ins.
        const string saved = "G91\nG00X1Y0\nG01X0Y1:LEADIN\nG01X2Y0:DISPLAY\n"
            + "G03X0Y2I0J1:DISPLAY\nG01X1Y0:LEADOUT\nG01X1Y0:DISPLAYPERIMETER\n";

        var program = new ProgramReader(new MemoryStream(Encoding.ASCII.GetBytes(saved))).Read();

        var layers = program.Codes.Where(c => c is LinearMove or ArcMove)
            .Select(c => c is LinearMove line ? line.Layer : ((ArcMove)c).Layer);
        Assert.Equal(new[]
        {
            LayerType.Leadin, LayerType.Cut, LayerType.Cut, LayerType.Leadout,
            LayerType.DisplayPerimeter,
        }, layers);
    }

    [Fact]
    public void The_laser_software_svg_holds_the_contours_of_a_part_with_lead_ins()
    {
        var plate = new Plate(new Size(100, 100));
        plate.Parts.Add(LedPart());
        using var stream = new MemoryStream();

        Svg.ExportPlate(plate, stream, Units.Inches, SvgExportOptions.LaserSoftware);

        var read = new MemoryStream(stream.ToArray());
        var box = SvgBox(read);
        // The outside lead-in reaches at most its length past the part.
        Assert.InRange(box.Length, 10 - 1e-3, 10.15);
        Assert.InRange(box.Width, 6 - 1e-3, 6.15);
    }

    // The drawn size: the view box less its margin of 1% of the longer side at each end.
    private static Size SvgBox(Stream svg)
    {
        var view = System.Xml.Linq.XDocument.Load(svg).Root!.Attribute("viewBox")!.Value
            .Split(' ').Select(v => double.Parse(v, CultureInfo.InvariantCulture))
            .ToArray();
        var margin = System.Math.Max(view[2], view[3]) / 1.02 * 0.01;
        return new Size(view[3] - 2 * margin, view[2] - 2 * margin);
    }
}
