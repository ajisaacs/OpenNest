using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Collections;

namespace OpenNest
{
    public class PlateChangedEventArgs : EventArgs
    {
        public Plate Plate { get; }
        public int Index { get; }

        public PlateChangedEventArgs(Plate plate, int index)
        {
            Plate = plate;
            Index = index;
        }
    }

    public class PlateManager : IDisposable
    {
        private readonly Nest nest;
        private bool disposed;
        private bool suppressNavigation;
        private bool batching;
        private Plate subscribedLast;
        private Plate subscribedSecondToLast;
        private Plate reorderCurrent;

        public event EventHandler<PlateChangedEventArgs> CurrentPlateChanged;
        public event EventHandler PlateListChanged;

        public PlateManager(Nest nest)
        {
            this.nest = nest;
            nest.Plates.ItemAdded += OnPlateAdded;
            nest.Plates.ItemRemoved += OnPlateRemoved;
            nest.Plates.ItemsReordered += OnPlatesReordered;
        }

        public int CurrentIndex { get; private set; }

        public Plate CurrentPlate => nest.Plates.Count > 0 ? nest.Plates[CurrentIndex] : null;

        public int Count => nest.Plates.Count;

        public bool IsFirst => Count == 0 || CurrentIndex <= 0;

        public bool IsLast => CurrentIndex + 1 >= Count;

        // A plate with parts or hand-placed grain marks; a blank one is removed with the
        // nest's empty plates.
        public bool CanRemoveCurrent =>
            Count > 1 && CurrentPlate != null && !CurrentPlate.IsBlank;

        public void LoadFirst()
        {
            if (Count == 0)
                return;

            CurrentIndex = 0;
            FireCurrentPlateChanged();
        }

        public void LoadLast()
        {
            if (Count == 0)
                return;

            CurrentIndex = Count - 1;
            FireCurrentPlateChanged();
        }

        public bool LoadNext()
        {
            if (CurrentIndex + 1 >= Count)
                return false;

            CurrentIndex++;
            FireCurrentPlateChanged();
            return true;
        }

        public bool LoadPrevious()
        {
            if (Count == 0 || CurrentIndex - 1 < 0)
                return false;

            CurrentIndex--;
            FireCurrentPlateChanged();
            return true;
        }

        public void LoadAt(int index)
        {
            if (index < 0 || index >= Count)
                return;

            CurrentIndex = index;
            FireCurrentPlateChanged();
        }

        public void EnsureSentinel()
        {
            suppressNavigation = true;
            try
            {
                // A plate with grain marks placed by hand is not blank: it keeps a fresh empty sheet
                // after it, and is never taken for one.
                if (Count == 0 || !nest.Plates[^1].IsBlank)
                    nest.CreatePlate();

                while (
                    Count > 1
                    && nest.Plates[^1].IsBlank
                    && nest.Plates[^2].IsBlank
                )
                {
                    nest.Plates.RemoveAt(Count - 1);
                }
            }
            finally
            {
                suppressNavigation = false;
            }

            SubscribeToTailPlates();
        }

        /// <summary>
        /// True when <paramref name="plate"/> is the nest's trailing empty sheet exactly as the nest
        /// defaults make it: the untouched workspace sentinel rather than stock someone set up.
        /// Exact configuration equality, not geometric tolerance: even a small edit makes it
        /// configured stock.
        /// </summary>
        public bool IsUntouchedSentinel(Plate plate)
        {
            ArgumentNullException.ThrowIfNull(plate);
            if (Count == 0 || !ReferenceEquals(nest.Plates[^1], plate))
                return false;
            var defaults = nest.PlateDefaults;
            var trailing = plate;
            return trailing.Parts.Count == 0
                && trailing.CutOffs.Count == 0
                && trailing.GrainMarkSpots.Count == 0
                && trailing.Outline == null
                && trailing.Size.Width == defaults.Size.Width
                && trailing.Size.Length == defaults.Size.Length
                && trailing.Quadrant == defaults.Quadrant
                && trailing.EdgeSpacing.Left == defaults.EdgeSpacing.Left
                && trailing.EdgeSpacing.Bottom == defaults.EdgeSpacing.Bottom
                && trailing.EdgeSpacing.Right == defaults.EdgeSpacing.Right
                && trailing.EdgeSpacing.Top == defaults.EdgeSpacing.Top
                && trailing.PartSpacing == defaults.PartSpacing
                && trailing.RemovedClamps.Count == 0
                && Equals(trailing.ClampRail, defaults.ClampRail)
                && (defaults.ClampRail == null
                    ? trailing.ClampZones.Count == 0
                    : defaults.ClampRail.Matches(trailing));
        }

        /// <summary>
        /// Applies a nest-defaults edit, moving only an untouched trailing empty sheet
        /// that matched the old defaults to the new defaults.
        /// </summary>
        public void ChangePlateDefaults(Action changeDefaults)
        {
            ArgumentNullException.ThrowIfNull(changeDefaults);
            var trailing = Count > 0 ? nest.Plates[^1] : null;
            var followsDefaults = trailing != null && IsUntouchedSentinel(trailing);

            changeDefaults();

            if (!followsDefaults)
                return;

            var defaults = nest.PlateDefaults;
            trailing.Size = defaults.Size;
            trailing.Quadrant = defaults.Quadrant;
            trailing.EdgeSpacing = defaults.EdgeSpacing;
            trailing.PartSpacing = defaults.PartSpacing;
            trailing.SetClampRail(defaults.ClampRail);
            PlateListChanged?.Invoke(this, EventArgs.Empty);
            if (ReferenceEquals(CurrentPlate, trailing))
                FireCurrentPlateChanged();
        }

        /// <summary>
        /// Number of plates the user can reorder: every plate except the trailing empty
        /// new-plate sentinel, which always stays last.
        /// </summary>
        public int MovableCount =>
            Count > 0 && nest.Plates[^1].Parts.Count == 0 ? Count - 1 : Count;

        /// <summary>Whether <see cref="MovePlate"/> would change the plate order.</summary>
        public bool CanMovePlate(int fromIndex, int toIndex) =>
            fromIndex >= 0 && fromIndex < MovableCount
            && toIndex >= 0 && toIndex < MovableCount
            && fromIndex != toIndex;

        /// <summary>
        /// Moves the plate at <paramref name="fromIndex"/> so it lands at
        /// <paramref name="toIndex"/>, shifting the plates between them. Only the order changes:
        /// no plate is added or removed, so quantity accounting is untouched. The current plate
        /// stays current at its new index. The trailing empty sentinel cannot be moved or passed;
        /// an empty plate moved to the end of the movable range becomes the new sentinel.
        /// </summary>
        /// <returns>Whether the order changed.</returns>
        public bool MovePlate(int fromIndex, int toIndex)
        {
            if (!CanMovePlate(fromIndex, toIndex))
                return false;

            var order = new List<Plate>(nest.Plates);
            var plate = order[fromIndex];
            order.RemoveAt(fromIndex);
            order.Insert(toIndex, plate);
            reorderCurrent = CurrentPlate;
            try
            {
                nest.Plates.Reorder(order);
            }
            finally
            {
                reorderCurrent = null;
            }
            return true;
        }

        /// <summary>Whether <see cref="SortPlatesBySize"/> would change the plate order.</summary>
        public bool CanSortPlatesBySize(bool largestFirst)
        {
            var movable = MovableCount;
            var sorted = SortedBySize(largestFirst);
            for (var i = 0; i < movable; i++)
            {
                if (!ReferenceEquals(sorted[i], nest.Plates[i]))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Orders the plates by sheet area, largest or smallest first; equal areas order by the
        /// longer side, and plates of the same size keep their order among themselves. Like
        /// <see cref="MovePlate"/>, only the order changes, the current plate stays current and
        /// the trailing empty sentinel stays last.
        /// </summary>
        /// <returns>Whether the order changed.</returns>
        public bool SortPlatesBySize(bool largestFirst)
        {
            if (!CanSortPlatesBySize(largestFirst))
                return false;

            var order = new List<Plate>(SortedBySize(largestFirst));
            for (var i = MovableCount; i < Count; i++)
                order.Add(nest.Plates[i]);

            reorderCurrent = CurrentPlate;
            try
            {
                nest.Plates.Reorder(order);
            }
            finally
            {
                reorderCurrent = null;
            }
            return true;
        }

        // The movable plates in size order; LINQ's ordering is stable, so ties keep their order.
        private List<Plate> SortedBySize(bool largestFirst)
        {
            var movable = new List<Plate>(MovableCount);
            for (var i = 0; i < MovableCount; i++)
                movable.Add(nest.Plates[i]);

            static double Area(Plate p) => p.Size.Width * p.Size.Length;
            static double LongSide(Plate p) => System.Math.Max(p.Size.Width, p.Size.Length);

            var sorted = largestFirst
                ? movable.OrderByDescending(Area).ThenByDescending(LongSide)
                : movable.OrderBy(Area).ThenBy(LongSide);
            return sorted.ToList();
        }

        /// <summary>
        /// Whether <see cref="DuplicatePlate"/> can copy the plate at <paramref name="fromIndex"/>
        /// to <paramref name="toIndex"/>: any plate but the trailing empty sentinel, landing
        /// anywhere from the first place to just before the sentinel.
        /// </summary>
        public bool CanDuplicatePlate(int fromIndex, int toIndex) =>
            fromIndex >= 0 && fromIndex < MovableCount
            && toIndex >= 0 && toIndex <= MovableCount
            && HasLayout(nest.Plates[fromIndex]);

        private static bool HasLayout(Plate plate) => plate.Parts.Count > 0 || plate.CutOffs.Count > 0;

        /// <summary>
        /// Inserts a copy of the plate at <paramref name="fromIndex"/> (see
        /// <see cref="Plate.CopyLayout"/>) so it lands at <paramref name="toIndex"/>, and makes
        /// the copy the current plate. The trailing empty sentinel stays last.
        /// </summary>
        /// <returns>The copy, or null when <see cref="CanDuplicatePlate"/> is false.</returns>
        public Plate DuplicatePlate(int fromIndex, int toIndex)
        {
            if (!CanDuplicatePlate(fromIndex, toIndex))
                return null;

            var copy = nest.Plates[fromIndex].CopyLayout();
            suppressNavigation = true;
            try
            {
                nest.Plates.Insert(toIndex, copy);
            }
            finally
            {
                suppressNavigation = false;
            }

            EnsureSentinel();
            PlateListChanged?.Invoke(this, EventArgs.Empty);
            CurrentIndex = nest.Plates.IndexOf(copy);
            FireCurrentPlateChanged();
            return copy;
        }

        public void BeginBatch()
        {
            batching = true;
        }

        public void EndBatch()
        {
            batching = false;
            EnsureSentinel();
            PlateListChanged?.Invoke(this, EventArgs.Empty);
            FireCurrentPlateChanged();
        }

        public Plate GetOrCreateEmpty()
        {
            for (var i = Count - 1; i >= 0; i--)
            {
                if (nest.Plates[i].IsBlank)
                    return nest.Plates[i];
            }

            return nest.CreatePlate();
        }

        public void RemoveCurrent()
        {
            if (Count < 2)
                return;

            nest.Plates.RemoveAt(CurrentIndex);
        }

        /// <summary>
        /// Whether <see cref="ClearAll"/> would change anything: more than one plate, or the
        /// remaining plate still holds parts, cut-off definitions or placed grain marks.
        /// </summary>
        public bool CanClearAll
        {
            get
            {
                if (Count == 0)
                    return false;

                var remaining = nest.Plates[0];
                return Count > 1
                    || remaining.Parts.Count > 0
                    || remaining.CutOffs.Count > 0
                    || remaining.GrainMarkSpots.Count > 0
                    || remaining.Quantity > 1;
            }
        }

        /// <summary>
        /// Clears the nest: removes every plate after the first and empties the remaining
        /// plate (parts, cut-off definitions and placed grain marks), resetting its repeat quantity. Nest metadata
        /// and plate defaults are preserved; the first plate's configuration stays as the
        /// workspace sentinel — the same result as removing every other plate one at a time.
        /// The plate count never reaches zero, so observers never see a null current plate.
        /// </summary>
        public void ClearAll()
        {
            if (Count == 0)
                return;

            BeginBatch();
            try
            {
                while (nest.Plates.Count > 1)
                    nest.Plates.RemoveAt(nest.Plates.Count - 1);

                var remaining = nest.Plates[0];
                remaining.CutOffs.Clear();
                remaining.GrainMarkSpots.Clear();
                remaining.Parts.Clear();
                remaining.Quantity = 1;
                remaining.StockItemCodes = Array.Empty<string>();
            }
            finally
            {
                EndBatch();
            }
        }

        private void SubscribeToTailPlates()
        {
            UnsubscribeFromTailPlates();

            if (Count > 0)
            {
                subscribedLast = nest.Plates[^1];
                subscribedLast.PartAdded += OnTailPartAdded;
                subscribedLast.PartRemoved += OnTailPartRemoved;
            }

            if (Count > 1)
            {
                subscribedSecondToLast = nest.Plates[^2];
                subscribedSecondToLast.PartAdded += OnTailPartAdded;
                subscribedSecondToLast.PartRemoved += OnTailPartRemoved;
            }
        }

        private void UnsubscribeFromTailPlates()
        {
            if (subscribedLast != null)
            {
                subscribedLast.PartAdded -= OnTailPartAdded;
                subscribedLast.PartRemoved -= OnTailPartRemoved;
                subscribedLast = null;
            }

            if (subscribedSecondToLast != null)
            {
                subscribedSecondToLast.PartAdded -= OnTailPartAdded;
                subscribedSecondToLast.PartRemoved -= OnTailPartRemoved;
                subscribedSecondToLast = null;
            }
        }

        private void OnTailPartAdded(object sender, ItemAddedEventArgs<Part> e)
        {
            if (!batching)
                EnsureSentinel();
        }

        private void OnTailPartRemoved(object sender, ItemRemovedEventArgs<Part> e)
        {
            if (!batching)
                EnsureSentinel();
        }

        private void OnPlateAdded(object sender, ItemAddedEventArgs<Plate> e)
        {
            if (!suppressNavigation && !batching)
                EnsureSentinel();

            PlateListChanged?.Invoke(this, EventArgs.Empty);

            if (!suppressNavigation)
            {
                CurrentIndex = Count - 1;
                FireCurrentPlateChanged();
            }
        }

        private void OnPlateRemoved(object sender, ItemRemovedEventArgs<Plate> e)
        {
            if (CurrentIndex >= Count && Count > 0)
                CurrentIndex = Count - 1;

            if (!suppressNavigation && !batching)
                EnsureSentinel();

            PlateListChanged?.Invoke(this, EventArgs.Empty);

            if (!suppressNavigation)
                FireCurrentPlateChanged();
        }

        // The current plate keeps its identity; only its index follows the new order.
        private void OnPlatesReordered(object sender, EventArgs e)
        {
            var current = reorderCurrent;
            if (current != null)
            {
                var index = nest.Plates.IndexOf(current);
                if (index >= 0)
                    CurrentIndex = index;
            }

            // An empty plate moved next to the sentinel doubles the empty tail; collapse it as
            // any other edit would, so the order saved and reloaded is the order shown.
            if (!batching)
                EnsureSentinel();
            else
                SubscribeToTailPlates();

            PlateListChanged?.Invoke(this, EventArgs.Empty);
            if (current != null && !nest.Plates.Contains(current))
                FireCurrentPlateChanged();
        }

        private void FireCurrentPlateChanged()
        {
            CurrentPlateChanged?.Invoke(
                this,
                new PlateChangedEventArgs(CurrentPlate, CurrentIndex)
            );
        }

        public void Dispose()
        {
            if (disposed)
                return;

            disposed = true;
            UnsubscribeFromTailPlates();
            nest.Plates.ItemAdded -= OnPlateAdded;
            nest.Plates.ItemRemoved -= OnPlateRemoved;
            nest.Plates.ItemsReordered -= OnPlatesReordered;
        }
    }
}
