using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using OpenNest.CNC.CuttingStrategy;
using static OpenNest.IO.CuttingParametersDto;

namespace OpenNest.IO;

public static class CuttingParametersSerializer
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>Writes desktop settings, retaining the legacy null-tab width fallback.</summary>
    public static string Serialize(CuttingParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var dto = ToDto(parameters);
        if (parameters.TabConfig == null)
            dto.TabConfig = null;
        return JsonSerializer.Serialize(dto, JsonOptions);
    }

    /// <summary>
    /// The plates' saved settings when every plate carries the same ones (compared as serialized
    /// settings); otherwise null.
    /// </summary>
    /// <exception cref="ArgumentException">No plates.</exception>
    public static CuttingParameters SharedBy(IReadOnlyList<Plate> plates)
    {
        ArgumentNullException.ThrowIfNull(plates);
        if (plates.Count == 0)
            throw new ArgumentException("At least one plate is needed.", nameof(plates));
        var first = plates[0].CuttingParameters;
        if (first == null)
            return null;
        var json = Serialize(first);
        return plates.All(p => p.CuttingParameters != null && Serialize(p.CuttingParameters) == json) ? first : null;
    }

    /// <summary>Reads desktop settings with their historical defaults and angle fallback.</summary>
    public static CuttingParameters Deserialize(string json)
    {
        var dto = JsonSerializer.Deserialize<CuttingParametersDto>(json, JsonOptions);
        var parameters = FromDto(dto) ?? new CuttingParameters();
        if (parameters.LeadInAngleIncrement <= 0)
            parameters.LeadInAngleIncrement = 5.0;
        return parameters;
    }

    /// <summary>
    /// Reads settings a caller supplied explicitly (a file or tool argument). A JSON null is
    /// refused rather than read as the defaults, so missing settings are never invented.
    /// </summary>
    public static CuttingParameters DeserializeExplicit(string json)
    {
        if (JsonSerializer.Deserialize<CuttingParametersDto>(json, JsonOptions) == null)
            throw new JsonException("Cutting settings must be a JSON object.");
        return Deserialize(json);
    }

    /// <summary>Captures an owned snapshot. Null stays null for absent plate parameters.</summary>
    public static CuttingParametersDto ToDto(CuttingParameters parameters)
    {
        if (parameters == null)
            return null;

        return new CuttingParametersDto
        {
            Id = parameters.Id,
            MachineName = parameters.MachineName,
            MaterialName = parameters.MaterialName,
            Grade = parameters.Grade,
            CutProcess = parameters.CutProcess,
            Thickness = parameters.Thickness,
            Kerf = parameters.Kerf,
            PartSpacing = parameters.PartSpacing,
            ExternalLeadIn = ToLeadInDto(parameters.ExternalLeadIn),
            ExternalLeadOut = ToLeadOutDto(parameters.ExternalLeadOut),
            InternalLeadIn = ToLeadInDto(parameters.InternalLeadIn),
            InternalLeadOut = ToLeadOutDto(parameters.InternalLeadOut),
            TabsEnabled = parameters.TabsEnabled,
            TabWidth = parameters.TabConfig?.Size ?? 0.25,
            TabConfig = ToTabDto(parameters.TabConfig),
            PierceClearance = parameters.PierceClearance,
            PierceDiameter = parameters.PierceDiameter,
            RoundLeadInAngles = parameters.RoundLeadInAngles,
            LeadInAngleIncrement = parameters.LeadInAngleIncrement,
            SupportTabs = parameters.SupportTabs,
            TabBySize = parameters.TabBySize,
            NoBedTabMinWidth = parameters.TabSizeMinWidth,
            NoBedTabMaxWidth = parameters.TabSizeMaxWidth,
            SliceTippingSlugs = parameters.SliceTippingSlugs,
            LabelMode = parameters.LabelMode,
            BendLabelHeight = parameters.BendLabelHeight,
            EtchGrainMarks = parameters.EtchGrainMarks,
            HeatStartLimit = parameters.HeatStartLimit,
            LongRapidRaiseDistance = parameters.LongRapidRaiseDistance,
        };
    }

    /// <summary>Restores an owned snapshot without the desktop settings' value normalization.</summary>
    public static CuttingParameters FromDto(CuttingParametersDto dto)
    {
        if (dto == null)
            return null;

        return new CuttingParameters
        {
            Id = dto.Id,
            MachineName = dto.MachineName,
            MaterialName = dto.MaterialName,
            Grade = dto.Grade,
            CutProcess = dto.CutProcess,
            Thickness = dto.Thickness,
            Kerf = dto.Kerf,
            PartSpacing = dto.PartSpacing,
            ExternalLeadIn = FromLeadInDto(dto.ExternalLeadIn),
            ExternalLeadOut = FromLeadOutDto(dto.ExternalLeadOut),
            InternalLeadIn = FromLeadInDto(dto.InternalLeadIn),
            InternalLeadOut = FromLeadOutDto(dto.InternalLeadOut),
            TabsEnabled = dto.TabsEnabled,
            TabConfig = dto.TabConfig == null
                ? new NormalTab { Size = dto.TabWidth }
                : FromTabDto(dto.TabConfig),
            PierceClearance = dto.PierceClearance,
            PierceDiameter = dto.PierceDiameter,
            RoundLeadInAngles = dto.RoundLeadInAngles,
            LeadInAngleIncrement = dto.LeadInAngleIncrement,
            SupportTabs = dto.SupportTabs,
            TabBySize = dto.TabBySize,
            TabSizeMinWidth = dto.NoBedTabMinWidth,
            TabSizeMaxWidth = dto.NoBedTabMaxWidth,
            SliceTippingSlugs = dto.SliceTippingSlugs,
            LabelMode = dto.ResolvedLabelMode,
            BendLabelHeight = double.IsFinite(dto.BendLabelHeight) && dto.BendLabelHeight > 0 ? dto.BendLabelHeight : 0,
            EtchGrainMarks = dto.EtchGrainMarks,
            HeatStartLimit = double.IsFinite(dto.HeatStartLimit) && dto.HeatStartLimit > 0 ? dto.HeatStartLimit : 0,
            LongRapidRaiseDistance = dto.LongRapidRaiseDistance is { } distance
                ? double.IsFinite(distance) && distance > 0 ? distance : 0
                : CuttingParameters.DefaultLongRapidRaiseDistance,
        };
    }

    internal static LeadInDto ToLeadInDto(LeadIn leadIn)
    {
        var dto = ToLeadInShape(leadIn);
        dto.FeedPercent = SavedFeed(leadIn?.FeedPercent);
        return dto;
    }

    internal static LeadIn FromLeadInDto(LeadInDto dto)
    {
        var leadIn = FromLeadInShape(dto);
        leadIn.FeedPercent = ReadFeed(dto?.FeedPercent);
        return leadIn;
    }

    internal static LeadOutDto ToLeadOutDto(LeadOut leadOut)
    {
        var dto = ToLeadOutShape(leadOut);
        dto.FeedPercent = SavedFeed(leadOut?.FeedPercent);
        return dto;
    }

    internal static LeadOut FromLeadOutDto(LeadOutDto dto)
    {
        var leadOut = FromLeadOutShape(dto);
        leadOut.FeedPercent = ReadFeed(dto?.FeedPercent);
        return leadOut;
    }

    // Full feed is written as absent, so settings without a slowed lead are unchanged.
    private static double? SavedFeed(double? percent) =>
        percent is { } p && p != LeadFeed.Full ? p : null;

    // Absent, unreadable or out-of-range percentages read as full feed.
    private static double ReadFeed(double? percent) =>
        percent is { } p && LeadFeed.IsValid(p) ? p : LeadFeed.Full;

    private static LeadInDto ToLeadInShape(LeadIn leadIn) => leadIn switch
    {
        LineLeadIn line => new LeadInDto
        {
            Type = "Line",
            Length = line.Length,
            ApproachAngle = line.ApproachAngle,
        },
        ArcLeadIn arc => new LeadInDto { Type = "Arc", Radius = arc.Radius, SweepAngle = arc.SweepAngle },
        LineArcLeadIn lineArc => new LeadInDto
        {
            Type = "LineArc",
            LineLength = lineArc.LineLength,
            ArcRadius = lineArc.ArcRadius,
            ApproachAngle = lineArc.ApproachAngle,
        },
        CleanHoleLeadIn cleanHole => new LeadInDto
        {
            Type = "CleanHole",
            LineLength = cleanHole.LineLength,
            ArcRadius = cleanHole.ArcRadius,
            Kerf = cleanHole.Kerf,
        },
        LineLineLeadIn lineLine => new LeadInDto
        {
            Type = "LineLine",
            Length1 = lineLine.Length1,
            Angle1 = lineLine.ApproachAngle1,
            Length2 = lineLine.Length2,
            Angle2 = lineLine.ApproachAngle2,
        },
        _ => new LeadInDto { Type = "None" },
    };

    private static LeadIn FromLeadInShape(LeadInDto dto) => dto?.Type switch
    {
        "Line" => new LineLeadIn { Length = dto.Length, ApproachAngle = dto.ApproachAngle },
        "Arc" => new ArcLeadIn { Radius = dto.Radius, SweepAngle = dto.SweepAngle },
        "LineArc" => new LineArcLeadIn
        {
            LineLength = dto.LineLength,
            ArcRadius = dto.ArcRadius,
            ApproachAngle = dto.ApproachAngle,
        },
        "CleanHole" => new CleanHoleLeadIn
        {
            LineLength = dto.LineLength,
            ArcRadius = dto.ArcRadius,
            Kerf = dto.Kerf,
        },
        "LineLine" => new LineLineLeadIn
        {
            Length1 = dto.Length1,
            ApproachAngle1 = dto.Angle1,
            Length2 = dto.Length2,
            ApproachAngle2 = dto.Angle2,
        },
        _ => new NoLeadIn(),
    };

    private static LeadOutDto ToLeadOutShape(LeadOut leadOut) => leadOut switch
    {
        LineLeadOut line => new LeadOutDto
        {
            Type = "Line",
            Length = line.Length,
            ApproachAngle = line.ApproachAngle,
        },
        ArcLeadOut arc => new LeadOutDto { Type = "Arc", Radius = arc.Radius },
        _ => new LeadOutDto { Type = "None" },
    };

    private static LeadOut FromLeadOutShape(LeadOutDto dto) => dto?.Type switch
    {
        "Line" => new LineLeadOut { Length = dto.Length, ApproachAngle = dto.ApproachAngle },
        "Arc" => new ArcLeadOut { Radius = dto.Radius },
        _ => new NoLeadOut(),
    };

    internal static TabDto ToTabDto(Tab tab)
    {
        var dto = tab switch
        {
            NormalTab normal => new TabDto
            {
                Type = "Normal",
                CutoutMinWidth = normal.CutoutMinWidth,
                CutoutMinHeight = normal.CutoutMinHeight,
                CutoutMaxWidth = normal.CutoutMaxWidth,
                CutoutMaxHeight = normal.CutoutMaxHeight,
            },
            MachineTab machine => new TabDto { Type = "Machine", MachineTabId = machine.MachineTabId },
            BreakerTab breaker => new TabDto
            {
                Type = "Breaker",
                BreakerDepth = breaker.BreakerDepth,
                BreakerLeadInLength = breaker.BreakerLeadInLength,
                BreakerAngle = breaker.BreakerAngle,
            },
            _ => new TabDto { Type = "None" },
        };
        if (tab != null)
        {
            dto.Size = tab.Size;
            dto.TabLeadIn = tab.TabLeadIn == null ? null : ToLeadInDto(tab.TabLeadIn);
            dto.TabLeadOut = tab.TabLeadOut == null ? null : ToLeadOutDto(tab.TabLeadOut);
        }
        return dto;
    }

    internal static Tab FromTabDto(TabDto dto)
    {
        var tab = dto.Type switch
        {
            "Normal" => (Tab)new NormalTab
            {
                CutoutMinWidth = dto.CutoutMinWidth,
                CutoutMinHeight = dto.CutoutMinHeight,
                CutoutMaxWidth = dto.CutoutMaxWidth,
                CutoutMaxHeight = dto.CutoutMaxHeight,
            },
            "Machine" => new MachineTab { MachineTabId = dto.MachineTabId },
            "Breaker" => new BreakerTab
            {
                BreakerDepth = dto.BreakerDepth,
                BreakerLeadInLength = dto.BreakerLeadInLength,
                BreakerAngle = dto.BreakerAngle,
            },
            _ => null,
        };
        if (tab != null)
        {
            tab.Size = dto.Size;
            tab.TabLeadIn = dto.TabLeadIn == null ? null : FromLeadInDto(dto.TabLeadIn);
            tab.TabLeadOut = dto.TabLeadOut == null ? null : FromLeadOutDto(dto.TabLeadOut);
        }
        return tab;
    }

}
