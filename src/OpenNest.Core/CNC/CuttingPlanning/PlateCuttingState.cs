using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Collections;
using OpenNest.CommonLines;
using OpenNest.CutOffs;
using OpenNest.Geometry;

namespace OpenNest.CNC.CuttingPlanning;

/// <summary>
/// Exact caller-thread record of everything a cutting proposal for one plate depends on:
/// part list instance and order, plate quantity/size/quadrant/settings, cutoff definitions, and
/// each part's complete cutting state with owned copies of its placed and drawing programs,
/// drawing cutoff classification, drawing pins and pins-off, display only, and exact settings content.
/// When labels are etched it also records what the label text and placement are made from:
/// each drawing's name, label box, bends and source offset, and the plate's grain.
/// A commit compares it with the live plate and refuses when anything differs.
/// </summary>
public sealed class PlateCuttingState
{
    private readonly ObservableList<Part> partList;
    private readonly PartRecord[] parts;
    private readonly int quantity;
    private readonly Size size;
    private readonly int quadrant;
    private readonly ObservableList<CutOff> cutOffList;
    private readonly CutOffRecord[] cutOffs;
    private readonly Dictionary<Drawing, DrawingRecord> drawings;
    private readonly Dictionary<CuttingParameters, string> settings;
    private readonly CuttingParameters plateSettings;
    private readonly ObservableList<CommonLineGroup> commonLineList;
    private readonly CommonLineRecord[] commonLines;
    private readonly bool cutCommonLinesTwice;
    private readonly bool labels;
    private readonly double grainAngle;

    private PlateCuttingState(Plate plate, PartRecord[] parts, CutOffRecord[] cutOffs,
        Dictionary<Drawing, DrawingRecord> drawings, Dictionary<CuttingParameters, string> settings, bool labels)
    {
        this.labels = labels;
        grainAngle = plate.GrainAngle;
        commonLineList = plate.CommonLines;
        commonLines = plate.CommonLines.Select(group => new CommonLineRecord(group, group.Kerf,
            group.Members.ToArray())).ToArray();
        cutCommonLinesTwice = plate.CutCommonLinesTwice;
        this.settings = settings;
        plateSettings = plate.CuttingParameters;
        Plate = plate;
        partList = plate.Parts;
        this.parts = parts;
        quantity = plate.Quantity;
        size = plate.Size;
        quadrant = plate.Quadrant;
        cutOffList = plate.CutOffs;
        this.cutOffs = cutOffs;
        this.drawings = drawings;
        Order = Array.AsReadOnly(parts.Select(p => p.Part).ToArray());
        CutOrder = Array.AsReadOnly(parts.Where(p => !p.DisplayOnly).Select(p => p.Part).ToArray());
        Held = Array.AsReadOnly(parts.Where(p => p.DisplayOnly).Select(p => p.Part).ToArray());
    }

    public Plate Plate { get; }

    /// <summary>Captured part order (reference identity).</summary>
    public IReadOnlyList<Part> Order { get; }

    /// <summary>Captured order of the parts the machine cuts (<see cref="Plate.CutParts"/>).</summary>
    public IReadOnlyList<Part> CutOrder { get; }

    /// <summary>
    /// The display-only parts in captured order: never planned, and kept after every cut part
    /// when a plan is applied.
    /// </summary>
    public IReadOnlyList<Part> Held { get; }

    /// <summary>
    /// Captures on the caller thread. Unsupported or malformed programs throw
    /// <see cref="ArgumentException"/> or <see cref="NotSupportedException"/>; so do part or
    /// plate settings that are not exact built-in settings types, whose state cannot be
    /// captured exactly. With <paramref name="labels"/> (the plan etches part labels) a later
    /// change to a drawing's name, label box, bends or source offset, or to the plate's grain,
    /// also makes the state stale, since the etched text and its placement come from them.
    /// </summary>
    public static PlateCuttingState Capture(Plate plate, CancellationToken token = default, bool labels = false)
    {
        ArgumentNullException.ThrowIfNull(plate);
        if (plate.Parts == null || plate.CutOffs == null)
            throw new ArgumentException("Plate part and cutoff lists are required.");
        var drawings = new Dictionary<Drawing, DrawingRecord>(ReferenceEqualityComparer.Instance);
        var settings = new Dictionary<CuttingParameters, string>(ReferenceEqualityComparer.Instance);
        Fingerprint(plate.CuttingParameters);
        var records = new List<PartRecord>(plate.Parts.Count);
        foreach (var part in plate.Parts)
        {
            token.ThrowIfCancellationRequested();
            if (part?.BaseDrawing == null || part.Program == null)
                throw new ArgumentException("Plate contains a missing part, drawing or program.");
            var drawing = part.BaseDrawing;
            if (!drawings.ContainsKey(drawing))
                drawings.Add(drawing, new(drawing.Program, drawing.Program == null ? null
                    : OwnedProgramCopy.Copy(drawing.Program, token), drawing.IsCutOff,
                    drawing.CutPins, StateFingerprint.Of(drawing.CutPins),
                    labels ? LabelInputs(drawing) : null));
            var state = part.CaptureCuttingState();
            Fingerprint(state.CuttingParameters);
            records.Add(new(part, state, OwnedProgramCopy.Copy(part.Program, token), BoxValues(state.BoundingBox),
                part.DrawingPinsOff, part.DisplayOnly));
        }
        var cutOffs = plate.CutOffs.Select(c => c == null
            ? throw new ArgumentException("Plate contains a missing cutoff definition.")
            : new CutOffRecord(c, c.Drawing, c.Axis, c.Position, c.StartLimit, c.EndLimit, c.Gaps,
                c.HeadLockOvercut, c.FarEdgeFirst, c.SafetyRaises)).ToArray();
        return new(plate, records.ToArray(), cutOffs, drawings, settings, labels);

        void Fingerprint(CuttingParameters parameters)
        {
            if (parameters != null && !settings.ContainsKey(parameters))
                settings.Add(parameters, StateFingerprint.Of(parameters));
        }
    }

    /// <summary>True when the live plate still has exactly the captured state.</summary>
    public bool IsCurrent(CancellationToken token = default) => Difference(token) == null;

    /// <summary>Null when current; otherwise the first observed difference.</summary>
    public string Difference(CancellationToken token = default)
    {
        var checkedSettings = new Dictionary<CuttingParameters, bool>(ReferenceEqualityComparer.Instance);
        var plate = Plate;
        if (!ReferenceEquals(plate.Parts, partList) || !ReferenceEquals(plate.CutOffs, cutOffList))
            return "The plate's part or cutoff list was replaced.";
        if (plate.Quantity != quantity || !Bits(plate.Size.Width, size.Width)
            || !Bits(plate.Size.Length, size.Length) || plate.Quadrant != quadrant)
            return "Plate quantity, size or quadrant changed.";
        if (!ReferenceEquals(plate.CuttingParameters, plateSettings) || !SameSettings(plateSettings))
            return "Plate cutting settings changed.";
        // The bend group letters of every etched label are read against the grain.
        if (labels && !Bits(plate.GrainAngle, grainAngle))
            return "Plate grain changed.";
        if (plate.Parts.Count != parts.Length)
            return "Parts were added or removed.";
        for (var i = 0; i < parts.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var record = parts[i];
            var part = plate.Parts[i];
            if (!ReferenceEquals(part, record.Part))
                return $"Part order changed at position {i + 1}.";
            var live = part.CaptureCuttingState();
            var was = record.State;
            if (!ReferenceEquals(live.Program, was.Program) || live.OwnsProgram != was.OwnsProgram
                || !ReferenceEquals(live.CuttingParameters, was.CuttingParameters)
                || !ReferenceEquals(live.BoundingBox, was.BoundingBox))
                return $"Part {i + 1} program, settings or bounds were replaced.";
            if (!Bits(live.Location.X, was.Location.X) || !Bits(live.Location.Y, was.Location.Y)
                || !Bits(live.PreLeadInRotation, was.PreLeadInRotation)
                || live.HasManualLeadIns != was.HasManualLeadIns || live.LeadInsLocked != was.LeadInsLocked)
                return $"Part {i + 1} pose, lead-in or lock state changed.";
            if (!BoxValues(live.BoundingBox).SequenceEqual(record.Bounds))
                return $"Part {i + 1} bounds changed.";
            if (!ProgramContent.Equal(part.Program, record.Program, token))
                return $"Part {i + 1} program was edited in place.";
            if (!SameSettings(live.CuttingParameters))
                return $"Part {i + 1} cutting settings were edited in place.";
            var drawing = drawings[part.BaseDrawing];
            if (!ReferenceEquals(part.BaseDrawing.Program, drawing.Program)
                || !ProgramContent.Equal(drawing.Program, drawing.Copy, token))
                return $"Part {i + 1} drawing program changed.";
            if (part.BaseDrawing.IsCutOff != drawing.IsCutOff)
                return $"Part {i + 1} cutoff classification changed.";
            // The drawing's pins decide how its pinned contours are cut, and pins-off whether
            // they apply to this placement: either change makes the proposal stale.
            if (part.DrawingPinsOff != record.DrawingPinsOff)
                return $"Part {i + 1} drawing pins were switched on or off.";
            if (part.DisplayOnly != record.DisplayOnly)
                return $"Part {i + 1} was made display only or cut again.";
            if (!ReferenceEquals(part.BaseDrawing.CutPins, drawing.Pins)
                || StateFingerprint.Of(drawing.Pins) != drawing.PinsFingerprint)
                return $"Part {i + 1} drawing pins changed.";
            if (labels && LabelInputs(part.BaseDrawing) != drawing.LabelInputs)
                return $"Part {i + 1} drawing name, label box or bends changed.";
        }
        if (plate.CutOffs.Count != cutOffs.Length)
            return "Cutoffs were added or removed.";
        for (var i = 0; i < cutOffs.Length; i++)
        {
            var record = cutOffs[i];
            var cutOff = plate.CutOffs[i];
            if (!ReferenceEquals(cutOff, record.CutOff) || !ReferenceEquals(cutOff.Drawing, record.Drawing)
                || cutOff.Axis != record.Axis || !Bits(cutOff.Position.X, record.Position.X)
                || !Bits(cutOff.Position.Y, record.Position.Y)
                || !Bits(cutOff.StartLimit, record.StartLimit) || !Bits(cutOff.EndLimit, record.EndLimit)
                // Gaps are replaced, never edited in place, so the reference decides.
                || !ReferenceEquals(cutOff.Gaps, record.Gaps)
                || !Bits(cutOff.HeadLockOvercut, record.HeadLockOvercut) || cutOff.FarEdgeFirst != record.FarEdgeFirst
                || !cutOff.SafetyRaises.SequenceEqual(record.SafetyRaises))
                return $"Cutoff {i + 1} definition changed.";
        }
        // Common lines decide which edges each member cuts, and whether they are cut once.
        if (!ReferenceEquals(plate.CommonLines, commonLineList) || plate.CutCommonLinesTwice != cutCommonLinesTwice
            || plate.CommonLines.Count != commonLines.Length)
            return "Common lines changed.";
        for (var i = 0; i < commonLines.Length; i++)
        {
            var record = commonLines[i];
            var group = plate.CommonLines[i];
            if (!ReferenceEquals(group, record.Group) || !Bits(group.Kerf, record.Kerf)
                || !group.Members.SequenceEqual(record.Members, ReferenceEqualityComparer.Instance))
                return $"Common line {i + 1} changed.";
        }
        // Part.Rotation derives from the manual flag, PreLeadInRotation and Program.Rotation,
        // all compared exactly above.
        return null;

        // References were compared already; this catches in-place edits of the same object.
        // Each distinct settings object is fingerprinted at most once per check. A nested
        // settings object replaced since capture by an unsupported type cannot equal the
        // captured built-in state: Stale, not an exception.
        bool SameSettings(CuttingParameters parameters)
        {
            if (parameters == null)
                return true;
            if (checkedSettings.TryGetValue(parameters, out var known))
                return known;
            bool current;
            try
            {
                current = settings.TryGetValue(parameters, out var captured)
                    && captured == StateFingerprint.Of(parameters);
            }
            catch (NotSupportedException)
            {
                current = false;
            }
            checkedSettings[parameters] = current;
            return current;
        }
    }

    private static long[] BoxValues(Box box) => box == null ? [] :
        [BitConverter.DoubleToInt64Bits(box.X), BitConverter.DoubleToInt64Bits(box.Y),
         BitConverter.DoubleToInt64Bits(box.Width), BitConverter.DoubleToInt64Bits(box.Length)];

    // Exact text of what a part label and its bend letters are made from (PartLabels.Strokes,
    // BendLabels.Spots): the name, the box, the bends and the source offset, doubles by bit pattern.
    private static string LabelInputs(Drawing drawing)
    {
        var text = new System.Text.StringBuilder();
        text.Append(drawing.Name?.Length ?? -1).Append(':').Append(drawing.Name).Append(';');
        var box = drawing.LabelBox;
        if (box == null)
            text.Append("nobox;");
        else
            Values(box.Center.X, box.Center.Y, box.Width, box.Height, box.Rotation);
        var offset = drawing.Source?.Offset ?? Vector.Zero;
        Values(offset.X, offset.Y);
        if (drawing.Bends == null)
            text.Append("nobends;");
        else
            foreach (var bend in drawing.Bends)
            {
                if (bend == null)
                    text.Append("null;");
                else
                    // The direction, angle and radius place the bend's own letter (BendLabels.Place).
                    Values(bend.StartPoint.X, bend.StartPoint.Y, bend.EndPoint.X, bend.EndPoint.Y,
                        (double)bend.Direction, bend.Angle ?? double.NaN, bend.Radius ?? double.NaN);
            }
        return text.ToString();

        void Values(params double[] values)
        {
            foreach (var value in values)
                text.Append(BitConverter.DoubleToInt64Bits(value).ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(',');
            text.Append(';');
        }
    }

    private static bool Bits(double a, double b) =>
        BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);

    private static bool Bits(double? a, double? b) => a.HasValue == b.HasValue
        && (!a.HasValue || Bits(a.Value, b.Value));

    private sealed record PartRecord(Part Part, PartCuttingState State, Program Program, long[] Bounds,
        bool DrawingPinsOff, bool DisplayOnly);

    private sealed record DrawingRecord(Program Program, Program Copy, bool IsCutOff,
        List<ContourCutPin> Pins, string PinsFingerprint, string LabelInputs);

    private sealed record CommonLineRecord(CommonLineGroup Group, double Kerf, Part[] Members);

    private sealed record CutOffRecord(CutOff CutOff, Drawing Drawing, CutOffAxis Axis, Vector Position,
        double? StartLimit, double? EndLimit, IReadOnlyList<CutOffGap> Gaps, double HeadLockOvercut,
        bool FarEdgeFirst, IReadOnlyList<bool> SafetyRaises);
}
