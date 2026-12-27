using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpenNest.CNC;
using OpenNest.Labels;

namespace OpenNest.Posts.Cincinnati
{
    public sealed class CincinnatiPostProcessor
        : IJsonConfigPostProcessor,
            IPostProcessorNestAware,
            IMaterialProvidingPostProcessor,
            IPostVerificationSupport,
            IPostProcessorMachineAware,
            IPostProcessorSourceAware
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() },
        };

        public string Name => "Cincinnati CL-707";
        public string Author => "OpenNest";
        public string Description => "Cincinnati CL-707/CL-800/CL-900/CL-940/CLX family";

        /// <summary>Etch-first writing and part sub-programs can change it; see <see cref="PlacedProgramOrderChange"/>.</summary>
        public bool PreservesPlacedProgramOrder => false;

        public bool WritesHeadHeightLock => Config.HasHeadHeightLockCodes();

        public bool WritesGrainMarks => true;

        /// <summary>
        /// Null when this nest posts with the current settings in exactly its placed motion order,
        /// which Plan Cutting's scribes-first programs do; otherwise what the post changes.
        /// </summary>
        public string PlacedProgramOrderChange(Nest nest) => CincinnatiPlacedOrder.Change(nest, Config);

        public CincinnatiPostConfig Config { get; private set; }

        // The machine's values for one nest (see UseMachineValues); never used for another. Held
        // weakly, so a post kept loaded does not keep a closed nest alive.
        private WeakReference<Nest> _machineValuesNest;
        private PostMachineValues _machineValues;

        /// <summary>
        /// Takes the nest's cut profile from its machine: its gas picks the cut library, its own
        /// library (when it names one) is selected, and its lens and nozzle are noted in the
        /// program. Without a profile the nest posts as before; the thickness's gas is not read.
        /// </summary>
        public void UseMachineValues(Nest nest, PostMachineValues values)
        {
            _machineValuesNest = nest == null ? null : new WeakReference<Nest>(nest);
            _machineValues = values;
            if (nest == null || values?.CutProfile is not { } profile)
                return;
            Config.SelectedLibrary = profile.Library.Length > 0
                ? profile.Library
                : MaterialLibraryResolver.FindCutEntry(
                    Config.MaterialLibraries, nest.Material?.Name ?? "", nest.Thickness, Gas(nest))
                    ?.Library ?? "";
        }

        private readonly NestPostSource _source = new();

        /// <summary>Takes the version, revision and user the header comment names.</summary>
        public void UseSource(Nest nest, PostSource source) => _source.Use(nest, source);

        /// <summary>The time in the program header; now unless a caller sets it.</summary>
        public Func<DateTime> Clock { get; set; } = () => DateTime.Now;

        private PostMachineValues MachineValues(Nest nest) =>
            _machineValuesNest != null
            && _machineValuesNest.TryGetTarget(out var known)
            && ReferenceEquals(nest, known)
                ? _machineValues ?? PostMachineValues.None
                : PostMachineValues.None;

        /// <summary>
        /// The gas the nest is cut with: its cut profile's, else the nest's own, else the post's
        /// default.
        /// </summary>
        private string Gas(Nest nest) =>
            MachineValues(nest).CutProfile is { AssistGas.Length: > 0 } profile
                ? profile.AssistGas
                : MaterialLibraryResolver.ResolveGas(nest, Config);

        object IConfigurablePostProcessor.Config => Config;

        public IEnumerable<string> GetMaterialNames()
        {
            if (Config?.MaterialLibraries == null)
                return System.Array.Empty<string>();

            return Config
                .MaterialLibraries.Select(e => e.Material)
                .Where(s => !string.IsNullOrWhiteSpace(s));
        }

        /// <summary>
        /// Pre-selects the library auto-resolution would post for this nest (material,
        /// thickness within tolerance and assist gas), so the configuration dialog shows
        /// it. With no matching entry the selection is cleared rather than guessed.
        /// </summary>
        public void PrepareForNest(Nest nest)
        {
            // Machine values given for an earlier post may be out of date; the front end hands
            // them over again after this.
            _machineValuesNest = null;
            Config.SelectedLibrary = "";
            if (nest == null)
                return;

            var entry = MaterialLibraryResolver.FindCutEntry(
                Config.MaterialLibraries,
                nest.Material?.Name ?? "",
                nest.Thickness,
                MaterialLibraryResolver.ResolveGas(nest, Config)
            );
            Config.SelectedLibrary = entry?.Library ?? "";
        }

        /// <summary>Loads this PC's saved settings, else the shipped defaults (see <see cref="PostSettingsFile"/>).</summary>
        public CincinnatiPostProcessor()
        {
            var json = PostSettingsFile.Read(typeof(CincinnatiPostProcessor).Assembly);
            Config = json == null
                ? new CincinnatiPostConfig()
                : JsonSerializer.Deserialize<CincinnatiPostConfig>(json, JsonOptions) ?? new CincinnatiPostConfig();
        }

        public CincinnatiPostProcessor(CincinnatiPostConfig config)
        {
            Config = config;
        }

        public void SaveConfig() => PostSettingsFile.Write(typeof(CincinnatiPostProcessor).Assembly, SerializeConfig());

        public string SerializeConfig() => JsonSerializer.Serialize(Config, JsonOptions);

        public void LoadConfig(string json) =>
            Config =
                JsonSerializer.Deserialize<CincinnatiPostConfig>(json, JsonOptions)
                ?? throw new JsonException("The post settings are empty.");

        /// <summary>
        /// Writes the program to <paramref name="outputStream"/> only once it is complete, so a
        /// refusal found while writing leaves the stream untouched.
        /// </summary>
        public void Post(Nest nest, Stream outputStream)
        {
            var program = Render(nest);
            outputStream.Write(program, 0, program.Length);
        }

        private byte[] Render(Nest nest)
        {
            using var buffer = new MemoryStream();
            Write(nest, buffer);
            return buffer.ToArray();
        }

        private void Write(Nest nest, Stream outputStream)
        {
            // Refuse before writing anything: a head-locked overcut needs the lock codes.
            HeadHeightLock.EnsurePostable(nest, Config.HasHeadHeightLockCodes(), Name);
            // M47 raises the head before a marked rapid; the markers must be well formed.
            HeadRaise.EnsurePostable(nest, true, Name);
            // Shared cuts and remainders need per-contour compensation this post does not write.
            CommonLineCuts.EnsurePostable(nest, this);
            EnsureProcessResolvable(nest);
            TableSize.EnsureFits(nest, Config.MaxTableX, Config.MaxTableY);
            var preAppliedKerf = PreAppliedKerf(nest);

            // 1. Create variable manager and register standard variables
            var vars = CreateVariableManager();

            // 2. Filter to plates with something to cut (display-only parts are never cut)
            var plates = nest.Plates.Where(p => p.CutParts.Any()).ToList();

            // 3. Register user variables from drawing programs
            var userVarMapping = RegisterUserVariables(vars, plates);

            // 4. Resolve gas and library files
            var resolver = new MaterialLibraryResolver(Config);
            var gas = Gas(nest);
            var etchLibrary = resolver.ResolveEtchLibrary(Config.DefaultEtchGas);

            // Resolve cut library from nest material/thickness for preamble
            var firstPlate = plates.FirstOrDefault();
            var initialCutLibrary = resolver.ResolveCutLibrary(
                nest.Material?.Name ?? "",
                nest.Thickness,
                gas
            );

            // 5. Build part sub-program registry (if enabled)
            Dictionary<Part, PartSubprogram> partSubprograms = null;
            List<(int subNum, string name, Program program, bool holes)> subprogramEntries = null;

            if (Config.UsePartSubprograms)
                (partSubprograms, subprogramEntries) = CincinnatiPartSubprogramWriter.BuildRegistry(
                    plates,
                    Config.PartSubprogramStart
                );

            // 5b. Build hole sub-program registry (SubProgramCalls across all parts)
            var holeStartNumber = Config.PartSubprogramStart + (subprogramEntries?.Count ?? 0);
            var (holeMapping, holeEntries) = CincinnatiPartSubprogramWriter.BuildHoleRegistry(
                plates,
                subprogramEntries?.Select(e => e.program),
                holeStartNumber
            );

            // 6. Create writers
            var preamble = new CincinnatiPreambleWriter(Config) { Clock = Clock };
            var sheetWriter = new CincinnatiSheetWriter(
                Config,
                vars,
                holeMapping.Count > 0 ? holeMapping : null
            )
            {
                PreAppliedKerf = preAppliedKerf,
            };

            // 7. Build material description from nest
            var material = nest.Material;
            var materialDesc =
                material != null
                    ? $"{material.Name}{(string.IsNullOrEmpty(material.Grade) ? "" : $", {material.Grade}")}"
                    : "";

            // 8. Write to stream
            // No byte-order mark: the control reads ASCII ISO text (EM-574 p.7-158).
            using var writer = new StreamWriter(
                outputStream,
                new UTF8Encoding(false),
                1024,
                leaveOpen: true
            );

            // Main program
            preamble.WriteMainProgram(
                writer,
                nest.Name ?? "NEST",
                materialDesc,
                plates,
                initialCutLibrary,
                MachineValues(nest).CutProfile?.OperatorNote(gas),
                _source.CommentFor(nest)
            );

            // Variable declaration subprogram
            preamble.WriteVariableDeclaration(writer, vars);

            // Sheet subprograms (one per unique layout, quantity handled via L count in main)
            for (var i = 0; i < plates.Count; i++)
            {
                var plate = plates[i];
                var layoutIndex = i + 1;
                var subNumber = Config.SheetSubprogramStart + i;
                var cutLibrary = resolver.ResolveCutLibrary(
                    nest.Material?.Name ?? "",
                    nest.Thickness,
                    gas
                );
                sheetWriter.Write(
                    writer,
                    plate,
                    nest.Name ?? "NEST",
                    layoutIndex,
                    subNumber,
                    cutLibrary,
                    etchLibrary,
                    partSubprograms,
                    userVarMapping
                );
            }

            // Part sub-programs (if enabled)
            if (subprogramEntries != null)
            {
                var partSubWriter = new CincinnatiPartSubprogramWriter(
                    Config,
                    holeMapping.Count > 0 ? holeMapping : null
                )
                {
                    PreAppliedKerf = preAppliedKerf,
                };
                var sheetDiagonal =
                    firstPlate != null
                        ? System.Math.Sqrt(
                            firstPlate.Size.Width * firstPlate.Size.Width
                                + firstPlate.Size.Length * firstPlate.Size.Length
                        )
                        : 100.0;

                foreach (var (subNum, name, pgm, holes) in subprogramEntries)
                {
                    partSubWriter.Write(
                        writer,
                        pgm,
                        name,
                        subNum,
                        initialCutLibrary,
                        etchLibrary,
                        sheetDiagonal,
                        holes
                    );
                }
            }

            // Hole sub-programs (SubProgramCall definitions)
            if (holeEntries.Count > 0)
            {
                var holeSubWriter = new CincinnatiPartSubprogramWriter(Config)
                {
                    PreAppliedKerf = preAppliedKerf,
                };
                var sheetDiagonal =
                    firstPlate != null
                        ? System.Math.Sqrt(
                            firstPlate.Size.Width * firstPlate.Size.Width
                                + firstPlate.Size.Length * firstPlate.Size.Length
                        )
                        : 100.0;

                // Entries are absolute-mode copies with a leading rapid already ensured.
                foreach (var (subNum, pgm) in holeEntries)
                {
                    holeSubWriter.Write(
                        writer,
                        pgm,
                        "HOLE",
                        subNum,
                        initialCutLibrary,
                        etchLibrary,
                        sheetDiagonal,
                        holes: true
                    );
                }
            }

            writer.Flush();
        }

        public void Post(Nest nest, string outputFile)
        {
            // Refuse before creating the file, so a refusal never empties an existing program.
            DisplayPerimeterTail.EnsurePostable(nest);
            HeadHeightLock.EnsurePostable(nest, Config.HasHeadHeightLockCodes(), Name);
            HeadRaise.EnsurePostable(nest, true, Name);
            // Shared cuts and remainders need per-contour compensation this post does not write.
            CommonLineCuts.EnsurePostable(nest, this);
            EnsureProcessResolvable(nest);
            PreAppliedKerf(nest);
            // Render the whole program first: a refusal found while writing must not empty or
            // half-write an existing program.
            var program = Render(nest);
            File.WriteAllBytes(outputFile, program);
        }

        /// <summary>
        /// Refuses a nest the controller would cut with the wrong process: a cut profile the
        /// machine lacks, coordinates in other
        /// units than the G20/G21 the post declares, or features with no G89 library, which
        /// leave the controller on whatever library it loaded last.
        /// </summary>
        private void EnsureProcessResolvable(Nest nest)
        {
            if (MachineValues(nest).MissingCutProfileMessage(nest) is { } missing)
                throw new InvalidOperationException(missing);
            if (nest.Units != Config.PostedUnits)
                throw new InvalidOperationException(
                    $"The nest is in {nest.Units} but the {Name} post writes {Config.PostedUnits}. "
                        + "Change the post's Posted units, or the nest's units, so they match.");

            // Each sheet's drop grain marks are etched too (docs/grain-marks.md).
            var parts = nest.Plates
                .SelectMany(p => GrainMarks.PostPart(p) is { } grain ? p.CutParts.Prepend(grain) : p.CutParts)
                .Where(p => p?.Program != null).ToList();
            if (!Config.RequireLibraries || parts.Count == 0)
                return;

            var resolver = new MaterialLibraryResolver(Config);
            var gas = Gas(nest);
            if (parts.Any(p => HasMoves(p.Program, etch: false))
                && string.IsNullOrEmpty(resolver.ResolveCutLibrary(nest.Material?.Name ?? "", nest.Thickness, gas)))
                throw new InvalidOperationException(
                    $"The {Name} post has no cut library for {nest.Material?.Name ?? "(no material)"} "
                        + $"{nest.Thickness} with {gas} assist gas. Add a row to the post's cut libraries "
                        + "or select a library before posting.");

            if (parts.Any(p => HasMoves(p.Program, etch: true))
                && string.IsNullOrEmpty(resolver.ResolveEtchLibrary(Config.DefaultEtchGas)))
                throw new InvalidOperationException(
                    $"The nest has etch features but the {Name} post has no etch library for "
                        + $"{Config.DefaultEtchGas} gas. Add one to the post's etch libraries before posting.");
        }

        /// <summary>
        /// The kerf <see cref="KerfMode.PreApplied"/> offsets paths by (half of it), or 0 when the
        /// control compensates. Every plate with parts must carry the same positive kerf: part
        /// and hole sub-programs are shared between plates, so they hold one offset.
        /// </summary>
        private double PreAppliedKerf(Nest nest)
        {
            if (Config.KerfCompensation != KerfMode.PreApplied)
                return 0;

            double? nestKerf = null;
            for (var i = 0; i < nest.Plates.Count; i++)
            {
                var plate = nest.Plates[i];
                if (plate.Parts.Count == 0)
                    continue;

                var kerf = plate.CuttingParameters?.Kerf ?? 0;
                if (!double.IsFinite(kerf) || kerf <= 0)
                    throw new InvalidOperationException(
                        $"The {Name} post's Kerf compensation is PreApplied, but plate {i + 1} has "
                            + "no kerf to offset the paths by. Set the kerf in the plate's cutting "
                            + "parameters, or set Kerf compensation to ControllerSide.");

                nestKerf ??= kerf;
                if (System.Math.Abs(nestKerf.Value - kerf) > 1e-9)
                    throw new InvalidOperationException(
                        $"The {Name} post's Kerf compensation is PreApplied, but plate {i + 1} has "
                            + $"a kerf of {kerf:0.####} and an earlier plate {nestKerf:0.####}. "
                            + "The plates share part programs, so they need one kerf: give them "
                            + "the same kerf, post them separately, or set Kerf compensation to "
                            + "ControllerSide.");
            }

            return nestKerf ?? 0;
        }

        private static bool HasMoves(Program program, bool etch) =>
            program.Codes.Any(code => code switch
            {
                LinearMove line => (line.Layer == LayerType.Scribe) == etch,
                ArcMove arc => (arc.Layer == LayerType.Scribe) == etch,
                _ => false,
            })
            || program.Codes.OfType<SubProgramCall>().Any(call => call.Program != null && HasMoves(call.Program, etch));

        private Dictionary<(int drawingId, string varName), int> RegisterUserVariables(
            ProgramVariableManager vars,
            List<Plate> plates
        )
        {
            var mapping = new Dictionary<(int drawingId, string varName), int>();
            var nextNumber = Config.UserVariableStart;

            // Track global variables by name so they share a single number
            var globalNumbers = new Dictionary<string, int>(
                System.StringComparer.OrdinalIgnoreCase
            );

            // Collect unique drawings from all plates
            var seenDrawings = new HashSet<int>();
            foreach (var plate in plates)
            {
                foreach (var part in plate.CutParts)
                {
                    var drawing = part.BaseDrawing;
                    if (drawing.IsCutOff || !seenDrawings.Add(drawing.Id))
                        continue;

                    foreach (var kvp in drawing.Program.Variables)
                    {
                        var varDef = kvp.Value;

                        // Skip inline variables — they emit literal values
                        if (varDef.Inline)
                            continue;

                        if (varDef.Global)
                        {
                            if (!globalNumbers.TryGetValue(varDef.Name, out var globalNum))
                            {
                                globalNum = nextNumber++;
                                globalNumbers[varDef.Name] = globalNum;

                                // Register once in the variable manager
                                var commentName = ToPascalCase(varDef.Name);
                                var expression = FormatVariableValue(varDef.Value);
                                vars.GetOrCreate(commentName, globalNum, expression);
                            }

                            mapping[(drawing.Id, varDef.Name)] = globalNum;
                        }
                        else
                        {
                            var num = nextNumber++;
                            mapping[(drawing.Id, varDef.Name)] = num;

                            // Register with drawing name prefix in the comment
                            var drawingLabel = ToPascalCase(drawing.Name);
                            var varLabel = ToPascalCase(varDef.Name);
                            var commentName = $"{drawingLabel}{varLabel}";
                            var expression = FormatVariableValue(varDef.Value);
                            vars.GetOrCreate(commentName, num, expression);
                        }
                    }
                }
            }

            return mapping;
        }

        /// <summary>
        /// Converts a variable name from snake_case or camelCase to PascalCase.
        /// Examples: "sheet_width" → "SheetWidth", "holeSpacing" → "HoleSpacing"
        /// </summary>
        private static string ToPascalCase(string name)
        {
            var sb = new StringBuilder(name.Length);
            var capitalizeNext = true;

            foreach (var c in name)
            {
                if (c == '_')
                {
                    capitalizeNext = true;
                    continue;
                }

                if (capitalizeNext)
                {
                    sb.Append(char.ToUpper(c));
                    capitalizeNext = false;
                }
                else
                {
                    sb.Append(c);
                }
            }

            return sb.ToString();
        }

        private static string FormatVariableValue(double value)
        {
            return value.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
        }

        private ProgramVariableManager CreateVariableManager()
        {
            var vars = new ProgramVariableManager();
            vars.GetOrCreate("ProcessFeedrate", 148); // Set by G89, no expression
            vars.GetOrCreate("LeadInFeedrate", 126, $"[#148*{Config.LeadInFeedratePercent}]");
            vars.GetOrCreate(
                "LeadInArcLine2Feedrate",
                127,
                $"[#148*{Config.LeadInArcLine2FeedratePercent}]"
            );
            vars.GetOrCreate(
                "CircleFeedrate",
                128,
                Config.CircleFeedrateMultiplier.ToString("0.#")
            );
            vars.GetOrCreate("LeadOutFeedrate", 129, $"[#148*{Config.LeadOutFeedratePercent}]");

            if (Config.ArcFeedrate == ArcFeedrateMode.Variables)
            {
                foreach (var range in Config.ArcFeedrateRanges)
                {
                    var name =
                        $"ArcFeedR{range.MaxRadius.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)}";
                    vars.GetOrCreate(
                        name,
                        range.VariableNumber,
                        $"[#148*{range.FeedratePercent.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}]"
                    );
                }
            }

            return vars;
        }
    }
}
