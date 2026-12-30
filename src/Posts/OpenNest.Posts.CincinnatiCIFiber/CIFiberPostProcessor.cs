using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpenNest.CNC;
using OpenNest.CNC.Posting;
using OpenNest.CNC.Reading;

namespace OpenNest.Posts.CincinnatiCIFiber
{
    /// <summary>
    /// Post-processor for the CI Fiber family (e.g. the CI Fiber 4020 8kW with
    /// nLight CLX / Beckhoff TF5200 / Precitec ProCutter). Named by machine
    /// family, not table size: the same post drives other CI Fiber tables via
    /// the configured table envelope. Emits the TF5200 skippable-macro program
    /// structure of the machine sample (see <see cref="CIFiberProgramWriter"/>).
    /// </summary>
    public sealed class CIFiberPostProcessor
        : IJsonConfigPostProcessor,
            IMultiFilePostProcessor,
            IPostVerificationSupport,
            ICommonLinePostProcessor,
            IPostProcessorMachineAware,
            IPostProcessorSourceAware,
            IPostedProgramReader,
            IPostFileExtension
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() },
        };

        public string Name => "Cincinnati CI Fiber";

        /// <summary>Etch marks are written before each part's cuts, which may not be the placed order.</summary>
        public bool PreservesPlacedProgramOrder => Config.SkipScribe;

        public string PlacedProgramOrderChange(Nest nest) => Writer(nest).EtchOrderChange(nest);

        public bool LeavesOutMarks => Config.SkipScribe;

        public bool WritesGrainMarks => !Config.SkipScribe;

        public bool WritesHeadHeightLock => Config.HasHeadHeightLockCodes();

        /// <summary>The cut end macro lifts the head after every cut, so the changed rapids are made head up.</summary>
        public bool ReversesFarEdgeStarts => !Config.HasHeadHeightLockCodes();

        public string Author => "OpenNest";
        public string Description =>
            "CI Fiber family laser (TF5200 / nLight CLX), e.g. CI Fiber 4020 8kW";

        public CIFiberPostConfig Config { get; private set; }

        // The machine's values for one nest (see UseMachineValues); never used for another. Held
        // weakly, so a post kept loaded does not keep a closed nest alive.
        private WeakReference<Nest> _machineValuesNest;
        private PostMachineValues _machineValues;

        /// <summary>
        /// Takes the assist gas and material density the nest's machine holds. The gas picks the
        /// V.E.MATERIAL code when the nest names none; the density gives the sheet weight when the
        /// nest's material has none.
        /// </summary>
        public void UseMachineValues(Nest nest, PostMachineValues values)
        {
            _machineValuesNest = nest == null ? null : new WeakReference<Nest>(nest);
            _machineValues = values;
        }

        private readonly NestPostSource _source = new();

        /// <summary>Takes the version, revision and user the header comment names.</summary>
        public void UseSource(Nest nest, PostSource source) => _source.Use(nest, source);

        /// <summary>The time in the program header; now unless a caller sets it.</summary>
        public Func<DateTime> Clock { get; set; } = () => DateTime.Now;

        private CIFiberProgramWriter Writer(Nest nest)
        {
            var mine = _machineValuesNest != null
                && _machineValuesNest.TryGetTarget(out var known)
                && ReferenceEquals(nest, known);
            return new CIFiberProgramWriter(Config, mine ? _machineValues : null)
            {
                SourceComment = _source.CommentFor(nest),
                Clock = Clock,
            };
        }

        object IConfigurablePostProcessor.Config => Config;

        /// <summary>Loads this PC's saved settings, else the shipped defaults (see <see cref="PostSettingsFile"/>).</summary>
        public CIFiberPostProcessor()
        {
            var json = PostSettingsFile.Read(typeof(CIFiberPostProcessor).Assembly);
            Config = json == null
                ? new CIFiberPostConfig()
                : CIFiberPostConfig.FromJson(json, JsonOptions) ?? new CIFiberPostConfig();
        }

        public CIFiberPostProcessor(CIFiberPostConfig config)
        {
            Config = config ?? throw new ArgumentNullException(nameof(config));
        }

        public void SaveConfig() => PostSettingsFile.Write(typeof(CIFiberPostProcessor).Assembly, SerializeConfig());

        public string SerializeConfig() => JsonSerializer.Serialize(Config, JsonOptions);

        public void LoadConfig(string json) =>
            Config =
                CIFiberPostConfig.FromJson(json, JsonOptions)
                ?? throw new JsonException("The post settings are empty.");

        /// <summary>
        /// Writes every sheet into one program. A stream holds a single program,
        /// so this throws when "One program per sheet" is on and the nest has more
        /// than one sheet; use <see cref="Post(Nest, string)"/> for that.
        /// </summary>
        public void Post(Nest nest, Stream outputStream)
        {
            if (nest == null)
                throw new ArgumentNullException(nameof(nest));
            if (outputStream == null)
                throw new ArgumentNullException(nameof(outputStream));

            if (SplitsSheets(nest))
                throw new InvalidOperationException(
                    "\"One program per sheet\" writes several files; post this nest to a file path."
                );

            var program = Render(nest, PostedPlates.Of(nest), w => Writer(nest).Write(nest, w));
            outputStream.Write(program, 0, program.Length);
        }

        /// <summary>
        /// Writes the program(s) for the nest. With "One program per sheet" and more
        /// than one sheet, <c>JOB.nc</c> becomes <c>JOB-1.nc</c>, <c>JOB-2.nc</c>, ...;
        /// otherwise the single program goes to <paramref name="outputFile"/>. All
        /// programs are generated before any file is written, so a validation
        /// failure leaves no partial output.
        /// </summary>
        public void Post(Nest nest, string outputFile)
        {
            if (nest == null)
                throw new ArgumentNullException(nameof(nest));
            if (string.IsNullOrEmpty(outputFile))
                throw new ArgumentNullException(nameof(outputFile));

            var files = GetOutputFiles(nest, outputFile);
            var programs = new List<byte[]>();

            if (files.Count == 1)
            {
                programs.Add(Render(nest, PostedPlates.Of(nest), w => Writer(nest).Write(nest, w)));
            }
            else
            {
                var sheets = PostedPlates.Of(nest);
                var writer = Writer(nest);
                writer.Validate(sheets, singleProgram: false);
                for (var i = 0; i < sheets.Count; i++)
                {
                    var sheetNumber = i + 1;
                    var sheet = sheets[i];
                    programs.Add(Render(nest, new[] { sheet }, w => writer.WriteSheet(nest, sheet, sheetNumber, w)));
                }
            }

            for (var i = 0; i < files.Count; i++)
                File.WriteAllBytes(files[i], programs[i]);
        }

        public IReadOnlyList<string> GetOutputFiles(Nest nest, string outputFile)
        {
            if (nest == null)
                throw new ArgumentNullException(nameof(nest));
            if (string.IsNullOrEmpty(outputFile))
                throw new ArgumentNullException(nameof(outputFile));

            if (!SplitsSheets(nest))
                return new[] { outputFile };

            var dir = Path.GetDirectoryName(outputFile) ?? "";
            var name = Path.GetFileNameWithoutExtension(outputFile);
            var ext = Path.GetExtension(outputFile);
            var count = PostedPlates.Of(nest).Count;

            return Enumerable
                .Range(1, count)
                .Select(n => Path.Combine(dir, $"{name}-{n}{ext}"))
                .ToList();
        }

        private bool SplitsSheets(Nest nest) =>
            Config.OneProgramPerSheet && PostedPlates.Of(nest).Count > 1;

        /// <summary>The control's program list shows <c>.nc</c> files only.</summary>
        public string ProgramFileExtension => ".nc";

        public IReadOnlyList<string> ReadableExtensions => CIFiberProgramReader.Extensions;

        /// <summary>Scores a file's start with <see cref="CIFiberProgramReader.Recognize"/>, under the current settings.</summary>
        public double Recognize(string head) => new CIFiberProgramReader(Config).Recognize(head);

        /// <summary>
        /// Reads a CI Fiber program, this post's or another program's for the machine, with the
        /// current settings' macro names, unit codes and material codes (see <see cref="CIFiberProgramReader"/>).
        /// </summary>
        public PostedProgram Read(TextReader text, string sourceName) => new CIFiberProgramReader(Config).Read(text, sourceName);

        /// <summary>Renders a program and refuses it unless it reads back as <paramref name="sheets"/>.</summary>
        private byte[] Render(Nest nest, IReadOnlyList<Plate> sheets, Action<TextWriter> write)
        {
            var program = Render(write);
            new CIFiberReadBackCheck(Config).EnsureMatches(nest, sheets, Encoding.UTF8.GetString(program));
            return program;
        }

        // CRLF file, ASCII (UTF-8 without BOM), matching the machine sample.
        private static byte[] Render(Action<TextWriter> write)
        {
            using var ms = new MemoryStream();
            using (var writer = new StreamWriter(ms, new UTF8Encoding(false), 1024, leaveOpen: true))
            {
                write(writer);
            }
            return ms.ToArray();
        }
    }
}
