using System.ComponentModel;

namespace OpenNest.Mcp;

/// <summary>
/// A session drawing and how many of it, for <c>pack_plate</c>, <c>autonest_plate</c> and
/// <c>autonest_job</c>. The first two place that many in the call; <c>autonest_job</c> reads it as
/// the total wanted in the whole session.
/// </summary>
public sealed class SessionDrawingInput
{
    [Description("Exact name of a drawing in the session")]
    public string Drawing { get; set; }

    [Description("How many (default 1). pack_plate and autonest_plate: how many to place in this call. "
        + "autonest_job: the total wanted in the whole session, from which copies already nested are subtracted.")]
    public int Quantity { get; set; } = 1;
}
