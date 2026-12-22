using System.Collections.Generic;

namespace OpenNest.CNC.CuttingStrategy
{
    /// <summary>
    /// A lead's feed: the share, in percent, of its contour's cut feed the machine runs while on
    /// the lead. Every <see cref="LeadIn"/> and <see cref="LeadOut"/> holds one, and the moves a
    /// lead emits carry it in <see cref="Motion.FeedPercent"/>, so each placed lead keeps its own
    /// value through replay, locking and save/load (the program is the record, as for the lead's
    /// geometry). <see cref="Full"/> is the default and means the lead runs at the cut feed.
    /// </summary>
    public static class LeadFeed
    {
        /// <summary>The default: the lead runs at the contour's cut feed.</summary>
        public const double Full = 100.0;

        /// <summary>The slowest feed a lead may hold.</summary>
        public const double Minimum = 10.0;

        /// <summary>
        /// Whether <paramref name="percent"/> is a feed a lead may hold: 10-100 inclusive.
        /// </summary>
        public static bool IsValid(double percent) => percent >= Minimum && percent <= Full;

        /// <summary>Whether <paramref name="code"/> is a lead-in or lead-out move.</summary>
        public static bool IsLeadMove(ICode code) =>
            code is LinearMove { Layer: LayerType.Leadin or LayerType.Leadout }
                or ArcMove { Layer: LayerType.Leadin or LayerType.Leadout };

        /// <summary>
        /// Sets <paramref name="percent"/> on every lead-in and lead-out move in
        /// <paramref name="codes"/>, which it returns. Other moves are left as they are.
        /// </summary>
        public static List<ICode> Stamp(List<ICode> codes, double percent)
        {
            foreach (var code in codes)
            {
                if (IsLeadMove(code))
                    ((Motion)code).FeedPercent = percent;
            }
            return codes;
        }
    }
}
