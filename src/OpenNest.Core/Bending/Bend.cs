using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Bending
{
    public class Bend
    {
        /// <summary>The layer bend marks are etched on.</summary>
        public const string EtchLayerName = "ETCH";

        private const double DefaultEtchLength = 1.0;
        private const string BendEtchTag = "BendEtch";
        private const double MarkTolerance = 0.001;

        public Vector StartPoint { get; set; }
        public Vector EndPoint { get; set; }
        public BendDirection Direction { get; set; }
        public double? Angle { get; set; }
        public double? Radius { get; set; }
        public string NoteText { get; set; }

        [System.Text.Json.Serialization.JsonIgnore]
        public Entity SourceEntity { get; set; }

        // Import-only identity of the original CAD annotation (not nest metadata).
        [System.Text.Json.Serialization.JsonIgnore]
        public ulong? SourceNoteHandle { get; set; }

        public double Length => StartPoint.DistanceTo(EndPoint);

        public double AngleRadians =>
            Angle.HasValue ? OpenNest.Math.Angle.ToRadians(Angle.Value) : 0;

        public Line ToLine() => new Line(StartPoint, EndPoint);

        /// <summary>
        /// A copy with both ends mapped by <paramref name="map"/> and the same direction, angle,
        /// radius and note. The import-only source entity and note handle are not copied: they
        /// belong to the unmapped geometry.
        /// </summary>
        public Bend Map(System.Func<Vector, Vector> map) => new Bend
        {
            StartPoint = map(StartPoint),
            EndPoint = map(EndPoint),
            Direction = Direction,
            Angle = Angle,
            Radius = Radius,
            NoteText = NoteText,
        };

        /// <summary>
        /// The same bend seen from the other face: up becomes down, in its note as well.
        /// </summary>
        public Bend TurnedOver()
        {
            var turned = Map(point => point);
            turned.Direction = Direction switch
            {
                BendDirection.Up => BendDirection.Down,
                BendDirection.Down => BendDirection.Up,
                _ => Direction,
            };
            turned.NoteText = NoteText == null
                ? null
                : DirectionWord.Replace(NoteText, word => OtherDirection(word.Value));
            return turned;
        }

        /// <summary>
        /// A drawing's text as it reads from the other face: a bend note such as "UP 90° R.06"
        /// says the other direction, and any other text is unchanged.
        /// </summary>
        public static string TurnNoteOver(string text) =>
            text != null && BendNoteStart.IsMatch(text)
                ? DirectionWord.Replace(text, word => OtherDirection(word.Value), 1)
                : text;

        private static readonly Regex DirectionWord =
            new("(?<![A-Z])(UP|DOWN|DN)(?![A-Z])",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // The direction, then an angle: "UP TO REV B", "UP 3 PLCS" and "SCALE UP 2:1" are not
        // bend notes, "2X UP 90° R.06" is.
        private static readonly Regex BendNoteStart =
            new("^\\W*([0-9]+\\s*X\\s+)?(BEND\\s+)?(UP|DOWN|DN)\\s*[0-9.]+\\s*(°|DEG|R|,|\\)|$)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static string OtherDirection(string word)
        {
            var other = word.Equals("UP", StringComparison.OrdinalIgnoreCase) ? "DOWN" : "UP";
            if (word == word.ToUpperInvariant())
                return other;
            var isCapitalized = char.IsUpper(word[0]);
            return isCapitalized
                ? other[0] + other[1..].ToLowerInvariant()
                : other.ToLowerInvariant();
        }

        /// <summary>
        /// Returns the angle of the bend line itself (not the bend angle).
        /// Used for grain direction comparison.
        /// </summary>
        public double LineAngle => StartPoint.AngleTo(EndPoint);

        /// <summary>
        /// The IDs of the etch marks made for this bend, in the order of
        /// <see cref="GetEtchEntities"/>. Marks made again take them, so what the user chose for
        /// a mark still holds. Null until the marks have been made once.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public IReadOnlyList<Guid> EtchIds { get; set; }

        /// <summary>
        /// Generates etch mark entities for this bend (up bends only).
        /// Returns 1" dashes at each end of the bend line, or the full line if shorter than 3".
        /// </summary>
        public List<Line> GetEtchEntities(double etchLength = DefaultEtchLength)
        {
            if (Direction != BendDirection.Up)
                return new List<Line>();

            var marks = EtchMarks(etchLength);
            for (var i = 0; i < marks.Count && i < EtchIds?.Count; i++)
                marks[i].Id = EtchIds[i];
            return marks;
        }

        // Where the marks go when the bend is up, whichever way it is now.
        private List<Line> EtchMarks(double etchLength = DefaultEtchLength)
        {
            if (Length < etchLength * 3.0)
                return [CreateEtchLine(StartPoint, EndPoint)];

            var angle = StartPoint.AngleTo(EndPoint);
            var dx = PortableMath.Cos(angle) * etchLength;
            var dy = PortableMath.Sin(angle) * etchLength;
            return
            [
                CreateEtchLine(StartPoint, new Vector(StartPoint.X + dx, StartPoint.Y + dy)),
                CreateEtchLine(new Vector(EndPoint.X - dx, EndPoint.Y - dy), EndPoint),
            ];
        }

        /// <summary>
        /// Removes existing etch entities from the list and regenerates from the given bends,
        /// with the IDs they had, on the drawing's own etch layer when it has one.
        /// </summary>
        public static void UpdateEtchEntities(List<Entity> entities, List<Bend> bends)
        {
            RememberEtch(entities, bends);
            var layer = entities.Find(IsOnEtchLayer)?.Layer;
            entities.RemoveAll(e => IsEtchOf(e, bends));
            if (bends == null)
                return;

            foreach (var mark in bends.SelectMany(bend => bend.GetEtchEntities()))
            {
                mark.Layer = layer ?? mark.Layer;
                entities.Add(mark);
            }
        }

        /// <summary>
        /// Sets <see cref="EtchIds"/> of each bend whose marks are among
        /// <paramref name="entities"/>, before either is moved.
        /// </summary>
        public static void RememberEtch(
            IReadOnlyCollection<Entity> entities, IReadOnlyCollection<Bend> bends)
        {
            foreach (var bend in bends ?? [])
            {
                var found = bend.EtchMarks()
                    .Select(mark => entities.FirstOrDefault(e => bend.IsMark(e, mark)))
                    .ToList();
                if (found.All(mark => mark == null))
                    continue;

                // A bend made shorter has one mark, and the second it had may come back.
                var earlier = bend.EtchIds ?? [];
                bend.EtchIds = found
                    .Select((mark, i) => mark?.Id ?? earlier.ElementAtOrDefault(i))
                    .Concat(earlier.Skip(found.Count))
                    .Select(id => id == Guid.Empty ? Guid.NewGuid() : id)
                    .ToList();
            }
        }

        /// <summary>
        /// Whether <paramref name="entity"/> is the etch made for a bend, not a mark of the
        /// drawing's own. A drawing reopened from a nest has lost the tag on it, so a line on the
        /// etch layer exactly where a bend's mark goes counts too.
        /// </summary>
        public static bool IsEtchOf(Entity entity, IReadOnlyCollection<Bend> bends) =>
            entity.Tag == BendEtchTag
            || bends != null
                && IsOnEtchLayer(entity)
                && bends.Any(bend => bend.EtchMarks().Any(mark => bend.IsMark(entity, mark)));

        private bool IsMark(Entity entity, Line mark) =>
            entity is Line line
            && line != SourceEntity
            && IsOnEtchLayer(line)
            && line.StartPoint.DistanceTo(mark.StartPoint) <= MarkTolerance
            && line.EndPoint.DistanceTo(mark.EndPoint) <= MarkTolerance;

        /// <summary>Whether <paramref name="entity"/> is on the etch layer, whoever drew it.</summary>
        public static bool IsOnEtchLayer(Entity entity) =>
            EtchLayerName.Equals(entity.Layer?.Name, StringComparison.OrdinalIgnoreCase);

        /// <summary>Whether <paramref name="mark"/> is a line lying on this bend line.</summary>
        public bool Holds(Entity mark) =>
            mark is Line line && IsOnLine(line.StartPoint) && IsOnLine(line.EndPoint);

        private bool IsOnLine(Vector point) =>
            ToLine().ClosestPointTo(point).DistanceTo(point) <= MarkTolerance;

        private static Line CreateEtchLine(Vector start, Vector end)
        {
            return new Line(start, end)
            {
                // Its own, so hiding it in one drawing hides nothing in another.
                Layer = new Layer(EtchLayerName) { Color = Color.Green, IsVisible = true },
                Color = Color.Green,
                Tag = BendEtchTag,
            };
        }

        public override string ToString()
        {
            var dir = Direction.ToString();
            var angle = Angle?.ToString("0.##") ?? "?";
            var radius = Radius?.ToString("0.###") ?? "?";
            return $"{dir} {angle}° R{radius}";
        }
    }
}
