using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace OpenNest.Posts.HyperthermPhoenix
{
    /// <summary>
    /// Post-processor for the Hypertherm EDGE Pro / Phoenix control driving an HPR260XD plasma.
    /// Writes one program per plate, <c>JOB_001.CNC</c>, <c>JOB_002.CNC</c>, ... (see
    /// <see cref="PhoenixProgramWriter"/>). Every program is rendered and checked before any
    /// file is opened, so a refusal leaves existing programs untouched.
    /// </summary>
    public sealed class PhoenixPostProcessor
        : IJsonConfigPostProcessor, IMultiFilePostProcessor, IPostProcessChoices,
            IPostProcessorSourceAware
    {
        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

        public string Name => PhoenixProgramWriter.PostName;

        public string Author => "OpenNest";

        public string Description => "Hypertherm EDGE Pro / Phoenix plasma control (HPR260XD)";

        public PhoenixPostConfig Config { get; private set; }

        object IConfigurablePostProcessor.Config => Config;

        private readonly NestPostSource _source = new();

        /// <summary>Takes the version, revision and user the header comment names.</summary>
        public void UseSource(Nest nest, PostSource source) => _source.Use(nest, source);

        /// <summary>The date in the program header; today unless a caller sets it.</summary>
        public Func<DateTime> Clock { get; set; } = () => DateTime.Now;

        /// <summary>
        /// Loads this PC's saved settings, else the shipped defaults (see
        /// <see cref="PostSettingsFile"/>).
        /// </summary>
        public PhoenixPostProcessor()
        {
            var json = PostSettingsFile.Read(typeof(PhoenixPostProcessor).Assembly);
            Config = json == null
                ? new PhoenixPostConfig()
                : PhoenixPostConfig.FromJson(json, JsonOptions) ?? new PhoenixPostConfig();
        }

        public PhoenixPostProcessor(PhoenixPostConfig config)
        {
            Config = config ?? throw new ArgumentNullException(nameof(config));
        }

        public void SaveConfig() =>
            PostSettingsFile.Write(typeof(PhoenixPostProcessor).Assembly, SerializeConfig());

        public string SerializeConfig() => JsonSerializer.Serialize(Config, JsonOptions);

        public void LoadConfig(string json) =>
            Config =
                PhoenixPostConfig.FromJson(json, JsonOptions)
                ?? throw new JsonException("The post settings are empty.");

        /// <summary>The process table's rows for the material and thickness; none in millimeters.</summary>
        public IReadOnlyList<PostProcessChoice> ProcessChoices(
            string material, double thickness, Units units) =>
            units == Units.Inches
                ? Config.Choices(material, thickness)
                : Array.Empty<PostProcessChoice>();

        /// <summary>
        /// The kerf, feeds and pierce time of the row the nest would post with; no feeds for a row
        /// that leaves them to the control, and none in millimeters.
        /// </summary>
        public PostProcessRates ProcessRates(
            string material, double thickness, Units units, string key)
        {
            if (units != Units.Inches || Config.Find(material, thickness, key) is not { } process)
                return null;
            return new PostProcessRates(
                Positive(process.Kerf),
                process.WriteFeeds ? Positive(process.ExternalFeed) : null,
                process.WriteFeeds ? Positive(process.InternalFeed) : null,
                process.PierceTime);
        }

        private static double? Positive(double value) => value > 0 ? value : null;

        /// <summary>
        /// Writes a one-plate nest's program. A stream holds one program, so a nest with more
        /// plates is refused; post it to a file path instead.
        /// </summary>
        public void Post(Nest nest, Stream outputStream)
        {
            if (nest == null)
                throw new ArgumentNullException(nameof(nest));
            if (outputStream == null)
                throw new ArgumentNullException(nameof(outputStream));

            var programs = Render(nest);
            if (programs.Count != 1)
                throw new InvalidOperationException(
                    "The Hypertherm Phoenix post writes one program per plate; post this nest "
                        + "to a file path."
                );
            outputStream.Write(programs[0], 0, programs[0].Length);
        }

        /// <summary>Writes each plate's program to its <see cref="GetOutputFiles"/> file.</summary>
        public void Post(Nest nest, string outputFile)
        {
            var files = GetOutputFiles(nest, outputFile);
            var programs = Render(nest);
            for (var i = 0; i < files.Count; i++)
                File.WriteAllBytes(files[i], programs[i]);
        }

        /// <summary>
        /// <c>dir/JOB.CNC</c> becomes <c>dir/JOB_001.CNC</c>, <c>dir/JOB_002.CNC</c>, ...
        /// </summary>
        public IReadOnlyList<string> GetOutputFiles(Nest nest, string outputFile)
        {
            if (nest == null)
                throw new ArgumentNullException(nameof(nest));
            if (string.IsNullOrEmpty(outputFile))
                throw new ArgumentNullException(nameof(outputFile));

            var dir = Path.GetDirectoryName(outputFile) ?? "";
            var name = Path.GetFileNameWithoutExtension(outputFile);
            var count = System.Math.Max(1, PhoenixProgramWriter.PostedPlates(nest).Count);
            return Enumerable
                .Range(1, count)
                .Select(n => Path.Combine(dir, $"{name}_{n:000}.CNC"))
                .ToList();
        }

        private List<byte[]> Render(Nest nest)
        {
            var writer = new PhoenixProgramWriter(Config) { SourceComment = _source.CommentFor(nest) };
            var process = writer.Validate(nest);
            var date = Clock();
            var programs = new List<byte[]>();
            foreach (var plate in PhoenixProgramWriter.PostedPlates(nest))
            {
                var program = Render(w => writer.Write(nest, plate, process, date, w));
                PhoenixReadBackCheck.EnsureMatches(
                    plate, Encoding.ASCII.GetString(program), $"program {programs.Count + 1}");
                programs.Add(program);
            }
            return programs;
        }

        // ASCII, no BOM; the writer ends every line with CRLF.
        private static byte[] Render(Action<TextWriter> write)
        {
            using var ms = new MemoryStream();
            using (var writer = new StreamWriter(ms, Encoding.ASCII, 1024, leaveOpen: true))
            {
                write(writer);
            }
            return ms.ToArray();
        }
    }
}
