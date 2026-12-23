using System;
using System.IO;
using System.Linq;
using System.Text;
using OpenNest.CNC;
using OpenNest.Geometry;
using OpenNest.Posts.Cincinnati;

namespace OpenNest.Tests.Cincinnati;

/// <summary>
/// The Cincinnati CL post cuts with the nest's cut profile from its machine: the profile's gas
/// picks the G89 library unless the profile names its own, and its lens and nozzle are noted.
/// </summary>
public class CincinnatiCutProfileTests
{
    private static Nest NestOf()
    {
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(new Vector(0, -0.25)));
        program.Codes.Add(new LinearMove(Vector.Zero) { Layer = LayerType.Leadin });
        foreach (var corner in new[] { new Vector(0, 1), new Vector(1, 1), new Vector(1, 0), Vector.Zero })
            program.Codes.Add(new LinearMove(corner) { Layer = LayerType.Cut });
        var plate = new Plate(60, 120);
        plate.Parts.Add(new Part(new Drawing("SYN-SQUARE", program), new Vector(1, 1)));
        var nest = new Nest("N26-0001") { Units = Units.Inches, Thickness = 0.25, Material = new Material("Mild Steel", "", 0) };
        nest.Plates.Add(plate);
        return nest;
    }

    private static CincinnatiPostConfig Config() => new()
    {
        DefaultAssistGas = "O2",
        MaterialLibraries =
        [
            new MaterialLibraryEntry { Material = "Mild Steel", Thickness = 0.25, Gas = "O2", Library = "MS250O2" },
            new MaterialLibraryEntry { Material = "Mild Steel", Thickness = 0.25, Gas = "N2", Library = "MS250N2" },
        ],
        EtchLibraries = [new EtchLibraryEntry { Gas = "N2", Library = "ETCHN2" }],
    };

    private static string Post(Nest nest, PostMachineValues values)
    {
        var post = new CincinnatiPostProcessor(Config());
        post.PrepareForNest(nest);
        if (values != null)
            post.UseMachineValues(nest, values);
        using var stream = new MemoryStream();
        post.Post(nest, stream);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static PostMachineValues With(string gas, string library = "") =>
        new(gas, 0) { CutProfile = new PostCutProfile($"{gas}, 5 lens", "5", "1.5", gas, library) };

    [Fact]
    public void TheProfilesGas_PicksTheLibrary_AndItsLoadIsNoted()
    {
        var output = Post(NestOf(), With("N2"));

        Assert.Contains("MS250N2.lib", output);
        Assert.DoesNotContain("MS250O2", output);
        Assert.Contains("( LENS 5 NOZZLE 1.5 GAS N2 )", output);
    }

    [Fact]
    public void AProfilesOwnLibrary_WinsOverTheLookup()
    {
        var output = Post(NestOf(), With("N2", "MS250N2LENS5"));

        Assert.Contains("MS250N2LENS5.lib", output);
        Assert.DoesNotContain("MS250N2.lib", output);
    }

    [Fact]
    public void WithoutAProfile_TheNestPostsAsBefore()
    {
        var before = Post(NestOf(), null);
        var plain = Post(NestOf(), new PostMachineValues("N2", 0));

        Assert.Contains("MS250O2.lib", plain);
        Assert.DoesNotContain("LENS", plain);
        Assert.Equal(Lines(before), Lines(plain));
    }

    [Fact]
    public void ACutProfileTheMachineLacks_IsRefused()
    {
        var refusal = Assert.Throws<InvalidOperationException>(
            () => Post(NestOf(), new PostMachineValues("O2", 0) { MissingCutProfile = "Ar, 5 lens" }));

        Assert.Contains("\"Ar, 5 lens\"", refusal.Message);
    }

    [Fact]
    public void OperatorNote_CannotCloseItsComment()
    {
        var profile = new PostCutProfile("", "7.5 (HD)", "2.0\tS", "O2", "");

        Assert.Equal("LENS 7.5 [HD] NOZZLE 2.0S GAS O2", profile.OperatorNote("O2"));
    }

    // Everything but the timestamp line, which differs between runs.
    private static string[] Lines(string output) =>
        output.Replace("\r", "").Split('\n').Where(line => !line.Contains(':')).ToArray();
}
