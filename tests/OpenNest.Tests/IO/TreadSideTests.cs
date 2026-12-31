using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using CSMath;
using OpenNest.CutOffs;
using OpenNest.IO;
using Line = ACadSharp.Entities.Line;

namespace OpenNest.Tests.IO;

/// <summary>The side the tread is on is read from a file's notes and follows the drawing.</summary>
public class TreadSideTests
{
    private static Drawing Import(params (string Text, string Layer)[] notes)
    {
        var path = Path.Combine(Path.GetTempPath(), $"tread-{Guid.NewGuid():N}.dxf");
        try
        {
            var document = new CadDocument();
            XYZ[] corners = [new(0, 0, 0), new(10, 0, 0), new(10, 5, 0), new(0, 5, 0)];
            for (var i = 0; i < corners.Length; i++)
                document.Entities.Add(new Line { StartPoint = corners[i], EndPoint = corners[(i + 1) % 4] });
            foreach (var (text, layer) in notes)
                document.Entities.Add(new MText
                {
                    Value = text,
                    Height = 0.25,
                    InsertPoint = new XYZ(2, 2, 0),
                    Layer = document.Layers.TryGetValue(layer, out var known)
                        ? known
                        : new ACadSharp.Tables.Layer(layer),
                });
            using (var writer = new DxfWriter(path, document, false))
                writer.Write();
            return CadImporter.ImportDrawing(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static Drawing RoundTrip(Drawing drawing, Func<string, string>? edit = null)
    {
        var nest = new Nest();
        nest.Drawings.Add(drawing);
        using var stream = new MemoryStream();
        new NestWriter(nest).Write(stream);
        if (edit != null)
            EditJson(stream, edit);
        stream.Position = 0;
        return new NestReader(stream).Read().Drawings.Single();
    }

    private static void EditJson(MemoryStream stream, Func<string, string> edit)
    {
        using var zip = new System.IO.Compression.ZipArchive(
            stream, System.IO.Compression.ZipArchiveMode.Update, leaveOpen: true);
        var entry = zip.GetEntry("nest.json")!;
        string json;
        using (var reader = new StreamReader(entry.Open()))
            json = reader.ReadToEnd();
        entry.Delete();
        using var writer = new StreamWriter(zip.CreateEntry("nest.json").Open());
        writer.Write(edit(json));
    }

    [Theory]
    [InlineData("TREAD SIDE UP", "DISPLAY", TreadSide.Up)]
    [InlineData("TREAD SIDE DOWN", "NOTES", TreadSide.Down)]
    [InlineData("TREAD DOWN", "0", TreadSide.Down)]
    [InlineData(@"\A1;3/16 A36 FLOOR PLATE 50\PTREAD SIDE UP", "DISPLAY", TreadSide.Up)]
    [InlineData("DIAMOND PLATE - 6061-T6", "DISPLAY", TreadSide.NotSet)]
    public void Import_ReadsTheNote_OnAnyLayer(string note, string layer, TreadSide side) =>
        Assert.Equal(side, Import((note, layer)).TreadSide);

    [Fact]
    public void Import_TakesNoSide_FromNotesThatDisagree()
    {
        Assert.Equal(TreadSide.Up, Import(("TREAD SIDE UP", "0"), ("tread up", "NOTES")).TreadSide);
        Assert.Equal(TreadSide.NotSet, Import(("TREAD SIDE UP", "0"), ("TREAD DOWN", "0")).TreadSide);
    }

    [Theory]
    [InlineData("Tread Side: DN", TreadSide.Down)]
    [InlineData("TREAD\nSIDE UP", TreadSide.Up)]
    [InlineData("TREAD PLATE SIDE UP", TreadSide.Up)]
    [InlineData("TREAD SIDE UP/DOWN", TreadSide.NotSet)]
    [InlineData("TREAD SIDE UP OR DOWN", TreadSide.NotSet)]
    [InlineData("TREAD UPSTAIRS", TreadSide.NotSet)]
    [InlineData("STAIR TREAD 10 UP", TreadSide.NotSet)]
    [InlineData("STAIR TREAD\nDOWN 90° R.06", TreadSide.NotSet)]
    [InlineData("TREAD\nDOWN", TreadSide.NotSet)]
    [InlineData("STAIR TREAD - UP 90°", TreadSide.NotSet)]
    [InlineData("STAIR TREAD UP", TreadSide.NotSet)]
    [InlineData("TREAD UP 10 STEPS", TreadSide.NotSet)]
    [InlineData("TREAD DOWN R.06", TreadSide.NotSet)]
    [InlineData("TREAD SIDE UP AND DOWN", TreadSide.NotSet)]
    [InlineData("TREAD SIDE UP & DOWN", TreadSide.NotSet)]
    [InlineData("TREAD SIDE UP, DOWN", TreadSide.NotSet)]
    [InlineData("TREAD SIDE UP-DOWN", TreadSide.NotSet)]
    [InlineData("TREAD SIDE UP OR SIDE DOWN", TreadSide.NotSet)]
    [InlineData("TREAD SIDE UP OR TREAD SIDE DOWN", TreadSide.NotSet)]
    [InlineData("TREAD SIDE UP AND TREAD SIDE DOWN", TreadSide.NotSet)]
    [InlineData("TREAD SIDE UP, TREAD SIDE DOWN", TreadSide.NotSet)]
    [InlineData("TREAD UP/TREAD DOWN", TreadSide.NotSet)]
    [InlineData("TREAD SIDE\nUP 90° R.06", TreadSide.NotSet)]
    [InlineData("DON’T CUT TREAD UP", TreadSide.NotSet)]
    [InlineData("NOT TO SCALE TREAD SIDE UP", TreadSide.Up)]
    [InlineData("DO NOT SCALE - TREAD SIDE DOWN", TreadSide.Down)]
    [InlineData("TREAD UP.", TreadSide.Up)]
    [InlineData("TREAD DOWN. DEBURR", TreadSide.Down)]
    [InlineData("TREAD UP\n3/16 A36", TreadSide.Up)]
    [InlineData("TREAD DOWN\n12 GA", TreadSide.Down)]
    [InlineData("DO NOT CUT TREAD SIDE UP", TreadSide.NotSet)]
    [InlineData("DO NOT DEBURR. TREAD SIDE UP", TreadSide.Up)]
    [InlineData("TREAD SIDE UP / DEBURR ALL EDGES", TreadSide.Up)]
    [InlineData("TREAD SIDE UP OR REJECT", TreadSide.Up)]
    [InlineData("TREAD SIDE UP, BEND DOWN 90°", TreadSide.Up)]
    [InlineData("TREAD SIDE IS UP", TreadSide.Up)]
    [InlineData("TREAD SIDE (DOWN)", TreadSide.Down)]
    [InlineData("TREAD SIDE, UP", TreadSide.Up)]
    [InlineData("TREAD-SIDE UP", TreadSide.Up)]
    [InlineData("TREADPLATE SIDE DOWN", TreadSide.Down)]
    [InlineData("BEND UP 90", TreadSide.NotSet)]
    public void ReadNotes_NeedsTheTreadsSide(string note, TreadSide side) =>
        Assert.Equal(side, TreadPlate.ReadNotes([null!, note]));

    [Theory]
    [InlineData("TREAD SIDE UP", "TREAD SIDE DOWN")]
    [InlineData("50 FLOOR PLATE\nTread side dn, deburr", "50 FLOOR PLATE\nTread side up, deburr")]
    [InlineData("TREAD SIDE UP/DOWN", "TREAD SIDE UP/DOWN")]
    [InlineData("TREAD SIDE UP & DOWN", "TREAD SIDE UP & DOWN")]
    [InlineData("TREAD SIDE (UP)", "TREAD SIDE (DOWN)")]
    [InlineData("TREAD UP/TREAD DOWN", "TREAD DOWN/TREAD UP")]
    [InlineData("BEND UP 90", "BEND UP 90")]
    [InlineData(null, null)]
    public void TurnNoteOver_SwapsOnlyTheTreadsSide(string? note, string? turned) =>
        Assert.Equal(turned, TreadPlate.TurnNoteOver(note!));

    [Theory]
    [InlineData("1025", "Floor Plate", true)]
    [InlineData("1025", "floor plate", true)]
    [InlineData("Tread Plate", "", true)]
    [InlineData("Treadplate", null, true)]
    [InlineData("Aluminum Diamond Plate", null, true)]
    [InlineData("Mild Steel", "Checkered Plate", true)]
    [InlineData("Mild Steel", "CHECKER PL", true)]
    [InlineData("Floor Plates", null, true)]
    [InlineData("Floor_Plate", null, true)]
    [InlineData("Mild Steel", "FLR PL", true)]
    [InlineData("Chequer Plate", null, true)]
    [InlineData("Mild Steel", "CHKD PL", true)]
    [InlineData("Checkered", null, true)]
    [InlineData("Mild Steel", "A786", true)]
    [InlineData("Non-Tread", null, false)]
    [InlineData("No Tread", null, false)]
    [InlineData("Smooth (not tread)", null, false)]
    [InlineData("Treadstone", null, false)]
    [InlineData("Mild Steel", "A36", false)]
    [InlineData("Plate", "HR", false)]
    [InlineData(null, null, false)]
    public void IsTreadPlate_ReadsNameAndGrade(string? name, string? grade, bool expected) =>
        Assert.Equal(expected, TreadPlate.IsTreadPlate(new Material(name!, grade!)));

    [Theory]
    [InlineData(TreadSide.Up)]
    [InlineData(TreadSide.Down)]
    public void ANest_KeepsTheSide(TreadSide side)
    {
        var drawing = Import();
        drawing.TreadSide = side;
        Assert.Equal(side, RoundTrip(drawing).TreadSide);
    }

    [Fact]
    public void ANest_LeavesOutASideNotSet_AndReadsAnUnknownOneAsNotSet()
    {
        var json = "";
        Assert.Equal(TreadSide.NotSet, RoundTrip(Import(), text => json = text).TreadSide);
        Assert.DoesNotContain("treadSide", json);

        var drawing = Import(("TREAD UP", "0"));
        Assert.Equal(TreadSide.NotSet, RoundTrip(drawing, text =>
        {
            Assert.Contains("\"treadSide\": \"up\"", text);
            return text.Replace("\"treadSide\": \"up\"", "\"treadSide\": \"sideways\"");
        }).TreadSide);
    }

    [Fact]
    public void ApplyEdit_AndSplit_KeepTheSide()
    {
        var drawing = Import();
        CadImporter.ApplyEdit(drawing, Import(("TREAD DOWN", "0")));
        Assert.Equal(TreadSide.Down, drawing.TreadSide);

        var pieces = DrawingSplitter.Split(
            drawing, [new SplitLine(5, CutOffAxis.Vertical)], new SplitParameters());
        Assert.Equal(2, pieces.Count);
        Assert.All(pieces, piece => Assert.Equal(TreadSide.Down, piece.TreadSide));
    }
}
