using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace OpenNest.Posts.AmadaAmncF
{
    /// <summary>
    /// Post-processor for Amada lasers with the AMNC-F control. Written from Amada's programming
    /// manual; it hasn't been run on a machine yet. Writes one program per plate (see
    /// <see cref="AmadaProgramWriter"/>); every program is rendered before any file is opened, so
    /// a refusal leaves existing programs untouched.
    /// </summary>
    public sealed class AmadaPostProcessor
        : IJsonConfigPostProcessor, IMultiFilePostProcessor, IPostVerificationSupport, IPostProcessorSourceAware
    {
        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

        private readonly NestPostSource _source = new();

        public string Name => AmadaProgramWriter.PostName;

        public string Author => "OpenNest";

        public string Description =>
            "Amada lasers with the AMNC-F control (written from the manual; not run on a machine yet)";

        public AmadaPostConfig Config { get; private set; }

        object IConfigurablePostProcessor.Config => Config;

        /// <summary>The date in the program header; today unless a caller sets it.</summary>
        public Func<DateTime> Clock { get; set; } = () => DateTime.Now;

        public bool PreservesPlacedProgramOrder => true;

        public bool LeavesOutMarks => Config.MarkCondition == 0;

        public bool WritesHeadHeightLock => false;

        /// <summary>Loads this PC's saved settings, else the shipped defaults (see <see cref="PostSettingsFile"/>).</summary>
        public AmadaPostProcessor()
        {
            var json = PostSettingsFile.Read(typeof(AmadaPostProcessor).Assembly);
            Config = (json == null ? null : Deserialize(json)) ?? new AmadaPostConfig();
        }

        public AmadaPostProcessor(AmadaPostConfig config)
        {
            Config = config ?? throw new ArgumentNullException(nameof(config));
        }

        /// <summary>Takes the version, revision and user the header comment names.</summary>
        public void UseSource(Nest nest, PostSource source) => _source.Use(nest, source);

        public void SaveConfig() => PostSettingsFile.Write(typeof(AmadaPostProcessor).Assembly, SerializeConfig());

        public string SerializeConfig() => JsonSerializer.Serialize(Config, JsonOptions);

        public void LoadConfig(string json) =>
            Config = Deserialize(json) ?? throw new JsonException("The post settings are empty.");

        private static AmadaPostConfig Deserialize(string json) =>
            JsonSerializer.Deserialize<AmadaPostConfig>(json, JsonOptions);

        /// <summary>
        /// Writes a one-plate nest's program. A stream holds one program, so a nest with more
        /// plates is refused; post it to a file path instead.
        /// </summary>
        public void Post(Nest nest, Stream outputStream)
        {
            ArgumentNullException.ThrowIfNull(nest);
            ArgumentNullException.ThrowIfNull(outputStream);

            var programs = Render(nest);
            if (programs.Count != 1)
                throw new InvalidOperationException(
                    $"The {Name} post writes one program per plate; post this nest to a file path.");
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

        /// <summary>The chosen file for one plate; <c>JOB-1.cnc</c>, <c>JOB-2.cnc</c>, ... for more.</summary>
        public IReadOnlyList<string> GetOutputFiles(Nest nest, string outputFile)
        {
            ArgumentNullException.ThrowIfNull(nest);
            ArgumentException.ThrowIfNullOrEmpty(outputFile);

            var count = AmadaProgramWriter.PostedPlates(nest).Count;
            if (count <= 1)
                return new[] { outputFile };

            var dir = Path.GetDirectoryName(outputFile) ?? "";
            var name = Path.GetFileNameWithoutExtension(outputFile);
            var extension = Path.GetExtension(outputFile);
            return Enumerable.Range(1, count).Select(n => Path.Combine(dir, $"{name}-{n}{extension}")).ToList();
        }

        private List<byte[]> Render(Nest nest)
        {
            var writer = new AmadaProgramWriter(Config) { SourceComment = _source.CommentFor(nest) };
            var materialTable = writer.Validate(nest);
            var date = Clock();
            return AmadaProgramWriter.PostedPlates(nest)
                .Select((plate, index) =>
                {
                    using var text = new StringWriter();
                    writer.Write(nest, plate, materialTable, index, date, text);
                    return Encoding.ASCII.GetBytes(text.ToString());
                })
                .ToList();
        }
    }
}
