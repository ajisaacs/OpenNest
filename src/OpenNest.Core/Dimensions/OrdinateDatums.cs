using System.Collections.Generic;
using System.Linq;

namespace OpenNest.Dimensions
{
    /// <summary>
    /// Where each set of ordinate dimensions measures from. The origin a file stores for a set
    /// can be left anywhere once its values are typed over, so a typed set is measured from
    /// the feature its own <c>0</c> dimension points at, and a set with nothing to show its
    /// origin is not held to one.
    /// </summary>
    internal sealed class OrdinateDatums
    {
        private readonly Dictionary<SourceDimension, double> anchors = new();

        private OrdinateDatums() { }

        public static OrdinateDatums Find(IEnumerable<SourceDimension> dimensions)
        {
            var datums = new OrdinateDatums();
            var sets = dimensions
                .Where(dimension => dimension.Kind == SourceDimensionKind.Ordinate)
                .Where(dimension => dimension.Space == null)
                .Where(dimension => OrdinateMeasure.Stored(dimension) != null)
                .GroupBy(Set);
            foreach (var set in sets)
            {
                if (Anchor(set.ToList()) is not { } anchor)
                    continue;
                foreach (var dimension in set)
                    datums.anchors[dimension] = anchor;
            }

            return datums;
        }

        /// <summary>
        /// Where along its axis the dimension's set measures from; null when nothing in the
        /// set shows it.
        /// </summary>
        public double? AnchorOf(SourceDimension dimension) =>
            anchors.TryGetValue(dimension, out var anchor) ? anchor : null;

        // Dimensions of one set share an axis and the origin the file stores.
        private static (bool AlongX, long Origin) Set(SourceDimension dimension)
        {
            var (alongX, origin, _) = OrdinateMeasure.Stored(dimension).Value;
            return (alongX, (long)System.Math.Round(origin / DimensionCheck.SnapTolerance));
        }

        // A 0 dimension shows the origin; so does a value nobody typed, which the file
        // measured from the origin it stores. Two that disagree show nothing.
        private static double? Anchor(List<SourceDimension> set)
        {
            var shown = set.Where(IsZero).Select(Feature).ToList();
            if (set.Any(dimension => !dimension.IsTyped))
                shown.Add(OrdinateMeasure.Stored(set[0]).Value.Origin);
            if (shown.Count == 0)
                return null;

            return shown.All(at => IsSamePlace(at, shown[0])) ? shown[0] : null;
        }

        private static bool IsSamePlace(double a, double b) =>
            System.Math.Abs(a - b) <= DimensionCheck.SnapTolerance;

        private static bool IsZero(SourceDimension dimension) =>
            dimension.IsTyped && DimensionText.Parse(dimension.Text) is { Value: 0 };

        private static double Feature(SourceDimension dimension) =>
            OrdinateMeasure.Stored(dimension).Value.Feature;
    }
}
