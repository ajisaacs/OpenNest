using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using ACadSharp.Entities;
using OpenNest.Bending;
using OpenNest.Geometry;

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
