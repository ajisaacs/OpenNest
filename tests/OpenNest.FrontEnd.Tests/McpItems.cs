using OpenNest.Mcp;

namespace OpenNest.FrontEnd.Tests;

/// <summary>The <c>items</c> argument of pack_plate, autonest_plate and autonest_job.</summary>
internal static class McpItems
{
    public static SessionDrawingInput[] Of(params (string Drawing, int Quantity)[] items) =>
        items.Select(item => new SessionDrawingInput { Drawing = item.Drawing, Quantity = item.Quantity }).ToArray();
}
