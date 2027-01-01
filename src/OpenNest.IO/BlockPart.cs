using System.Collections.Generic;
using OpenNest.Geometry;

namespace OpenNest.IO
{
    /// <summary>
    /// One block insert of a DXF or DWG that could be the part: its geometry, placed where the
    /// insert puts it. Import leaves it out of the drawing; the CAD Converter's Drawing tab
    /// brings it in when the user asks.
    /// </summary>
    public sealed class BlockPart
    {
        public BlockPart(string name, List<Entity> entities, List<Entity> cornerExtensions = null)
        {
            Name = name;
            Entities = entities;
            CornerExtensions = cornerExtensions ?? [];
        }

        /// <summary>The name of the block inserted.</summary>
        public string Name { get; }

        /// <summary>
        /// The block's geometry in the drawing's coordinates. One insert's outlines are its
        /// own: they are never joined with the drawing's lines or another insert's.
        /// </summary>
        public List<Entity> Entities { get; }

        /// <summary>
        /// The lines that only extend a rounded corner's edges to a point. Import drops them from
        /// <see cref="Entities"/>.
        /// </summary>
        internal List<Entity> CornerExtensions { get; }
    }
}
