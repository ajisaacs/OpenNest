using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Data;

namespace OpenNest.Desktop;

/// <summary>A drawing waiting in the label queue and how many of its parts to label.</summary>
public sealed record LibraryLabelQueueEntry(DrawingLibraryRecord Record, long Quantity);

/// <summary>
/// The Drawing Library's label queue: drawings gathered from any search or page, so their labels
/// print together in one run of label sheets. It lasts while the app runs (<see cref="Shared"/>)
/// and is not saved. See docs/part-labels.md (Library labels).
/// </summary>
public sealed class LibraryLabelQueue
{
    private readonly List<LibraryLabelQueueEntry> entries = new();

    /// <summary>The app's queue, kept across Drawing Library windows.</summary>
    public static LibraryLabelQueue Shared { get; } = new();

    /// <summary>Raised after any change.</summary>
    public event EventHandler Changed;

    /// <summary>The queued drawings in the order they were added.</summary>
    public IReadOnlyList<LibraryLabelQueueEntry> Entries
    {
        get
        {
            lock (entries)
                return entries.ToList();
        }
    }

    public int Count
    {
        get
        {
            lock (entries)
                return entries.Count;
        }
    }

    /// <summary>
    /// Adds drawings at <paramref name="quantity"/> each. A drawing already queued keeps its place
    /// and quantity but moves to the revision given. Returns how many were new.
    /// </summary>
    public int Add(IEnumerable<DrawingLibraryRecord> records, long quantity = 1)
    {
        ArgumentNullException.ThrowIfNull(records);
        if (quantity < 0)
            throw new ArgumentOutOfRangeException(nameof(quantity), "The quantity cannot be negative.");
        var added = 0;
        lock (entries)
        {
            foreach (var record in records.Where(record => record != null))
            {
                var at = entries.FindIndex(entry => entry.Record.Id == record.Id);
                if (at >= 0)
                {
                    entries[at] = entries[at] with { Record = record };
                    continue;
                }
                entries.Add(new LibraryLabelQueueEntry(record, quantity));
                added++;
            }
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return added;
    }

    /// <summary>Sets the quantities of queued drawings by id; drawings not queued are ignored.</summary>
    public void SetQuantities(IEnumerable<(Guid Id, long Quantity)> quantities)
    {
        ArgumentNullException.ThrowIfNull(quantities);
        lock (entries)
        {
            foreach (var (id, quantity) in quantities)
            {
                var at = entries.FindIndex(entry => entry.Record.Id == id);
                if (at >= 0)
                    entries[at] = entries[at] with { Quantity = System.Math.Max(0, quantity) };
            }
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Takes drawings out of the queue by id.</summary>
    public void Remove(IEnumerable<Guid> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var set = ids.ToHashSet();
        lock (entries)
            entries.RemoveAll(entry => set.Contains(entry.Record.Id));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Clear()
    {
        lock (entries)
            entries.Clear();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
