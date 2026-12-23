using System.Collections.Generic;
using System.Linq;
using OpenNest.Desktop;
using OpenNest.Geometry;
using OpenNest.Math;
using OpenNest.Mcp.Database;

namespace OpenNest.Mcp
{
    /// <summary>
    /// The plate settings create_plate and update_plate were given, over a plate's own
    /// (<see cref="PlateEditValues"/>); null keeps the plate's.
    /// </summary>
    internal sealed record PlateEdit
    {
        public double? Width { get; init; }
        public double? Length { get; init; }
        public double? PartSpacing { get; init; }

        /// <summary>The spacing of every side without its own.</summary>
        public double? EdgeSpacing { get; init; }

        public double? LeftSpacing { get; init; }
        public double? BottomSpacing { get; init; }
        public double? RightSpacing { get; init; }
        public double? TopSpacing { get; init; }
        public int? Quadrant { get; init; }
        public int? Quantity { get; init; }

        /// <summary>In degrees.</summary>
        public double? GrainAngle { get; init; }

        /// <summary>The refusal for a value no plate can take; null when every given one is usable.</summary>
        public string Refusal()
        {
            if (!IsDimension(Width) || !IsDimension(Length))
                return "Error: width and length must be numbers greater than zero.";
            if (Quadrant is < 1 or > 4)
                return "Error: quadrant must be 1 to 4.";
            if (Quantity < 1)
                return "Error: quantity must be 1 or more.";
            if (GrainAngle is { } angle && !double.IsFinite(angle))
                return "Error: grainAngle must be a number of degrees.";
            return NestInfoEdit.SpacingRefusal("partSpacing", PartSpacing)
                ?? NestInfoEdit.SpacingRefusal("edgeSpacing", EdgeSpacing)
                ?? NestInfoEdit.SpacingRefusal("leftSpacing", LeftSpacing)
                ?? NestInfoEdit.SpacingRefusal("bottomSpacing", BottomSpacing)
                ?? NestInfoEdit.SpacingRefusal("rightSpacing", RightSpacing)
                ?? NestInfoEdit.SpacingRefusal("topSpacing", TopSpacing);
        }

        private static bool IsDimension(double? value) => value is not { } number || double.IsFinite(number) && number > 0;

        /// <summary>The refusal for edge spacing that leaves no room on the sheet; null when it leaves some.</summary>
        public static string RoomRefusal(PlateEditValues values) =>
            values.CanApply
                ? null
                : $"Error: the edge spacing leaves no room on a {SheetSizes.Format(values.Size)} plate.";

        /// <summary><paramref name="current"/> with the given settings over it.</summary>
        public PlateEditValues Over(PlateEditValues current) => current with
        {
            Size = new Size(Width ?? current.Size.Width, Length ?? current.Size.Length),
            PartSpacing = PartSpacing ?? current.PartSpacing,
            LeftSpacing = LeftSpacing ?? EdgeSpacing ?? current.LeftSpacing,
            BottomSpacing = BottomSpacing ?? EdgeSpacing ?? current.BottomSpacing,
            RightSpacing = RightSpacing ?? EdgeSpacing ?? current.RightSpacing,
            TopSpacing = TopSpacing ?? EdgeSpacing ?? current.TopSpacing,
            Quadrant = Quadrant ?? current.Quadrant,
            Quantity = Quantity ?? current.Quantity,
        };

        /// <summary>A plate's settings as labels and values, for telling what changed.</summary>
        public static IReadOnlyList<(string Label, string Value)> Describe(Plate plate) => new[]
        {
            ("Size", SheetSizes.Format(plate.Size)),
            ("Part spacing", NestServerText.Number(plate.PartSpacing)),
            ("Edge spacing", NestInfoEdit.EdgeText(plate.EdgeSpacing)),
            ("Quadrant", plate.Quadrant.ToString()),
            ("Quantity", plate.Quantity.ToString()),
            ("Grain", $"{NestServerText.Number(Angle.ToDegrees(plate.GrainAngle))} degrees"),
            ("Clamps", ClampsText(plate)),
        };

        /// <summary>The plate's clamps with their X and Y ranges from the sheet's lower-left corner; "none" without any.</summary>
        public static string ClampsText(Plate plate) =>
            plate.ClampZones.Count == 0
                ? "none"
                : string.Join(", ", plate.ClampZones.Select(zone =>
                    $"{zone.Id} X {Range(zone.Bounds.Left, zone.Bounds.Right)} Y {Range(zone.Bounds.Bottom, zone.Bounds.Top)}"));

        private static string Range(double from, double to) => $"{NestServerText.Number(from)} to {NestServerText.Number(to)}";
    }
}
