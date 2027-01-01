using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using ACadSharp;
using ACadSharp.IO;
using CSMath;
using OpenNest.CNC;
using OpenNest.Geometry;
using OpenNest.IO.Bending;
using OpenNest.Math;
using AcadArc = ACadSharp.Entities.Arc;
using AcadCircle = ACadSharp.Entities.Circle;
using AcadLine = ACadSharp.Entities.Line;
using Layer = ACadSharp.Tables.Layer;

namespace OpenNest.IO
{
    public static class Dxf
    {
        #region Import

        /// <summary>
        /// The entities of the block import reads the drawing from: model space, or the layout
        /// a file with nothing in model space is drawn in. For callers that read what import
        /// does not convert, such as text.
        /// </summary>
        public static IEnumerable<ACadSharp.Entities.Entity> DrawingEntities(
            CadDocument document
        ) => DxfDrawingSpace.Find(document).Entities;

        /// <summary>
        /// Imports a DXF file, returning both converted entities and the raw CadDocument
        /// for bend detection. The CadDocument is NOT disposed — caller can use it for
        /// additional analysis (e.g., MText extraction for bend notes).
        /// </summary>
        public static DxfImportResult Import(string path, bool preserveRepairMarks = false)
        {
            var doc = ReadDocument(path);
            var space = DxfDrawingSpace.Find(doc);
            var extensions = new List<Entity>();
            // Isolate marks before optimization, including cross-layer circle/arc deduplication.
            var entities = preserveRepairMarks
                ? ConvertEntities(
                    space.Entities,
                    name => IsNonCutLayer(name) || IsRepairMarkLayer(name),
                    extensions: extensions)
                : ConvertEntities(space.Entities, extensions: extensions);
            if (preserveRepairMarks)
            {
                // Keep source marks separate: optimization could merge two ticks or unrelated scribing.
                entities.AddRange(
                    ConvertEntities(
                        space.Entities, name => !IsRepairMarkLayer(name), optimize: false)
                );
            }

            var result = new DxfImportResult
            {
                Entities = entities,
                RawEntities = ConvertEntities(space.Entities, _ => false, optimize: false),
                CornerExtensions = extensions,
                BlockParts = DxfBlockParts.Read(space),
                Document = doc,
                Layout = space.Layout,
            };
            if (space.IsLayout)
                result.Warnings.Add(space.Note);
            if (DxfBlockParts.HoldTheDrawing(result.BlockParts, result.Entities, extensions))
                result.Warnings.Add(DxfBlockParts.Note(result.BlockParts.Count));
            return result;
        }

        public static List<Entity> GetGeometry(string path) =>
            ReadGeometry(() => ReadDocument(path), null);

        public static List<Entity> GetGeometry(Stream stream) =>
            GetGeometry(stream, null);

        public static List<Entity> GetGeometry(string path, Func<string, bool> layerFilter) =>
            ReadGeometry(
                () =>
                {
                    using var stream = SharedFile.OpenRead(path);
                    return ReadDxf(new DxfReader(stream));
                },
                layerFilter
            );

        public static List<Entity> GetGeometry(Stream stream, Func<string, bool> layerFilter) =>
            ReadGeometry(() => ReadDxf(new DxfReader(stream)), layerFilter);

        #endregion

        #region Export

        /// <summary>
        /// The DXF version plate and drawing exports write when no other is chosen: DXF 2004,
        /// which older CAD and laser software reads.
        /// </summary>
        public const ACadVersion DefaultExportVersion = ACadVersion.AC1018;

        public static void ExportProgram(Program program, string path, ACadVersion version = DefaultExportVersion)
        {
            using var stream = File.Create(path);
            ExportProgram(program, stream, version);
        }

        public static void ExportProgram(Program program, Stream stream, ACadVersion version = DefaultExportVersion)
        {
            var ctx = new ExportContext(version);
            ctx.AddProgram(program);

            using var writer = new DxfWriter(stream, ctx.Document, false);
            writer.Write();
        }

        public static void ExportPlate(Plate plate, string path, ACadVersion version = DefaultExportVersion)
        {
            using var stream = File.Create(path);
            ExportPlate(plate, stream, version);
        }

        public static void ExportPlate(Plate plate, Stream stream, ACadVersion version = DefaultExportVersion)
        {
            var ctx = new ExportContext(version);
            ctx.AddPlateOutline(plate);

            foreach (var part in plate.Parts)
            {
                ctx.MoveFrame(part.Location.ToAcadXYZ());
                ctx.AddProgram(part.Program);
            }

            using var writer = new DxfWriter(stream, ctx.Document, false);
            writer.Write();
        }

        #endregion

        #region Private

        private static bool IsDwg(string path) =>
            Path.GetExtension(path).Equals(".dwg", StringComparison.OrdinalIgnoreCase);

        // An unreadable drawing yields no geometry rather than an exception.
        private static List<Entity> ReadGeometry(Func<CadDocument> read, Func<string, bool> layerFilter)
        {
            try
            {
                return ConvertEntities(DxfDrawingSpace.Find(read()).Entities, layerFilter);
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex.Message);
                return new List<Entity>();
            }
        }

        private static CadDocument ReadDxf(DxfReader reader)
        {
            using (reader)
                return reader.Read();
        }

        // Read through a shared stream so a drawing still open in AutoCAD can be imported.
        private static CadDocument ReadDocument(string path)
        {
            using var stream = SharedFile.OpenRead(path);
            if (IsDwg(path))
            {
                using var reader = new DwgReader(stream);
                return reader.Read();
            }
            else
            {
                using var reader = new DxfReader(stream);
                return reader.Read();
            }
        }

        // Optimizing joins lines, so it also takes the extensions of rounded corners off the edges
        // they would be joined to. Those on their own are added to the given extensions: the
        // caller drops them once ids are given.
        internal static List<Entity> ConvertEntities(
            IEnumerable<ACadSharp.Entities.Entity> source,
            Func<string, bool> layerFilter = null,
            bool optimize = true,
            List<Entity> extensions = null
        )
        {
            var entities = new List<Entity>();
            var lines = new List<Line>();
            var arcs = new List<Arc>();
            var circles = new List<Circle>();
            var filter = layerFilter ?? IsNonCutLayer;
            var bendLines = SolidWorksBendDetector.FindBendLines(source);
            var tracedArcs = FindTracedArcs(source);

            foreach (var entity in source)
            {
                if (filter(LayerFor(entity, bendLines, tracedArcs)))
                    continue;

                switch (entity)
                {
                    case ACadSharp.Entities.Line line:
                        lines.Add(line.ToOpenNest());
                        break;

                    case ACadSharp.Entities.Arc arc:
                        arcs.Add(arc.ToOpenNest());
                        break;

                    case ACadSharp.Entities.Circle circle:
                        circles.Add(circle.ToOpenNest());
                        break;

                    case ACadSharp.Entities.Spline spline:
                        foreach (var e in spline.ToOpenNest())
                        {
                            if (e is Line l)
                                lines.Add(l);
                            else if (e is Arc a)
                                arcs.Add(a);
                        }
                        break;

                    case ACadSharp.Entities.LwPolyline lwPolyline:
                        lines.AddRange(lwPolyline.ToOpenNest());
                        break;

                    case ACadSharp.Entities.Polyline polyline:
                        lines.AddRange(polyline.ToOpenNest());
                        break;

                    case ACadSharp.Entities.Ellipse ellipse:
                        foreach (var e in ellipse.ToOpenNest())
                        {
                            if (e is Line l)
                                lines.Add(l);
                            else if (e is Arc a)
                                arcs.Add(a);
                        }
                        break;
                }
            }

            if (optimize)
            {
                var corners = CornerExtensions.Find(lines, arcs);
                GeometryOptimizer.Optimize(lines);
                var onTheirOwn = CornerExtensions.Trim(lines, corners);
                extensions?.AddRange(onTheirOwn);
                GeometryOptimizer.Optimize(arcs);
                GeometryOptimizer.Deduplicate(circles);
                GeometryOptimizer.Deduplicate(circles, arcs);
            }

            entities.AddRange(circles);
            entities.AddRange(lines);
            entities.AddRange(arcs);

            return entities;
        }

        // A bend line drawn on layer 0 (exporters that put everything on one layer mark bends
        // only by linetype) is filtered as if it were on the BEND layer, so it imports as a bend
        // and never also as cut geometry. So is an arc traced over the outline there, which
        // would cut the edge under it twice and leave the outline unable to close.
        private static string LayerFor(
            ACadSharp.Entities.Entity entity,
            HashSet<AcadLine> bendLines,
            HashSet<AcadArc> tracedArcs) =>
            entity switch
            {
                AcadLine line when bendLines.Contains(line) => "BEND",
                AcadArc arc when tracedArcs.Contains(arc) => "BEND",
                _ => entity.Layer?.Name,
            };

        // The center-type arcs on layer 0 that lie on a solid arc there.
        private static HashSet<AcadArc> FindTracedArcs(
            IEnumerable<ACadSharp.Entities.Entity> source)
        {
            var arcs = source.OfType<AcadArc>()
                .Where(SolidWorksBendDetector.IsOnLayerZero)
                .ToLookup(SolidWorksBendDetector.HasCenterLineType);
            var edges = arcs[false].Select(arc => arc.ToOpenNest()).ToList();
            return arcs[true]
                .Where(arc => TracedEdge.Covers(edges, arc.ToOpenNest()))
                .ToHashSet();
        }

        private static bool IsRepairMarkLayer(string name) =>
            string.Equals(name, "ETCH", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "SCRIBE", StringComparison.OrdinalIgnoreCase);

        internal static bool IsNonCutLayer(string layerName)
        {
            // Etch/scribe marks are never cut geometry — drop them on default import.
            return string.Equals(layerName, "BEND", StringComparison.OrdinalIgnoreCase)
                || IsRepairMarkLayer(layerName);
        }

        private class ExportContext
        {
            public CadDocument Document { get; }
            public XYZ CurPos { get; set; }
            public Layer CutLayer { get; }
            public Layer RapidLayer { get; }
            public Layer PlateLayer { get; }

            private Mode mode;

            // Where the tool really is while CurPos has jumped to a part or sub-program origin
            // that the tool never visits. The next move is drawn as a rapid from here.
            private XYZ? travelFrom;

            public ExportContext(ACadVersion version)
            {
                Document = new CadDocument();
                Document.Header.Version = version;

                CutLayer = new Layer("Cut") { Color = new Color(1) };
                RapidLayer = new Layer("Rapid") { Color = new Color(5) };
                PlateLayer = new Layer("Plate") { Color = new Color(4) };

                Document.Layers.Add(CutLayer);
                Document.Layers.Add(RapidLayer);
                Document.Layers.Add(PlateLayer);
            }

            public void AddLine(XYZ start, XYZ end, Layer layer)
            {
                var ln = new AcadLine
                {
                    StartPoint = start,
                    EndPoint = end,
                    Layer = layer,
                };
                Document.Entities.Add(ln);
            }

            /// <summary>
            /// Makes <paramref name="origin"/> the reference for the next moves without drawing
            /// a rapid to it: the travel is drawn to where the next move actually goes.
            /// </summary>
            public void MoveFrame(XYZ origin)
            {
                travelFrom ??= CurPos;
                CurPos = origin;
            }

            // Draws the pending travel as a rapid to the start of a cut.
            private void FlushTravel()
            {
                if (travelFrom is not XYZ from)
                    return;

                travelFrom = null;
                if (from.X != CurPos.X || from.Y != CurPos.Y)
                    AddLine(from, CurPos, RapidLayer);
            }

            public void AddPlateOutline(Plate plate)
            {
                XYZ pt1,
                    pt2,
                    pt3,
                    pt4;

                switch (plate.Quadrant)
                {
                    case 1:
                        pt1 = new XYZ(0, 0, 0);
                        pt2 = new XYZ(0, plate.Size.Width, 0);
                        pt3 = new XYZ(plate.Size.Length, plate.Size.Width, 0);
                        pt4 = new XYZ(plate.Size.Length, 0, 0);
                        break;

                    case 2:
                        pt1 = new XYZ(0, 0, 0);
                        pt2 = new XYZ(0, plate.Size.Width, 0);
                        pt3 = new XYZ(-plate.Size.Length, plate.Size.Width, 0);
                        pt4 = new XYZ(-plate.Size.Length, 0, 0);
                        break;

                    case 3:
                        pt1 = new XYZ(0, 0, 0);
                        pt2 = new XYZ(0, -plate.Size.Width, 0);
                        pt3 = new XYZ(-plate.Size.Length, -plate.Size.Width, 0);
                        pt4 = new XYZ(-plate.Size.Length, 0, 0);
                        break;

                    case 4:
                        pt1 = new XYZ(0, 0, 0);
                        pt2 = new XYZ(0, -plate.Size.Width, 0);
                        pt3 = new XYZ(plate.Size.Length, -plate.Size.Width, 0);
                        pt4 = new XYZ(plate.Size.Length, 0, 0);
                        break;

                    default:
                        return;
                }

                AddLine(pt1, pt2, PlateLayer);
                AddLine(pt2, pt3, PlateLayer);
                AddLine(pt3, pt4, PlateLayer);
                AddLine(pt4, pt1, PlateLayer);

                var m1 = new XYZ(
                    pt1.X + plate.EdgeSpacing.Left,
                    pt1.Y + plate.EdgeSpacing.Bottom,
                    0
                );
                var m2 = new XYZ(m1.X, pt2.Y - plate.EdgeSpacing.Top, 0);
                var m3 = new XYZ(pt3.X - plate.EdgeSpacing.Right, m2.Y, 0);
                var m4 = new XYZ(m3.X, m1.Y, 0);

                AddLine(m1, m2, PlateLayer);
                AddLine(m2, m3, PlateLayer);
                AddLine(m3, m4, PlateLayer);
                AddLine(m4, m1, PlateLayer);
            }

            public void AddProgram(Program program)
            {
                // A sub-program's Offset is measured from where this program started, not from
                // the tool position at the call (the same frame ConvertProgram.ToGeometry uses).
                var frameOrigin = CurPos;
                mode = program.Mode;

                for (var i = 0; i < program.Length; ++i)
                {
                    var code = program[i];

                    switch (code.Type)
                    {
                        case CodeType.ArcMove:
                            AddArcMove((ArcMove)code);
                            break;

                        case CodeType.LinearMove:
                            AddLinearMove((LinearMove)code);
                            break;

                        case CodeType.RapidMove:
                            AddRapidMove((RapidMove)code);
                            break;

                        case CodeType.SubProgramCall:
                            var tmpmode = mode;
                            var call = (SubProgramCall)code;
                            MoveFrame(
                                new XYZ(
                                    frameOrigin.X + call.Offset.X,
                                    frameOrigin.Y + call.Offset.Y,
                                    0
                                )
                            );
                            AddProgram(call.Program);
                            mode = tmpmode;
                            break;
                    }
                }
            }

            private void AddLinearMove(LinearMove line)
            {
                var pt = line.EndPoint.ToAcadXYZ();

                if (mode == Mode.Incremental)
                    pt = new XYZ(pt.X + CurPos.X, pt.Y + CurPos.Y, 0);

                FlushTravel();
                AddLine(CurPos, pt, CutLayer);
                CurPos = pt;
            }

            private void AddRapidMove(RapidMove rapid)
            {
                var pt = rapid.EndPoint.ToAcadXYZ();

                if (mode == Mode.Incremental)
                    pt = new XYZ(pt.X + CurPos.X, pt.Y + CurPos.Y, 0);

                AddLine(travelFrom ?? CurPos, pt, RapidLayer);
                travelFrom = null;
                CurPos = pt;
            }

            private void AddArcMove(ArcMove arc)
            {
                var center = arc.CenterPoint.ToAcadXYZ();
                var endpt = arc.EndPoint.ToAcadXYZ();

                if (mode == Mode.Incremental)
                {
                    endpt = new XYZ(endpt.X + CurPos.X, endpt.Y + CurPos.Y, 0);
                    center = new XYZ(center.X + CurPos.X, center.Y + CurPos.Y, 0);
                }

                FlushTravel();

                var startAngle = PortableMath.Atan2(CurPos.Y - center.Y, CurPos.X - center.X);

                var endAngle = PortableMath.Atan2(endpt.Y - center.Y, endpt.X - center.X);

                if (arc.Rotation == RotationType.CW)
                    Generic.Swap(ref startAngle, ref endAngle);

                var dx = endpt.X - center.X;
                var dy = endpt.Y - center.Y;
                var radius = System.Math.Sqrt(dx * dx + dy * dy);

                if (startAngle.IsEqualTo(endAngle))
                {
                    var circle = new AcadCircle
                    {
                        Center = center,
                        Radius = radius,
                        Layer = CutLayer,
                    };
                    Document.Entities.Add(circle);
                }
                else
                {
                    var acadArc = new AcadArc
                    {
                        Center = center,
                        Radius = radius,
                        StartAngle = startAngle,
                        EndAngle = endAngle,
                        Layer = CutLayer,
                    };
                    Document.Entities.Add(acadArc);
                }

                CurPos = endpt;
            }
        }

        #endregion
    }
}
