using System;
using OpenNest.CNC.CuttingStrategy;

namespace OpenNest.CNC.CuttingPlanning;

/// <summary>Copies only supported, exact setting types; never slices custom subclasses.</summary>
internal static class OwnedCuttingParameters
{
    internal static CuttingParameters Copy(CuttingParameters source)
    {
        Exact<CuttingParameters>(source);
        if (!double.IsFinite(source.LeadInAngleIncrement) || source.LeadInAngleIncrement <= 0
            || source.LeadInAngleIncrement > 360)
            throw new ArgumentException("Angle increment must be in (0, 360] degrees.");
        return new CuttingParameters
        {
            Id = source.Id,
            MachineName = source.MachineName,
            MaterialName = source.MaterialName,
            Grade = source.Grade,
            CutProcess = source.CutProcess,
            Thickness = Dimension(source.Thickness),
            Kerf = Dimension(source.Kerf),
            PartSpacing = Dimension(source.PartSpacing),
            PierceClearance = Dimension(source.PierceClearance),
            PierceDiameter = Dimension(source.PierceDiameter),
            ExternalLeadIn = CopyLeadIn(source.ExternalLeadIn),
            InternalLeadIn = CopyLeadIn(source.InternalLeadIn),
            ExternalLeadOut = CopyLeadOut(source.ExternalLeadOut),
            InternalLeadOut = CopyLeadOut(source.InternalLeadOut),
            RoundLeadInAngles = source.RoundLeadInAngles,
            LeadInAngleIncrement = source.LeadInAngleIncrement,
            TabConfig = source.TabConfig == null
                ? source.TabsEnabled ? throw new ArgumentException("Enabled tabs require a configuration.") : null
                : CopyTab(source.TabConfig),
            TabsEnabled = source.TabsEnabled,
            SupportTabs = source.SupportTabs,
            TabBySize = source.TabBySize,
            TabSizeMinWidth = Dimension(source.TabSizeMinWidth),
            TabSizeMaxWidth = Dimension(source.TabSizeMaxWidth),
            SliceTippingSlugs = source.SliceTippingSlugs,
            LabelMode = source.LabelMode,
            BendLabelHeight = Dimension(source.BendLabelHeight),
            EtchGrainMarks = source.EtchGrainMarks,
            HeatStartLimit = Dimension(source.HeatStartLimit),
            LongRapidRaiseDistance = Dimension(source.LongRapidRaiseDistance)
        };
    }

    internal static LeadIn CopyLeadIn(LeadIn source) => source switch
    {
        NoLeadIn n when n.GetType() == typeof(NoLeadIn) =>
            new NoLeadIn { FeedPercent = Feed(n.FeedPercent) },
        LineLeadIn n when n.GetType() == typeof(LineLeadIn) => new LineLeadIn
        {
            Length = Dimension(n.Length),
            ApproachAngle = Angle(n.ApproachAngle),
            FeedPercent = Feed(n.FeedPercent),
        },
        ArcLeadIn n when n.GetType() == typeof(ArcLeadIn) => new ArcLeadIn
        {
            Radius = Dimension(n.Radius),
            SweepAngle = Sweep(n.SweepAngle),
            FeedPercent = Feed(n.FeedPercent),
        },
        LineArcLeadIn n when n.GetType() == typeof(LineArcLeadIn) => new LineArcLeadIn
        {
            LineLength = Dimension(n.LineLength),
            ArcRadius = Dimension(n.ArcRadius),
            ApproachAngle = Angle(n.ApproachAngle),
            FeedPercent = Feed(n.FeedPercent)
        },
        LineLineLeadIn n when n.GetType() == typeof(LineLineLeadIn) => new LineLineLeadIn
        {
            Length1 = Dimension(n.Length1),
            Length2 = Dimension(n.Length2),
            ApproachAngle1 = Angle(n.ApproachAngle1),
            ApproachAngle2 = Angle(n.ApproachAngle2),
            FeedPercent = Feed(n.FeedPercent)
        },
        CleanHoleLeadIn n when n.GetType() == typeof(CleanHoleLeadIn) => new CleanHoleLeadIn
        {
            LineLength = Dimension(n.LineLength),
            ArcRadius = Dimension(n.ArcRadius),
            Kerf = Dimension(n.Kerf),
            FeedPercent = Feed(n.FeedPercent)
        },
        null => throw new ArgumentException("Missing lead-in settings."),
        _ => throw new NotSupportedException("Unsupported lead-in runtime type.")
    };

    internal static LeadOut CopyLeadOut(LeadOut source) => source switch
    {
        NoLeadOut n when n.GetType() == typeof(NoLeadOut) =>
            new NoLeadOut { FeedPercent = Feed(n.FeedPercent) },
        LineLeadOut n when n.GetType() == typeof(LineLeadOut) => new LineLeadOut
        {
            Length = Dimension(n.Length),
            ApproachAngle = Angle(n.ApproachAngle),
            FeedPercent = Feed(n.FeedPercent),
        },
        ArcLeadOut n when n.GetType() == typeof(ArcLeadOut) => new ArcLeadOut
        { Radius = Dimension(n.Radius), FeedPercent = Feed(n.FeedPercent) },
        null => throw new ArgumentException("Missing lead-out settings."),
        _ => throw new NotSupportedException("Unsupported lead-out runtime type.")
    };

    internal static Tab CopyTab(Tab source)
    {
        Tab copy = source switch
        {
            NormalTab n when n.GetType() == typeof(NormalTab) => new NormalTab
            {
                CutoutMinWidth = Dimension(n.CutoutMinWidth),
                CutoutMinHeight = Dimension(n.CutoutMinHeight),
                CutoutMaxWidth = Dimension(n.CutoutMaxWidth),
                CutoutMaxHeight = Dimension(n.CutoutMaxHeight)
            },
            BreakerTab n when n.GetType() == typeof(BreakerTab) => new BreakerTab
            {
                BreakerDepth = Dimension(n.BreakerDepth),
                BreakerLeadInLength = Dimension(n.BreakerLeadInLength),
                BreakerAngle = Angle(n.BreakerAngle)
            },
            MachineTab n when n.GetType() == typeof(MachineTab) => new MachineTab { MachineTabId = n.MachineTabId },
            _ => throw new NotSupportedException("Unsupported tab runtime type.")
        };
        copy.Size = Dimension(source.Size);
        copy.TabLeadIn = source.TabLeadIn == null ? null : CopyLeadIn(source.TabLeadIn);
        copy.TabLeadOut = source.TabLeadOut == null ? null : CopyLeadOut(source.TabLeadOut);
        return copy;
    }

    private static void Exact<T>(T value) where T : class
    {
        if (value == null)
            throw new ArgumentException("Missing cutting settings.");
        if (value.GetType() != typeof(T))
            throw new NotSupportedException("Unsupported settings runtime type.");
    }

    private static double Dimension(double value) => double.IsFinite(value) && value >= 0
        ? value : throw new ArgumentException("Dimensions must be finite and nonnegative.");

    // Approach angles are degrees, not lengths. Signed and periodic angles are valid.
    private static double Angle(double value) => double.IsFinite(value)
        ? value : throw new ArgumentException("Angles must be finite.");

    // A lead's feed percent: the one range check settings and posts share.
    private static double Feed(double value) => LeadFeed.IsValid(value)
        ? value : throw new ArgumentException("Lead feed must be 10-100 percent of the cut feed.");

    private static double Sweep(double value) => double.IsFinite(value) && value > 0 && value <= 180
        ? value : throw new ArgumentException("Arc sweep must be in (0, 180] degrees.");
}
