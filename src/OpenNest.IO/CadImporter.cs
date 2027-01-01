using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using OpenNest.Bending;
using OpenNest.Breakoffs;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Converters;
using OpenNest.Dimensions;
using OpenNest.Geometry;
using OpenNest.IO.Bending;
using OpenNest.Labels;
using OpenNest.Math;
using OpenNest.TabbedCutouts;

namespace OpenNest.IO
{
    /// <summary>
    /// Shared service that converts a CAD source file into a fully-populated
    /// <see cref="Drawing"/>. Used by the UI, console, MCP, API, and training
    /// tools so all code paths produce identical drawings.
    /// </summary>
    public static class CadImporter
    {
        /// <summary>
        /// Load a DXF file, run bend detection, and return a mutable result
        /// ready for interactive editing or direct conversion to a Drawing.
        /// </summary>
        public static CadImportResult Import(string path, CadImportOptions options = null)
        {
            options ??= CadImportOptions.Default;

            var dxf = Svg.IsSvg(path)
                ? Svg.Import(path, options)
                : Dxf.Import(path, preserveRepairMarks: true);

            // Marks the file draws (labels, part numbers) are etched and keep room clear on the
            // sheet. They are set aside here and added last, so every other entity keeps the
            // position, and so the id, it had when imports dropped them.
            var marks = new List<Entity>();
            if (options.BendRepair == null)
            {
                marks = dxf.Entities.Where(IsRepairMark).ToList();
                dxf.Entities.RemoveAll(IsRepairMark);
            }

            var cleanup =
                options.BendRepair == null
                    ? dxf.Entities
                    : dxf.Entities.Where(e => !IsRepairMark(e)).ToList();
            CleanUp(cleanup);
            if (options.BendRepair != null)
            {
                dxf.Entities.RemoveAll(e => !IsRepairMark(e) && !cleanup.Contains(e));
                dxf.Entities.AddRange(cleanup.Where(e => !dxf.Entities.Contains(e)).ToList());
            }

            var bends = new List<Bend>();
            if (options.DetectBends && dxf.Bends != null)
                bends = dxf.Bends;
            else if (options.DetectBends && dxf.Document != null)
            {
                bends =
                    options.BendDetectorName == null
                        ? BendDetectorRegistry.AutoDetect(dxf.Document)
                        : BendDetectorRegistry
                            .GetByName(options.BendDetectorName)
                            ?.DetectBends(dxf.Document)
                            ?? new List<Bend>();
            }

            var repairReports = new List<BendRepairReport>();
            if (options.BendRepair == null)
            {
                Bend.UpdateEtchEntities(dxf.Entities, bends);
                // A bend's own etch is regenerated from the bend; a copy in the file (OpenNest's
                // split export writes one) would etch it twice.
                dxf.Entities.AddRange(marks.Where(mark => !bends.Any(bend => bend.Holds(mark))));
            }
            else
            {
                // Unitless DXFs require the explicit caller declaration. Never override a conflicting header.
                var headerUnits = (int)(dxf.Document?.Header.InsUnits ?? 0);
                var requestedUnits =
                    options.BendRepair.DrawingUnits == BendRepairUnits.Inches ? 1 : 4;
                if (headerUnits != 0 && headerUnits != requestedUnits)
                    repairReports = bends
                        .Select(
                            (b, i) =>
                                new BendRepairReport(
                                    i,
                                    "Skipped",
                                    "DXF insertion units conflict with the declared repair units or are unsupported.",
                                    b.StartPoint,
                                    b.EndPoint,
                                    b.StartPoint,
                                    b.EndPoint
                                )
                        )
                        .ToList();
                else
                    repairReports = BendRepair.Apply(dxf.Entities, bends, options.BendRepair);
            }

            // Block geometry is numbered after the drawing's own, so the drawing's ids do not
            // depend on its blocks.
            foreach (var part in dxf.BlockParts)
                CleanUp(part.Entities);
            AssignFileIds(
                path, dxf.Entities.Concat(dxf.BlockParts.SelectMany(p => p.Entities)).ToList());

            // Only now, so the entities kept have the ids they had when imports kept these.
            RemoveNeedlessCuts(dxf.Entities, dxf.CornerExtensions);
            foreach (var part in dxf.BlockParts)
                RemoveNeedlessCuts(part.Entities, part.CornerExtensions);

            return new CadImportResult
            {
                Entities = dxf.Entities,
                RawEntities = dxf.RawEntities,
                BlockParts = dxf.BlockParts,
                Bends = bends,
                Labels = dxf.Labels ?? new List<LabeledRegion>(),
                BendRepairReports = repairReports,
                Bounds = dxf.Entities.GetBoundingBox(),
                SourcePath = path,
                Name = options.Name ?? Path.GetFileNameWithoutExtension(path),
                Document = dxf.Document,
                Layout = dxf.Layout,
                Warnings = dxf.Warnings,
                SourceDimensions = DxfDimensions.Read(dxf.Document),
                TreadSide = DxfTreadNote.Read(dxf.Document),
            };
        }

        internal static void RemoveNeedlessCuts(List<Entity> entities, List<Entity> extensions)
        {
            entities.RemoveAll(extensions.Contains);
            GeometryOptimizer.RemoveRepeatedArcs(entities);
            // Left by CAD where a sketch had a point: too small to see, and it would still pierce.
            entities.RemoveAll(entity => entity is Circle { Radius: <= Tolerance.Epsilon });
        }

        private static void CleanUp(List<Entity> entities)
        {
            RemoveDuplicateArcs(entities);
            RemoveZeroSweepArcs(entities);
            GeometryOptimizer.JoinFullCircles(entities);
        }

        /// <summary>
        /// Gives each imported entity an id derived from the file's bytes and the entity's
        /// position in the import, so importing an unchanged file again yields the same ids
        /// (and the same library package), while any change to the file yields entirely new
        /// ids: ids key suppression, roles and edge selections, so one must never move to
        /// another entity.
        /// </summary>
        private static void AssignFileIds(string path, IList<Entity> entities)
        {
            Span<byte> input = stackalloc byte[32 + 4];
            Span<byte> digest = stackalloc byte[32];
            using (var stream = SharedFile.OpenRead(path))
                SHA256.HashData(stream, input[..32]);

            for (var i = 0; i < entities.Count; i++)
            {
                BinaryPrimitives.WriteInt32LittleEndian(input[32..], i);
                SHA256.HashData(input, digest);
                // RFC 9562 version 8 (custom) layout.
                digest[7] = (byte)((digest[7] & 0x0F) | 0x80);
                digest[8] = (byte)((digest[8] & 0x3F) | 0x80);
                entities[i].Id = new Guid(digest[..16]);
            }
        }

        /// <summary>
        /// Convenience for headless callers: Import a file and build a Drawing
        /// in a single call, using all loaded entities and detected bends.
        /// </summary>
        public static Drawing ImportDrawing(string path, CadImportOptions options = null) =>
            ImportDrawing(path, options, out _);

        /// <summary>
        /// <see cref="ImportDrawing(string, CadImportOptions)"/>, also handing back the import's
        /// <see cref="CadImportResult.Warnings"/> (a drawing read from a paper-space layout is
        /// one) for the caller to show beside the file.
        /// </summary>
        /// <exception cref="InvalidDataException">
        /// The file has nothing to cut; the message includes the import's warnings, which say
        /// what was left out.
        /// </exception>
        public static Drawing ImportDrawing(
            string path, CadImportOptions options, out IReadOnlyList<string> warnings)
        {
            options ??= CadImportOptions.Default;
            var result = Import(path, options);
            warnings = result.Warnings;
            if (result.Entities.Count == 0)
                throw new InvalidDataException(
                    string.Join(" ", result.Warnings.Prepend("the file has no cut geometry.")));
            return BuildDrawing(
                result,
                result.Entities,
                result.Bends,
                options.Quantity,
                options.Customer,
                editedProgram: null
            );
        }

        /// <summary>
        /// Reads a sheet outline (<see cref="SheetOutline.FromGeometry"/>) from a DXF, DWG or
        /// SVG file. A file read from a paper-space layout is refused: a layout is a whole
        /// drawing sheet, whose border would become the sheet and whose views its obstacles.
        /// </summary>
        /// <exception cref="InvalidDataException">The file was read from a layout.</exception>
        /// <exception cref="ArgumentException">
        /// The file holds no closed contour with an area.
        /// </exception>
        public static SheetOutline ImportSheetOutline(string path, CadImportOptions options = null)
        {
            var import = Import(path, options);
            if (import.Layout != null)
                throw new InvalidDataException(LayoutOutlineRefusal(import.Layout));
            return SheetOutline.FromGeometry(import.Entities);
        }

        private static string LayoutOutlineRefusal(string layout) =>
            $"model space is empty, and the layout \"{layout}\" is a whole drawing sheet, not a "
            + "sheet outline. Draw the outline in model space.";

        /// <summary>
        /// Build a fully-populated <see cref="Drawing"/> from an import result plus
        /// the caller's current entity and bend state. UI callers pass the currently
        /// visible subset; headless callers pass the full lists.
        ///
        /// The produced drawing has:
        /// - Program generated from the visible entities, with its first rapid moved
        ///   to the origin and the pierce location stored in Source.Offset
        /// - SourceEntities containing all non-bend-source entities from the result
        /// - SuppressedEntityIds containing entities whose layer or IsVisible is false
        /// - Bends copied from the provided list
        /// - Customer, Quantity, Source.Path from options / result
        /// </summary>
        /// <param name="result">Import result from <see cref="Import"/>.</param>
        /// <param name="entities">
        /// Entities to build the program from. Typically the currently visible subset.
        /// </param>
        /// <param name="bends">Bends to attach to the drawing.</param>
        /// <param name="quantity">Required quantity.</param>
        /// <param name="customer">Customer name, or null.</param>
        /// <param name="editedProgram">
        /// When non-null, replaces the generated program (used by the UI to honor
        /// in-place G-code edits). Source.Offset is still populated from the
        /// generated program so round-trips stay consistent.
        /// </param>
        /// <param name="breakoffs">
        /// Breakoffs to merge into the program and keep on the drawing; ones that cannot be
        /// resolved against <paramref name="entities"/> are kept but not applied.
        /// </param>
        /// <param name="tabbedCutouts">
        /// Tabbed cutouts to merge into the program (after breakoffs) and keep on the drawing;
        /// ones that cannot be resolved are kept but not applied.
        /// </param>
        /// <param name="entityRoles">
        /// Per-entity role overrides keyed by source entity ID, applied before breakoffs and kept
        /// on the drawing; display-only entities stay out of the program.
        /// </param>
        /// <param name="dimensions">Dimensions to keep on the drawing; they never affect the program.</param>
        /// <param name="labelBox">The part number label box to keep on the drawing; it never affects the program.</param>
        public static Drawing BuildDrawing(
            CadImportResult result,
            IEnumerable<Entity> entities,
            IEnumerable<Bend> bends,
            int quantity,
            string customer,
            OpenNest.CNC.Program editedProgram,
            IReadOnlyList<Breakoff> breakoffs = null,
            IReadOnlyList<TabbedCutout> tabbedCutouts = null,
            IReadOnlyDictionary<System.Guid, EntityRole> entityRoles = null,
            IReadOnlyList<DrawingDimension> dimensions = null,
            LabelBox labelBox = null
        )
        {
            var visible = entityRoles is { Count: > 0 }
                ? EntityRoles.ForProgram(entities, entityRoles)
                : entities as IList<Entity> ?? new List<Entity>(entities);
            var bendList = bends as IList<Bend> ?? new List<Bend>(bends);

            var cut = breakoffs is { Count: > 0 }
                ? BreakoffBuilder.Apply(visible.ToList(), breakoffs, out _)
                : visible;
            if (tabbedCutouts is { Count: > 0 })
                cut = TabbedCutoutBuilder.Apply(cut.ToList(), tabbedCutouts, out _);
            var normalized = ShapeProfile.NormalizeEntities(cut);
            var pgm = ConvertGeometry.ToProgram(normalized);

            var offset = Vector.Zero;
            if (
                pgm != null
                && pgm.Codes.Count > 0
                && pgm[0].Type == OpenNest.CNC.CodeType.RapidMove
            )
            {
                var rapid = (OpenNest.CNC.RapidMove)pgm[0];
                offset = rapid.EndPoint;
                pgm.Offset(-offset);
            }

            var drawing = new Drawing(result.Name)
            {
                Color = Drawing.GetNextColor(),
                Customer = customer,
                TreadSide = result.TreadSide,
            };
            drawing.Source.Path = result.SourcePath;
            drawing.Source.Offset = offset;
            drawing.Quantity.Required = quantity;
            drawing.Bends.AddRange(bendList);
            drawing.Breakoffs = breakoffs?.Select(b => b.Clone()).ToList() ?? new List<Breakoff>();
            drawing.TabbedCutouts = tabbedCutouts?.Select(c => c.Clone()).ToList() ?? new List<TabbedCutout>();
            drawing.Dimensions = dimensions?.Select(d => d.Clone()).ToList() ?? new List<DrawingDimension>();
            drawing.LabelBox = labelBox?.Clone();
            drawing.Program = editedProgram ?? pgm;

            var bendSources = new HashSet<Entity>(
                bendList.Where(b => b.SourceEntity != null).Select(b => b.SourceEntity)
            );

            drawing.SourceEntities = result.Entities.Where(e => !bendSources.Contains(e)).ToList();

            drawing.SuppressedEntityIds = new HashSet<System.Guid>(
                drawing
                    .SourceEntities.Where(e =>
                        !(e.Layer != null && e.Layer.IsVisible && e.IsVisible)
                    )
                    .Select(e => e.Id)
            );

            var sourceIds = new HashSet<System.Guid>(drawing.SourceEntities.Select(e => e.Id));
            drawing.EntityRoles = entityRoles?
                .Where(r => sourceIds.Contains(r.Key))
                .ToDictionary(r => r.Key, r => r.Value) ?? new Dictionary<System.Guid, EntityRole>();

            return drawing;
        }

        /// <summary>
        /// The entities an editor shows for an existing drawing, in its source frame: the stored
        /// source entities with their suppression applied to <see cref="Entity.IsVisible"/>, or
        /// for older drawings without them, the program geometry moved back by
        /// <c>Source.Offset</c> without rapids.
        /// </summary>
        public static List<Entity> EditableEntities(Drawing drawing)
        {
            if (drawing.SourceEntities != null)
            {
                // Use stored entities with stable GUIDs; apply suppression state
                var entities = new List<Entity>(drawing.SourceEntities);

                foreach (var entity in entities)
                    entity.IsVisible = !drawing.SuppressedEntityIds.Contains(entity.Id);

                return entities;
            }

            var derived = ConvertProgram.ToGeometry(drawing.Program);

            // Re-apply source offset so entities appear in their natural position
            if (drawing.Source?.Offset != null && drawing.Source.Offset != Vector.Zero)
            {
                foreach (var entity in derived)
                    entity.Offset(drawing.Source.Offset);
            }

            // Remove rapid traversals — they aren't part of the cut geometry
            derived.RemoveAll(e => e.Layer == SpecialLayers.Rapid);
            return derived;
        }

        /// <summary>
        /// Applies an edited rebuild of <paramref name="existing"/> in place, so placed parts keep
        /// their drawing reference. Geometry, source, customer, quantity and bends are taken from
        /// <paramref name="edited"/>; the library link stays. Cut pins stay too, since they
        /// live in the source frame and are resolved against the new program when used, unless
        /// <paramref name="cutPins"/> replaces them.
        /// </summary>
        /// <param name="cutPins">
        /// The cut pins of an edit that can move them; null keeps the drawing's own.
        /// </param>
        public static void ApplyEdit(
            Drawing existing, Drawing edited, List<ContourCutPin> cutPins = null)
        {
            existing.Program = edited.Program;
            existing.SourceEntities = edited.SourceEntities;
            existing.SuppressedEntityIds = edited.SuppressedEntityIds;
            existing.EntityRoles = edited.EntityRoles;
            existing.Source = edited.Source;
            existing.Customer = edited.Customer;
            existing.Quantity.Required = edited.Quantity.Required;
            existing.Bends.Clear();
            existing.Bends.AddRange(edited.Bends);
            existing.Breakoffs = edited.Breakoffs;
            existing.TabbedCutouts = edited.TabbedCutouts;
            existing.Dimensions = edited.Dimensions;
            existing.LabelBox = edited.LabelBox;
            existing.IsFlipped = edited.IsFlipped;
            existing.TreadSide = edited.TreadSide;
            if (cutPins != null)
                existing.CutPins = cutPins;
        }

        private static bool IsRepairMark(Entity e) =>
            string.Equals(e.Layer?.Name, "ETCH", System.StringComparison.OrdinalIgnoreCase)
            || string.Equals(e.Layer?.Name, "SCRIBE", System.StringComparison.OrdinalIgnoreCase);

        internal static void RemoveZeroSweepArcs(List<Entity> entities)
        {
            entities.RemoveAll(e =>
                e is Arc arc && arc.StartAngle.IsEqualTo(arc.EndAngle, Tolerance.ChainTolerance)
            );
        }

        internal static void RemoveDuplicateArcs(List<Entity> entities)
        {
            var circles = entities.OfType<Circle>().ToList();
            var arcs = entities.OfType<Arc>().ToList();
            var arcsToRemove = new List<Arc>();

            foreach (var arc in arcs)
            {
                foreach (var circle in circles)
                {
                    if (!GeometryOptimizer.IsSameStyle(arc, circle))
                        continue;

                    if (!arc.Center.DistanceTo(circle.Center).IsEqualTo(0))
                        continue;

                    if (!arc.Radius.IsEqualTo(circle.Radius))
                        continue;

                    arcsToRemove.Add(arc);
                    break;
                }
            }

            foreach (var arc in arcsToRemove)
                entities.Remove(arc);
        }
    }
}
