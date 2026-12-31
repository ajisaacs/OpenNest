using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using OpenNest.Bending;
using OpenNest.BestFit;
using OpenNest.Breakoffs;
using OpenNest.Clamps;
using OpenNest.CNC;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.CommonLines;
using OpenNest.Converters;
using OpenNest.CutOffs;
using OpenNest.Dimensions;
using OpenNest.Geometry;
using OpenNest.Labels;
using OpenNest.Support;
using OpenNest.TabbedCutouts;
using static OpenNest.IO.NestFormat;

namespace OpenNest.IO
{
    public sealed class NestReader
    {
        private readonly Stream stream;
        private readonly ZipArchive zipArchive;
        private readonly Dictionary<int, string> drawingHashes = new();
        private readonly List<string> warnings = new();

        /// <summary>Part programs and library links that could not be restored; everything else still loads.</summary>
        public IReadOnlyList<string> Warnings => warnings.AsReadOnly();

        /// <summary>
        /// Receives saved best-fit sets. Without a store, <c>bestfits/</c> entries are skipped
        /// unread; they are only a cache.
        /// </summary>
        public IBestFitStore BestFitStore { get; init; }

        /// <summary>
        /// Snapshot restore only: live drawings by <see cref="NestWriter.GetDrawingFingerprints"/>,
        /// used in place of saved drawings with the same fingerprint.
        /// </summary>
        internal IReadOnlyDictionary<string, Drawing> ReusableDrawings { get; init; }

        public NestReader(string file)
        {
            stream = new FileStream(file, FileMode.Open, FileAccess.Read);
            try
            {
                zipArchive = new ZipArchive(stream, ZipArchiveMode.Read);
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }

        public NestReader(Stream stream)
        {
            this.stream = stream;
            zipArchive = new ZipArchive(stream, ZipArchiveMode.Read);
        }

        public Nest Read()
        {
            try
            {
                return ReadNest();
            }
            finally
            {
                zipArchive.Dispose();
                stream.Close();
            }
        }

        private Nest ReadNest()
        {
            var nestJson = ReadEntry("nest.json");
            var dto = JsonSerializer.Deserialize<NestDto>(nestJson, JsonOptions);

            var reused = MatchReusableDrawings(nestJson);
            var programs = ReadPrograms(dto.Drawings.Count, reused);
            var entitySets = ReadEntitySets(dto.Drawings.Count, reused);
            var drawingMap = BuildDrawings(dto, programs, entitySets, reused);
            ReadBestFits(drawingMap);
            var nest = BuildNest(dto, drawingMap);
            // Nests converted from PEP kept etch marks only in the placed programs; give them
            // back to the drawing so removing lead-ins does not remove the marks too.
            DrawingMarkRecovery.Apply(nest);

            return nest;
        }

        private string ReadEntry(string name)
        {
            var entry =
                zipArchive.GetEntry(name)
                ?? throw new InvalidDataException($"Nest file is missing required entry '{name}'.");
            using var entryStream = entry.Open();
            using var reader = new StreamReader(entryStream);
            return reader.ReadToEnd();
        }

        /// <summary>
        /// Matches saved drawings to <see cref="ReusableDrawings"/> by fingerprint. A matched
        /// drawing is used as it is: its program and entities are not parsed, though its
        /// program hash is still recorded so saved part programs restore against it.
        /// </summary>
        private Dictionary<int, Drawing> MatchReusableDrawings(string nestJson)
        {
            var reused = new Dictionary<int, Drawing>();
            if (ReusableDrawings == null || ReusableDrawings.Count == 0)
                return reused;

            var drawings = JsonNode.Parse(nestJson)?["drawings"]?.AsArray();
            if (drawings == null)
                return reused;

            foreach (var node in drawings)
            {
                var json = node.AsObject();
                var id = json["id"].GetValue<int>();
                var name = $"programs/program-{id}";
                if (zipArchive.GetEntry(name) == null)
                    continue;

                var text = ReadEntry(name);
                var subs = zipArchive.GetEntry(name + "-subs") == null ? "" : ReadEntry(name + "-subs");
                var entitiesName = $"entities/entities-{id}";
                var entities = zipArchive.GetEntry(entitiesName) == null ? null : ReadEntry(entitiesName);
                var fingerprint = NestWriter.GetDrawingFingerprint(json, text, subs, entities);
                if (ReusableDrawings.TryGetValue(fingerprint, out var live))
                {
                    reused[id] = live;
                    drawingHashes[id] = NestWriter.GetDrawingHash(text, subs);
                }
            }
            return reused;
        }

        private Dictionary<int, Program> ReadPrograms(int count, Dictionary<int, Drawing> reused)
        {
            var programs = new Dictionary<int, Program>();
            for (var i = 1; i <= count; i++)
            {
                var name = $"programs/program-{i}";
                if (reused.ContainsKey(i) || zipArchive.GetEntry(name) == null)
                    continue;
                programs[i] = ReadProgram(name, out var hash);
                drawingHashes[i] = hash;
            }
            return programs;
        }

        private Program ReadProgram(string name, out string hash)
        {
            var text = ReadEntry(name);
            var subs = zipArchive.GetEntry(name + "-subs") == null ? "" : ReadEntry(name + "-subs");
            hash = NestWriter.GetDrawingHash(text, subs);
            using var programStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text));
            var program = new ProgramReader(programStream).Read();
            if (subs.Length > 0)
            {
                using var subsStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(subs));
                ReadSubPrograms(program, subsStream);
            }
            return program;
        }

        private void RestorePartProgram(Part part, PartDto dto, int plateId, int partIndex)
        {
            // Old files had only transient flags. They still load clean and silently.
            if (string.IsNullOrEmpty(dto.Program))
                return;

            // A missing hash cannot establish that this program belongs to the current drawing.
            if (!drawingHashes.TryGetValue(dto.DrawingId, out var hash)
                || !string.Equals(dto.DrawingHash, hash, StringComparison.Ordinal))
                return;

            try
            {
                var program = ReadProgram(dto.Program, out _);
                foreach (var call in program.Codes.OfType<SubProgramCall>())
                    if (call.Program == null || !call.Program.Codes.Any(c => c is Motion))
                        throw new InvalidDataException($"Missing or empty hole sub-program {call.Id}.");

                if (!part.RestoreLeadInProgram(program, dto.LeadInsLocked))
                    throw new InvalidDataException("The saved part program has no motion.");
                // After the install, which clears it: the settings belong to this program.
                part.CuttingParameters = CuttingParametersSerializer.FromDto(dto.CuttingParameters);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is FormatException
                || ex is OverflowException || ex is ArgumentException || ex is InvalidOperationException)
            {
                warnings.Add($"Plate {plateId}, part {partIndex} ('{part.BaseDrawing.Name}'): "
                    + $"could not restore '{dto.Program}'; loaded the clean drawing without lead-ins or tabs. {ex.Message}");
            }
        }

        private static void ReadSubPrograms(Program parent, Stream stream)
        {
            using var reader = new StreamReader(stream);
            var currentId = (int?)null;
            var lines = new List<string>();

            string line;
            while ((line = reader.ReadLine()) != null)
            {
                var trimmed = line.Trim();

                if (trimmed.StartsWith(":") && int.TryParse(trimmed.Substring(1), out var id))
                {
                    // Flush previous sub-program
                    if (currentId.HasValue && lines.Count > 0)
                        parent.SubPrograms[currentId.Value] = ParseSubProgram(lines);

                    currentId = id;
                    lines.Clear();
                }
                else if (trimmed == "M99")
                {
                    if (currentId.HasValue && lines.Count > 0)
                        parent.SubPrograms[currentId.Value] = ParseSubProgram(lines);

                    currentId = null;
                    lines.Clear();
                }
                else
                {
                    lines.Add(trimmed);
                }
            }

            // Wire up SubProgramCall.Program references
            foreach (var code in parent.Codes)
            {
                if (
                    code is SubProgramCall call
                    && parent.SubPrograms.TryGetValue(call.Id, out var sub)
                )
                    call.Program = sub;
            }
        }

        private static Program ParseSubProgram(List<string> lines)
        {
            var text = string.Join("\n", lines);
            var memStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text));
            var reader = new ProgramReader(memStream);
            return reader.Read();
        }

        private Dictionary<int, (List<Entity> entities, HashSet<Guid> suppressed, Dictionary<Guid, EntityRole> roles)> ReadEntitySets(
            int count,
            Dictionary<int, Drawing> reused
        )
        {
            var result = new Dictionary<int, (List<Entity>, HashSet<Guid>, Dictionary<Guid, EntityRole>)>();
            for (var i = 1; i <= count; i++)
            {
                var entry = zipArchive.GetEntry($"entities/entities-{i}");
                if (entry == null || reused.ContainsKey(i))
                    continue;

                using var entryStream = entry.Open();
                using var reader = new StreamReader(entryStream);
                var json = reader.ReadToEnd();
                var dto = JsonSerializer.Deserialize<EntitySetDto>(json, JsonOptions);
                var (entities, suppressed) = EntitySerializer.FromDto(dto);
                result[i] = (entities, suppressed, EntitySerializer.RolesFromDto(dto));
            }
            return result;
        }

        private Dictionary<int, Drawing> BuildDrawings(
            NestDto dto,
            Dictionary<int, Program> programs,
            Dictionary<int, (List<Entity> entities, HashSet<Guid> suppressed, Dictionary<Guid, EntityRole> roles)> entitySets,
            Dictionary<int, Drawing> reused
        )
        {
            var map = new Dictionary<int, Drawing>();
            foreach (var d in dto.Drawings)
            {
                if (reused.TryGetValue(d.Id, out var live))
                {
                    map[d.Id] = live;
                    continue;
                }

                var drawing = new Drawing(d.Name);
                drawing.Customer = d.Customer;
                drawing.Color = Color.FromArgb(d.Color.A, d.Color.R, d.Color.G, d.Color.B);
                drawing.HasCustomColor = d.CustomColor;
                drawing.Quantity.Required = d.Quantity.Required;
                drawing.Priority = NestingPriority.FromStored(d.NestPriority ?? LegacyPriority.Convert(d.Priority));
                drawing.CutFirst = d.CutFirst;
                drawing.AllowCommonLine = d.AllowCommonLine;
                drawing.IsFlipped = d.Flipped;
                drawing.TreadSide = TreadSideNames.Parse(d.TreadSide);
                drawing.FormedOverride = d.Formed;
                drawing.UnloadOverride = UnloadHandlingNames.Parse(d.Unload);
                drawing.Constraints.StepAngle = d.Constraints.StepAngle;
                drawing.Constraints.StartAngle = d.Constraints.StartAngle;
                drawing.Constraints.EndAngle = d.Constraints.EndAngle;
                drawing.Constraints.Allow180Equivalent = d.Constraints.Allow180Equivalent;
                drawing.Material = new Material(
                    d.Material.Name,
                    d.Material.Grade,
                    d.Material.Density
                );
                drawing.Source.Path = d.Source.Path;
                drawing.Source.Offset = new Vector(d.Source.Offset.X, d.Source.Offset.Y);

                if (d.Bends != null)
                {
                    foreach (var b in d.Bends)
                    {
                        drawing.Bends.Add(
                            new Bend
                            {
                                StartPoint = new Vector(b.StartX, b.StartY),
                                EndPoint = new Vector(b.EndX, b.EndY),
                                Direction = Enum.TryParse<BendDirection>(
                                    b.Direction,
                                    true,
                                    out var dir
                                )
                                    ? dir
                                    : BendDirection.Unknown,
                                Angle = b.Angle,
                                Radius = b.Radius,
                                NoteText = b.NoteText,
                            }
                        );
                    }
                }

                if (programs.TryGetValue(d.Id, out var pgm))
                    drawing.Program = pgm;

                if (entitySets.TryGetValue(d.Id, out var entitySet))
                {
                    drawing.SourceEntities = entitySet.entities;
                    drawing.SuppressedEntityIds = entitySet.suppressed;
                    drawing.EntityRoles = entitySet.roles;

                    // Older files saved etch marks as cut moves; restore their Scribe layer so
                    // nesting ignores them. The program was mutated in place, so refresh. Marks
                    // the user set to cut or display were not etched, so they are not repair sources.
                    var marks = drawing.SourceEntities.Where(e =>
                        EntityRoles.Of(e, drawing.EntityRoles) == EntityRole.Etch);
                    if (
                        drawing.Program != null
                        && ScribeLayerRepair.Apply(drawing.Program, marks, drawing.Source.Offset) > 0
                    )
                    {
                        drawing.ProgramChanged();
                    }
                }

                drawing.Library = ReadLibraryLink(d);
                drawing.CutPins = ReadCutPins(d);
                drawing.Breakoffs = ReadBreakoffs(d);
                drawing.TabbedCutouts = ReadTabbedCutouts(d);
                drawing.Dimensions = ReadDimensions(d);
                drawing.LabelBox = ReadLabelBox(d);
                map[d.Id] = drawing;
            }
            return map;
        }

        // A link that cannot be fully trusted is dropped: the drawing loads as a plain nest
        // drawing, which is what it is without a verifiable library revision.
        private DrawingLibraryLink ReadLibraryLink(DrawingDto d)
        {
            var link = d.Library;
            if (link == null)
                return null;

            if (!link.Malformed
                && !string.IsNullOrWhiteSpace(link.ServerKey)
                && link.Id != Guid.Empty
                && link.Revision >= 1
                && TryParseName<CutType>(link.CutType, out var cutType)
                && TryParseName<Units>(link.Units, out var units)
                && double.IsFinite(link.Thickness)
                && link.Thickness >= 0)
            {
                return new DrawingLibraryLink(link.ServerKey, link.Id, link.Revision, cutType, link.Thickness,
                    link.MaterialName, link.MaterialGrade, units, link.Notes, link.PackageSha256);
            }

            warnings.Add($"Drawing '{d.Name}': its drawing library link could not be read; "
                + "loaded it as a nest drawing without a library revision.");
            return null;
        }

        // Pins are independent: one that cannot be trusted is skipped and the rest still apply.
        private List<ContourCutPin> ReadCutPins(DrawingDto d)
        {
            var pins = new List<ContourCutPin>();
            if (d.CutPins == null)
                return pins;

            for (var i = 0; i < d.CutPins.Count; i++)
            {
                var pin = CutPinFormat.Read(d.CutPins[i], out var problem);
                if (pin != null)
                    pins.Add(pin);
                else
                    warnings.Add($"Drawing '{d.Name}': cut pin {i + 1} could not be read ({problem}); "
                        + "skipped it, so that contour uses the nest's cutting settings.");
            }
            return pins;
        }

        // The program already has breakoffs applied; a dropped definition only loses editability.
        private List<Breakoff> ReadBreakoffs(DrawingDto d)
        {
            return ReadTabbedDefinitions(d, d.Breakoffs, "breakoff", dto =>
                HasValidTabs(dto.EdgeIds, dto.TabWidth, dto.TabCenters)
                    ? new Breakoff
                    {
                        EdgeIds = dto.EdgeIds.ToList(),
                        Flip = dto.Flip,
                        TabWidth = dto.TabWidth,
                        TabCenters = dto.TabCenters.ToList(),
                    }
                    : null);
        }

        // Like breakoffs: the program already has the tabs applied, so a dropped definition only
        // loses editability.
        private List<TabbedCutout> ReadTabbedCutouts(DrawingDto d)
        {
            return ReadTabbedDefinitions(d, d.TabbedCutouts, "tabbed cutout", dto =>
                HasValidTabs(dto.EdgeIds, dto.TabWidth, dto.TabCenters)
                    ? new TabbedCutout
                    {
                        EdgeIds = dto.EdgeIds.ToList(),
                        TabWidth = dto.TabWidth,
                        TabCenters = dto.TabCenters.ToList(),
                    }
                    : null);
        }

        // Breakoffs and tabbed cutouts persist the same tab spans; read returns null for an
        // unreadable entry, which is dropped with a warning naming its kind and 1-based position.
        private List<T> ReadTabbedDefinitions<TDto, T>(
            DrawingDto d, List<TDto> dtos, string kind, Func<TDto, T> read)
            where TDto : class
            where T : class
        {
            var definitions = new List<T>();
            if (dtos == null)
                return definitions;

            for (var i = 0; i < dtos.Count; i++)
            {
                var dto = dtos[i];
                var definition = dto == null ? null : read(dto);
                if (definition != null)
                {
                    definitions.Add(definition);
                }
                else
                {
                    warnings.Add($"Drawing '{d.Name}': {kind} {i + 1} could not be read; its cut geometry "
                        + $"is kept, but it can no longer be edited as a {kind}.");
                }
            }
            return definitions;
        }

        private static bool HasValidTabs(List<Guid> edgeIds, double tabWidth, List<double> tabCenters)
        {
            return edgeIds is { Count: > 0 } && tabCenters != null
                && tabWidth > 0 && double.IsFinite(tabWidth)
                && tabCenters.All(double.IsFinite);
        }

        // Dimensions are annotations: a dropped one never changes what is cut.
        private List<DrawingDimension> ReadDimensions(DrawingDto d)
        {
            var dimensions = new List<DrawingDimension>();
            if (d.Dimensions == null)
                return dimensions;

            for (var i = 0; i < d.Dimensions.Count; i++)
            {
                var dto = d.Dimensions[i];
                if (ReadDimension(dto) is { } dimension)
                    dimensions.Add(dimension);
                else
                    warnings.Add($"Drawing '{d.Name}': dimension {i + 1} could not be read; skipped it.");
            }
            return dimensions;
        }

        // Null when the entry lacks something its kind needs.
        private static DrawingDimension ReadDimension(DimensionDto dto)
        {
            if (dto == null || !TryParseName<DimensionKind>(dto.Kind, out var kind)
                || !double.IsFinite(dto.Offset))
                return null;
            if (kind == DimensionKind.Aligned)
                return ReadAlignedDimension(dto);
            if (dto.Offset == 0)
                return null;
            if (!DrawingDimension.IsRadialKind(kind))
                return new DrawingDimension { Kind = kind, Offset = dto.Offset };
            if (!IsEntityId(dto.EntityId) || dto.Angle is not { } angle || !double.IsFinite(angle))
                return null;
            return new DrawingDimension
            {
                Kind = kind,
                Offset = dto.Offset,
                EntityId = dto.EntityId!.Value,
                Angle = angle,
            };
        }

        private static DrawingDimension ReadAlignedDimension(DimensionDto dto)
        {
            if (!IsEntityId(dto.EntityId) || !double.IsFinite(dto.Along ?? 0)
                || !TryParseName<DimensionAnchor>(dto.Anchor, out var anchor)
                || anchor != DimensionAnchor.Length && !IsEntityId(dto.ToEntityId))
                return null;
            return new DrawingDimension
            {
                Kind = DimensionKind.Aligned,
                Offset = dto.Offset,
                EntityId = dto.EntityId!.Value,
                Anchor = anchor,
                ToEntityId = anchor == DimensionAnchor.Length ? Guid.Empty : dto.ToEntityId!.Value,
                Along = dto.Along,
            };
        }

        private static bool IsEntityId(Guid? id) => id is { } value && value != Guid.Empty;

        // The label box is an annotation: one that cannot be read is dropped, never what is cut.
        private LabelBox ReadLabelBox(DrawingDto d)
        {
            if (d.LabelBox == null)
                return null;

            var box = new LabelBox(new Vector(d.LabelBox.X, d.LabelBox.Y), d.LabelBox.Width, d.LabelBox.Height,
                d.LabelBox.Rotation);
            if (box.IsValid)
                return box;

            warnings.Add($"Drawing '{d.Name}': its label box could not be read; skipped it.");
            return null;
        }

        private bool ReadPinsOff(PartDto dto, int plateId, int partIndex, Part part)
        {
            if (dto.DrawingPinsOff is bool pinsOff)
                return pinsOff;

            warnings.Add($"Plate {plateId}, part {partIndex} ('{part.BaseDrawing.Name}'): its drawing pins "
                + "setting could not be read; the drawing's cut pins apply.");
            return false;
        }

        private bool ReadDisplayOnly(PartDto dto, int plateId, int partIndex, Part part)
        {
            if (dto.DisplayOnly is bool displayOnly)
                return displayOnly;

            warnings.Add($"Plate {plateId}, part {partIndex} ('{part.BaseDrawing.Name}'): its display only "
                + "setting could not be read; the part is cut.");
            return false;
        }

        // Single enum names only: Enum.TryParse also accepts numbers and comma lists.
        private static bool TryParseName<T>(string text, out T value)
            where T : struct, Enum
        {
            value = default;
            return !string.IsNullOrEmpty(text)
                && text.All(char.IsAsciiLetter)
                && Enum.TryParse(text, ignoreCase: false, out value)
                && Enum.IsDefined(value);
        }

        private void ReadBestFits(Dictionary<int, Drawing> drawingMap)
        {
            if (BestFitStore == null)
                return;

            foreach (var kvp in drawingMap)
            {
                var entry = zipArchive.GetEntry($"bestfits/bestfit-{kvp.Key}");
                if (entry == null)
                    continue;

                using var entryStream = entry.Open();
                using var reader = new StreamReader(entryStream);
                var json = reader.ReadToEnd();

                var sets = JsonSerializer.Deserialize<List<BestFitSetDto>>(json, JsonOptions);
                if (sets == null)
                    continue;

                BestFitStore.Import(kvp.Value, sets.Select(FromDto).ToList());
            }
        }

        private static SavedPairSet FromDto(BestFitSetDto set) =>
            new(
                set.PlateWidth,
                set.PlateHeight,
                set.Spacing,
                set.Results.Select(r => new SavedPairResult(
                    r.Part1Rotation,
                    r.Part2Rotation,
                    r.Part2OffsetX,
                    r.Part2OffsetY,
                    r.StrategyType,
                    r.TestNumber,
                    r.CandidateSpacing,
                    r.RotatedArea,
                    r.BoundingWidth,
                    r.BoundingHeight,
                    r.OptimalRotation,
                    r.Keep,
                    r.Reason,
                    r.TrueArea,
                    r.HullAngles
                )).ToList(),
                set.CanonicalAngle
            );

        /// <summary>
        /// The saved machine clamp rail, or null when absent, empty or malformed (a bad rail
        /// is ignored rather than failing the nest; each plate's saved zones still load). A
        /// missing or invalid removal-minutes value falls back to <see cref="ClampRail.DefaultRemovalMinutes"/>,
        /// and a missing or invalid clearance to the sheet's bottom edge spacing.
        /// </summary>
        /// <summary>The saved support bed, or null when absent or invalid (a bad bed never fails the nest).</summary>
        /// <summary>
        /// The plate's sheet outline, or null (a rectangle) when the file has none or the value
        /// is malformed or not a simple polygon; the latter adds a warning naming the plate.
        /// </summary>
        private SheetOutline ReadOutline(SheetOutlineDto dto, int plateId)
        {
            if (dto == null)
                return null;
            string problem = dto.Problem;
            if (problem == null)
            {
                try
                {
                    return new SheetOutline(
                        dto.Points.Select(p => new Vector(p.X, p.Y)),
                        dto.Obstacles?.Select(o => o.Select(p => new Vector(p.X, p.Y))));
                }
                catch (ArgumentException exception)
                {
                    problem = exception.Message;
                }
            }
            warnings.Add($"Plate {plateId}: its sheet outline could not be read ({problem}); "
                + "the plate loads as a rectangle of its saved size.");
            return null;
        }

        /// <summary>
        /// The saved cut-off settings, field by field over the defaults: a missing, negative or
        /// nonfinite length keeps its default rather than generating different geometry.
        /// </summary>
        private static CutOffSettings ReadCutOffSettings(CutOffSettingsDto dto)
        {
            var settings = new CutOffSettings();
            if (dto == null)
                return settings;
            static bool Valid(double value) => double.IsFinite(value) && value >= 0;
            if (Valid(dto.PartClearance))
                settings.PartClearance = dto.PartClearance;
            if (Valid(dto.Overtravel))
                settings.Overtravel = dto.Overtravel;
            if (Valid(dto.MinSegmentLength))
                settings.MinSegmentLength = dto.MinSegmentLength;
            if (string.Equals(dto.CutDirection, "towardOrigin", StringComparison.OrdinalIgnoreCase))
                settings.CutDirection = CutDirection.TowardOrigin;
            settings.LockHeadHeight = dto.LockHeadHeight;
            if (Valid(dto.HeadLockOvercut))
                settings.HeadLockOvercut = dto.HeadLockOvercut;
            return settings;
        }

        private static SupportBed ReadSupportBed(SupportBedDto dto)
        {
            if (dto == null)
                return null;
            try
            {
                if (dto.Type != "slats")
                    return new SupportGrid(dto.PitchX, dto.PitchY, dto.OffsetX, dto.OffsetY,
                        dto.RegistrationTolerance, dto.StabilityMargin);
                SlatAxis? axis = dto.Axis switch
                {
                    "x" => SlatAxis.X,
                    "y" => SlatAxis.Y,
                    _ => null,
                };
                return axis is { } along
                    ? new SupportSlats(along, dto.Pitch, dto.Thickness, dto.Offset,
                        dto.RegistrationTolerance, dto.StabilityMargin)
                    : null;
            }
            catch (ArgumentOutOfRangeException)
            {
                return null;
            }
        }

        private static ClampRail ReadClampRail(ClampRailDto dto)
        {
            if (dto == null)
                return null;
            var clamps = Edge(dto.Centers, ClampEdge.OriginSide)
                .Concat(Edge(dto.FarSideCenters, ClampEdge.FarSide))
                .Concat(Edge(dto.OriginEndCenters, ClampEdge.OriginEnd))
                .Concat(Edge(dto.FarEndCenters, ClampEdge.FarEnd))
                .ToList();
            if (clamps.Count == 0)
                return null;
            try
            {
                // An invalid removal time (negative or not finite) falls back to the default
                // rather than dropping the rail, which would also discard every sheet's
                // removed-clamp state.
                var minutes = dto.RemovalMinutes is double m && double.IsFinite(m) && m >= 0
                    ? m
                    : ClampRail.DefaultRemovalMinutes;
                double? clearance = dto.Clearance is double c && double.IsFinite(c) && c >= 0 ? c : null;
                return new ClampRail(dto.Width, dto.Depth, clamps, minutes, clearance);
            }
            catch (ArgumentException)
            {
                return null;
            }

            static IEnumerable<RailClamp> Edge(List<double> centers, ClampEdge edge) =>
                centers?.Select(c => new RailClamp(edge, c)) ?? Enumerable.Empty<RailClamp>();
        }

        private Nest BuildNest(NestDto dto, Dictionary<int, Drawing> drawingMap)
        {
            var nest = new Nest();
            nest.Name = dto.Name;

            Units units;
            if (Enum.TryParse(dto.Units, true, out units))
                nest.Units = units;

            nest.Customer = dto.Customer;
            nest.DateCreated = DateTime.Parse(dto.DateCreated);
            nest.DateLastModified = DateTime.Parse(dto.DateLastModified);
            nest.Notes = dto.Notes;
            nest.AssistGas = dto.AssistGas ?? "";
            // Additive v2 fields: absent or unknown values keep the defaults.
            nest.Status = Enum.TryParse<NestStatus>(dto.Status, true, out var status)
                ? status
                : NestStatus.Quote;
            nest.MadeBy = dto.MadeBy ?? "";
            nest.JobNumber = dto.JobNumber ?? "";
            nest.Machine = dto.Machine is { } machine ? new NestMachine(machine.Id, machine.Name) : null;

            // Nest-level material and thickness (fall back to PlateDefaults for old files)
            var pd = dto.PlateDefaults;
            var matDto = dto.Material ?? pd.Material;
            nest.Thickness = dto.Thickness > 0 ? dto.Thickness : pd.Thickness;
            nest.ThicknessName = dto.ThicknessName ?? "";
            nest.CutProcess = dto.CutProcess ?? "";
            nest.Material = new Material(matDto.Name, matDto.Grade, matDto.Density);

            // Plate defaults
            nest.PlateDefaults.Size = new OpenNest.Geometry.Size(pd.Size.Width, pd.Size.Length);
            nest.PlateDefaults.Quadrant = pd.Quadrant;
            nest.PlateDefaults.PartSpacing = pd.PartSpacing;
            nest.PlateDefaults.EdgeSpacing = new Spacing(
                pd.EdgeSpacing.Left,
                pd.EdgeSpacing.Bottom,
                pd.EdgeSpacing.Right,
                pd.EdgeSpacing.Top
            );
            nest.PlateDefaults.Cost = pd.Cost;
            var clampRail = ReadClampRail(pd.ClampRail);
            nest.PlateDefaults.ClampRail = clampRail;
            // Plates read below follow the nest's bed as they are added.
            nest.SetSupportBed(ReadSupportBed(pd.SupportBed));

            // Stock options: sheet sizes and salvage rate
            nest.SalvageRate = dto.SalvageRate;
            nest.CommonLineUsage = CommonLineUsageNames.Parse(dto.CommonLineUsage);
            nest.PartOrientation = PartOrientationNames.Parse(dto.PartOrientation);
            nest.MinimumRemnantDimension = double.IsFinite(dto.MinimumRemnantDimension)
                && dto.MinimumRemnantDimension > 0
                    ? dto.MinimumRemnantDimension
                    : Nest.DefaultMinimumRemnantDimension;
            if (dto.PlateOptions != null)
            {
                nest.PlateOptions = dto
                    .PlateOptions.Select(o => new PlateOption
                    {
                        Width = o.Width,
                        Length = o.Length,
                        Cost = o.Cost,
                    })
                    .ToList();
            }

            // Drawings
            foreach (var d in drawingMap.OrderBy(k => k.Key))
                nest.Drawings.Add(d.Value);

            // Plates
            foreach (var p in dto.Plates.OrderBy(p => p.Id))
            {
                var plate = new Plate();
                plate.Size = new OpenNest.Geometry.Size(p.Size.Width, p.Size.Length);
                plate.Quadrant = p.Quadrant;
                plate.Quantity = p.Quantity;
                plate.PartSpacing = p.PartSpacing;
                plate.EdgeSpacing = new Spacing(
                    p.EdgeSpacing.Left,
                    p.EdgeSpacing.Bottom,
                    p.EdgeSpacing.Right,
                    p.EdgeSpacing.Top
                );
                plate.GrainAngle = p.GrainAngle;
                plate.CuttingParameters = CuttingParametersSerializer.FromDto(p.CuttingParameters);
                // Compared with the loaded layout, so a plan stays current only if nothing moved.
                if (!string.IsNullOrWhiteSpace(p.CuttingPlan?.Fingerprint))
                    plate.CuttingPlan = new CNC.CuttingPlanning.CuttingPlanStamp(p.CuttingPlan.Fingerprint, p.CuttingPlan.Verified);
                if (!string.IsNullOrWhiteSpace(p.PostedLayout))
                    plate.PostedLayout = p.PostedLayout;
                plate.Outline = ReadOutline(p.Outline, p.Id);
                plate.Cost = p.Cost;
                plate.ChargeFullSheet = p.ChargeFullSheet;
                foreach (var spot in p.GrainMarks ?? [])
                    plate.GrainMarkSpots.Add(new Vector(spot.X, spot.Y));

                // Clamp zones: older files have no key at all; an individually invalid
                // entry is dropped rather than poisoning the whole nest.
                if (p.Clamps != null)
                {
                    foreach (var c in p.Clamps)
                    {
                        try
                        {
                            plate.ClampZones.Add(
                                new ClampZone(c.Id, new OpenNest.Geometry.Box(c.X, c.Y, c.Length, c.Width))
                            );
                        }
                        catch (ArgumentException)
                        {
                            // Invalid zone definition; ignore this one entry.
                        }
                    }
                }

                // A plate follows the nest rail only when its saved zones are exactly the
                // rail's for this sheet minus any saved removed-clamp ids (C13); otherwise
                // the saved zones are kept as static, explicit data.
                var removedClamps = p.RemovedClamps?
                    .Where(id => !string.IsNullOrEmpty(id))
                    .ToHashSet(StringComparer.Ordinal)
                    ?? new HashSet<string>();
                // A sheet saved with its own rail (not the nest default) follows that one.
                var plateRail = ReadClampRail(p.ClampRail) ?? clampRail;
                if (plateRail != null && plateRail.Matches(plate, removedClamps))
                    plate.SetClampRail(plateRail, removedClamps);

                // Codes name sheets in order, so a blank entry ends the coded sheets.
                if (p.StockItemCodes != null)
                    plate.StockItemCodes = p.StockItemCodes.TakeWhile(code => !string.IsNullOrWhiteSpace(code)).ToList();

                var readParts = new Part[p.Parts.Count];
                for (var partIndex = 0; partIndex < p.Parts.Count; partIndex++)
                {
                    var partDto = p.Parts[partIndex];
                    if (!drawingMap.TryGetValue(partDto.DrawingId, out var dwg))
                        continue;

                    var part = new Part(dwg);
                    part.Rotate(partDto.Rotation);
                    part.Offset(new Vector(partDto.X, partDto.Y));
                    RestorePartProgram(part, partDto, p.Id, partIndex);
                    part.DrawingPinsOff = ReadPinsOff(partDto, p.Id, partIndex, part);
                    part.DisplayOnly = ReadDisplayOnly(partDto, p.Id, partIndex, part);
                    plate.Parts.Add(part);
                    readParts[partIndex] = part;
                }

                // Common lines: a group naming a missing part keeps the rest; one left with
                // fewer than two parts, or with an unusable kerf, is dropped.
                plate.CutCommonLinesTwice = p.CutCommonLinesTwice;
                foreach (var group in p.CommonLines ?? new List<CommonLineDto>())
                {
                    var members = (group?.Parts ?? Array.Empty<int>())
                        .Where(index => index >= 0 && index < readParts.Length && readParts[index] != null)
                        .Select(index => readParts[index])
                        .Distinct()
                        .ToList();
                    if (members.Count >= 2 && double.IsFinite(group.Kerf) && group.Kerf > 0
                        && !members.Any(member => plate.CommonLineGroupOf(member) != null))
                        plate.CommonLines.Add(new CommonLineGroup(members, group.Kerf));
                }

                // Cut-offs
                if (p.CutOffs != null)
                {
                    var places = new Dictionary<CutOff, IReadOnlyList<int>>();
                    var firstPlaces = new Dictionary<CutOff, int>();

                    foreach (var cutoffDto in p.CutOffs)
                    {
                        var axis =
                            cutoffDto.Axis?.ToLowerInvariant() == "horizontal"
                                ? CutOffAxis.Horizontal
                                : CutOffAxis.Vertical;
                        var cutoff = new CutOff(new Vector(cutoffDto.X, cutoffDto.Y), axis)
                        {
                            StartLimit = cutoffDto.StartLimit,
                            EndLimit = cutoffDto.EndLimit,
                            // A nonpositive or nonfinite overcut is no head-locked overcut.
                            HeadLockOvercut = double.IsFinite(cutoffDto.HeadLockOvercut)
                                && cutoffDto.HeadLockOvercut > 0 ? cutoffDto.HeadLockOvercut : 0,
                            FarEdgeFirst = cutoffDto.FarEdgeFirst,
                            SafetyRaises = cutoffDto.SafetyRaises,
                            // Nonfinite or empty gaps are dropped; overlapping ones merge.
                            Gaps = cutoffDto.Gaps?.Where(gap => gap != null)
                                .Select(gap => new CutOffGap(gap.Start, gap.End)).ToList(),
                        };
                        plate.CutOffs.Add(cutoff);

                        if (cutoffDto.Segments is { Length: > 0 } segments)
                            places[cutoff] = segments;
                        else if (cutoffDto.Sequence is int index)
                            firstPlaces[cutoff] = index;
                    }

                    plate.RegenerateCutOffs(ReadCutOffSettings(p.CutOffSettings), places, firstPlaces);
                }

                nest.Plates.Add(plate);
            }

            return nest;
        }
    }
}
