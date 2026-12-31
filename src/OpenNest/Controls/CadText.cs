using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using ACadSharp.Entities;
using OpenNest.Bending;
using OpenNest.Converters;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Controls
{
    public class CadText
    {
        public ulong? SourceHandle { get; set; }

        public bool IsReplacedByBendNote(IEnumerable<Bend> bends) =>
            SourceHandle.HasValue
            && bends != null
            && bends.Any(b =>
                b.SourceNoteHandle == SourceHandle && !string.IsNullOrEmpty(b.NoteText)
            );

        public Vector Position { get; set; }
        public string Value { get; set; }
        public double Height { get; set; }

        /// <summary>Radians, counterclockwise as in CAD.</summary>
        public double Rotation { get; set; }
        public string LayerName { get; set; }
        public StringAlignment HAlign { get; set; }
        public StringAlignment VAlign { get; set; }

        /// <summary>The text's lines, top to bottom.</summary>
        internal string[] Lines => (Value ?? string.Empty).Split('\n');

        /// <summary>From one line to the next: five thirds of the height, as in CAD.</summary>
        internal double LineSpacing => Height * 5 / 3;

        /// <summary>
        /// How much of a text lies before the point it is aligned to: left of it, or above it.
        /// </summary>
        internal static float ShareBefore(StringAlignment alignment) =>
            alignment switch
            {
                StringAlignment.Near => 0f,
                StringAlignment.Center => 0.5f,
                _ => 1f,
            };

        /// <summary>
        /// The text once <paramref name="transform"/> has moved the drawing. A flipped drawing's
        /// texts cover the place they covered and still read left to right, or upward; a bend
        /// note gives the direction seen from the other face, and a tread note the other side.
        /// </summary>
        internal CadText Moved(DrawingTransform transform)
        {
            var moved = (CadText)MemberwiseClone();
            moved.Position = transform.Map(Position);
            moved.Height *= transform.Factor;
            if (!transform.IsFlip)
                return moved;

            moved.Value = TreadPlate.TurnNoteOver(Bend.TurnNoteOver(Value));
            moved.HAlign = Opposite(HAlign);
            moved.Rotation = System.Math.IEEERemainder(-Rotation, Angle.TwoPI);
            if (IsUpsideDown(moved.Rotation) && !IsUpsideDown(Rotation))
                moved.TurnHalfAround();
            return moved;
        }

        private static bool IsUpsideDown(double rotation) =>
            PortableMath.Cos(rotation) is var along
            && (along < -Math.Tolerance.Epsilon
                || along < Math.Tolerance.Epsilon && PortableMath.Sin(rotation) < 0);

        // A half turn about its position, aligned the other way both ways, covers the same place.
        private void TurnHalfAround()
        {
            Rotation += System.Math.PI;
            HAlign = Opposite(HAlign);
            VAlign = Opposite(VAlign);
        }

        private static StringAlignment Opposite(StringAlignment alignment) =>
            alignment switch
            {
                StringAlignment.Near => StringAlignment.Far,
                StringAlignment.Far => StringAlignment.Near,
                _ => alignment,
            };

        /// <summary>
        /// The text as the file places it, showing <paramref name="value"/>: its own value with
        /// the formatting codes taken out.
        /// </summary>
        internal static CadText From(MText text, string value) =>
            new CadText
            {
                SourceHandle = text.Handle,
                Position = new Vector(text.InsertPoint.X, text.InsertPoint.Y),
                Value = value,
                Height = text.Height,
                Rotation = text.Rotation,
                LayerName = text.Layer?.Name,
                HAlign = HorizontalAlignment(text.AttachmentPoint),
                VAlign = VerticalAlignment(text.AttachmentPoint),
            };

        /// <inheritdoc cref="From(MText, string)"/>
        internal static CadText From(TextEntity text, string value)
        {
            var isAligned = text.HorizontalAlignment != 0 || text.VerticalAlignment != 0;
            var position = isAligned ? text.AlignmentPoint : text.InsertPoint;
            return new CadText
            {
                SourceHandle = text.Handle,
                Position = new Vector(position.X, position.Y),
                Value = value,
                Height = text.Height,
                Rotation = text.Rotation,
                LayerName = text.Layer?.Name,
                HAlign = text.HorizontalAlignment switch
                {
                    TextHorizontalAlignment.Center => StringAlignment.Center,
                    TextHorizontalAlignment.Right => StringAlignment.Far,
                    _ => StringAlignment.Near,
                },
                VAlign = text.VerticalAlignment switch
                {
                    TextVerticalAlignmentType.Middle => StringAlignment.Center,
                    TextVerticalAlignmentType.Top => StringAlignment.Near,
                    _ => StringAlignment.Far,
                },
            };
        }

        private static StringAlignment HorizontalAlignment(AttachmentPointType attachment) =>
            attachment switch
            {
                AttachmentPointType.TopCenter
                or AttachmentPointType.MiddleCenter
                or AttachmentPointType.BottomCenter => StringAlignment.Center,
                AttachmentPointType.TopRight
                or AttachmentPointType.MiddleRight
                or AttachmentPointType.BottomRight => StringAlignment.Far,
                _ => StringAlignment.Near,
            };

        private static StringAlignment VerticalAlignment(AttachmentPointType attachment) =>
            attachment switch
            {
                AttachmentPointType.MiddleLeft
                or AttachmentPointType.MiddleCenter
                or AttachmentPointType.MiddleRight => StringAlignment.Center,
                AttachmentPointType.BottomLeft
                or AttachmentPointType.BottomCenter
                or AttachmentPointType.BottomRight => StringAlignment.Far,
                _ => StringAlignment.Near,
            };
    }
}
