using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using OpenNest.Controls;
using OpenNest.Converters;
using OpenNest.Geometry;

namespace OpenNest.Forms
{
    // Right-click an arc on the Part tab to cut its corner rounded or sharp, where the file draws
    // both and import could not tell which is the part's. See docs/extract-part.md.
    public partial class CadConverterForm
    {
        private void ChangeCorners(FileListItem item, IReadOnlyList<Entity> arcs, bool isRounded)
        {
            // Simplify started from the edges as they were.
            simplifierViewer?.Close();
            foreach (var arc in arcs.OfType<Arc>())
            {
                // An edge between two corners is changed by both, so each is looked at anew.
                var change = entityView1.FindCornerChange(arc, isRounded);
                if (change == null)
                    continue;
                if (WhyNot(item, change, arc, isRounded) is { } reason)
                {
                    ReportCornerNotice(reason);
                    break;
                }
                ApplyCornerChange(item, change, arc, isRounded);
            }

            entityView1.ClearSelection();
            OnFilterChanged(this, EventArgs.Empty);
            item.Bounds = item.Entities.GetBoundingBox();
            RefreshDimensions(item);
            fileList.RefreshItems();
            entityView1.Invalidate();
        }

        internal virtual void ReportCornerNotice(string message) =>
            MessageBox.Show(
                this, message, "CAD Converter", MessageBoxButtons.OK, MessageBoxIcon.Information);

        private static string WhyNot(
            FileListItem item, CornerChange change, Arc arc, bool isRounded) =>
            HoldsTabs(item, change, arc)
                ? "A breakoff or tabbed cutout uses this corner. Remove it first, then change "
                    + "the corner."
            : !isRounded && IsFromSimplify(item, arc)
                ? "Simplify made this arc from short lines, so its corner can't be made sharp."
            : null;

        // Simplify starts from the short lines each time, and would put the arc back.
        private static bool IsFromSimplify(FileListItem item, Arc arc) =>
            item.OriginalEntities?.Exists(entity => entity.Id == arc.Id) == false;

        // Their tabs are placed by distance along the edges.
        private static bool HoldsTabs(FileListItem item, CornerChange change, Arc arc) =>
            item.Breakoffs.SelectMany(breakoff => breakoff.EdgeIds)
                .Concat(item.TabbedCutouts.SelectMany(cutout => cutout.EdgeIds))
                .Intersect(change.Moved.Keys.Concat(change.Needless).Append<Entity>(arc)
                    .Select(entity => entity.Id))
                .Any();

        // The edges are replaced, not moved: those of a drawing opened from a nest are the nest's
        // until Accept.
        private void ApplyCornerChange(
            FileListItem item, CornerChange change, Arc arc, bool isRounded)
        {
            var moved = change.Moved.ToDictionary(edge => edge.Key.Id, edge => edge.Value);
            item.Entities = Replaced(item.Entities);
            item.OriginalEntities = item.OriginalEntities == null
                ? null
                : Replaced(item.OriginalEntities);
            foreach (var line in change.Needless)
                item.ExcludedEntityIds.Add(line.Id);
            if (isRounded)
            {
                IncludeAs(item, arc, EntityRole.Cut);
                arc.IsVisible = true;
            }
            else
            {
                item.ExcludedEntityIds.Add(arc.Id);
            }
            item.HasChangedCorners = true;
            ShowEntities(item);

            List<Entity> Replaced(List<Entity> entities) =>
                entities
                    .Select(entity => moved.TryGetValue(entity.Id, out var edge) ? edge : entity)
                    .ToList();
        }
    }
}
