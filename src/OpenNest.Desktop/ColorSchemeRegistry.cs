using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;

namespace OpenNest
{
    /// <summary>
    /// The built-in colour schemes plus any scheme JSON files in <see cref="SchemesDirectory"/>,
    /// and the active scheme, which lives in <see cref="ColorScheme.Default"/>.
    /// </summary>
    public static class ColorSchemeRegistry
    {
        /// <summary>The user setting that names the chosen scheme, as the WinForms app stores it.</summary>
        public const string SettingName = "ActiveColorScheme";

        /// <summary>The scheme used when none is chosen, or the chosen one no longer exists.</summary>
        public const string DefaultSchemeName = "Classic";

        private static readonly Dictionary<string, ColorScheme> builtIns = new(
            StringComparer.OrdinalIgnoreCase
        )
        {
            ["Classic"] = BuildClassic(),
            ["Pastel"] = BuildPastel(),
            ["Dark"] = BuildDark(),
            ["Workshop"] = BuildWorkshop(),
            ["Halloween"] = BuildHalloween(),
            ["Christmas"] = BuildChristmas(),
            ["4th of July"] = BuildFourthOfJuly(),
        };

        private static List<ColorScheme> diskCache;
        private static string schemesDirectory = Path.Combine(AppContext.BaseDirectory, "Schemes");

        /// <summary>
        /// Raised after <see cref="Apply"/> copies a scheme into <see cref="ColorScheme.Default"/>
        /// and the drawing palette, so each front end can recolour its open nests and repaint.
        /// </summary>
        public static event EventHandler<ColorScheme> Applied;

        /// <summary>
        /// The folder of scheme JSON files: Schemes beside the application. A file that does not
        /// parse is skipped, and one named like a built-in scheme never replaces it.
        /// </summary>
        public static string SchemesDirectory
        {
            get => schemesDirectory;
            set
            {
                schemesDirectory = value;
                Refresh();
            }
        }

        public static IEnumerable<ColorScheme> AllSchemes
        {
            get
            {
                diskCache ??= LoadDiskSchemes().ToList();
                return builtIns.Values.Concat(diskCache);
            }
        }

        public static void Refresh() => diskCache = null;

        public static ColorScheme Get(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return builtIns[DefaultSchemeName];

            var hit = AllSchemes.FirstOrDefault(s =>
                string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)
            );
            return hit ?? builtIns[DefaultSchemeName];
        }

        /// <summary>
        /// The scheme name saved in the user settings (<see cref="SettingName"/>), or the default
        /// scheme's name when none is saved, as the WinForms setting defaults.
        /// </summary>
        public static string SavedSchemeName(IReadOnlyDictionary<string, string> settings) =>
            settings != null && settings.TryGetValue(SettingName, out var name) ? name : DefaultSchemeName;

        /// <summary>Applies the scheme saved in the user settings.</summary>
        public static ColorScheme ApplySaved(IReadOnlyDictionary<string, string> settings)
        {
            var scheme = Get(SavedSchemeName(settings));
            Apply(scheme);
            return scheme;
        }

        public static void Apply(ColorScheme scheme)
        {
            var d = ColorScheme.Default;
            d.Name = scheme.Name;
            d.Snowfall = scheme.Snowfall;
            d.BackgroundColor = scheme.BackgroundColor;
            d.LayoutOutlineColor = scheme.LayoutOutlineColor;
            d.LayoutFillColor = scheme.LayoutFillColor;
            d.BoundingBoxColor = scheme.BoundingBoxColor;
            d.RapidColor = scheme.RapidColor;
            d.OriginColor = scheme.OriginColor;
            d.EdgeSpacingColor = scheme.EdgeSpacingColor;
            d.PreviewPartColor = scheme.PreviewPartColor;
            d.PartColors = scheme.PartColors;
            d.UseGoldenAngleColors = scheme.UseGoldenAngleColors;
            d.PartOutlineColor = scheme.PartOutlineColor;
            d.SelectedPartColor = scheme.SelectedPartColor;
            d.EtchColor = scheme.EtchColor;
            d.LibraryBackgroundColor = scheme.LibraryBackgroundColor;
            d.LibraryFillColor = scheme.LibraryFillColor;
            d.LibraryOutlineColor = scheme.LibraryOutlineColor;
            d.LibraryEtchColor = scheme.LibraryEtchColor;
            d.LibraryBendColor = scheme.LibraryBendColor;

            // A copy: editing the scheme's array afterwards must not recolor drawings.
            PartColorPalette.Use(new PartPalette(scheme.PartColors ?? [], scheme.UseGoldenAngleColors));

            Applied?.Invoke(null, scheme);
        }

        /// <summary>
        /// Gives each non-cutoff drawing its palette color by position: on opening a nest, so the
        /// view follows the application's scheme rather than the one the file was saved under,
        /// and when a scheme is applied. Custom colors are kept,
        /// but still take their slot so the other drawings' colors don't shift around them.
        /// </summary>
        public static void RecolorDrawings(Nest nest)
        {
            var i = 0;
            foreach (var drawing in nest.Drawings)
            {
                if (drawing.IsCutOff)
                    continue;
                if (!drawing.HasCustomColor)
                    drawing.Color = Drawing.GetPartColor(i);
                i++;
            }
        }

        private static IEnumerable<ColorScheme> LoadDiskSchemes()
        {
            var dir = schemesDirectory;
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                yield break;

            foreach (var path in Directory.GetFiles(dir, "*.json"))
            {
                ColorScheme scheme;
                try
                {
                    scheme = ColorSchemeSerializer.Deserialize(File.ReadAllText(path));
                }
                catch
                {
                    continue;
                }
                if (!builtIns.ContainsKey(scheme.Name))
                    yield return scheme;
            }
        }

        private static ColorScheme BuildWorkshop() =>
            new ColorScheme
            {
                Name = "Workshop",
                BackgroundColor = Color.FromArgb(205, 208, 212),
                LayoutOutlineColor = Color.FromArgb(145, 150, 156),
                LayoutFillColor = Color.FromArgb(242, 242, 242),
                BoundingBoxColor = Color.FromArgb(95, 125, 155),
                RapidColor = Color.FromArgb(65, 115, 165),
                OriginColor = Color.FromArgb(110, 115, 120),
                EdgeSpacingColor = Color.FromArgb(185, 190, 196),
                PreviewPartColor = Color.FromArgb(100, 145, 180),
                PartOutlineColor = Color.FromArgb(48, 48, 48),
                EtchColor = Color.Lime,
                UseGoldenAngleColors = true,
                // Samples for previews/legacy consumers; assignment uses the full index.
                PartColors = Enumerable.Range(0, 12).Select(PartColorPalette.GoldenAngle).ToArray(),
            };

        // Festive schemes theme the background, sheet and accents; their part palettes
        // stay varied and light enough for black part IDs, and avoid the etch green.
        private static ColorScheme BuildHalloween() =>
            new ColorScheme
            {
                Name = "Halloween",
                BackgroundColor = Color.FromArgb(28, 18, 36),
                LayoutOutlineColor = Color.FromArgb(110, 80, 130),
                LayoutFillColor = Color.FromArgb(52, 48, 58),
                BoundingBoxColor = Color.FromArgb(170, 120, 230),
                RapidColor = Color.FromArgb(255, 140, 0),
                OriginColor = Color.FromArgb(130, 110, 140),
                EdgeSpacingColor = Color.FromArgb(80, 70, 92),
                PreviewPartColor = Color.FromArgb(160, 255, 80),
                PartColors = new[]
                {
                    Color.FromArgb(255, 130, 30), // Pumpkin
                    Color.FromArgb(170, 110, 230), // Witch Purple
                    Color.FromArgb(255, 205, 60), // Candy Corn
                    Color.FromArgb(235, 235, 245), // Ghost
                    Color.FromArgb(220, 60, 60), // Blood Red
                    Color.FromArgb(130, 170, 230), // Moonlight
                    Color.FromArgb(225, 210, 170), // Bone
                    Color.FromArgb(230, 90, 200), // Potion
                    Color.FromArgb(60, 200, 180), // Cauldron Teal
                    Color.FromArgb(200, 120, 60), // Caramel Apple
                    Color.FromArgb(200, 170, 240), // Phantom Lavender
                    Color.FromArgb(255, 90, 40), // Ember
                },
            };

        private static ColorScheme BuildChristmas() =>
            new ColorScheme
            {
                Name = "Christmas",
                Snowfall = true,
                BackgroundColor = Color.FromArgb(16, 84, 48),
                LayoutOutlineColor = Color.FromArgb(225, 180, 70),
                LayoutFillColor = Color.FromArgb(252, 252, 250),
                BoundingBoxColor = Color.FromArgb(225, 45, 50),
                RapidColor = Color.FromArgb(200, 150, 30),
                OriginColor = Color.FromArgb(225, 180, 70),
                EdgeSpacingColor = Color.FromArgb(225, 130, 130),
                PreviewPartColor = Color.FromArgb(230, 60, 60),
                PartColors = new[]
                {
                    Color.FromArgb(214, 40, 48), // Santa Red
                    Color.FromArgb(46, 139, 87), // Evergreen
                    Color.FromArgb(240, 190, 60), // Gold
                    Color.FromArgb(250, 165, 170), // Candy Cane
                    Color.FromArgb(150, 205, 165), // Mint
                    Color.FromArgb(190, 115, 65), // Gingerbread
                    Color.FromArgb(190, 60, 95), // Cranberry
                    Color.FromArgb(110, 160, 70), // Holly
                    Color.FromArgb(245, 225, 165), // Eggnog
                    Color.FromArgb(235, 90, 75), // Poinsettia
                    Color.FromArgb(195, 200, 205), // Silver Bells
                    Color.FromArgb(95, 165, 140), // Spruce
                },
            };

        private static ColorScheme BuildFourthOfJuly() =>
            new ColorScheme
            {
                Name = "4th of July",
                BackgroundColor = Color.FromArgb(18, 28, 60),
                LayoutOutlineColor = Color.FromArgb(110, 120, 150),
                LayoutFillColor = Color.FromArgb(250, 250, 252),
                BoundingBoxColor = Color.FromArgb(120, 150, 230),
                RapidColor = Color.FromArgb(210, 40, 50),
                OriginColor = Color.FromArgb(120, 130, 160),
                EdgeSpacingColor = Color.FromArgb(205, 210, 225),
                PreviewPartColor = Color.FromArgb(255, 190, 40),
                PartColors = new[]
                {
                    Color.FromArgb(220, 60, 60), // Old Glory Red
                    Color.FromArgb(110, 160, 230), // Liberty Blue
                    Color.FromArgb(250, 195, 60), // Firework Gold
                    Color.FromArgb(200, 205, 215), // Star Silver
                    Color.FromArgb(220, 90, 180), // Magenta Burst
                    Color.FromArgb(70, 190, 180), // Teal Burst
                    Color.FromArgb(240, 120, 110), // Coral
                    Color.FromArgb(150, 200, 240), // Sky
                    Color.FromArgb(250, 150, 60), // Sparkler
                    Color.FromArgb(170, 150, 230), // Twilight
                    Color.FromArgb(235, 150, 170), // Rose
                    Color.FromArgb(90, 120, 210), // Royal Blue
                },
            };

        private static ColorScheme BuildClassic() =>
            new ColorScheme
            {
                Name = "Classic",
                BackgroundColor = Color.DarkGray,
                LayoutOutlineColor = Color.Gray,
                LayoutFillColor = Color.WhiteSmoke,
                BoundingBoxColor = Color.FromArgb(128, 128, 255),
                RapidColor = Color.DodgerBlue,
                OriginColor = Color.Gray,
                EdgeSpacingColor = Color.FromArgb(180, 180, 180),
                PreviewPartColor = Color.FromArgb(255, 140, 0),
                PartColors = new[]
                {
                    Color.FromArgb(205, 92, 92),
                    Color.FromArgb(148, 103, 189),
                    Color.FromArgb(75, 180, 175),
                    Color.FromArgb(210, 190, 75),
                    Color.FromArgb(190, 85, 175),
                    Color.FromArgb(185, 115, 85),
                    Color.FromArgb(120, 100, 190),
                    Color.FromArgb(200, 100, 140),
                    Color.FromArgb(80, 175, 155),
                    Color.FromArgb(195, 160, 85),
                    Color.FromArgb(175, 95, 160),
                    Color.FromArgb(215, 130, 130),
                },
            };

        private static ColorScheme BuildPastel() =>
            new ColorScheme
            {
                Name = "Pastel",
                BackgroundColor = Color.FromArgb(70, 75, 85),
                LayoutOutlineColor = Color.FromArgb(180, 180, 190),
                LayoutFillColor = Color.FromArgb(245, 245, 248),
                BoundingBoxColor = Color.FromArgb(128, 128, 255),
                RapidColor = Color.DodgerBlue,
                OriginColor = Color.FromArgb(160, 160, 160),
                EdgeSpacingColor = Color.FromArgb(200, 200, 210),
                PreviewPartColor = Color.FromArgb(255, 140, 0),
                PartColors = new[]
                {
                    Color.FromArgb(122, 179, 209),
                    Color.FromArgb(254, 229, 174),
                    Color.FromArgb(143, 177, 229),
                    Color.FromArgb(167, 172, 227),
                    Color.FromArgb(216, 249, 195),
                    Color.FromArgb(209, 168, 216),
                    Color.FromArgb(222, 157, 190),
                    Color.FromArgb(176, 255, 240),
                    Color.FromArgb(235, 205, 153),
                    Color.FromArgb(177, 225, 180),
                    Color.FromArgb(125, 202, 241),
                    Color.FromArgb(187, 206, 151),
                    Color.FromArgb(251, 175, 190),
                    Color.FromArgb(129, 226, 227),
                    Color.FromArgb(255, 253, 207),
                    Color.FromArgb(235, 205, 255),
                    Color.FromArgb(255, 197, 168),
                    Color.FromArgb(116, 213, 234),
                    Color.FromArgb(190, 169, 122),
                    Color.FromArgb(213, 159, 135),
                    Color.FromArgb(124, 184, 155),
                    Color.FromArgb(255, 189, 214),
                    Color.FromArgb(146, 222, 255),
                    Color.FromArgb(177, 173, 125),
                    Color.FromArgb(177, 166, 202),
                    Color.FromArgb(197, 208, 255),
                    Color.FromArgb(255, 209, 243),
                    Color.FromArgb(210, 255, 237),
                    Color.FromArgb(255, 237, 204),
                    Color.FromArgb(167, 233, 255),
                    Color.FromArgb(182, 220, 255),
                    Color.FromArgb(159, 177, 142),
                    Color.FromArgb(190, 248, 255),
                    Color.FromArgb(187, 169, 136),
                    Color.FromArgb(199, 162, 168),
                    Color.FromArgb(250, 255, 239),
                    Color.FromArgb(222, 233, 255),
                    Color.FromArgb(255, 234, 225),
                    Color.FromArgb(240, 249, 255),
                    Color.FromArgb(152, 176, 176),
                },
            };

        private static ColorScheme BuildDark() =>
            new ColorScheme
            {
                Name = "Dark",
                BackgroundColor = Color.FromArgb(30, 30, 34),
                LayoutOutlineColor = Color.FromArgb(90, 90, 95),
                LayoutFillColor = Color.FromArgb(50, 50, 55),
                BoundingBoxColor = Color.FromArgb(100, 160, 220),
                RapidColor = Color.FromArgb(255, 200, 50),
                OriginColor = Color.FromArgb(120, 120, 130),
                EdgeSpacingColor = Color.FromArgb(90, 90, 100),
                PreviewPartColor = Color.FromArgb(255, 170, 60),
                LibraryBackgroundColor = Color.FromArgb(30, 30, 34),
                LibraryFillColor = Color.FromArgb(70, 76, 86),
                LibraryOutlineColor = Color.FromArgb(205, 210, 220),
                LibraryEtchColor = Color.FromArgb(120, 230, 120),
                LibraryBendColor = Color.FromArgb(100, 180, 255),
                PartColors = new[]
                {
                    Color.FromArgb(255, 85, 85), // Neon Red
                    Color.FromArgb(80, 220, 255), // Electric Cyan
                    Color.FromArgb(255, 200, 50), // Amber
                    Color.FromArgb(130, 255, 130), // Lime Green
                    Color.FromArgb(255, 130, 220), // Hot Pink
                    Color.FromArgb(255, 165, 70), // Tangerine
                    Color.FromArgb(100, 180, 255), // Sky Blue
                    Color.FromArgb(200, 160, 255), // Lavender
                    Color.FromArgb(50, 230, 180), // Mint
                    Color.FromArgb(255, 255, 100), // Lemon
                    Color.FromArgb(255, 120, 120), // Salmon
                    Color.FromArgb(140, 230, 255), // Ice Blue
                },
            };
    }
}
