using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenNest.Controls;
using OpenNest.Converters;
using OpenNest.Geometry;

namespace OpenNest.Forms
{
    // Separating a file that draws several parts (a sheet of ornaments, say) into one drawing per part.
    public partial class CadConverterForm
    {
        private PartBodies currentBodies;
        private Dictionary<Guid, int> currentOwners;
        private FileListItem bodiesItem;
        private int bodiesVersion;

        /// <summary>The parts found in the shown item, once the background search has finished; null before.</summary>
        internal PartBodies CurrentBodies => bodiesItem == CurrentItem ? currentBodies : null;

        /// <summary>Completes when the parts search started by the last item load or filter change has finished.</summary>
        internal Task BodiesSearch { get; private set; } = Task.CompletedTask;

        // The outlines that make parts: shown entities that cut, on material layers.
        private static List<Entity> Outlines(FileListItem item) =>
            item.Entities
                .Where(e => IsShown(e)
                    && SpecialLayers.IsMaterial(e.Layer)
                    && EntityRoles.Of(e, item.EntityRoles) == EntityRole.Cut)
                .ToList();

        // Finds the item's parts off the UI thread, as the Simplify check does, and shows the
        // Separate button when there are two or more.
        private void RefreshSeparable(FileListItem item)
        {
            var version = ++bodiesVersion;
            currentBodies = null;
            currentOwners = null;
            bodiesItem = null;
            ShowSeparable(0);
            if (item == null)
            {
                BodiesSearch = Task.CompletedTask;
                return;
            }

            var outlines = Outlines(item);
            var entities = item.Entities.ToList();
            BodiesSearch = Task.Run(() =>
                {
                    var bodies = PartBodies.Find(outlines);
                    var owners = new Dictionary<Guid, int>();
                    if (bodies.Count >= 2)
                        foreach (var entity in entities)
                            owners.TryAdd(entity.Id, bodies.IndexOf(entity));
                    return (bodies, owners);
                })
                .ContinueWith(
                    t =>
                    {
                        if (version != bodiesVersion || item != CurrentItem || !t.IsCompletedSuccessfully)
                            return;
                        currentBodies = t.Result.bodies;
                        currentOwners = t.Result.owners;
                        bodiesItem = item;
                        ShowSeparable(currentBodies.Count);
                    },
                    CancellationToken.None,
                    TaskContinuationOptions.None,
                    TaskScheduler.FromCurrentSynchronizationContext());
        }

        private void ShowSeparable(int count)
        {
            var separable = count >= 2;
            separateGroup.Visible = separable;
            btnSeparate.Text = separable ? $"Separate ({count})" : "Separate...";
            entityView1.SeparablePartCount = separable ? count : 0;
            RefreshPartPreview();
        }

        private void OnPreviewPartsChanged(object sender, EventArgs e) => RefreshPartPreview();

        // While Preview is checked, draws each part separating would make in its own color, labeled
        // with the name it would get. The toggle stays on across items, so each multi-part item shows.
        private void RefreshPartPreview()
        {
            // The Extract Part preview owns the colors while it shows.
            if (IsExtracting)
                return;
            var item = CurrentItem;
            var bodies = CurrentBodies;
            entityView1.PartPreview = chkPreviewParts.Checked && item != null && bodies is { Count: >= 2 }
                ? BuildPartPreview(item, bodies, currentOwners, TakenNames(item))
                : null;
        }

        internal static PartPreview BuildPartPreview(
            FileListItem item, PartBodies bodies, IReadOnlyDictionary<Guid, int> owners, HashSet<string> taken)
        {
            var colors = new Dictionary<Guid, Color>();
            foreach (var entity in item.Entities)
            {
                var index = owners != null && owners.TryGetValue(entity.Id, out var owner)
                    ? owner
                    : bodies.IndexOf(entity);
                if (index >= 0)
                    colors.TryAdd(entity.Id, HoleTableForm.ColorFor(index));
            }

            var labels = new List<PartPreviewLabel>();
            for (var i = 0; i < bodies.Count; i++)
            {
                var bounds = bodies.Bounds(i);
                var name = UniqueName(bodies.NameOf(i, item.Labels) ?? $"{item.Name}-{i + 1}", taken);
                labels.Add(new PartPreviewLabel(name, new Vector(bounds.Center.X, bounds.Top), HoleTableForm.ColorFor(i)));
            }
            return new PartPreview(colors, labels);
        }

        private void OnSeparateClicked(object sender, EventArgs e) => SeparateParts(null);

        /// <summary>
        /// Replaces the shown item with one item per part. With <paramref name="chosen"/>, only those
        /// parts leave; the rest stay together under the item's name. Returns false when nothing changed.
        /// </summary>
        internal bool SeparateParts(IReadOnlyCollection<int> chosen)
        {
            var item = CurrentItem;
            var bodies = CurrentBodies;
            if (item == null || bodies == null || bodies.Count < 2)
                return false;

            var spanning = SpanningFeature(item, bodies);
            if (spanning != null)
            {
                ShowSeparateMessage($"A {spanning} joins more than one of these parts, so they cannot be separated. "
                    + "Remove it first.");
                return false;
            }
            if (programEditor.IsDirty && !ConfirmSeparate(
                    "Separating rebuilds each part's program, so your edits to this program will be lost. Separate anyway?"))
                return false;

            var leaving = (chosen ?? Enumerable.Range(0, bodies.Count)).Distinct().OrderBy(i => i).ToList();
            var staying = Enumerable.Range(0, bodies.Count).Except(leaving).ToList();
            var taken = TakenNames(item);

            var replacements = new List<FileListItem>();
            foreach (var index in leaving)
            {
                var name = UniqueName(bodies.NameOf(index, item.Labels) ?? $"{item.Name}-{index + 1}", taken);
                replacements.Add(Slice(item, bodies, new HashSet<int> { index }, name));
            }
            if (staying.Count > 0)
                replacements.Add(Slice(item, bodies, staying.ToHashSet(), UniqueName(item.Name, taken)));

            programEditor.Clear();
            fileList.ReplaceItem(fileList.SelectedIndex, replacements);
            return true;
        }

        internal virtual void ShowSeparateMessage(string message) =>
            MessageBox.Show(this, message, "Separate Parts", MessageBoxButtons.OK, MessageBoxIcon.Information);

        internal virtual bool ConfirmSeparate(string message) =>
            MessageBox.Show(this, message, "Separate Parts", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning)
                == DialogResult.OK;

        private void SeparateSelectedParts(IReadOnlyList<Entity> selection)
        {
            var bodies = CurrentBodies;
            if (bodies == null)
                return;
            var chosen = selection.Select(bodies.IndexOf).Where(i => i >= 0).ToHashSet();
            if (chosen.Count > 0)
                SeparateParts(chosen);
        }

        // A breakoff or tabbed cutout whose edges lie in more than one part cannot follow either.
        private static string SpanningFeature(FileListItem item, PartBodies bodies)
        {
            var owners = new Dictionary<Guid, int>();
            foreach (var entity in item.Entities)
                owners.TryAdd(entity.Id, bodies.IndexOf(entity));
            bool Spans(IEnumerable<Guid> ids) =>
                ids.Where(owners.ContainsKey).Select(id => owners[id]).Distinct().Count() > 1;
            if (item.Breakoffs.Any(b => Spans(b.EdgeIds)))
                return "breakoff";
            if (item.TabbedCutouts.Any(c => Spans(c.EdgeIds)))
                return "tabbed cutout";
            return null;
        }

        // The part of an item that lies in the given parts: its entities keep their IDs, so roles,
        // exclusions, suppression, breakoffs, tabbed cutouts and dimensions follow them; bends,
        // text and the file's own dimensions go by position.
        private static FileListItem Slice(FileListItem item, PartBodies bodies, HashSet<int> parts, string name)
        {
            bool Owns(Entity e) => parts.Contains(bodies.IndexOf(e));
            bool OwnsPoint(Vector p) => parts.Contains(bodies.IndexOf(p));

            var entities = item.Entities.Where(Owns).ToList();
            var ids = entities.Select(e => e.Id).ToHashSet();
            bool OwnsIds(IEnumerable<Guid> edgeIds) => edgeIds.Any(ids.Contains);

            return new FileListItem
            {
                Name = name,
                Customer = item.Customer,
                Quantity = item.Quantity,
                Path = item.Path,
                // Every part records the same file, so each carries the file's findings.
                DimensionFindings = item.DimensionFindings,
                Entities = entities,
                OriginalEntities = item.OriginalEntities?.Where(Owns).ToList(),
                RawEntities = item.RawEntities?.Where(Owns).ToList(),
                Bends = item.Bends?
                    .Where(b => b.SourceEntity != null
                        ? Owns(b.SourceEntity)
                        : OwnsPoint(new Vector((b.StartPoint.X + b.EndPoint.X) / 2, (b.StartPoint.Y + b.EndPoint.Y) / 2)))
                    .ToList() ?? new List<Bending.Bend>(),
                Breakoffs = item.Breakoffs.Where(b => OwnsIds(b.EdgeIds)).ToList(),
                TabbedCutouts = item.TabbedCutouts.Where(c => OwnsIds(c.EdgeIds)).ToList(),
                Dimensions = item.Dimensions.Where(d => ids.Contains(d.EntityId)
                    && (d.ToEntityId == Guid.Empty || ids.Contains(d.ToEntityId))).ToList(),
                SuppressedEntityIds = item.SuppressedEntityIds?.Where(ids.Contains).ToHashSet(),
                ExcludedEntityIds = item.ExcludedEntityIds.Where(ids.Contains).ToHashSet(),
                EntityRoles = item.EntityRoles.Where(r => ids.Contains(r.Key)).ToDictionary(r => r.Key, r => r.Value),
                Bounds = entities.GetBoundingBox(),
                EntityCount = entities.Count,
                FileDimensions =
                    item.FileDimensions.Where(d => OwnsPoint(d.MeasuredPoint)).ToList(),
                Texts = item.Texts?.Where(t => OwnsPoint(t.Position)).ToList() ?? new List<CadText>(),
                Labels = item.Labels,
            };
        }

        // The names of the other items in the list, which a separated part's name must not repeat.
        private HashSet<string> TakenNames(FileListItem item) =>
            new HashSet<string>(fileList.Items.Where(i => i != item).Select(i => i.Name), StringComparer.OrdinalIgnoreCase);

        private static string UniqueName(string name, HashSet<string> taken)
        {
            var unique = name;
            for (var n = 2; taken.Contains(unique); n++)
                unique = $"{name} ({n})";
            taken.Add(unique);
            return unique;
        }
    }
}
