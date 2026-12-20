using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Geometry;

namespace OpenNest.Forms
{
    /// <summary>
    /// The main window's status bar text, worded as the WinForms main window words it: cursor
    /// location, nest machine and material, plate utilization and the version, with the labels'
    /// tooltips and the location display mode both desktop apps keep in user-settings.json.
    /// Numbers are in the current culture.
    /// </summary>
    public static class MainStatusText
    {
        /// <summary>The user setting: true while the location follows the mouse, false while it shows the last left click.</summary>
        public const string LocationFollowsMouseName = "StatusBarLocationFollowsMouse";

        public const string MachineToolTip = "Click or right-click to change the machine";
        public const string MaterialToolTip = "Click to edit nest info; right-click for more";

        /// <summary>The machine label's tooltip while the nest has no machine; the label is shown in red.</summary>
        public const string MachineNotSetToolTip = "No machine is set. " + MachineToolTip;

        /// <summary>The material label's tooltip while the nest lacks a material or thickness; the label is shown in red.</summary>
        public const string MaterialNotSetToolTip = "The material or thickness is not set. " + MaterialToolTip;

        /// <summary>
        /// The material label's tooltip while the nest's machine has no cutting settings for its
        /// material and thickness (<see cref="NestMaterialChoices.MachineMismatch"/>); the label is shown in amber.
        /// </summary>
        public static string MaterialNotOnMachineToolTip(string mismatch) => mismatch + " " + MaterialToolTip;
        public const string VersionToolTip = "OpenNest version";

        /// <summary>Whether the location follows the mouse (the WinForms default) rather than only left clicks.</summary>
        public static bool ReadLocationFollowsMouse(IReadOnlyDictionary<string, string> settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            return UserSettingText.ReadBool(settings, LocationFollowsMouseName, true);
        }

        /// <summary>Stores the location mode in the WinForms format.</summary>
        public static void WriteLocationFollowsMouse(IDictionary<string, string> settings, bool followsMouse)
        {
            ArgumentNullException.ThrowIfNull(settings);
            settings[LocationFollowsMouseName] = UserSettingText.Format(followsMouse);
        }

        /// <summary>"Location: [x, y]", to four places.</summary>
        public static string Location(Vector point) =>
            string.Format(
                "Location: [{0}, {1}]",
                point.X.ToString("n4"),
                point.Y.ToString("n4"));

        /// <summary>"Util: 61.3%", the plate's utilization to one place.</summary>
        public static string Utilization(double utilization) =>
            string.Format("Util: {0:P1}", utilization);

        /// <summary>Status text for the nest's machine, e.g. "Machine: Generic Laser".</summary>
        public static string Machine(NestMachine machine)
        {
            if (machine == null)
                return "Machine: (none)";
            return "Machine: " + (string.IsNullOrWhiteSpace(machine.Name) ? "(unnamed)" : machine.Name.Trim());
        }

        /// <summary>Whether the nest has a machine; the status bar shows the machine in red when not.</summary>
        public static bool IsMachineSet(NestMachine machine) => machine != null;

        /// <summary>
        /// Whether the nest names its material (a name or grade) and has a thickness; the status
        /// bar shows the material in red when either is missing.
        /// </summary>
        public static bool IsMaterialSet(Nest nest)
        {
            ArgumentNullException.ThrowIfNull(nest);
            return IsMaterialSet(nest.Material?.Name, nest.Material?.Grade, nest.Thickness);
        }

        /// <summary>Whether a material name or grade and a thickness are both given.</summary>
        public static bool IsMaterialSet(string name, string grade, double thickness) =>
            (!string.IsNullOrWhiteSpace(name) || !string.IsNullOrWhiteSpace(grade)) && thickness > 0;

        /// <summary>
        /// The material text for <paramref name="nest"/> (see
        /// <see cref="Material(string, string, double, Units, string)"/>), its thickness named by
        /// <see cref="Nest.ThicknessName"/> or, without one, the nearest standard gauge or fraction.
        /// </summary>
        public static string Material(Nest nest)
        {
            ArgumentNullException.ThrowIfNull(nest);
            var thicknessName = string.IsNullOrWhiteSpace(nest.ThicknessName)
                ? ThicknessNames.For(Array.Empty<MachineConfig>(), nest)
                : nest.ThicknessName;
            return Material(nest.Material?.Name, nest.Material?.Grade, nest.Thickness, nest.Units, thicknessName);
        }

        /// <summary>
        /// Status text for the nest's material, grade and thickness, e.g. "Material: Steel A36 · 0.25 in".
        /// </summary>
        public static string Material(string name, string grade, double thickness, Units units) =>
            Material(name, grade, thickness, units, null);

        /// <summary>
        /// Status text for the nest's material, grade and thickness, the thickness after its name
        /// when it has one, e.g. "Material: Steel A36 · 10 ga (0.135 in)".
        /// </summary>
        public static string Material(string name, string grade, double thickness, Units units, string thicknessName)
        {
            var parts = new List<string>();
            var description = string.Join(" ", new[] { name?.Trim(), grade?.Trim() }
                .Where(s => !string.IsNullOrEmpty(s)));
            if (description.Length > 0)
                parts.Add(description);
            if (thickness > 0)
            {
                var value = thickness.ToString("0.####", CultureInfo.CurrentCulture) + " " + UnitsHelper.GetShortString(units);
                parts.Add(string.IsNullOrWhiteSpace(thicknessName) ? value : $"{thicknessName.Trim()} ({value})");
            }

            return "Material: " + (parts.Count == 0 ? "(none)" : string.Join(" · ", parts));
        }

        /// <summary>The version label: "v" and the version.</summary>
        public static string Version(string version) => "v" + version;

        /// <summary>
        /// The informational version of <paramref name="assembly"/> without its "+commit" build
        /// metadata, else its version, else "unknown".
        /// </summary>
        public static string DisplayVersion(Assembly assembly)
        {
            ArgumentNullException.ThrowIfNull(assembly);
            var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? assembly.GetName().Version?.ToString()
                ?? "unknown";
            var metadata = version.IndexOf('+');
            return metadata < 0 ? version : version.Substring(0, metadata);
        }
    }
}
