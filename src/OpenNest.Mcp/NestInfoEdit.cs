using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.CommonLines;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Geometry;
using OpenNest.Mcp.Database;

namespace OpenNest.Mcp
{
    /// <summary>
    /// What new_nest and update_nest set on a nest: null keeps the nest's value. Applied as Nest >
    /// Edit and Nest > Machine do, so a new machine, material or thickness brings the machine's
    /// spacing and a spacing given here wins over it.
    /// </summary>
    internal sealed record NestInfoEdit
    {
        public string Name { get; init; }
        public string Customer { get; init; }
        public string JobNumber { get; init; }
        public string Notes { get; init; }

        /// <summary>The material; its text may end with the grade, as the desktop's one material box takes it.</summary>
        public string Material { get; init; }

        /// <summary>The grade; blank clears it.</summary>
        public string Grade { get; init; }

        public double? Thickness { get; init; }
        public string ThicknessName { get; init; }
        public string CutProcess { get; init; }
        public PartOrientation? PartOrientation { get; init; }
        public CommonLineUsage? CommonLineUsage { get; init; }
        public Size? PlateSize { get; init; }
        public double? PartSpacing { get; init; }

        /// <summary>The default edge spacing, the same on all four sides.</summary>
        public double? EdgeSpacing { get; init; }

        /// <summary>The refusal for a value no nest can take; null when every given one is usable.</summary>
        public string Refusal() =>
            NestServerText.BlankNameRefusal(Name)
            ?? (Material != null && string.IsNullOrWhiteSpace(Material) ? "Error: material cannot be blank." : null)
            ?? NestServerText.ThicknessRefusal(Thickness)
            ?? SpacingRefusal("partSpacing", PartSpacing)
            ?? SpacingRefusal("edgeSpacing", EdgeSpacing);

        /// <summary>The refusal for a spacing that is given but is not zero or more; null otherwise.</summary>
        public static string SpacingRefusal(string name, double? spacing) =>
            spacing is { } value && !(double.IsFinite(value) && value >= 0)
                ? $"Error: {name} must be a number of zero or more."
                : null;

        /// <summary>
        /// Writes the values to <paramref name="nest"/>. <paramref name="machine"/> is the nest's
        /// machine configuration (null for none) and <paramref name="catalog"/> the materials on
        /// file, whose spelling a material takes. An untouched trailing empty plate follows new
        /// plate defaults; every other plate keeps its own.
        /// </summary>
        public void ApplyTo(Nest nest, PlateManager plates, MachineConfig machine, IReadOnlyList<MaterialConfig> catalog) =>
            plates.ChangePlateDefaults(() =>
            {
                MachineCuttingDefaults.ApplySpacingAfter(nest, machine, () => InfoOf(nest, machine, catalog).ApplyTo(nest));
                PlateDefaultsOf(nest).ApplyTo(nest);
                nest.PartOrientation = PartOrientation ?? nest.PartOrientation;
                nest.CommonLineUsage = CommonLineUsage ?? nest.CommonLineUsage;
            });

        private NestInfoValues InfoOf(Nest nest, MachineConfig machine, IReadOnlyList<MaterialConfig> catalog)
        {
            var before = Values(nest);
            var (material, grade) = MaterialAfter(before, catalog);
            var thickness = Thickness ?? before.Thickness;
            var thicknessName = thickness == before.Thickness
                ? before.ThicknessName
                : ThicknessNames.For(new[] { machine }, material, grade, thickness, before.Units);
            return before with
            {
                Name = Name ?? before.Name,
                Customer = Customer?.Trim() ?? before.Customer,
                JobNumber = JobNumber ?? before.JobNumber,
                Notes = Notes ?? before.Notes,
                MaterialName = material,
                MaterialGrade = grade,
                Thickness = thickness,
                ThicknessName = ThicknessName ?? thicknessName,
                CutProcess = CutProcess ?? before.CutProcess,
            };
        }

        // A grade belongs to its material, so a new material clears one it does not have.
        private (string Name, string Grade) MaterialAfter(NestInfoValues before, IReadOnlyList<MaterialConfig> catalog)
        {
            if (Material == null)
                return (before.MaterialName, Grade?.Trim() ?? before.MaterialGrade);
            if (Grade != null)
                return (Material.Trim(), Grade.Trim());
            var (name, grade) = NestMaterialChoices.Parse(Material, catalog, null);
            return grade.Length > 0
                ? (name, grade)
                : (name, NestInfoValues.GradeAfterMaterialChange(SharedListNames.Key(before.MaterialName), name,
                    before.MaterialGrade, NestInfoValues.Grades(catalog, name)));
        }

        private NestInfoValues PlateDefaultsOf(Nest nest)
        {
            var before = Values(nest);
            return before with
            {
                SizeText = PlateSize?.ToString() ?? before.SizeText,
                PartSpacing = PartSpacing ?? before.PartSpacing,
                LeftSpacing = EdgeSpacing ?? before.LeftSpacing,
                TopSpacing = EdgeSpacing ?? before.TopSpacing,
                RightSpacing = EdgeSpacing ?? before.RightSpacing,
                BottomSpacing = EdgeSpacing ?? before.BottomSpacing,
            };
        }

        private static NestInfoValues Values(Nest nest)
        {
            var values = NestInfoValues.FromNest(nest);
            return values with { Name = values.Name ?? "" };
        }

        /// <summary>
        /// Whether the nest's default edge spacing leaves room on its default plate. A session nest
        /// may still be unnamed, which the desktop's dialog would not accept.
        /// </summary>
        public static bool PlateDefaultsFit(Nest nest) =>
            (NestInfoValues.FromNest(nest) with { Name = "unnamed" }).CanApply(thicknessValid: true);

        /// <summary>
        /// A nest with <paramref name="nest"/>'s info and plate defaults but no plates or drawings,
        /// to try an edit on before the nest itself is changed.
        /// </summary>
        public static Nest TrialOf(Nest nest)
        {
            var trial = new Nest { Machine = nest.Machine, PartOrientation = nest.PartOrientation };
            Values(nest).ApplyTo(trial);
            trial.PlateDefaults.ClampRail = nest.PlateDefaults.ClampRail;
            return trial;
        }

        /// <summary>The nest's info and plate defaults as labels and one-line values, for answers and for telling what changed.</summary>
        public static IReadOnlyList<(string Label, string Value)> Describe(Nest nest)
        {
            var defaults = nest.PlateDefaults;
            return new[]
            {
                ("Name", Line(nest.Name)),
                ("Customer", Line(nest.Customer)),
                ("Job number", Line(nest.JobNumber)),
                ("Notes", Line(nest.Notes)),
                ("Machine", Line(nest.Machine?.Name)),
                ("Material", Line(NestMaterialChoices.Text(nest.Material?.Name, nest.Material?.Grade))),
                ("Thickness", nest.Thickness > 0
                    ? $"{NestServerText.Number(nest.Thickness)} {UnitsHelper.GetShortString(nest.Units)}" : "(none)"),
                ("Thickness name", Line(nest.ThicknessName)),
                ("Process", nest.CutProcess.Length > 0 ? Line(nest.CutProcess) : "(the post's default)"),
                ("Units", UnitsHelper.GetLongString(nest.Units)),
                ("Part orientation", nest.PartOrientation == OpenNest.PartOrientation.OneWay ? "oneWay" : "any"),
                ("Common lines", CommonLineUsageNames.Format(nest.CommonLineUsage) ?? "off"),
                ("Default plate size", SheetSizes.Format(defaults.Size)),
                ("Default part spacing", NestServerText.Number(defaults.PartSpacing)),
                ("Default edge spacing", EdgeText(defaults.EdgeSpacing)),
            };
        }

        /// <summary>The four edge spacings, as "L=1 B=1 R=1 T=1".</summary>
        public static string EdgeText(Spacing edge) =>
            $"L={NestServerText.Number(edge.Left)} B={NestServerText.Number(edge.Bottom)} "
            + $"R={NestServerText.Number(edge.Right)} T={NestServerText.Number(edge.Top)}";

        private static string Line(string text) =>
            string.IsNullOrWhiteSpace(text) ? "(none)" : SharedSettingsSource.OneLine(text);
    }
}
