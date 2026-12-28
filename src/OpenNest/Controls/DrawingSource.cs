using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Bending;
using OpenNest.Converters;
using OpenNest.Dimensions;
using OpenNest.Geometry;
using OpenNest.IO;
using OpenNest.Math;

namespace OpenNest.Controls
{
    /// <summary>
    /// A file as it was read, at the size it is drawn. The Drawing tab shows it and parts are made
    /// from it; it shares no entity, layer or bend with a part, so nothing done to one changes it.
    /// </summary>
    public sealed class DrawingSource
    {
        private readonly Lazy<DrawingViews> views;

        /// <summary>
        /// Copies what <paramref name="item"/> holds, before anything is done to it.
        /// <paramref name="blocks"/> are the file's block inserts that could be the part, which
        /// import leaves out of the item.
        /// </summary>
        public DrawingSource(FileListItem item, IEnumerable<BlockPart> blocks)
        {
            var copies = new EntityCopies();
            Entities = copies.Of(item.Entities)
                .Concat(blocks.SelectMany(block => copies.Of(block.Entities)))
                .ToList();
            blockEntities = blocks
                .Select(block => copies.Of(block.Entities).ToList())
                .ToList();
            Bends = copies.Of(item.Bends).ToList();
            RawEntities = item.RawEntities;
            Texts = item.Texts?.ToList() ?? new List<CadText>();
            FileDimensions = item.FileDimensions.ToList();
            Findings = item.DimensionFindings;
            Labels = item.Labels;
            views = new Lazy<DrawingViews>(SearchViews);

            // All of it is shown when a file loads, whatever the file hides.
            foreach (var entity in Entities)
            {
                entity.IsVisible = true;
                entity.Layer.IsVisible = true;
            }
            foreach (var bend in Bends.Where(bend => bend.SourceEntity != null))
                bend.SourceEntity.IsVisible = false;
        }

        // How finely a bend is searched for a stretch that lies on the part.
        private const int BendSteps = 200;

        private readonly List<List<Entity>> blockEntities;

        /// <summary>The drawing's own entities, then what its block inserts draw.</summary>
        public IReadOnlyList<Entity> Entities { get; }

        public IReadOnlyList<Bend> Bends { get; }

        public IReadOnlyList<Entity> RawEntities { get; }

        public IReadOnlyList<CadText> Texts { get; }

        public IReadOnlyList<FileDimension> FileDimensions { get; }

        public DimensionCheckResult Findings { get; }

        public IReadOnlyList<LabeledRegion> Labels { get; }

        /// <summary>
        /// The views that could be the part. It takes a while on a large drawing, and is done once:
        /// a search turns lines around as it joins them, so two at a time would damage them.
        /// </summary>
        public DrawingViews FindViews() => views.Value;

        private DrawingViews SearchViews()
        {
            var inBlocks = blockEntities.SelectMany(block => block).ToHashSet();
            return DrawingViews.Find(
                Entities.Where(entity => !inBlocks.Contains(entity) && IsOutline(entity)).ToList(),
                Findings.Findings.SelectMany(finding => finding.Dimension.ModelPoints).ToList(),
                Texts.Where(text => !text.IsReplacedByBendNote(Bends.ToList()))
                    .Select(text => text.Position)
                    .ToList(),
                blockEntities.Select(block => block.Where(IsOutline).ToList()).ToList());
        }

        private static bool IsOutline(Entity entity) =>
            entity.IsVisible
            && SpecialLayers.IsMaterial(entity.Layer)
            && EntityRoles.CanOutline(entity);

        /// <summary>
        /// Whether <paramref name="view"/> is anything other than what import made of the file:
        /// the drawing holds something outside it, or a block insert draws some of it that the
        /// drawing does not draw as well.
        /// </summary>
        public bool DiffersFrom(DrawingView view)
        {
            if (Entities.Any(entity => entity.IsVisible && !DrawingViews.Holds(view, entity)))
                return true;
            var inBlocks = blockEntities.SelectMany(block => block).ToHashSet();
            return HeldBy(view, []).Exists(inBlocks.Contains);
        }

        /// <summary>
        /// Whether the file draws one part and nothing else, so its dimensions are the part's.
        /// </summary>
        public bool IsOnlyAPart()
        {
            var found = FindViews();
            var view = found.Proposed ?? (found.Views is [var only] ? only : null);
            return view != null && !DiffersFrom(view);
        }

        // What the view holds, with the lines of its bends. A block insert often draws over what
        // the drawing draws already, as a symbol on a hole does; kept twice, it is cut twice.
        private List<Entity> HeldBy(DrawingView view, IReadOnlyCollection<Entity> bendLines)
        {
            var inBlocks = blockEntities.SelectMany(block => block).ToHashSet();
            var held = new List<Entity>();
            foreach (var entity in Entities)
            {
                if (!DrawingViews.Holds(view, entity) && !bendLines.Contains(entity))
                    continue;
                if (!inBlocks.Contains(entity) || !held.Exists(other => Repeats(entity, other)))
                    held.Add(entity);
            }
            return held;
        }

        // A mark and a cut of the same shape are two things: without the cut, the hole is lost.
        private static bool Repeats(Entity entity, Entity other) =>
            SpecialLayers.IsMark(entity.Layer) == SpecialLayers.IsMark(other.Layer)
            && (entity, other) switch
            {
                (Line a, Line b) => HasEnds(a.StartPoint, a.EndPoint, b.StartPoint, b.EndPoint),
                (Circle a, Circle b) => a.Center == b.Center && a.Radius.IsEqualTo(b.Radius),
                (Arc a, Arc b) => a.Center == b.Center
                    && a.Radius.IsEqualTo(b.Radius)
                    && a.MidPoint() == b.MidPoint()
                    && HasEnds(a.StartPoint(), a.EndPoint(), b.StartPoint(), b.EndPoint()),
                _ => false,
            };

        private static bool HasEnds(Vector start, Vector end, Vector from, Vector to) =>
            (start == from && end == to) || (start == to && end == from);

        /// <summary>
        /// Makes <paramref name="view"/> the part <paramref name="item"/> holds, at the size it is
        /// drawn, in place of whatever it held. Its name, quantity and customer stay.
        /// </summary>
        public void MakePart(FileListItem item, DrawingView view)
        {
            var copies = new EntityCopies();
            var bends = Bends.Where(bend => Holds(view, bend)).ToList();

            // A bend's own line goes with it, wherever its middle is.
            var held = HeldBy(view, bends.Select(bend => bend.SourceEntity).ToHashSet());

            item.PickedView = view;
            item.Entities = copies.Of(held).ToList();
            item.RawEntities = RawEntities?
                .Where(entity => DrawingViews.Holds(view, entity))
                .ToList();
            item.Bends = copies.Of(bends).ToList();
            item.Texts = Texts
                .Where(text => DrawingViews.Holds(view, text.Position)
                    || text.IsReplacedByBendNote(bends))
                .ToList();
            // The check measured the file before import cleaned it up, bend lines included.
            var near = view.Bounds.Offset(1);
            var others = Entities
                .Where(entity => entity.BoundingBox.Intersects(near))
                .Except(held)
                .Where(entity => !DrawingViews.Holds(view, entity))
                .ToList();
            item.DimensionFindings = Findings.On(
                view,
                [.. held, .. item.RawEntities ?? [], .. bends.Select(bend => bend.ToLine())],
                others);
            item.FileDimensions = DimensionsOn(view, item.DimensionFindings);

            item.OriginalEntities = null;
            item.SimplifyIds = null;
            item.Breakoffs = new();
            item.TabbedCutouts = new();
            item.Dimensions = new();
            item.LabelBox = null;
            item.IsFlipped = false;
            item.HidesBendEtch = false;
            item.ExcludesBendEtch = false;
            item.SuppressedEntityIds = null;
            item.ExcludedEntityIds = new();
            item.EntityRoles = new();
            item.Labels = Labels?.ToList();
            item.AppliedScale = 1;
            item.TotalFactor = 1;
            item.DrawnAt = null;
            item.EntityCount = item.Entities.Count;
            item.Bounds = item.Entities.GetBoundingBox();
        }

        // Any stretch of it on the part will do: its middle can lie over a notch and its ends a
        // little past the edges. The ends themselves say nothing, as a neighboring view's bend
        // can end on this one's edge.
        private static bool Holds(DrawingView view, Bend bend) =>
            Enumerable.Range(1, BendSteps - 1).Any(step => DrawingViews.Holds(
                view,
                bend.StartPoint + (bend.EndPoint - bend.StartPoint) * ((double)step / BendSteps)));

        // Each dimension drawn on the view, with what the check says of the view alone.
        private List<FileDimension> DimensionsOn(DrawingView view, DimensionCheckResult check)
        {
            var findings = check.Findings.ToDictionary(finding => finding.Dimension);
            return FileDimensions
                .Where(dimension =>
                    dimension.Finding is { Drawn: not null } finding
                        ? findings.ContainsKey(finding.Dimension)
                        : DrawingViews.Measures(view, dimension.MeasuredPoint))
                .Select(dimension => dimension.WithFinding(
                    dimension.Finding == null
                        ? null
                        : findings.GetValueOrDefault(dimension.Finding.Dimension)))
                .ToList();
        }

        // Copies with their IDs, each on a copy of its layer: hiding a layer hides it on every
        // entity sharing the object.
        private sealed class EntityCopies
        {
            private readonly Dictionary<Entity, Entity> entities =
                new(ReferenceEqualityComparer.Instance);
            private readonly Dictionary<Layer, Layer> layers =
                new(ReferenceEqualityComparer.Instance);

            public IEnumerable<Entity> Of(IEnumerable<Entity> originals) =>
                originals.Select(Of).ToList();

            public IEnumerable<Bend> Of(IEnumerable<Bend> originals) =>
                (originals ?? []).Select(Of).ToList();

            private Entity Of(Entity original)
            {
                if (entities.TryGetValue(original, out var copy))
                    return copy;
                copy = original.Clone();
                copy.Id = original.Id;
                copy.Layer = Of(original.Layer);
                return entities[original] = copy;
            }

            private Bend Of(Bend original)
            {
                var copy = original.Map(point => point);
                copy.SourceEntity =
                    original.SourceEntity == null ? null : Of(original.SourceEntity);
                copy.SourceNoteHandle = original.SourceNoteHandle;
                copy.EtchIds = original.EtchIds?.ToList();
                return copy;
            }

            private Layer Of(Layer original)
            {
                if (layers.TryGetValue(original, out var copy))
                    return copy;
                return layers[original] = new Layer(original.Name)
                {
                    Color = original.Color,
                    IsVisible = original.IsVisible,
                    LineTypeName = original.LineTypeName,
                };
            }
        }
    }
}
