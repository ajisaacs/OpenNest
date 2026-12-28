using System.Collections.Generic;
using System.Linq;
using OpenNest.Geometry;
using OpenNest.IO;

namespace OpenNest.Controls
{
    /// <summary>
    /// A file's text as lines to engrave, placed, aligned and turned as the drawing shows it.
    /// </summary>
    internal static class TextEngraving
    {
        public static List<Entity> Render(ChrFont font, CadText text, Layer layer)
        {
            var lines = text.Lines;
            var entities = lines
                .SelectMany((line, index) => RenderLine(
                    font, text, line, -index * text.LineSpacing, layer))
                .ToList();
            if (entities.Count == 0)
                return entities;

            var box = entities.GetBoundingBox();
            var up = -box.Top + CadText.ShareBefore(text.VAlign) * (box.Top - box.Bottom);
            foreach (var entity in entities)
            {
                entity.Offset(new Vector(text.Position.X, text.Position.Y + up));
                entity.Rotate(text.Rotation, text.Position);
            }

            return entities;
        }

        // Each line is aligned by itself, about X = 0.
        private static List<Entity> RenderLine(
            ChrFont font, CadText text, string line, double y, Layer layer)
        {
            var entities = font.RenderText(line, text.Height, new Vector(0, y), layer);
            if (entities.Count == 0)
                return entities;

            var box = entities.GetBoundingBox();
            var left = -CadText.ShareBefore(text.HAlign) * (box.Right - box.Left);
            entities.ForEach(entity => entity.Offset(left - box.Left, 0));
            return entities;
        }
    }
}
