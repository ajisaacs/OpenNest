using OpenNest.CNC;
using OpenNest.CommonLines;
using OpenNest.Data;
using OpenNest.Desktop.Tests.Drawings;
using OpenNest.Geometry;
using OpenNest.Undo;

namespace OpenNest.Desktop.Tests.Forms;

public class NestCommandsTests
{
    /// <summary>A nest window's state: one plate with a part, the trailing empty plate and a history.</summary>
    private sealed class Env
    {
        public Env(Action<Nest>? arrange = null)
        {
            var nest = TestNests.OneSquare();
            arrange?.Invoke(nest);
            nest.PlateDefaults.Size = new Size(48, 96);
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
    }

    [Fact]
    public void EditNestInfo_IsOneNestInfoStep_TheTrailingPlateFollows_AndUndoes()
    {
        var env = new Env();
        var values = NestInfoValues.FromNest(env.Nest) with { Customer = "Acme", SizeText = "60 x 120" };
        var applied = false;

        var changed = NestCommands.EditNestInfo(env.Nest, env.Plates, values, null, env.BeginChange,
            () => applied = true);

        Assert.True(changed);
        Assert.True(applied);
        Assert.Equal("Acme", env.Nest.Customer);
        Assert.Equal(new Size(60, 120), env.Nest.PlateDefaults.Size);
        Assert.Equal(new Size(60, 120), env.Nest.Plates[^1].Size);
        Assert.Equal(new Size(48, 96), env.Nest.Plates[0].Size);
        Assert.Equal("Undo Nest Info", env.Undo.UndoText);

        env.Undo.Undo();
        Assert.Equal(new Size(48, 96), env.Nest.PlateDefaults.Size);
        Assert.NotEqual("Acme", env.Nest.Customer);
    }

    [Fact]
    public void EditNestInfo_OfOnlyTheIdentity_RecordsNothing_ButKeepsIt()
    {
        var env = new Env();
        var values = NestInfoValues.FromNest(env.Nest) with { Name = "renamed", Status = NestStatus.HasBeenCut };

        var changed = NestCommands.EditNestInfo(env.Nest, env.Plates, values, null, env.BeginChange);

        Assert.False(changed);
        Assert.Equal(0, env.Steps);
        Assert.Equal("renamed", env.Nest.Name);
        Assert.Equal(NestStatus.HasBeenCut, env.Nest.Status);
    }

    [Fact]
    public void NewNestDefaults_TakeTheNestsMachine_OrTheSavedOne()
    {
        var env = new Env();
        env.Nest.CommonLineUsage = CommonLineUsage.Whenever;
        var saved = new NestDefaults { MachineId = Guid.NewGuid() };

        var withoutMachine = NestCommands.NewNestDefaults(env.Nest, saved);
        Assert.Equal(saved.MachineId, withoutMachine.MachineId);
        Assert.Equal(CommonLineUsage.Whenever, withoutMachine.CommonLineUsage);
        Assert.Equal(new Size(48, 96), withoutMachine.Size);

        var machine = Guid.NewGuid();
        env.Nest.Machine = new NestMachine(machine, "Laser");
        Assert.Equal(machine, NestCommands.NewNestDefaults(env.Nest, saved).MachineId);
    }

    [Fact]
    public void ClearNest_IsOneClearNestStep_LeavingOneEmptyPlate_AndUndoes()
    {
        var env = new Env();
        var before = env.Nest.Plates.Count;

        NestCommands.ClearNest(env.Plates, env.BeginChange);

        Assert.Single(env.Nest.Plates);
        Assert.Empty(env.Nest.Plates[0].Parts);
        Assert.Equal("Undo Clear Nest", env.Undo.UndoText);
        env.Undo.Undo();
        Assert.Equal(before, env.Nest.Plates.Count);
        Assert.Single(env.Nest.Plates[0].Parts);
    }

    [Fact]
    public void RemoveImportedLeadIns_IsOneStep_LeavingThePartInPlace_AndUndoes()
    {
        var env = new Env(AddPartWithAnImportedLeadIn);
        var part = env.Nest.Plates[0].Parts[1];
        var pose = (part.Location, part.Rotation);
        Assert.Equal("Lead-ins drawn as cut geometry were found on 1 drawing:\n\n"
            + "1001 A01 PT01: 1 cutout (1 part on plate 1)\n\n"
            + "Remove them? The parts stay where they are. Lead-ins already applied to those parts are "
            + "removed too, so plan cutting again afterward.",
            NestCommands.RemoveImportedLeadInsQuestion(ImportedLeadIns.Find(env.Nest)));

        var removed = NestCommands.RemoveImportedLeadIns(env.Nest, env.BeginChange);

        Assert.Equal(1, removed.Contours);
        Assert.Equal("Undo Remove Imported Lead-Ins", env.Undo.UndoText);
        Assert.Equal(0, ImportedLeadIns.Count(part.Program));
        Assert.Equal(pose, (part.Location, part.Rotation));

        env.Undo.Undo();
        var restored = env.Nest.Plates[0].Parts[1];
        Assert.Equal(1, ImportedLeadIns.Count(restored.BaseDrawing.Program));
        Assert.Equal(1, ImportedLeadIns.Count(restored.Program));
        Assert.Equal(pose, (restored.Location, restored.Rotation));

        env.Undo.Redo();
        Assert.False(ImportedLeadIns.Find(env.Nest).Any);
    }

    [Fact]
    public void RemoveImportedLeadIns_WithNoneInTheNest_RecordsNothing()
    {
        var env = new Env();

        var removed = NestCommands.RemoveImportedLeadIns(env.Nest, env.BeginChange);

        Assert.False(removed.Any);
        Assert.Equal(0, env.Steps);
    }

    [Fact]
    public void RemoveImportedLeadIns_OnACutNest_IsRefusedAndReportsNothingRemoved()
    {
        var env = new Env(nest =>
        {
            AddPartWithAnImportedLeadIn(nest);
            nest.Status = NestStatus.HasBeenCut;
        });
        var refused = new List<string>();
        env.Undo.EditRefused += (_, label) => refused.Add(label);

        var removed = NestCommands.RemoveImportedLeadIns(env.Nest, env.BeginChange);

        Assert.False(removed.Any);
        Assert.Equal(1, ImportedLeadIns.Find(env.Nest).Contours);
        Assert.Equal(0, env.Steps);
        Assert.Equal(new[] { NestCommands.RemoveImportedLeadInsLabel }, refused);
    }

    [Fact]
    public void RemoveImportedLeadInsQuestion_NamesAFewDrawingsAndCountsTheRest()
    {
        var found = new ImportedLeadInSummary(Enumerable.Range(1, 5)
            .Select(index => new ImportedLeadInDrawing(new Drawing($"1001 A01 PT0{index}"), index, 0, 0, []))
            .ToArray());

        var question = NestCommands.RemoveImportedLeadInsQuestion(found, maxDrawings: 2);

        Assert.Contains("found on 5 drawings", question);
        Assert.Contains("1001 A01 PT02: 2 cutouts (not placed)", question);
        Assert.DoesNotContain("PT03", question);
        Assert.Contains("... and 3 more.", question);
    }

    // A 10 x 10 part with a 2 x 2 cutout pierced at its center: a line to the cutout's edge, the
    // cutout, and the same line back.
    private static void AddPartWithAnImportedLeadIn(Nest nest)
    {
        var program = new Program();
        program.MoveTo(0, 0);
        program.LineTo(10, 0); program.LineTo(10, 10); program.LineTo(0, 10); program.LineTo(0, 0);
        program.MoveTo(5, 5);
        program.LineTo(5, 4);
        program.LineTo(6, 4); program.LineTo(6, 6); program.LineTo(4, 6); program.LineTo(4, 4); program.LineTo(5, 4);
        program.LineTo(5, 5);
        var drawing = new Drawing("1001 A01 PT01", program);
        drawing.Quantity.Required = 1;
        nest.Drawings.Add(drawing);
        nest.Plates[0].Parts.Add(new Part(drawing, new Vector(20, 20)));
    }

    [Fact]
    public void FixOutlines_OnACutNest_IsRefusedAndKeepsTheGap()
    {
        var env = new Env(nest =>
        {
            OutlineGapNests.Open(nest, nest.Drawings.First(), 0.00005);
            nest.Status = NestStatus.HasBeenCut;
        });

        var changed = DrawingCommands.FixOutlines(env.Nest.Drawings.ToList(), env.Nest.Plates.ToList(),
            env.Nest.Units, env.BeginChange);

        Assert.False(changed);
        Assert.Single(OutlineGaps.Find(env.Nest.Drawings.First(), env.Nest.Units));
        Assert.Equal(0, env.Steps);
    }

    [Fact]
    public void OutlineGapQuestion_SaysWhatIsLeftAlone()
    {
        var drawing = new Drawing("1001 A01 PT01")
        {
            Library = new DrawingLibraryLink("http://server", Guid.NewGuid(), 1,
            CutType.Laser, 0.25, "Mild Steel", "A36", Units.Inches, "", new string('a', 64))
        };
        var report = new OutlineGapReport(drawing,
            [new OutlineGap(Vector.Zero, new Vector(0.0005, 0), null), new OutlineGap(Vector.Zero, new Vector(2, 0), "Too wide.")],
            UpdatedParts: 1, KeptParts: 2);

        var question = OutlineGapText.Question([report], Units.Inches);

        Assert.Contains("1 placed part will use the closed outline.", question);
        Assert.Contains("2 parts with lead-ins will not change.", question);
        Assert.Contains("1001 A01 PT01: 2 in at X 2, Y 0. Too wide.", question);
        Assert.Contains("Drawing Library's copy keeps the gap", question);
    }

    [Fact]
    public void ClearNest_OfAnEmptyNest_RecordsNothing()
    {
        var env = new Env();
        NestCommands.ClearNest(env.Plates, env.BeginChange);
        var steps = env.Steps;

        NestCommands.ClearNest(env.Plates, env.BeginChange);

        Assert.Equal(steps, env.Steps);
    }
}
