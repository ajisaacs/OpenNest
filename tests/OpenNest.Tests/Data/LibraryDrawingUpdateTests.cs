using System.Security.Cryptography;
using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.CutOffs;
using OpenNest.Data;
using OpenNest.Geometry;

namespace OpenNest.Tests.Data;

public class LibraryDrawingUpdateTests
{
    private const string Server = "http://library.test:8090";
    private const double Quarter = System.Math.PI / 2;
    private static readonly Guid LibraryId = Guid.Parse("3f1e2d4c-5b6a-4987-8a1b-2c3d4e5f6a7b");

    /// <summary>A rectangle whose lower-left corner is at <paramref name="x"/>, <paramref name="y"/>, cut from that corner.</summary>
    private static Program Rectangle(double length, double width, double x = 0, double y = 0)
    {
        var program = new Program();
        program.MoveTo(x, y);
        program.LineTo(x + length, y);
        program.LineTo(x + length, y + width);
        program.LineTo(x, y + width);
        program.LineTo(x, y);
        return program;
    }

    private static DrawingLibraryLink Link(int revision = 1, Guid? id = null, string server = Server) =>
        new(server, id ?? LibraryId, revision, CutType.Laser, 0.25, "Synthetic Steel", "Grade A", Units.Inches, "", "");

    private static Drawing NestDrawing(string name = "1001 A01 PT01", DrawingLibraryLink? link = null)
    {
        var drawing = new Drawing(name, Rectangle(4, 2)) { Library = link ?? Link(), Color = System.Drawing.Color.Teal };
        drawing.Quantity.Required = 7;
        return drawing;
    }

    private static Nest NestWith(params Drawing[] drawings)
    {
        var nest = new Nest("N26-0001")
        {
            Units = Units.Inches,
            Thickness = 0.25,
            Material = new Material("Synthetic Steel", "Grade A"),
        };
        foreach (var drawing in drawings)
            nest.Drawings.Add(drawing);
        return nest;
    }

    private static Plate AddPlate(Nest nest, params Part[] parts)
    {
        var plate = nest.CreatePlate();
        plate.Size = new Size(48, 96);
        plate.Quantity = 2;
        plate.PartSpacing = 0.25;
        plate.EdgeSpacing = new Spacing(0, 0);
        foreach (var part in parts)
            plate.Parts.Add(part);
        return plate;
    }

    private static Part Place(Drawing drawing, double x, double y, double rotation = 0)
    {
        var part = new Part(drawing);
        part.Rotate(rotation);
        part.Location = new Vector(x, y);
        return part;
    }

    private static LibraryUpdateRequest Request(Drawing drawing, Program? program = null, int revision = 2,
        Action<DrawingLibraryRecord>? change = null, Units packageUnits = Units.Inches, Action<Drawing>? package = null)
    {
        var bytes = new byte[] { (byte)'P', (byte)'K', (byte)revision };
        var record = new DrawingLibraryRecord
        {
            Id = drawing.Library?.Id ?? LibraryId,
            Revision = revision,
            Name = drawing.Name,
            Customer = "Acme",
            MaterialName = "Synthetic Steel",
            MaterialGrade = "Grade A",
            Thickness = 0.25,
            Units = Units.Inches,
            PackageSha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
        };
        change?.Invoke(record);
        var latest = new Drawing("package", program ?? Rectangle(4, 2));
        package?.Invoke(latest);
        return new LibraryUpdateRequest(drawing, record, new LibraryPackage(bytes, latest, packageUnits));
    }

    private static LibraryDrawingUpdate Apply(Nest nest, params LibraryUpdateRequest[] requests)
    {
        var update = LibraryDrawingUpdate.Plan(nest, Server + "/", requests);
        Assert.All(update.Items, item => Assert.False(item.IsRefused, item.Refusal));
        update.Apply();
        return update;
    }

    private static void AssertBox(Box box, double left, double bottom, double right, double top)
    {
        Assert.Equal(left, box.Left, 6);
        Assert.Equal(bottom, box.Bottom, 6);
        Assert.Equal(right, box.Right, 6);
        Assert.Equal(top, box.Top, 6);
    }

    [Fact]
    public void EveryPlacedPart_IsReplacedAtItsLocationRotationAndPlaceInTheSequence()
    {
        var drawing = NestDrawing();
        var other = new Drawing("1001 A01 PT02", Rectangle(1, 1));
        var nest = NestWith(drawing, other);
        var first = AddPlate(nest, Place(drawing, 1.123456789, 2), Place(other, 20, 20), Place(drawing, 12, 8, Quarter));
        var second = AddPlate(nest, Place(drawing, 30, 10, 0.3));
        var before = nest.Plates.SelectMany(p => p.Parts)
            .Select(p => (p.BaseDrawing.Name, p.Location, p.Rotation, p.BoundingBox.Left, p.BoundingBox.Top)).ToList();
        var untouched = first.Parts[1];

        var update = Apply(nest, Request(drawing));

        var latest = nest.Drawings.Single(d => d.Name == drawing.Name);
        Assert.NotSame(drawing, latest);
        Assert.Equal(before, nest.Plates.SelectMany(p => p.Parts)
            .Select(p => (p.BaseDrawing.Name, p.Location, p.Rotation, p.BoundingBox.Left, p.BoundingBox.Top)));
        Assert.Same(untouched, first.Parts[1]);
        Assert.All(new[] { first.Parts[0], first.Parts[2], second.Parts[0] }, p => Assert.Same(latest, p.BaseDrawing));
        Assert.Equal(3, update.ReplacedParts);
        Assert.Equal(new[] { 1, 2 }, update.ChangedPlates.Select(p => p.Number));
        // Two sheets of each plate.
        Assert.Equal((6, 0), (latest.Quantity.Nested, drawing.Quantity.Nested));
    }

    [Fact]
    public void QuantityColorAndCommonLinePermissionStay_AndTheRestComesFromTheRecord()
    {
        var drawing = NestDrawing();
        drawing.HasCustomColor = true;
        drawing.AllowCommonLine = true;
        var nest = NestWith(drawing);

        Apply(nest, Request(drawing, change: record =>
        {
            record.Notes = "Deburr";
            record.Settings = new DrawingNestingSettings { Priority = 4, ColorArgb = System.Drawing.Color.Red.ToArgb() };
        }));

        var latest = Assert.Single(nest.Drawings);
        Assert.Equal((7, System.Drawing.Color.Teal, true, true),
            (latest.Quantity.Required, latest.Color, latest.HasCustomColor, latest.AllowCommonLine));
        Assert.Equal((4, "Acme"), (latest.Priority, latest.Customer));
        Assert.Equal((Server, LibraryId, 2, "Deburr"),
            (latest.Library!.ServerKey, latest.Library.Id, latest.Library.Revision, latest.Library.Notes));
    }

    [Fact]
    public void AFlippedDrawing_WarnsThatTheLibrarysRevisionIsNot()
    {
        var drawing = NestDrawing();
        drawing.IsFlipped = true;
        var nest = NestWith(drawing);

        var update = Apply(nest, Request(drawing));

        Assert.Contains(update.Items[0].Warnings, warning => warning.Contains("bottom side up"));
        Assert.False(Assert.Single(nest.Drawings).IsFlipped);
    }

    [Theory]
    [InlineData(false, TreadSide.Up)]
    [InlineData(true, TreadSide.Down)]
    public void ATreadSideSetInTheNest_StaysOnTheSamePhysicalSide(bool flipped, TreadSide expected)
    {
        var drawing = NestDrawing();
        drawing.TreadSide = TreadSide.Up;
        drawing.IsFlipped = flipped;
        var nest = NestWith(drawing);

        Apply(nest, Request(drawing));

        Assert.Equal(expected, Assert.Single(nest.Drawings).TreadSide);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(Quarter)]
    [InlineData(2 * Quarter)]
    public void AnotherOrigin_LeavesTheMaterialWhereItWas(double rotation)
    {
        var drawing = NestDrawing();
        var nest = NestWith(drawing);
        var plate = AddPlate(nest, Place(drawing, 10, 10, rotation));
        var before = plate.Parts[0].BoundingBox;

        var update = Apply(nest, Request(drawing, Rectangle(4, 2, 50, -30)));

        Assert.Empty(update.Items[0].Warnings);
        AssertBox(plate.Parts[0].BoundingBox, before.Left, before.Bottom, before.Right, before.Top);
    }

    [Fact]
    public void AnotherSize_GrowsFromTheDrawingsLowerLeftCorner_AndWarns()
    {
        var drawing = NestDrawing();
        var nest = NestWith(drawing);
        // Turned half way round, the drawing's lower-left corner is the part's upper-right one.
        var plate = AddPlate(nest, Place(drawing, 10, 10), Place(drawing, 30, 10, 2 * Quarter));

        var update = Apply(nest, Request(drawing, Rectangle(5, 3, 1, 1)));

        Assert.Contains("size changes from 4 x 2 to 5 x 3", Assert.Single(update.Items[0].Warnings));
        AssertBox(plate.Parts[0].BoundingBox, 10, 10, 15, 13);
        AssertBox(plate.Parts[1].BoundingBox, 25, 7, 30, 10);
    }

    [Fact]
    public void ACornerMovedByACleanedUpOutline_KeepsTheExactLocation()
    {
        var drawing = NestDrawing();
        var nest = NestWith(drawing);
        var plate = AddPlate(nest, Place(drawing, 10.1, 10.2));

        Apply(nest, Request(drawing, Rectangle(4, 2, 0.0002, 0)));

        Assert.Equal(new Vector(10.1, 10.2), plate.Parts[0].Location);
    }

    [Fact]
    public async Task TheCheck_FindsNothingOnAnUnchangedLayout_AndReadsOnlyChangedPlates()
    {
        var drawing = NestDrawing();
        var other = new Drawing("1001 A01 PT02", Rectangle(1, 1));
        var nest = NestWith(drawing, other);
        AddPlate(nest, Place(other, 1, 1), Place(other, 1.5, 1.5)); // overlapping, but not ours
        AddPlate(nest, Place(drawing, 1, 1), Place(drawing, 1, 4));

        var update = Apply(nest, Request(drawing));
        var check = Assert.Single(await update.CheckAsync());

        Assert.True(check.IsClear);
        Assert.Equal(2, check.PlateNumber);
        Assert.Contains("from revision 1 to 2", update.Describe([check]));
        Assert.Contains("found no problems", update.Describe([check]));
    }

    [Fact]
    public async Task TheCheck_ReportsOverlapsSpacingAndEdges()
    {
        var drawing = NestDrawing();
        var nest = NestWith(drawing);
        AddPlate(nest, Place(drawing, 1, 1), Place(drawing, 5.5, 1), Place(drawing, 1, 20), Place(drawing, 6.1, 20),
            Place(drawing, 91.5, 40));

        var update = Apply(nest, Request(drawing, Rectangle(5, 2)));
        var check = Assert.Single(await update.CheckAsync());

        Assert.True(check.IsComplete);
        Assert.False(check.IsClear);
        Assert.Equal(new[]
        {
            "1 pair of parts overlaps",
            "1 pair of parts is closer than the part spacing",
            "1 part is off the plate",
        }, check.Findings);
        Assert.Contains("- Plate 1: 1 pair of parts overlaps;", update.Describe([check]));
    }

    [Fact]
    public async Task TheCheck_IsNeverClearWhenAPartCannotBeRead()
    {
        var drawing = NestDrawing();
        var nest = NestWith(drawing);
        AddPlate(nest, Place(drawing, 1, 1));
        var open = new Program();
        open.MoveTo(0, 0);
        open.LineTo(4, 0);
        open.LineTo(4, 2);
        open.LineTo(0, 2);

        var update = Apply(nest, Request(drawing, open));
        var check = Assert.Single(await update.CheckAsync());

        Assert.False(check.IsComplete);
        Assert.False(check.IsClear);
        Assert.Contains("1 part could not be checked", check.Findings);
        Assert.DoesNotContain("no problems", update.Describe([check]));
    }

    [Fact]
    public void LeadIns_AreRemovedWithAWarning_AndThePlanIsNoLongerReady()
    {
        var drawing = NestDrawing();
        var nest = NestWith(drawing);
        var plate = AddPlate(nest, Place(drawing, 10, 10, Quarter));
        plate.Parts[0].ApplyLeadIns(new CuttingParameters { ExternalLeadIn = new LineLeadIn { Length = 0.25 } }, new Vector(0, 0));
        plate.Parts[0].DrawingPinsOff = true;
        plate.CuttingPlan = CuttingPlanStamp.Capture(plate, verified: true);
        Assert.True(plate.Parts[0].HasManualLeadIns);

        var update = Apply(nest, Request(drawing));

        Assert.Contains("1 placed part has lead-ins", Assert.Single(update.Items[0].Warnings));
        var part = plate.Parts[0];
        Assert.False(part.HasManualLeadIns);
        Assert.True(part.DrawingPinsOff);
        Assert.Equal((new Vector(10, 10), Quarter), (part.Location, part.Rotation));
        Assert.False(plate.CuttingPlan.Matches(plate));
    }

    [Fact]
    public void APlatePostedWithoutLeadIns_NoLongerCountsAsPosted()
    {
        var drawing = NestDrawing();
        var nest = NestWith(drawing);
        var plate = AddPlate(nest, Place(drawing, 10, 10));
        plate.PostedLayout = CuttingPlanStamp.FingerprintOf(plate);
        Assert.True(plate.IsPosted);

        Apply(nest, Request(drawing));

        Assert.False(plate.IsPosted);
    }

    [Fact]
    public void LeadInsPlacedAgainAtTheSamePoses_NeitherReadAsPlannedNorPosted()
    {
        var drawing = NestDrawing();
        var nest = NestWith(drawing);
        var plate = AddPlate(nest, Place(drawing, 10, 10));
        var leadIns = new CuttingParameters { ExternalLeadIn = new LineLeadIn { Length = 0.25 } };
        plate.Parts[0].ApplyLeadIns(leadIns, new Vector(0, 0));
        plate.CuttingPlan = CuttingPlanStamp.Capture(plate, verified: true);
        plate.PostedLayout = plate.CuttingPlan.Fingerprint;
        var planned = plate.PostedLayout;

        Apply(nest, Request(drawing));
        plate.Parts[0].ApplyLeadIns(leadIns, new Vector(0, 0));

        // The layout is the planned one again; only the outline is another revision's.
        Assert.Equal(planned, CuttingPlanStamp.FingerprintOf(plate));
        Assert.False(plate.CuttingPlan.Matches(plate));
        Assert.False(plate.IsPosted);
    }

    [Fact]
    public void TwoDrawingsWithOneName_RefuseTheUpdate()
    {
        var drawing = NestDrawing();
        var nest = NestWith(drawing);
        var first = new Drawing("Twin A", Rectangle(1, 1));
        var second = new Drawing("Twin B", Rectangle(2, 1));
        nest.Drawings.Add(first);
        nest.Drawings.Add(second);
        second.Name = first.Name;

        var update = LibraryDrawingUpdate.Plan(nest, Server, [Request(drawing)]);
        update.Apply();

        Assert.Contains("more than one drawing named 'Twin A'", Assert.Single(update.Items).Refusal);
        Assert.Equal(3, nest.Drawings.Count);
        Assert.Contains(drawing, nest.Drawings);
    }

    [Fact]
    public async Task CommonLineGroups_FollowTheNewParts()
    {
        var drawing = NestDrawing();
        var nest = NestWith(drawing);
        var plate = AddPlate(nest, Place(drawing, 1, 1), Place(drawing, 1, 3.01), Place(drawing, 20, 20));
        plate.JoinCommonLine([plate.Parts[0], plate.Parts[1]], 0.01);

        var update = Apply(nest, Request(drawing));

        var group = Assert.Single(plate.CommonLines);
        Assert.Equal(0.01, group.Kerf);
        Assert.Equal(new[] { plate.Parts[0], plate.Parts[1] }, group.Members);
        Assert.True(Assert.Single(await update.CheckAsync()).IsClear);
    }

    [Fact]
    public async Task ACommonLineTheNewOutlineBreaks_IsReported()
    {
        var drawing = NestDrawing();
        var nest = NestWith(drawing);
        var plate = AddPlate(nest, Place(drawing, 1, 1), Place(drawing, 1, 3.01));
        plate.JoinCommonLine([plate.Parts[0], plate.Parts[1]], 0.01);

        var update = Apply(nest, Request(drawing, Rectangle(4, 1.5)));

        Assert.Contains("1 common-line group no longer shares its cuts",
            Assert.Single(await update.CheckAsync()).Findings);
    }

    [Fact]
    public void CutOffs_AreTrimmedToTheNewOutline()
    {
        var drawing = NestDrawing();
        var nest = NestWith(drawing);
        var plate = AddPlate(nest, Place(drawing, 10, 10));
        plate.CutOffs.Add(new CutOff(new Vector(14.5, 0), CutOffAxis.Vertical));
        plate.RegenerateCutOffs(new CutOffSettings());
        Assert.Single(plate.Parts, p => p.BaseDrawing.IsCutOff);

        Apply(nest, Request(drawing, Rectangle(6, 2)));

        // The part now crosses the line, so the cut-off stops and starts again around it.
        Assert.Equal(2, plate.Parts.Count(p => p.BaseDrawing.IsCutOff));
    }

    [Fact]
    public void AnotherThickness_UpdatesButDropsTheCutPins()
    {
        var drawing = NestDrawing();
        var nest = NestWith(drawing);
        static void Pin(Drawing d) => d.CutPins.Add(new ContourCutPin(new Vector(4, 2),
            new LineLeadIn { Length = 0.25 }, new NoLeadOut(), new NormalTab { Size = 0.03 }));

        var kept = LibraryDrawingUpdate.Plan(nest, Server, [Request(drawing, package: Pin)]);
        var dropped = LibraryDrawingUpdate.Plan(nest, Server, [Request(drawing, package: Pin, change: r => r.Thickness = 0.375)]);

        Assert.Single(kept.Items[0].Drawing!.CutPins);
        Assert.Empty(kept.Items[0].Warnings);
        Assert.Empty(dropped.Items[0].Drawing!.CutPins);
        Assert.Contains("thickness 0.375 (nest 0.25)", Assert.Single(dropped.Items[0].Warnings));
        Assert.Equal(0.25, nest.Thickness);
    }

    [Fact]
    public void ARenamedDrawing_TakesTheNewName_UnlessAnotherHasIt()
    {
        var first = NestDrawing();
        var second = NestDrawing("1001 A01 PT02", Link(id: Guid.NewGuid()));
        var nest = NestWith(first, second);

        var update = Apply(nest, Request(first, change: r => r.Name = "1001 A01 PT03"),
            Request(second, change: r => r.Name = "1001 A01 PT01"));

        Assert.Equal(new[] { "1001 A01 PT02", "1001 A01 PT03" }, nest.Drawings.Select(d => d.Name).Order());
        Assert.Contains("so will this nest", Assert.Single(update.Items[0].Warnings));
        Assert.Contains("stays '1001 A01 PT02'", Assert.Single(update.Items[1].Warnings));
    }

    [Fact]
    public void Refusals_ChangeNothingAndSayWhy()
    {
        static string Refusal(Drawing drawing, LibraryUpdateRequest request)
        {
            var nest = NestWith(drawing);
            var plate = AddPlate(nest, Place(drawing, 1, 1));
            var part = plate.Parts[0];
            var update = LibraryDrawingUpdate.Plan(nest, Server, [request]);
            update.Apply();
            Assert.Same(drawing, Assert.Single(nest.Drawings));
            Assert.Same(part, Assert.Single(plate.Parts));
            Assert.Empty(update.ChangedPlates);
            return update.Items[0].Refusal;
        }

        var linked = NestDrawing();
        Assert.Contains("Converting units is not supported",
            Refusal(linked, Request(linked, change: r => r.Units = Units.Millimeters, packageUnits: Units.Millimeters)));
        Assert.Contains("is drawn in millimeters, but its library record says inches",
            Refusal(linked, Request(linked, packageUnits: Units.Millimeters)));
        Assert.Contains("does not match the library record", Refusal(linked, Request(linked, change: r => r.PackageSha256 = "00")));
        Assert.Contains("Archived", Refusal(linked, Request(linked, change: r => r.Archived = true)));
        Assert.Contains("Already the latest", Refusal(linked, Request(linked, revision: 1)));
        var elsewhere = NestDrawing(link: Link(server: "http://other.test:8090"));
        Assert.Contains("another server", Refusal(elsewhere, Request(elsewhere)));
        var local = new Drawing("1001 A01 PT09", Rectangle(1, 1));
        Assert.Contains("Not from the library", Refusal(local, Request(local)));
    }

    [Fact]
    public async Task Find_ListsEveryDrawingWithItsRevisionsAndWhyItIsSkipped()
    {
        var store = new RecordStore();
        Drawing Linked(string name, int latest, Action<DrawingLibraryRecord>? change = null, bool stored = true)
        {
            var drawing = NestDrawing(name, Link(revision: 2, id: Guid.NewGuid()));
            var record = Request(drawing, revision: latest, change: change).Record;
            if (stored)
                store.Records[record.Id] = record;
            return drawing;
        }
        var nest = NestWith(
            Linked("a newer", 5), Linked("b current", 2), Linked("c archived", 3, r => r.Archived = true),
            Linked("d missing", 3, stored: false), Linked("e metric", 3, r => r.Units = Units.Millimeters),
            NestDrawing("f elsewhere", Link(server: "http://other.test:8090")), new Drawing("g local", Rectangle(1, 1)));

        var found = await LibraryDrawingUpdate.FindAsync(nest, Server + "/", store);

        Assert.Equal(new[]
        {
            ("a newer", LibraryUpdateState.Available, (int?)2, (int?)5),
            ("b current", LibraryUpdateState.Current, 2, 2),
            ("c archived", LibraryUpdateState.Archived, 2, 3),
            ("d missing", LibraryUpdateState.Missing, 2, null),
            ("e metric", LibraryUpdateState.OtherUnits, 2, 3),
            ("f elsewhere", LibraryUpdateState.OtherServer, 1, null),
            ("g local", LibraryUpdateState.NotFromLibrary, null, null),
        }, found.Select(c => (c.Drawing.Name, c.State, c.NestRevision, c.LatestRevision)));
        Assert.All(found, c => Assert.Equal(c.CanUpdate, c.Reason.Length == 0));
    }

    private sealed class RecordStore : IDrawingLibraryStore
    {
        public Dictionary<Guid, DrawingLibraryRecord> Records { get; } = new();

        public Task<DrawingLibraryRecord?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(Records.GetValueOrDefault(id));

        public Task<DrawingLibraryPage> QueryAsync(DrawingLibraryQuery query, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<byte[]?> GetRevisionPackageAsync(Guid id, int revision, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<DrawingLibraryPage?> GetRevisionsAsync(Guid id, int offset = 0, int limit = 0,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<DrawingLibraryRecord> UploadAsync(DrawingLibraryRecord record, byte[] package,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<DrawingLibraryRecord> UpdatePackageAsync(Guid id, DrawingLibraryRecord record, byte[] package,
            int expectedRevision, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<DrawingLibraryRecord> UpdateMetadataAsync(Guid id, DrawingLibraryRecord record, int expectedRevision,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
