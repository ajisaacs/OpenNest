using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using OpenNest.Bending;
using OpenNest.Breakoffs;
using OpenNest.Controls;
using OpenNest.Converters;
using OpenNest.Dimensions;
using OpenNest.Geometry;
using OpenNest.TabbedCutouts;

namespace OpenNest.Forms
{
    // Scale and Flip: resizing the shown drawing, and turning its part over so it is cut bottom
    // side up. See docs/scale-and-flip.md.
    public partial class CadConverterForm
    {
        private void OnScaleClicked(object sender, EventArgs e)
        {
            var item = CurrentItem;
            if (item == null || PartBounds(item) is not { } part)
                return;

            using var dialog = new ScaleDrawingForm(
                part, item.DimensionFindings, DrawingUnits, item.AppliedScale);
            if (!AskScale(dialog) || dialog.Choice is not { } choice)
                return;

            TransformDrawing(choice.IsUnits
                ? DrawingTransform.ConvertUnits(choice.Factor, part.Location)
                : DrawingTransform.Scale(choice.Factor, part.Location));
        }

        private void OnFlipClicked(object sender, EventArgs e)
        {
            var item = CurrentItem;
            if (item == null || PartBounds(item) is not { } part)
                return;

            if (!TransformDrawing(DrawingTransform.Flip(part.Center)) || !item.IsFlipped)
                return;

            var marks = OwnEtchMarks(item);
            if (marks > 0)
                ShowTransformMessage(
                    $"This drawing has {marks} etched line{(marks == 1 ? "" : "s")} besides its bend "
                        + "marks. Cut bottom side up, they are etched on the back of the part and read "
                        + "backward there."
                        + "\n\nTo leave them off, select them, right-click and choose Exclude.");
        }

        private void OnTreadSideClicked(object sender, EventArgs e)
        {
            if (CurrentItem is not { } item)
                return;

            item.TreadSide = sender == mnuTreadUp ? TreadSide.Up
                : sender == mnuTreadDown ? TreadSide.Down
                : TreadSide.NotSet;
            fileList.RefreshItems();
        }

        /// <summary>
        /// Moves everything the shown item holds and shows it again. Returns false when there is
        /// no item or the user keeps the program edits it would lose.
        /// </summary>
        internal bool TransformDrawing(DrawingTransform transform)
        {
            var item = CurrentItem;
            if (item == null)
                return false;
            if (programEditor.IsDirty && !ConfirmTransform(
                    $"{(transform.IsFlip ? "Flipping" : "Scaling")} rebuilds the part's program, so "
                        + "your edits to this program will be lost. Go on?"))
                return false;

            // Both hold the geometry as it was.
            simplifierViewer?.Close();
            CancelSeparate();

            var held = HeldByTabs(item);
            Move(item, transform);
            var lost = held.Except(HeldByTabs(item)).ToList();
            programEditor.Clear();
            LoadItem(item);
            ReloadProgram();
            RefreshDimensionCheck();
            fileList.RefreshItems();
            if (lost.Count > 0)
                ShowTransformMessage(
                    $"{string.Join(" and ", lost)} no longer {(lost.Count == 1 ? "has" : "have")} "
                        + "room for the tabs, so nothing there would hold: the line is cut "
                        + "through.\n\nEdit it for fewer or narrower tabs, or remove it.");
            return true;
        }

        // The breakoffs and tabbed cutouts that apply, by the names their lists give them.
        private static List<string> HeldByTabs(FileListItem item)
        {
            var visible = VisibleEntities(item);
            var edges = item.Breakoffs.SelectMany(b => b.EdgeIds).ToList();
            var cutouts = CutoutEntities(item);
            return item.Breakoffs
                .Select((b, i) =>
                    (Name: $"Breakoff {i + 1}", BreakoffBuilder.Layout(visible, b, edges).IsValid))
                .Concat(item.TabbedCutouts.Select((c, i) =>
                    (Name: $"Tabbed cutout {i + 1}",
                        TabbedCutoutBuilder.Layout(cutouts, c).IsValid)))
                .Where(feature => feature.IsValid)
                .Select(feature => feature.Name)
                .ToList();
        }

        // The size and place of what is cut, or of everything when nothing is; null when the
        // item is empty.
        private static Box PartBounds(FileListItem item)
        {
            var part = VisibleEntities(item);
            if (part.Count == 0)
                part = item.Entities;
            return part.Count == 0 ? null : part.GetBoundingBox();
        }

        private static int OwnEtchMarks(FileListItem item) =>
            item.Entities.Count(entity =>
                IsShown(entity)
                && EntityRoles.Of(entity, item.EntityRoles) == EntityRole.Etch
                && !Bend.IsEtchOf(entity, item.Bends));

        // Every entity is replaced by a moved copy with its ID: until the converter is accepted,
        // the entities of a drawing being edited are still the nest's own.
        private static void Move(FileListItem item, DrawingTransform transform)
        {
            var copies = new Dictionary<Entity, Entity>(ReferenceEqualityComparer.Instance);
            Entity Moved(Entity entity)
            {
                if (!copies.TryGetValue(entity, out var copy))
                    copies[entity] = copy = transform.Map(entity);
                return copy;
            }

            var before = ProgramEntities(item);
            var etch = BendEtch(item);
            RememberEtch(item, etch);
            MovePlacedDimensions(item, transform);
            item.Entities = item.Entities.Select(Moved).ToList();
            item.OriginalEntities = item.OriginalEntities?.Select(Moved).ToList();
            item.RawEntities = item.RawEntities?.Select(Moved).ToList();
            (item.Breakoffs, item.TabbedCutouts) =
                transform.Map(item.Breakoffs, item.TabbedCutouts, before, ProgramEntities(item));

            MoveBends(item, transform, Moved);
            // A drawing saved without bend marks gets none from being resized.
            if (etch.Count > 0 || transform.IsFlip)
                RemakeBendEtch(item, etch);
            MoveAnnotations(item, transform);
            item.CutPins = item.CutPins?.Select(transform.Map).ToList();
            item.IsFlipped ^= transform.IsFlip;
            if (transform.IsFlip)
                item.TreadSide = TreadPlate.Flipped(item.TreadSide);
            item.TotalFactor *= transform.Factor;
            if (transform.DimensionFactor != 1)
            {
                item.AppliedScale *= transform.DimensionFactor;
                item.DrawnAt = null;
            }
            item.EntityCount = item.Entities.Count;
            item.Bounds = item.Entities.GetBoundingBox();
        }

        // What the program is built from, with any joining line or cutout a filter hides: its tabs
        // move with the part all the same.
        private static List<Entity> ProgramEntities(FileListItem item)
        {
            var edges = item.Breakoffs.SelectMany(b => b.EdgeIds)
                .Concat(item.TabbedCutouts.SelectMany(c => c.EdgeIds))
                .ToHashSet();
            return EntityRoles.ForProgram(
                item.Entities.Where(entity => IsShown(entity) || edges.Contains(entity.Id)),
                item.EntityRoles);
        }

        private static void MovePlacedDimensions(FileListItem item, DrawingTransform transform)
        {
            Entity Find(Guid id) => item.Entities.FirstOrDefault(entity => entity.Id == id);
            item.Dimensions = item.Dimensions.Select(d => transform.Map(d, Find)).ToList();
        }

        // Up bends are etched and down bends are not, and the marks are one length at any size.
        // A mark made again takes the ID it had, so its role and exclusion hold.
        private static void MoveBends(
            FileListItem item, DrawingTransform transform, Func<Entity, Entity> moved)
        {
            item.Bends = (item.Bends ?? new List<Bend>())
                .Select(bend =>
                {
                    var copy = transform.Map(bend);
                    copy.SourceEntity = bend.SourceEntity == null ? null : moved(bend.SourceEntity);
                    copy.SourceNoteHandle = bend.SourceNoteHandle;
                    copy.EtchIds = bend.EtchIds;
                    return copy;
                })
                .ToList();
        }

        private static List<Entity> BendEtch(FileListItem item) =>
            item.Entities.Where(entity => Bend.IsEtchOf(entity, item.Bends)).ToList();

        private static void RememberEtch(FileListItem item, IReadOnlyCollection<Entity> etch)
        {
            Bend.RememberEtch(item.Entities, item.Bends);
            if (etch.Count == 0)
            {
                // With no bend marks to go by, new ones follow the drawing's own etch.
                var own = item.Entities.Where(Bend.IsOnEtchLayer).ToList();
                if (own.Count > 0)
                    item.HidesBendEtch = own.TrueForAll(entity => !entity.Layer.IsVisible);
                return;
            }
            item.HidesBendEtch = !etch.Any(IsShown);
            item.ExcludesBendEtch = etch.All(mark => item.ExcludedEntityIds.Contains(mark.Id));
        }

        // Makes the marks again after a bend is added, changed or removed. They stay hidden when
        // ETCH is unticked, also when the last of them went and took the layer off the list.
        private static void UpdateBendEtch(FileListItem item)
        {
            RememberEtch(item, BendEtch(item));
            Bend.UpdateEtchEntities(item.Entities, item.Bends);
            if (item.HidesBendEtch && !item.ExcludesBendEtch)
                BendEtch(item).ForEach(mark => mark.Layer.IsVisible = false);
        }

        private static void RemakeBendEtch(FileListItem item, IReadOnlyCollection<Entity> old)
        {
            var ids = old.Select(entity => entity.Id).ToHashSet();
            var made = item.Bends.SelectMany(bend => RemakeEtch(item, bend)).ToList();
            foreach (var entities in new[] { item.Entities, item.OriginalEntities })
            {
                entities?.RemoveAll(entity => ids.Contains(entity.Id));
                entities?.AddRange(made);
            }

            if (item.HidesBendEtch)
                (item.SuppressedEntityIds ??= new HashSet<Guid>())
                    .UnionWith(made.Select(entity => entity.Id));
        }

        // A bend made longer can get a second mark. It is treated as the first one is.
        private static List<Line> RemakeEtch(FileListItem item, Bend bend)
        {
            var known = bend.EtchIds ?? [];
            var made = bend.GetEtchEntities();
            bend.EtchIds = made.Select(mark => mark.Id).Concat(known.Skip(made.Count)).ToList();
            foreach (var id in made.Select(mark => mark.Id).Skip(known.Count))
            {
                var isExcluded = known.Count > 0
                    ? item.ExcludedEntityIds.Contains(known[0])
                    : item.ExcludesBendEtch;
                if (isExcluded)
                    item.ExcludedEntityIds.Add(id);
                if (known.Count > 0 && item.EntityRoles.TryGetValue(known[0], out var role))
                    item.EntityRoles[id] = role;
            }
            return made;
        }

        private static void MoveAnnotations(FileListItem item, DrawingTransform transform)
        {
            var findings = item.DimensionFindings.Findings;
            item.DimensionFindings = item.DimensionFindings.Moved(transform);
            var restated = new Dictionary<DimensionFinding, DimensionFinding>();
            for (var i = 0; i < findings.Count; i++)
                restated[findings[i]] = item.DimensionFindings.Findings[i];

            item.FileDimensions = item.FileDimensions
                .Select(d => d.Moved(
                    transform, d.Finding == null ? null : restated.GetValueOrDefault(d.Finding)))
                .ToList();
            item.Texts = item.Texts?.Select(text => text.Moved(transform)).ToList();
            item.Labels = item.Labels?
                .Select(label => label with
                {
                    Bounds = label.Bounds == null ? null : transform.Map(label.Bounds),
                })
                .ToList();
            item.LabelBox = item.LabelBox == null ? null : transform.Map(item.LabelBox);
        }

        internal virtual bool AskScale(ScaleDrawingForm dialog) =>
            dialog.ShowDialog(this) == DialogResult.OK;

        internal virtual bool ConfirmTransform(string message) =>
            MessageBox.Show(
                this, message, "CAD Converter", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning)
                    == DialogResult.OK;

        internal virtual void ShowTransformMessage(string message) =>
            MessageBox.Show(
                this, message, "CAD Converter", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
