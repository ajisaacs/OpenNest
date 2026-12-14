using System;

namespace OpenNest;

public class CutParameters
{
    public double Feedrate { get; set; }
    public double RapidTravelRate { get; set; }
    public TimeSpan PierceTime { get; set; }

    /// <summary>
    /// What one head raise adds to the rapid it is made for, the raise and the lowering together;
    /// null is not set. Estimates then add nothing, and a heat-aware part order takes its own stand-in.
    /// Applied, like <see cref="Motion"/>, by <see cref="CNC.CutSimulation"/> and the plate/nest overloads of
    /// <see cref="Timing.CalculateTime(Plate, CutParameters)"/>.
    /// </summary>
    public TimeSpan? HeadRaiseTime { get; set; }

    public double LeadInLength { get; set; }
    public string PostProcessor { get; set; }
    public Units Units { get; set; }

    /// <summary>
    /// Acceleration limits; null estimates every move at full speed. Applied by
    /// <see cref="CNC.CutSimulation"/> and the plate/nest overloads of <see cref="Timing.CalculateTime(Plate, CutParameters)"/>.
    /// </summary>
    public MotionProfile Motion { get; set; }

    /// <summary>Feed for interior contours (holes); null or zero uses <see cref="Feedrate"/>.</summary>
    public double? HoleFeedrate { get; set; }

    /// <summary>
    /// Feed for scribe/etch moves; null or zero uses <see cref="Feedrate"/>. Same units as
    /// <see cref="Feedrate"/>: inches per minute or millimeters per second.
    /// </summary>
    public double? EtchFeedrate { get; set; }

    /// <summary>Leave out contours that only scribe/etch, as the CI Fiber post does by default.</summary>
    public bool SkipScribe { get; set; }

    public static CutParameters Default =>
        new()
        {
            Feedrate = 100,
            RapidTravelRate = 300,
            PierceTime = TimeSpan.FromSeconds(0.5),
            Units = OpenNest.Units.Inches,
        };
}
