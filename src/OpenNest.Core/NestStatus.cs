using System.Linq;

namespace OpenNest
{
    /// <summary>
    /// Shop-floor workflow state of a saved nest, persisted as a string in
    /// <c>nest.json</c> so unknown future values can fall back safely.
    /// </summary>
    /// <remarks>
    /// New values go at the end: the nest server still accepts integer statuses from
    /// existing callers, so existing values must keep their numbers. Lists shown to the
    /// operator use <see cref="NestStatuses.WorkflowOrder"/>, not declaration order.
    /// </remarks>
    public enum NestStatus
    {
        Quote,
        ToBeCut,
        HasBeenCut,

        /// <summary>
        /// Created but not yet ready to quote or cut, such as a nest released from a
        /// drawing set before it has been nested and checked. Comes before Quote.
        /// </summary>
        Draft,

        /// <summary>
        /// Will never be cut as saved: its parts were moved into another nest (such as onto a
        /// drop sheet) or another nest replaced it. Its notes say which nest took over
        /// (<see cref="NestStatuses.MergedIntoNote"/>). Not open work, so lists can hide it.
        /// </summary>
        Superseded,
    }

    public static class NestStatuses
    {
        /// <summary>Every status in the order a nest moves through them.</summary>
        public static readonly NestStatus[] WorkflowOrder =
        {
            NestStatus.Draft,
            NestStatus.Quote,
            NestStatus.ToBeCut,
            NestStatus.HasBeenCut,
            NestStatus.Superseded,
        };

        /// <summary>
        /// True when a nest in <paramref name="status"/> must not be edited: it has been cut, so
        /// its layout is a record of what ran. Changing the status back unlocks it.
        /// </summary>
        public static bool IsReadOnly(NestStatus status) => status == NestStatus.HasBeenCut;

        /// <summary>The name shown to the operator, such as "To Be Cut".</summary>
        public static string DisplayName(NestStatus status) => status switch
        {
            NestStatus.Draft => "Draft",
            NestStatus.Quote => "Quote",
            NestStatus.ToBeCut => "To Be Cut",
            NestStatus.HasBeenCut => "Has Been Cut",
            NestStatus.Superseded => "Superseded",
            _ => status.ToString(),
        };

        /// <summary>
        /// The notes line recording which nest took over a superseded nest's parts, such as
        /// "Superseded: merged into N26-0002".
        /// </summary>
        public static string MergedIntoNote(string nestName)
        {
            System.ArgumentException.ThrowIfNullOrWhiteSpace(nestName);
            return MergedIntoPrefix + nestName.Trim();
        }

        /// <summary>
        /// <paramref name="notes"/> without its <see cref="MergedIntoNote"/> lines, for a copy of
        /// a superseded nest: no other nest took over the copy's parts.
        /// </summary>
        public static string WithoutMergedIntoNotes(string notes) =>
            string.Join('\n', (notes ?? "").Split('\n').Where(line =>
                !line.StartsWith(MergedIntoPrefix, System.StringComparison.Ordinal)));

        private const string MergedIntoPrefix = "Superseded: merged into ";
    }
}
