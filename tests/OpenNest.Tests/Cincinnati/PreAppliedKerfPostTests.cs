using System.IO;
using System.Text;
using OpenNest.CNC;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.CutOffs;
using OpenNest.Geometry;
using OpenNest.Posts.Cincinnati;

namespace OpenNest.Tests.Cincinnati;

/// <summary>
/// <see cref="KerfMode.PreApplied"/> through the whole post: paths move by half the plate kerf
/// with no G41/G42, a nest without one kerf is refused, and a refusal found while writing never
/// touches an existing program.
/// </summary>
public class PreAppliedKerfPostTests
{
    /// <summary>A 10x10 square cut CW at (1,2); <paramref name="holeRadius"/> adds a hole call.</summary>
    private static Plate SquarePlate(double? kerf, double? holeRadius = null)
    {
        var pgm = new Program(Mode.Absolute);
        if (holeRadius is { } r)
        {
            var hole = new Program(Mode.Absolute);
            hole.Codes.Add(new RapidMove(Vector.Zero));
            hole.Codes.Add(new LinearMove(new Vector(r, 0)) { Layer = LayerType.Leadin });
            hole.Codes.Add(new ArcMove(new Vector(r, 0), Vector.Zero, RotationType.CCW));
            pgm.Codes.Add(new SubProgramCall { Id = 1, Program = hole, Offset = new Vector(5, 5) });
        }

        pgm.Codes.Add(new RapidMove(new Vector(0, -0.5)));
        pgm.Codes.Add(new LinearMove(Vector.Zero) { Layer = LayerType.Leadin });
        foreach (var corner in new[] { new Vector(0, 10), new Vector(10, 10), new Vector(10, 0), Vector.Zero })
            pgm.Codes.Add(new LinearMove(corner) { Layer = LayerType.Cut });

        var plate = new Plate(60, 120);
        if (kerf is { } k)
            plate.CuttingParameters = new CuttingParameters { Kerf = k };
        plate.Parts.Add(new Part(new Drawing("bracket", pgm), new Vector(1, 2)));
        return plate;
    }

    private static Nest NestOf(params Plate[] plates)
    {
        var nest = new Nest("N26-0001");
        foreach (var plate in plates)
            nest.Plates.Add(plate);
        return nest;
    }

    private static CincinnatiPostConfig Config(KerfMode mode)
    {
        var config = CincinnatiReplay.Config(partSubprograms: false);
        config.KerfCompensation = mode;
        return config;
    }

    [Fact]
    public void PreApplied_MovesThePerimeterByHalfThePlateKerf_WithoutCompensationCodes()
    {
        var output = CincinnatiReplay.Post(NestOf(SquarePlate(0.01)), Config(KerfMode.PreApplied));

        Assert.Contains("N1 G0 X1 Y1.5\n", output);
        Assert.Contains("G1 X0.995 Y2 F#126\n", output);
        Assert.Contains("G1 X0.995 Y12 F#148\n", output);
        Assert.Contains("G2 X1 Y12.005 I", output);
        Assert.Contains("G1 X11 Y12.005", output);
        Assert.Contains("G2 X11.005 Y12 I", output);
        Assert.Contains("G1 X11.005 Y2", output);
        Assert.Contains("G2 X11 Y1.995 I", output);
        Assert.Contains("G1 X1 Y1.995", output);
        Assert.Contains("G2 X0.995 Y2 I0 J0.005\n", output);
        Assert.DoesNotContain("G41", output);
        Assert.DoesNotContain("G42", output);
        Assert.DoesNotContain("G40", output);
    }

    [Fact]
    public void PreApplied_HoleWithARadialLineLeadIn_PostsAFullCircle()
    {
        var output = CincinnatiReplay.Post(
            NestOf(SquarePlate(0.01, holeRadius: 1)), Config(KerfMode.PreApplied));

        Assert.Contains("G1 X0.995 Y0 F#126\n", output);
        Assert.Contains("G3 I-0.995 J0 F[#148*#128]\n", output);
    }

    [Fact]
    public void PreApplied_OffsetsAHeadLockedCutOffParallel_WithItsLockCodes()
    {
        var plate = SquarePlate(0.01);
        plate.CutOffs.Add(new CutOff(new Vector(40, 0), CutOffAxis.Vertical) { HeadLockOvercut = 1.5 });
        plate.RegenerateCutOffs(new CutOffSettings());
        var config = Config(KerfMode.PreApplied);
        config.HeadHeightLockCode = "M150";
        config.HeadHeightUnlockCode = "M151";

        var output = CincinnatiReplay.Post(NestOf(plate), config);

        Assert.Contains("G0 X40 Y0\n", output);
        Assert.Contains("G1 X39.995 Y0 F#126\n", output);
        Assert.Contains("M150\nG1 X39.995 Y61.5\nM151\n", output);
        Assert.DoesNotContain("G1 X40 ", output);
    }

    [Fact]
    public void PreApplied_CornerArcs_PostAtTheLinearFeed_WhenArcFeedratesAreOn()
    {
        var config = Config(KerfMode.PreApplied);
        config.ArcFeedrate = ArcFeedrateMode.Percentages;

        var output = CincinnatiReplay.Post(NestOf(SquarePlate(0.01)), config);

        Assert.Contains("G2 X1 Y12.005 I0.005 J0\n", output);
        Assert.DoesNotMatch(@"G2 [^\n]*F\[#148\*0", output);
    }

    [Fact]
    public void PreApplied_OffsetsThePartSubprogramBody()
    {
        var config = Config(KerfMode.PreApplied);
        config.UsePartSubprograms = true;

        var output = CincinnatiReplay.Post(NestOf(SquarePlate(0.01)), config);

        // The part sub-program is normalized so the lead-in's pierce sits at its origin.
        Assert.Contains("M98 P200 (bracket)", output);
        Assert.Contains(":200\n", output);
        Assert.Contains("N1 G0 X0 Y0\n", output);
        Assert.Contains("G1 X-0.005 Y0.5 F#126\nG1 X-0.005 Y10.5 F#148\n"
            + "G2 X0 Y10.505 I0.005 J0\n", output);
        Assert.Contains("G1 X0 Y0.495\nG2 X-0.005 Y0.5 I0 J0.005\n", output);
        Assert.DoesNotContain("G41", output);
    }

    [Fact]
    public void PreApplied_PlateWithoutKerf_IsRefused()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            CincinnatiReplay.Post(NestOf(SquarePlate(null)), Config(KerfMode.PreApplied)));

        Assert.Contains("plate 1 has no kerf", error.Message);
        Assert.Contains("Kerf compensation to ControllerSide", error.Message);
    }

    [Fact]
    public void PreApplied_PlatesWithDifferentKerfs_AreRefused()
    {
        var nest = NestOf(SquarePlate(0.01), SquarePlate(0.02));

        var error = Assert.Throws<InvalidOperationException>(() =>
            CincinnatiReplay.Post(nest, Config(KerfMode.PreApplied)));

        Assert.Contains("plate 2 has a kerf of 0.02", error.Message);
    }

    [Fact]
    public void RefusalWhileWriting_LeavesTheStreamAndAnExistingProgramUnchanged()
    {
        // The hole is smaller than half the kerf: only the writer finds it.
        var nest = NestOf(SquarePlate(1.2, holeRadius: 0.5));
        var post = new CincinnatiPostProcessor(Config(KerfMode.PreApplied));

        using var stream = new MemoryStream();
        Assert.Throws<InvalidOperationException>(() => post.Post(nest, stream));
        Assert.Equal(0, stream.Length);

        var path = Path.Combine(Path.GetTempPath(), $"opennest-cl-{Guid.NewGuid():N}.cnc");
        var existing = Encoding.ASCII.GetBytes("%\n:1\nM30\n%\n");
        File.WriteAllBytes(path, existing);
        try
        {
            Assert.Throws<InvalidOperationException>(() => post.Post(nest, path));
            Assert.Equal(existing, File.ReadAllBytes(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ControllerSide_IgnoresThePlateKerf()
    {
        var config = Config(KerfMode.ControllerSide);

        Assert.Equal(
            CincinnatiReplay.Post(NestOf(SquarePlate(null, holeRadius: 0.5)), config),
            CincinnatiReplay.Post(NestOf(SquarePlate(0.01, holeRadius: 0.5)), config));
    }
}
