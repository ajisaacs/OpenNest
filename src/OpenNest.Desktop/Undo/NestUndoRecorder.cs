using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Data;
using OpenNest.IO;

namespace OpenNest.Undo
{
    /// <summary>
    /// Records a document's nest edits into its undo history and steps through it, for any
    /// desktop front end. Edits go through <see cref="BeginChange"/> or
    /// <see cref="RecordChange"/>; an edit made outside a scope is found by fingerprint before
    /// the next scope, Undo, Redo or save and committed as "Change". Undo and Redo read a
    /// whole-nest copy back and hand it to <see cref="SwapIn"/>, which the view sets to rebind
    /// everything that held the old nest.
    /// </summary>
    public sealed class NestUndoRecorder
    {
        /// <summary>The label of an edit no scope recorded, found by fingerprint.</summary>
        public const string UnrecordedChangeLabel = "Change";

        private readonly Document document;
        private ChangeScope openChange;
        private int recordedFingerprint;
        private (NestUndoState State, int Revision) postedUnedited;
        private int warnedFingerprint;

        public NestUndoRecorder(Document document)
        {
            ArgumentNullException.ThrowIfNull(document);
            this.document = document;
            document.History.Changed += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Raised after the history or the recorded state changed: a commit, an Undo or Redo,
        /// a save point or a restore. Unsaved-change marks and Edit menu labels follow it.
        /// </summary>
        public event EventHandler Changed;

        /// <summary>Raised after <see cref="RestoreNest"/> swapped a nest in.</summary>
        public event EventHandler Restored;

        /// <summary>
        /// Raised after an edit of a read-only nest (<see cref="IsReadOnly"/>) was rolled back;
        /// the argument is the edit's label. The view tells the user why nothing changed.
        /// </summary>
        public event EventHandler<string> EditRefused;

        public Document Document => document;

        public UndoHistory<NestUndoState> History => document.History;

        /// <summary>
        /// Puts a nest read back from the history in the document and rebinds the view to it.
        /// It must set <see cref="OpenNest.Document.Nest"/>; the default does only that. A view
        /// that cannot take the nest now throws and the live nest stays.
        /// </summary>
        public Action<Nest> SwapIn { get; set; }

        /// <summary>True while <see cref="RestoreNest"/> swaps a nest in.</summary>
        public bool IsRestoring { get; private set; }

        /// <summary>True while a change scope is open or a nest is being swapped in.</summary>
        public bool IsChangeInProgress => openChange != null || IsRestoring;

        /// <summary>
        /// True while the nest has been cut (<see cref="NestStatuses.IsReadOnly"/>): every edit
        /// is rolled back and Undo and Redo do nothing until its status changes.
        /// </summary>
        public bool IsReadOnly => NestStatuses.IsReadOnly(document.Nest.Status);

        /// <summary>
        /// Whether <see cref="Undo"/> would step back: there is a step, no edit is open and the
        /// nest is not read-only.
        /// </summary>
        public bool CanUndo => History.CanUndo && !IsChangeInProgress && !IsReadOnly;

        public bool CanRedo => History.CanRedo && !IsChangeInProgress && !IsReadOnly;

        /// <summary>"Undo Rotate", or "Undo" when there is nothing to undo.</summary>
        public string UndoText => UndoMenuText(History);

        /// <summary>"Redo Fill", or "Redo" when there is nothing to redo.</summary>
        public string RedoText => RedoMenuText(History);

        public static string UndoMenuText<TState>(UndoHistory<TState> history)
            where TState : class, IUndoState =>
            history?.UndoLabel is { } label ? $"Undo {label}" : "Undo";

        public static string RedoMenuText<TState>(UndoHistory<TState> history)
            where TState : class, IUndoState =>
            history?.RedoLabel is { } label ? $"Redo {label}" : "Redo";

        /// <summary>
        /// True when the nest differs from the state last saved (or opened): the history has
        /// moved off its save point (<see cref="MarkChangedOutsideHistory"/> included), or an
        /// edit no scope recorded is pending.
        /// </summary>
        public bool HasUnsavedChanges =>
            History.Current != null
            && (!History.IsAtSavePoint || NestFingerprint.Compute(document.Nest) != recordedFingerprint);

        /// <summary>
        /// Marks the nest unsaved after a change the file keeps but Undo does not step through,
        /// such as the post stamps a post leaves on its plates. No history entry is added: no
        /// state in the history is the saved one until the next save.
        /// </summary>
        public void MarkChangedOutsideHistory()
        {
            if (History.Current != null)
                History.MarkUnsaved();
        }

        /// <summary>
        /// Marks the nest unsaved after a post stamped its plates, remembering that nothing else
        /// changed when it was saved until then.
        /// </summary>
        public void MarkPosted()
        {
            if (!HasEditsBesidesPosts)
                postedUnedited = (History.Current, document.RemoteRevision);
            MarkChangedOutsideHistory();
        }

        /// <summary>
        /// <see cref="HasUnsavedChanges"/>, not counting the stamps posting leaves: posting a saved
        /// nest twice posts the same nest.
        /// </summary>
        public bool HasEditsBesidesPosts =>
            HasUnsavedChanges
            && (HasUnrecordedChange
                || !ReferenceEquals(postedUnedited.State, History.Current)
                || postedUnedited.Revision != document.RemoteRevision);

        /// <summary>True when the nest changed since the last recorded state without a scope.</summary>
        public bool HasUnrecordedChange =>
            History.Current != null && NestFingerprint.Compute(document.Nest) != recordedFingerprint;

        /// <summary>
        /// Starts the history over from the nest as it stands, as opening it does. The state is
        /// treated as saved.
        /// </summary>
        public void Reset()
        {
            History.Reset(new NestUndoState(NestSnapshot.Capture(document.Nest)));
            recordedFingerprint = NestFingerprint.Compute(document.Nest);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Opens a scope that records one undoable edit named <paramref name="label"/>. Mark it
        /// changed and complete it; a scope opened inside another merges into the outermost one.
        /// Repeated edits with an equal <paramref name="coalesceKey"/> within a second undo as one.
        /// On a read-only nest the scope is refused: whatever it changes is rolled back and
        /// <see cref="EditRefused"/> raised.
        /// </summary>
        public ChangeScope BeginChange(string label, object coalesceKey = null)
        {
            ArgumentException.ThrowIfNullOrEmpty(label);
            if (openChange != null)
                return ChangeScope.Nested(openChange);
            // Swapping a nest in rebinds the view; nothing it does is an edit.
            if (IsRestoring)
                return ChangeScope.Detached();

            RecordUnrecordedChange();
            openChange = IsReadOnly
                ? ChangeScope.Refused(label, EndChange)
                : ChangeScope.Root(label, coalesceKey, EndChange);
            return openChange;
        }

        /// <summary>Runs <paramref name="edit"/>, which changes the nest, as one undoable step.</summary>
        public void RecordChange(string label, Action edit)
        {
            ArgumentNullException.ThrowIfNull(edit);
            using var change = BeginChange(label);
            change.MarkChanged();
            edit();
            change.Complete();
        }

        /// <summary>
        /// Steps back one edit; does nothing while an edit or restore is in progress or the nest
        /// is read-only.
        /// </summary>
        public void Undo()
        {
            if (IsChangeInProgress || IsReadOnly)
                return;
            RecordUnrecordedChange();
            if (History.CanUndo)
                Restore(History.Undo(), History.Redo);
        }

        /// <summary>
        /// Repeats the next undone edit; does nothing while an edit or restore is in progress or
        /// the nest is read-only.
        /// </summary>
        public void Redo()
        {
            if (IsChangeInProgress || IsReadOnly)
                return;
            // An edit made since the undo drops what could be redone.
            RecordUnrecordedChange();
            if (History.CanRedo)
                Restore(History.Redo(), History.Undo);
        }

        /// <summary>
        /// Marks the nest as it stands saved, committing any edit no scope recorded first so
        /// the save point covers it.
        /// </summary>
        public void MarkSaved()
        {
            RecordUnrecordedChange();
            if (History.Current != null)
                History.MarkSaved();
        }

        /// <summary>
        /// Commits an edit no scope recorded as its own entry, so a rollback, Undo or Redo
        /// does not silently discard it, and a save marks it saved. On a read-only nest the edit
        /// is rolled back instead and <see cref="EditRefused"/> raised. Detected by fingerprint,
        /// so best effort.
        /// </summary>
        public void RecordUnrecordedChange()
        {
            if (!HasUnrecordedChange)
                return;
            if (!IsReadOnly)
            {
                Commit(UnrecordedChangeLabel, null);
                return;
            }
            // A read-only nest keeps nothing, recorded or not.
            RestoreNest(History.Current.Snapshot.Restore(document.Nest));
            EditRefused?.Invoke(this, UnrecordedChangeLabel);
        }

        /// <summary>
        /// True the first time an unrecorded edit is seen, for a debug warning that an entry
        /// point forgot its scope; false while a scope is open or for the edit already reported.
        /// </summary>
        public bool TakeUnrecordedChangeWarning()
        {
            if (IsChangeInProgress || History.Current == null)
                return false;
            var fingerprint = NestFingerprint.Compute(document.Nest);
            if (fingerprint == recordedFingerprint || fingerprint == warnedFingerprint)
                return false;
            warnedFingerprint = fingerprint;
            return true;
        }

        /// <summary>
        /// Replaces the document's nest with <paramref name="restored"/>, a copy read back from
        /// the history, through <see cref="SwapIn"/>. The nest's identity (name, status, author,
        /// creation date) is carried over from the live nest; nothing it does is recorded.
        /// </summary>
        public void RestoreNest(Nest restored)
        {
            ArgumentNullException.ThrowIfNull(restored);
            var live = document.Nest;
            restored.Name = live.Name;
            restored.Status = live.Status;
            restored.MadeBy = live.MadeBy;
            restored.DateCreated = live.DateCreated;
            CarryPostedLayouts(live, restored);

            IsRestoring = true;
            try
            {
                if (SwapIn != null)
                    SwapIn(restored);
                else
                    document.Nest = restored;
            }
            finally
            {
                IsRestoring = false;
            }

            recordedFingerprint = NestFingerprint.Compute(document.Nest);
            Changed?.Invoke(this, EventArgs.Empty);
            Restored?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Reads <paramref name="state"/> back and swaps it in; when the copy cannot be read the
        /// live nest is untouched, so <paramref name="moveBack"/> points the history back at it.
        /// </summary>
        private void Restore(NestUndoState state, Func<NestUndoState> moveBack)
        {
            Nest restored;
            try
            {
                restored = state.Snapshot.Restore(document.Nest);
            }
            catch
            {
                moveBack();
                throw;
            }
            RestoreNest(restored);
        }

        private void EndChange(ChangeScope scope)
        {
            openChange = null;
            if (!scope.IsChanged)
                return;
            if (scope.Succeeded && !scope.IsRefused)
                Commit(scope.Label, scope.CoalesceKey);
            else
                RestoreNest(History.Current.Snapshot.Restore(document.Nest));
            if (scope.IsRefused)
                EditRefused?.Invoke(this, scope.Label);
        }

        private void Commit(string label, object coalesceKey)
        {
            History.Commit(label, new NestUndoState(NestSnapshot.Capture(document.Nest)), coalesceKey);
            recordedFingerprint = NestFingerprint.Compute(document.Nest);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Posting is not undoable, so a restore keeps what the live nest knows about it: each
        /// restored plate takes the stamp of the live plate in its place (a stamp counts only while
        /// its layout matches, so a different layout reads as changed since posting), and a plate
        /// whose layout the live nest posted elsewhere, after a plate move, counts as posted. A stamp
        /// names no drawing, so it never passes between plates holding different revisions of a library
        /// drawing (Update Drawings): undoing the update brings back the stamp it superseded, and
        /// otherwise the restored plate keeps its own.
        /// </summary>
        internal static void CarryPostedLayouts(Nest live, Nest restored)
        {
            var posted = live.Plates.Where(plate => plate.IsPosted).ToList();
            for (var i = 0; i < restored.Plates.Count; i++)
            {
                var plate = restored.Plates[i];
                if (i < live.Plates.Count && live.Plates[i].PostedLayout is { } stamp)
                {
                    if (!HoldsOtherRevisions(live.Plates[i], plate))
                        plate.PostedLayout = stamp;
                    else if (CNC.CuttingPlanning.CuttingPlanStamp.IsSuperseded(stamp)
                        && !CNC.CuttingPlanning.CuttingPlanStamp.IsSuperseded(plate.PostedLayout))
                        plate.PostedLayout = CNC.CuttingPlanning.CuttingPlanStamp.BeforeSuperseded(stamp);
                }
                if (plate.IsPosted || posted.Count == 0)
                    continue;
                var layout = CNC.CuttingPlanning.CuttingPlanStamp.PostedFingerprintOf(plate);
                if (posted.Any(other => string.Equals(other.PostedLayout, layout, StringComparison.Ordinal)
                    && !HoldsOtherRevisions(other, plate)))
                    plate.PostedLayout = layout;
            }
        }

        /// <summary>True when the plates hold parts of one library drawing at different revisions.</summary>
        private static bool HoldsOtherRevisions(Plate a, Plate b)
        {
            var revisions = Links(a).ToLookup(link => (link.ServerKey, link.Id), link => link.Revision);
            return Links(b).Any(link => revisions[(link.ServerKey, link.Id)].Any(revision => revision != link.Revision));

            static IEnumerable<DrawingLibraryLink> Links(Plate plate) =>
                plate.Parts.Select(part => part?.BaseDrawing?.Library).Where(link => link != null).Distinct();
        }
    }
}
