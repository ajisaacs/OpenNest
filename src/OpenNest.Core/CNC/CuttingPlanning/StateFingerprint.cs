using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using OpenNest.CNC.CuttingStrategy;

namespace OpenNest.CNC.CuttingPlanning;

/// <summary>
/// Exact text record of cutting settings for detecting in-place edits after capture. It is a
/// freshness fingerprint, not a serializer.
/// Only the exact built-in settings types are supported — the same set
/// <see cref="OwnedCuttingParameters"/> copies: <see cref="CuttingParameters"/> and the built-in
/// lead-in, lead-out and tab types. Every member is written explicitly by type, so nothing is
/// discovered reflectively and no code of another type ever runs: each object's runtime type
/// is checked before any of its members is read, and any other runtime type (a subclass
/// included) throws <see cref="NotSupportedException"/>. Doubles are written by bit pattern
/// and every number is formatted invariantly, so the text is exact and culture-free.
/// </summary>
internal static class StateFingerprint
{
    /// <summary>Fingerprint of <paramref name="settings"/>; null renders as a marker.</summary>
    /// <exception cref="NotSupportedException">A settings object is not an exact built-in type.</exception>
    internal static string Of(CuttingParameters settings)
    {
        var writer = new Writer();
        writer.Settings(settings);
        return writer.ToString();
    }

    /// <summary>
    /// Fingerprint of a drawing's cut pins in order: each pin's point, lead-in, lead-out and
    /// tab. A null list and an empty list differ.
    /// </summary>
    internal static string Of(IReadOnlyList<ContourCutPin> pins)
    {
        var writer = new Writer();
        writer.Pins(pins);
        return writer.ToString();
    }

    private sealed class Writer
    {
        private readonly StringBuilder text = new();

        public override string ToString() => text.ToString();

        internal void Pins(IReadOnlyList<ContourCutPin> pins)
        {
            if (pins == null)
            {
                text.Append("null;");
                return;
            }
            text.Append("Pins{");
            foreach (var pin in pins)
            {
                if (!Begin(pin, typeof(ContourCutPin)))
                    continue;
                Number(pin.Point.X);
                Number(pin.Point.Y);
                Lead(pin.LeadIn);
                Out(pin.LeadOut);
                TabSettings(pin.Tab);
                text.Append('}');
            }
            text.Append('}');
        }

        internal void Settings(CuttingParameters p)
        {
            if (!Begin(p, typeof(CuttingParameters)))
                return;
            Int(p.Id);
            Text(p.MachineName);
            Text(p.MaterialName);
            Text(p.Grade);
            Number(p.Thickness);
            Number(p.Kerf);
            Number(p.PartSpacing);
            Lead(p.ExternalLeadIn);
            Out(p.ExternalLeadOut);
            Lead(p.InternalLeadIn);
            Out(p.InternalLeadOut);
            Number(p.PierceClearance);
            Number(p.PierceDiameter);
            Flag(p.RoundLeadInAngles);
            Number(p.LeadInAngleIncrement);
            TabSettings(p.TabConfig);
            Flag(p.TabsEnabled);
            Flag(p.SupportTabs);
            Flag(p.TabBySize);
            Number(p.TabSizeMinWidth);
            Number(p.TabSizeMaxWidth);
            // Only when on, so fingerprints taken before the setting existed still match.
            if (p.SliceTippingSlugs)
                text.Append("slugSlices;");
            // "partLabels;" is what the old on/off option wrote for the full label, so those
            // fingerprints still match.
            if (p.LabelMode == PartLabelMode.PartNumberAndBendGroups)
                text.Append("partLabels;");
            else if (p.LabelMode == PartLabelMode.PartNumber)
                text.Append("partLabelNumber;");
            // Only when set, so fingerprints taken before the setting existed still match.
            if (p.BendLabelHeight != 0)
            {
                text.Append("bendLabelHeight;");
                Number(p.BendLabelHeight);
            }
            // Only when on, so fingerprints taken before the setting existed still match.
            if (p.EtchGrainMarks)
                text.Append("grainMarks;");
            // Only when set, so fingerprints taken before the setting existed still match.
            if (p.HeatStartLimit != 0)
            {
                text.Append("heatStartLimit;");
                Number(p.HeatStartLimit);
            }
            // Only when set, so fingerprints taken before it existed still match.
            if (p.CutProcess != null)
            {
                text.Append("cutProcess;");
                Text(p.CutProcess);
            }
            // Only when set: plans made with it off, as all were before it existed, still match.
            if (p.LongRapidRaiseDistance != 0)
            {
                text.Append("longRapidRaise;");
                Number(p.LongRapidRaiseDistance);
            }
            text.Append('}');
        }

        private void Lead(LeadIn lead)
        {
            if (lead == null)
            {
                text.Append("null;");
                return;
            }
            switch (lead)
            {
                case NoLeadIn when Begin(lead, typeof(NoLeadIn)):
                    break;
                case LineLeadIn l when Begin(lead, typeof(LineLeadIn)):
                    Number(l.Length);
                    Number(l.ApproachAngle);
                    break;
                case ArcLeadIn l when Begin(lead, typeof(ArcLeadIn)):
                    Number(l.Radius);
                    Number(l.SweepAngle);
                    break;
                case LineArcLeadIn l when Begin(lead, typeof(LineArcLeadIn)):
                    Number(l.LineLength);
                    Number(l.ApproachAngle);
                    Number(l.ArcRadius);
                    break;
                case LineLineLeadIn l when Begin(lead, typeof(LineLineLeadIn)):
                    Number(l.Length1);
                    Number(l.ApproachAngle1);
                    Number(l.Length2);
                    Number(l.ApproachAngle2);
                    break;
                case CleanHoleLeadIn l when Begin(lead, typeof(CleanHoleLeadIn)):
                    Number(l.LineLength);
                    Number(l.ArcRadius);
                    Number(l.Kerf);
                    break;
                default:
                    throw Unsupported(lead);
            }
            Feed(lead.FeedPercent);
            text.Append('}');
        }

        private void Out(LeadOut lead)
        {
            if (lead == null)
            {
                text.Append("null;");
                return;
            }
            switch (lead)
            {
                case NoLeadOut when Begin(lead, typeof(NoLeadOut)):
                    break;
                case LineLeadOut l when Begin(lead, typeof(LineLeadOut)):
                    Number(l.Length);
                    Number(l.ApproachAngle);
                    break;
                case ArcLeadOut l when Begin(lead, typeof(ArcLeadOut)):
                    Number(l.Radius);
                    break;
                default:
                    throw Unsupported(lead);
            }
            Feed(lead.FeedPercent);
            text.Append('}');
        }

        // Only when not 100, so fingerprints taken before leads had a feed still match.
        private void Feed(double percent)
        {
            if (percent == LeadFeed.Full)
                return;
            text.Append("feed;");
            Number(percent);
        }

        private void TabSettings(Tab tab)
        {
            if (tab == null)
            {
                text.Append("null;");
                return;
            }
            switch (tab)
            {
                case NormalTab t when Begin(tab, typeof(NormalTab)):
                    Number(t.CutoutMinWidth);
                    Number(t.CutoutMinHeight);
                    Number(t.CutoutMaxWidth);
                    Number(t.CutoutMaxHeight);
                    break;
                case BreakerTab t when Begin(tab, typeof(BreakerTab)):
                    Number(t.BreakerDepth);
                    Number(t.BreakerLeadInLength);
                    Number(t.BreakerAngle);
                    break;
                case MachineTab t when Begin(tab, typeof(MachineTab)):
                    Int(t.MachineTabId);
                    break;
                default:
                    throw Unsupported(tab);
            }
            Number(tab.Size);
            Lead(tab.TabLeadIn);
            Out(tab.TabLeadOut);
            text.Append('}');
        }

        // Writes the exact type tag and returns true; null writes a marker and returns false.
        // A runtime type other than the expected exact type throws before any member is read.
        private bool Begin(object value, Type exact)
        {
            if (value == null)
            {
                text.Append("null;");
                return false;
            }
            if (value.GetType() != exact)
                throw Unsupported(value);
            text.Append(exact.Name).Append('{');
            return true;
        }

        private void Number(double value) =>
            text.Append(BitConverter.DoubleToInt64Bits(value).ToString(CultureInfo.InvariantCulture)).Append(';');

        private void Int(int value) => text.Append(value.ToString(CultureInfo.InvariantCulture)).Append(';');

        private void Flag(bool value) => text.Append(value ? "1;" : "0;");

        // Length-prefixed so a delimiter inside the text cannot shift fields; null differs from "".
        private void Text(string value)
        {
            if (value == null)
                text.Append("~;");
            else
                text.Append(value.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(value).Append(';');
        }
    }

    private static NotSupportedException Unsupported(object value) =>
        new($"Cutting settings of type {value.GetType().FullName} cannot be captured exactly; " +
            "only the built-in settings types are supported.");
}
