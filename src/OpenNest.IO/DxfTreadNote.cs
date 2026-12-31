using System.Linq;
using ACadSharp;
using ACadSharp.Entities;

namespace OpenNest.IO
{
    /// <summary>
    /// The side a drawing's notes put the tread on. The words decide, not the layer: notes are
    /// mostly on DISPLAY, but some are on 0 or NOTES.
    /// </summary>
    internal static class DxfTreadNote
    {
        public static TreadSide Read(CadDocument document) =>
            document == null
                ? TreadSide.NotSet
                : TreadPlate.ReadNotes(Dxf.DrawingEntities(document).Select(TextOf));

        private static string TextOf(Entity entity) => entity switch
        {
            MText text => DrawingText.FromMText(text.Value),
            TextEntity text => DrawingText.FromText(text.Value),
            _ => null,
        };
    }
}
