using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ACadSharp;
using OpenNest.Bending;
using OpenNest.Converters;
using OpenNest.Geometry;
using OpenNest.IO;
using OpenNest.Math;
using Xunit;

namespace OpenNest.Tests.IO
{
    /// <summary>
    /// <see cref="CadExporter.ExportDrawing"/> writes a drawing's program geometry with its bends
    /// in the same frame, so each bend line lands on the part however far the source was from the
    /// origin and however the program is turned.
    /// </summary>
    public class DrawingExportTests : IDisposable
    {
        private const double Tolerance = 1e-6;

        private readonly string folder = Directory.CreateTempSubdirectory("drawing-export-tests").FullName;

        public void Dispose() => Directory.Delete(folder, true);

        // Where the blank sits in its source file: far from the origin, so the program's offset is
        // large and a bend left in the source frame would land well off the part.
        private static readonly Vector Origin = new Vector(30.74, 40.25);

        // A 20 x 10 blank with a hole, drawn at Origin, and two bends across it.
        private static List<Entity> Blank()
        {
            var cut = new Layer("CUT");
            var entities = new List<Entity>
            {
                new Line(At(0, 0), At(20, 0)),
                new Line(At(20, 0), At(20, 10)),
                new Line(At(20, 10), At(0, 10)),
                new Line(At(0, 10), At(0, 0)),
                new Circle(At(10, 5), 1),
            };
            foreach (var entity in entities)
                entity.Layer = cut;
            return entities;
        }

        private static List<Bend> Bends() =>
            new List<Bend>
            {
                new Bend { StartPoint = At(5, 0), EndPoint = At(5, 10), Direction = BendDirection.Up, Angle = 90, Radius = 0.06 },
                new Bend { StartPoint = At(16, 10), EndPoint = At(16, 0), Direction = BendDirection.Down, Angle = 45, Radius = 0.03 },
            };

        private static Vector At(double x, double y) => new Vector(Origin.X + x, Origin.Y + y);

        // A drawing as the CAD Converter makes it: imported from a file, its program moved so the
        // first pierce is at the origin and that move kept in Source.Offset.
        private Drawing Imported()
        {
            var source = Path.Combine(folder, "source.dxf");
            CadExporter.Export(source, Blank(), Bends(), Units.Inches);
            var drawing = CadImporter.ImportDrawing(source, new CadImportOptions { DrawingUnits = Units.Inches });
            Assert.NotEqual(Vector.Zero, drawing.Source.Offset);
            Assert.Equal(2, drawing.Bends.Count);
            return drawing;
        }

        public static IEnumerable<object[]> Cases()
        {
            foreach (var extension in new[] { ".dxf", ".dwg", ".svg" })
            {
                foreach (var degrees in new[] { 0.0, 90.0, 33.0 })
                    yield return new object[] { extension, degrees };
            }
        }

        [Theory]
        [MemberData(nameof(Cases))]
        public void BendLinesLandOnThePart(string extension, double degrees)
        {
            var drawing = Imported();
            var turn = Angle.ToRadians(degrees);
            if (turn != 0)
            {
                drawing.Program.Rotate(turn);
                drawing.ProgramChanged();
            }

            var path = Path.Combine(folder, $"exported-{degrees}{extension}");
            CadExporter.ExportDrawing(path, drawing, Units.Inches);
            var result = CadImporter.Import(path, new CadImportOptions { DrawingUnits = Units.Inches });

            var cut = result.Entities.Where(e => e.Layer?.Name == "CUT").ToList();
            var outline = cut.Where(e => e is Line).ToList();
            var hole = Assert.Single(cut.OfType<Circle>());
            Assert.Equal(4, outline.Count);
            Assert.Equal(2, result.Bends.Count);

            // The hole is where the program frame puts it, so the geometry is in that frame too.
            Assert.True(hole.Center.DistanceTo(drawing.ToProgramFrame(At(10, 5))) < Tolerance);

            foreach (var expected in Bends())
            {
                var actual = Assert.Single(result.Bends, b => b.Direction == expected.Direction);

                // Both ends on the cut outline.
                foreach (var end in new[] { actual.StartPoint, actual.EndPoint })
                    Assert.True(DistanceTo(outline, end) < Tolerance, $"Bend end {end} is off the outline.");

                // The same place relative to the geometry as in the source: the source bend moved
                // and turned exactly as the hole was.
                Assert.True(SameLine(actual, expected.Map(p => drawing.ToProgramFrame(p))),
                    $"Bend {actual.StartPoint} - {actual.EndPoint} is not where the source has it.");
                Assert.Equal(expected.Length, actual.Length, 6);
                Assert.Equal(expected.Angle.Value, actual.Angle.Value, 6);
                Assert.Equal(expected.Radius.Value, actual.Radius.Value, 6);
            }
        }

        // The drawing's own bends are in the source frame: written beside program geometry, as the
        // quote tool once did, they fall off the part. ExportDrawing exists so this cannot happen.
        [Fact]
        public void SourceFrameBendsBesideProgramGeometryMissThePart()
        {
            var drawing = Imported();
            var outline = ConvertProgram.ToGeometry(drawing.Program).Where(e => e is Line && e.Layer == SpecialLayers.Cut).ToList();

            Assert.Contains(drawing.Bends, b => DistanceTo(outline, b.StartPoint) > 1);
            Assert.All(drawing.BendsInProgramFrame(), b => Assert.True(DistanceTo(outline, b.StartPoint) < Tolerance));
        }

        // A drawing whose program is in its source frame (no offset, no rotation) keeps its bends
        // exactly where the source has them.
        [Theory]
        [InlineData(".dxf")]
        [InlineData(".svg")]
        public void SourceFrameDrawingKeepsItsBends(string extension)
        {
            var drawing = new Drawing("source-frame", ConvertGeometry.ToProgram(Blank()));
            drawing.Source.Offset = Vector.Zero;
            drawing.Bends.AddRange(Bends());

            var path = Path.Combine(folder, $"source-frame{extension}");
            CadExporter.ExportDrawing(path, drawing, Units.Inches);
            var result = CadImporter.Import(path, new CadImportOptions { DrawingUnits = Units.Inches });

            Assert.Equal(2, result.Bends.Count);
            Assert.All(Bends(), expected => Assert.Contains(result.Bends, b => SameLine(b, expected)));
            Assert.Equal(4, result.Entities.Count(e => e is Line && e.Layer?.Name == "CUT"));
            Assert.Single(result.Entities.OfType<Circle>());
        }

        [Fact]
        public void RapidsAreNeverWrittenAndMarksOnlyWhenAsked()
        {
            // The up bend's two etch dashes are in the program as scribe moves.
            var drawing = Imported();
            Assert.Contains(ConvertProgram.ToGeometry(drawing.Program), e => e.Layer == SpecialLayers.Rapid);

            var (with, _) = CadExporter.DrawingGeometry(drawing);
            var (without, bends) = CadExporter.DrawingGeometry(drawing, new DrawingExportOptions { IncludeMarks = false });

            Assert.DoesNotContain(with, e => e.Layer == SpecialLayers.Rapid);
            Assert.Equal(2, with.Count(e => e.Layer == SpecialLayers.Scribe));
            Assert.DoesNotContain(without, e => e.Layer == SpecialLayers.Scribe || e.Layer == SpecialLayers.Rapid);
            Assert.Equal(2, bends.Count);
        }

        [Fact]
        public void BendsInProgramFrameLeaveTheDrawingsBendsAlone()
        {
            var drawing = Imported();
            var before = drawing.Bends.Select(b => (b.StartPoint, b.EndPoint)).ToList();
            drawing.Program.Rotate(Angle.ToRadians(90));

            var mapped = drawing.BendsInProgramFrame();
            var unturned = drawing.BendsInProgramFrame(turned: false);

            Assert.Equal(before, drawing.Bends.Select(b => (b.StartPoint, b.EndPoint)).ToList());
            for (var i = 0; i < before.Count; i++)
            {
                var moved = before[i].StartPoint - drawing.Source.Offset;
                Assert.True(unturned[i].StartPoint.DistanceTo(moved) < Tolerance);
                Assert.True(mapped[i].StartPoint.DistanceTo(moved.Rotate(Angle.ToRadians(90))) < Tolerance);
            }
        }

        private static double DistanceTo(IEnumerable<Entity> entities, Vector point) =>
            entities.Min(e => e.ClosestPointTo(point).DistanceTo(point));

        private static bool SameLine(Bend a, Bend b) =>
            (a.StartPoint.DistanceTo(b.StartPoint) < Tolerance && a.EndPoint.DistanceTo(b.EndPoint) < Tolerance)
            || (a.StartPoint.DistanceTo(b.EndPoint) < Tolerance && a.EndPoint.DistanceTo(b.StartPoint) < Tolerance);
    }
}
