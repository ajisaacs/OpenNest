using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using OpenNest.Bending;
using OpenNest.Converters;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.IO
{
    /// <summary>
    /// Converts an SVG file's path geometry into entities: centerlines only, since stroke
    /// widths and fills do not describe a cut. Each entity keeps its stroke color, which
    /// generators use to tell kinds of line apart. Anything else is reported as a warning.
    /// </summary>
    internal sealed class SvgReader
    {
        private const double CssPixelsPerInch = 96;
        private const double MillimetersPerInch = 25.4;
        private const int MinCurveSegments = 8;
        private const int MaxCurveSegments = 512;

        // Bounded so a hostile file's entities cannot expand without limit.
        private const long MaxCharactersFromEntities = 1_000_000;

        private static readonly Regex Length = new Regex(
            @"^\s*([+-]?(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?)\s*([a-zA-Z%]*)\s*$",
            RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1)
        );

        private static readonly Regex HiddenStyle = new Regex(
            @"(?:^|;)\s*(?:display\s*:\s*none|visibility\s*:\s*(?:hidden|collapse))",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
            TimeSpan.FromSeconds(1)
        );

        private static readonly HashSet<string> IgnoredElements = new HashSet<string>
        {
            "clipPath", "defs", "desc", "filter", "linearGradient", "marker", "mask",
            "metadata", "pattern", "radialGradient", "script", "style", "symbol", "title",
        };

        private readonly XElement root;
        private readonly double tolerance;

        /// <summary>
        /// The widest gap between an open outline's end and its start that import closes: 0.02 in
        /// (0.5 mm), twenty times the curve tolerance, past Boxes.py's burn gap of burn times the
        /// square root of 2.
        /// </summary>
        private double ClosingGap => tolerance * 20;
        private readonly XNamespace svgNamespace;
        private readonly Dictionary<string, XElement> elementsById;
        private readonly Dictionary<string, Layer> layers = new Dictionary<string, Layer>(
            StringComparer.OrdinalIgnoreCase
        );
        private readonly Dictionary<string, int> skipped = new Dictionary<string, int>();
        private int droppedLoops;
        private int closedGaps;
        private readonly HashSet<XElement> captions = new HashSet<XElement>();
        private readonly List<Line> lines = new List<Line>();
        private readonly List<Arc> arcs = new List<Arc>();
        private readonly List<Circle> circles = new List<Circle>();
        private readonly List<Bend> bends = new List<Bend>();
        private readonly List<LabeledRegion> labels = new List<LabeledRegion>();
        private readonly HashSet<XElement> activeUses = new HashSet<XElement>();
        private readonly SvgStrokes strokes;

        // Boxes.py strokes etching green and deep etching cyan (its ColorMode), so in its files
        // those strokes import as etch marks rather than cuts.
        private readonly bool boxesPy;
        private static readonly Color[] BoxesPyEtchStrokes =
        {
            Color.FromArgb(0, 255, 0),
            Color.FromArgb(0, 255, 255),
        };

        // The stroke color of the element being read, inherited down the tree; null when none
        // is set, so its entities take their layer's color.
        private Color? stroke;

        private SvgReader(XElement root, double tolerance)
        {
            this.root = root;
            this.tolerance = tolerance;
            svgNamespace = root.Name.Namespace;
            elementsById = root
                .DescendantsAndSelf()
                .Where(e => e.Attribute("id") != null)
                .GroupBy(e => e.Attribute("id").Value)
                .ToDictionary(g => g.Key, g => g.First());
            strokes = new SvgStrokes(root);
            boxesPy = IsBoxesPy(root);
        }

        /// <summary>
        /// Boxes.py writes "Created with Boxes.py" in a comment and in its metadata's description;
        /// either may survive an editor's resave.
        /// </summary>
        private static bool IsBoxesPy(XElement root)
        {
            const string signature = "Created with Boxes.py";
            return root.Nodes().OfType<XComment>().Any(c => c.Value.Contains(signature, StringComparison.Ordinal))
                || root.Elements()
                    .Where(e => e.Name.LocalName == "metadata")
                    .Any(m => m.Value.Contains(signature, StringComparison.Ordinal));
        }

        public static DxfImportResult Read(string path, CadImportOptions options)
        {
            var root = Load(path);
            var perInch = DrawingUnitsPerInch(options.DrawingUnits);
            var scale = DeclaredScale(root)
                ?? ExplicitScale(options.SvgUserUnitsPerInch)
                ?? throw new InvalidDataException(
                    $"\"{Path.GetFileName(path)}\" does not state its real-world size, "
                    + "so its scale would be a guess. Choose how many of its units make an inch."
                );

            var tolerance = options.DrawingUnits == Units.Millimeters ? 0.025 : 0.001;
            var reader = new SvgReader(root, tolerance);
            var transform = SvgTransform.Scale(scale.X * perInch, -scale.Y * perInch);
            return reader.Convert(transform);
        }

        public static (double Width, double Height)? UndeclaredSize(string path)
        {
            var root = Load(path);
            if (DeclaredScale(root) != null)
                return null;

            var entities = new SvgReader(root, 0.001)
                .Convert(SvgTransform.Scale(1, -1))
                .Entities;
            if (entities.Count == 0)
                return (0, 0);

            var bounds = entities.GetBoundingBox();
            return (bounds.Length, bounds.Width);
        }

        private static XElement Load(string path)
        {
            // Older Illustrator files declare their namespaces as DTD entities, so a DTD has to
            // parse; it just may not fetch anything or expand without limit.
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Parse,
                XmlResolver = null,
                MaxCharactersFromEntities = MaxCharactersFromEntities,
            };

            try
            {
                using var stream = SharedFile.OpenRead(path);
                using var reader = XmlReader.Create(stream, settings);
                var root = XDocument.Load(reader).Root;
                if (root?.Name.LocalName != "svg")
                    throw new InvalidDataException($"\"{Path.GetFileName(path)}\" is not an SVG file.");
                return root;
            }
            catch (XmlException ex)
            {
                throw new InvalidDataException(
                    $"\"{Path.GetFileName(path)}\" is not valid SVG: {ex.Message}",
                    ex
                );
            }
        }

        private static double DrawingUnitsPerInch(Units units) =>
            units == Units.Millimeters ? MillimetersPerInch : 1;

        private static Vector? ExplicitScale(double? userUnitsPerInch)
        {
            if (userUnitsPerInch == null)
                return null;
            if (!(userUnitsPerInch > 0) || double.IsInfinity(userUnitsPerInch.Value))
                throw new ArgumentOutOfRangeException(
                    nameof(userUnitsPerInch),
                    userUnitsPerInch,
                    "SVG units per inch must be positive."
                );
            return new Vector(1 / userUnitsPerInch.Value, 1 / userUnitsPerInch.Value);
        }

        /// <summary>
        /// Inches per user unit, from the root's width and height. Only absolute units count:
        /// "px" is left out because applications disagree on what it means (a CSS pixel is
        /// 1/96 in, but Illustrator writes px at 72 per inch).
        /// </summary>
        private static Vector? DeclaredScale(XElement root)
        {
            var width = PhysicalInches(root.Attribute("width")?.Value);
            var height = PhysicalInches(root.Attribute("height")?.Value);
            if (width == null && height == null)
                return null;

            var viewBox = ParseViewBox(root.Attribute("viewBox")?.Value);
            if (viewBox == null)
                return new Vector(1 / CssPixelsPerInch, 1 / CssPixelsPerInch);

            var scaleX = width / viewBox.Value.Width;
            var scaleY = height / viewBox.Value.Height;
            var aspect = root.Attribute("preserveAspectRatio")?.Value.Trim() ?? string.Empty;
            if (scaleX != null && scaleY != null && aspect.StartsWith("none", StringComparison.Ordinal))
                return new Vector(scaleX.Value, scaleY.Value);

            // The default aspect handling fits the view box uniformly inside the page.
            var scale = System.Math.Min(scaleX ?? double.MaxValue, scaleY ?? double.MaxValue);
            return new Vector(scale, scale);
        }

        private static double? PhysicalInches(string text)
        {
            if (text == null)
                return null;
            var match = Length.Match(text);
            if (!match.Success)
                return null;

            var value = double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            if (value <= 0)
                return null;

            return match.Groups[2].Value switch
            {
                "in" => value,
                "cm" => value / 2.54,
                "mm" => value / MillimetersPerInch,
                "Q" => value / (MillimetersPerInch * 4),
                "pt" => value / 72,
                "pc" => value / 6,
                _ => null,
            };
        }

        private static (double Width, double Height)? ParseViewBox(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;
            var values = ParseNumbers(text);
            return values.Length == 4 && values[2] > 0 && values[3] > 0
                ? (values[2], values[3])
                : null;
        }

        internal static double[] ParseNumbers(string text)
        {
            var scanner = new PathScanner(text);
            var values = new List<double>();
            while (scanner.HasNumber)
                values.Add(scanner.ReadNumber());
            return values.ToArray();
        }

        private DxfImportResult Convert(SvgTransform transform)
        {
            stroke = strokes.Resolve(root, null);
            // Its own, so hiding it in one file hides nothing in another.
            var layerZero = new Layer(Layer.Default.Name) { Color = Color.White, IsVisible = true };
            WalkChildren(root, transform, layerZero);

            var raw = new List<Entity>();
            raw.AddRange(circles.CloneAll());
            raw.AddRange(lines.CloneAll());
            raw.AddRange(arcs.CloneAll());

            // Marks are kept as drawn, after everything else, as the DXF import keeps them.
            var marks = new List<Entity>();
            marks.AddRange(circles.Where(IsMark));
            marks.AddRange(lines.Where(IsMark));
            marks.AddRange(arcs.Where(IsMark));
            circles.RemoveAll(IsMark);
            lines.RemoveAll(IsMark);
            arcs.RemoveAll(IsMark);

            GeometryOptimizer.Optimize(lines);
            GeometryOptimizer.Optimize(arcs);
            GeometryOptimizer.Deduplicate(circles);
            GeometryOptimizer.Deduplicate(circles, arcs);

            var entities = new List<Entity>();
            entities.AddRange(circles);
            entities.AddRange(lines);
            entities.AddRange(arcs);
            entities.AddRange(marks);

            var warnings = skipped
                .OrderBy(s => s.Key, StringComparer.Ordinal)
                .Select(s => $"Skipped {s.Value} <{s.Key}> element(s); convert them to paths to import them.")
                .ToList();
            if (droppedLoops > 0)
                warnings.Add(
                    $"Dropped {droppedLoops} curve loop(s) that close on their own outline. Boxes.py draws "
                    + "one at each inside corner when its burn is above 0, which also enlarges every part: "
                    + "set burn to 0, since OpenNest compensates for kerf itself."
                );
            if (closedGaps > 0)
                warnings.Add(
                    $"Closed {closedGaps} outline(s) that stopped short of their start by less than "
                    + $"{ClosingGap:0.###} drawing units. Boxes.py leaves this gap "
                    + "when its burn is above 0."
                );

            return new DxfImportResult
            {
                Entities = entities,
                RawEntities = raw,
                Bends = bends,
                Labels = labels,
                Warnings = warnings,
            };
        }

        private void WalkChildren(XElement parent, SvgTransform transform, Layer layer)
        {
            foreach (var child in parent.Elements())
                Walk(child, transform, layer);
        }

        private void Walk(XElement element, SvgTransform parent, Layer parentLayer)
        {
            if (element.Name.Namespace != svgNamespace)
                return;

            var name = element.Name.LocalName;
            if (IgnoredElements.Contains(name) || IsHidden(element) || captions.Contains(element))
                return;

            var inherited = stroke;
            stroke = strokes.Resolve(element, inherited);
            try
            {
                WalkTitled(element, name, parent, parentLayer);
            }
            finally
            {
                stroke = inherited;
            }
        }

        private void WalkTitled(XElement element, string name, SvgTransform parent, Layer parentLayer)
        {
            var title = element.Element(svgNamespace + "title")?.Value;
            if (string.IsNullOrWhiteSpace(title))
                title = GroupCaption(element, name);
            if (!string.IsNullOrWhiteSpace(title))
            {
                var counts = (lines.Count, arcs.Count, circles.Count);
                WalkElement(element, name, parent, parentLayer);
                AddLabel(title, counts);
                return;
            }

            WalkElement(element, name, parent, parentLayer);
        }

        /// <summary>
        /// The one visible text a group holds directly, which names the group's geometry when it
        /// has no title: Boxes.py writes each piece as a group with its name ("Wall 1") as text.
        /// Layers are left out, since a layer's text is a note about many shapes, not a name.
        /// </summary>
        private string GroupCaption(XElement element, string name)
        {
            if (name != "g"
                || element.Attribute("data-layer") != null
                || element.Attributes().Any(a => a.Name.LocalName == "groupmode"))
                return null;

            var texts = element
                .Elements(svgNamespace + "text")
                .Where(t => !IsHidden(t) && !string.IsNullOrWhiteSpace(t.Value))
                .Take(2)
                .ToList();
            if (texts.Count != 1)
                return null;

            // Read as the group's name, the text is not reported as skipped.
            captions.Add(texts[0]);
            return texts[0].Value;
        }

        // An element's title names the geometry it draws, as the region that geometry covers.
        private void AddLabel(string title, (int Lines, int Arcs, int Circles) before)
        {
            var added = lines.Skip(before.Lines).Cast<Entity>()
                .Concat(arcs.Skip(before.Arcs))
                .Concat(circles.Skip(before.Circles))
                .ToList();
            if (added.Count > 0)
                labels.Add(new LabeledRegion(title.Trim(), added.GetBoundingBox()));
        }

        private void WalkElement(XElement element, string name, SvgTransform parent, Layer parentLayer)
        {
            var transform = parent.Then(SvgTransform.Parse(element.Attribute("transform")?.Value));
            switch (name)
            {
                case "g":
                case "a":
                case "switch":
                    var layer = LayerOf(element, parentLayer);
                    if (IsBendLayer(layer.Name))
                        ReadBends(element, transform);
                    else if (!IsSkippedLayer(layer.Name))
                        WalkChildren(element, transform, layer);
                    break;

                case "use":
                    WalkUse(element, transform, parentLayer);
                    break;

                case "path":
                    ReadPath(element.Attribute("d")?.Value, transform, parentLayer);
                    break;

                case "rect":
                    ReadShape(element, RectPath(element), transform, parentLayer);
                    break;

                case "line":
                    ReadShape(element, LinePath(element), transform, parentLayer);
                    break;

                case "polyline":
                    ReadPath(PointsPath(element, close: false), transform, parentLayer);
                    break;

                case "polygon":
                    ReadPath(PointsPath(element, close: true), transform, parentLayer);
                    break;

                case "circle":
                    ReadEllipse(element, Measure(element, "r"), Measure(element, "r"), transform, parentLayer);
                    break;

                case "ellipse":
                    ReadEllipse(element, Measure(element, "rx"), Measure(element, "ry"), transform, parentLayer);
                    break;

                default:
                    Skip(name);
                    break;
            }
        }

        private void Skip(string name)
        {
            skipped.TryGetValue(name, out var count);
            skipped[name] = count + 1;
        }

        private static bool IsHidden(XElement element)
        {
            var style = element.Attribute("style")?.Value;
            return element.Attribute("display")?.Value.Trim() == "none"
                || element.Attribute("visibility")?.Value.Trim() is "hidden" or "collapse"
                || (style != null && HiddenStyle.IsMatch(style));
        }

        /// <summary>
        /// A group names a layer through OpenNest's data-layer, an Inkscape layer label, or an
        /// id on a top-level group (how Illustrator writes its layers).
        /// </summary>
        private Layer LayerOf(XElement group, Layer parent)
        {
            var name = group.Attribute("data-layer")?.Value;
            name ??= group.Attributes().FirstOrDefault(a => a.Name.LocalName == "groupmode") != null
                ? group.Attributes().FirstOrDefault(a => a.Name.LocalName == "label")?.Value
                : null;
            if (name == null && group.Parent == root)
                name = group.Attribute("id")?.Value;
            if (string.IsNullOrWhiteSpace(name))
                return parent;

            if (!layers.TryGetValue(name, out var layer))
            {
                layer = new Layer(name) { Color = Color.White, IsVisible = true };
                layers.Add(name, layer);
            }

            return layer;
        }

        // Rapids and the plate outline are what OpenNest's own export adds around the part.
        private static bool IsSkippedLayer(string name) =>
            string.Equals(name, CadExporter.BendLayerName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, SpecialLayers.Rapid.Name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, Svg.PlateLayerName, StringComparison.OrdinalIgnoreCase);

        private static bool IsMark(Entity entity) => ScribeLayerRepair.IsMarkLayer(entity.Layer)
            && !string.Equals(entity.Layer?.Name, "ENGRAVE", StringComparison.OrdinalIgnoreCase);

        private static bool IsBendLayer(string name) =>
            string.Equals(name, CadExporter.BendLayerName, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Every <c>line</c> on a BEND layer is a bend, as a center line on a DXF's BEND layer
        /// is; OpenNest's export adds its direction, angle, radius and note as
        /// <c>data-bend-*</c> attributes. Other shapes and text there are only for people.
        /// </summary>
        private void ReadBends(XElement group, SvgTransform transform)
        {
            foreach (var child in group.Elements())
            {
                if (child.Name.Namespace != svgNamespace || IsHidden(child))
                    continue;

                var placed = transform.Then(SvgTransform.Parse(child.Attribute("transform")?.Value));
                if (child.Name.LocalName == "g")
                {
                    ReadBends(child, placed);
                    continue;
                }

                if (child.Name.LocalName != "line" || HasRelativeSize(child, "x1", "y1", "x2", "y2"))
                    continue;

                var start = placed.Apply(new Vector(Measure(child, "x1") ?? 0, Measure(child, "y1") ?? 0));
                var end = placed.Apply(new Vector(Measure(child, "x2") ?? 0, Measure(child, "y2") ?? 0));
                if (start.DistanceTo(end) < Tolerance.Epsilon)
                    continue;

                var direction = Enum.TryParse<BendDirection>(
                    child.Attribute(Svg.BendDirectionAttribute)?.Value,
                    ignoreCase: true,
                    out var parsed
                ) && Enum.IsDefined(parsed)
                    ? parsed
                    : BendDirection.Unknown;
                var radius = Number(child, Svg.BendRadiusAttribute);

                bends.Add(
                    new Bend
                    {
                        StartPoint = start,
                        EndPoint = end,
                        Direction = direction,
                        Angle = Number(child, Svg.BendAngleAttribute),
                        // The radius is a length in the file's units, like the line.
                        Radius = radius * placed.ScaleFactor,
                        NoteText = child.Attribute(Svg.BendNoteAttribute)?.Value,
                    }
                );
            }
        }

        private static double? Number(XElement element, string attribute) =>
            double.TryParse(
                element.Attribute(attribute)?.Value,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var value
            ) && double.IsFinite(value)
                ? value
                : null;

        private void WalkUse(XElement use, SvgTransform transform, Layer layer)
        {
            var href = use.Attributes().FirstOrDefault(a => a.Name.LocalName == "href")?.Value;
            if (href == null || !href.StartsWith('#')
                || !elementsById.TryGetValue(href[1..], out var target))
                return;

            if (target.Name.LocalName == "symbol" || !activeUses.Add(use))
            {
                Skip("use");
                return;
            }

            var placed = transform.Then(SvgTransform.Translate(
                Measure(use, "x") ?? 0,
                Measure(use, "y") ?? 0
            ));
            Walk(target, placed, layer);
            activeUses.Remove(use);
        }

        /// <summary>The attribute in user units, or null when missing or relative to the viewport.</summary>
        private static double? Measure(XElement element, string attribute)
        {
            var text = element.Attribute(attribute)?.Value;
            if (text == null)
                return null;
            var match = Length.Match(text);
            if (!match.Success)
                return null;

            var value = double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            return match.Groups[2].Value switch
            {
                "" or "px" => value,
                "in" => value * CssPixelsPerInch,
                "cm" => value * CssPixelsPerInch / 2.54,
                "mm" => value * CssPixelsPerInch / MillimetersPerInch,
                "Q" => value * CssPixelsPerInch / (MillimetersPerInch * 4),
                "pt" => value * CssPixelsPerInch / 72,
                "pc" => value * CssPixelsPerInch / 6,
                _ => null,
            };
        }

        private static bool HasRelativeSize(XElement element, params string[] attributes) =>
            attributes.Any(a => element.Attribute(a) != null && Measure(element, a) == null);

        private void ReadShape(XElement element, string data, SvgTransform transform, Layer layer)
        {
            if (data == null)
                Skip(element.Name.LocalName);
            else
                ReadPath(data, transform, layer);
        }

        private static string RectPath(XElement rect)
        {
            if (HasRelativeSize(rect, "x", "y", "width", "height", "rx", "ry"))
                return null;

            var x = Measure(rect, "x") ?? 0;
            var y = Measure(rect, "y") ?? 0;
            var width = Measure(rect, "width") ?? 0;
            var height = Measure(rect, "height") ?? 0;
            if (width <= 0 || height <= 0)
                return string.Empty;

            var rx = Measure(rect, "rx") ?? Measure(rect, "ry") ?? 0;
            var ry = Measure(rect, "ry") ?? rx;
            rx = System.Math.Min(rx, width / 2);
            ry = System.Math.Min(ry, height / 2);

            var data = new StringBuilder();
            void Add(FormattableString text) => data.Append(FormattableString.Invariant(text));

            if (rx <= 0 || ry <= 0)
            {
                Add($"M{x:R} {y:R}H{x + width:R}V{y + height:R}H{x:R}Z");
                return data.ToString();
            }

            var corner = FormattableString.Invariant($"A{rx:R} {ry:R} 0 0 1 ");
            Add($"M{x + rx:R} {y:R}H{x + width - rx:R}");
            data.Append(corner);
            Add($"{x + width:R} {y + ry:R}V{y + height - ry:R}");
            data.Append(corner);
            Add($"{x + width - rx:R} {y + height:R}H{x + rx:R}");
            data.Append(corner);
            Add($"{x:R} {y + height - ry:R}V{y + ry:R}");
            data.Append(corner);
            Add($"{x + rx:R} {y:R}Z");
            return data.ToString();
        }

        private static string LinePath(XElement line)
        {
            if (HasRelativeSize(line, "x1", "y1", "x2", "y2"))
                return null;

            var x1 = Measure(line, "x1") ?? 0;
            var y1 = Measure(line, "y1") ?? 0;
            var x2 = Measure(line, "x2") ?? 0;
            var y2 = Measure(line, "y2") ?? 0;
            return FormattableString.Invariant($"M{x1:R} {y1:R}L{x2:R} {y2:R}");
        }

        private static string PointsPath(XElement element, bool close)
        {
            var points = element.Attribute("points")?.Value;
            if (string.IsNullOrWhiteSpace(points))
                return null;

            // Point lists use the same number grammar as path data.
            return "M" + points + (close ? "Z" : string.Empty);
        }

        private void ReadEllipse(
            XElement element,
            double? rx,
            double? ry,
            SvgTransform transform,
            Layer layer
        )
        {
            if (rx == null || ry == null || HasRelativeSize(element, "cx", "cy"))
            {
                Skip(element.Name.LocalName);
                return;
            }

            if (rx <= 0 || ry <= 0)
                return;

            var center = new Vector(Measure(element, "cx") ?? 0, Measure(element, "cy") ?? 0);
            if (rx.Value.IsEqualTo(ry.Value) && transform.IsSimilarity)
                AddCircle(transform.Apply(center), rx.Value * transform.ScaleFactor, layer);
            else
                AddEllipticalArc(center, rx.Value, ry.Value, 0, 0, Angle.TwoPI, transform, layer);
        }

        private void AddCircle(Vector center, double radius, Layer layer) =>
            circles.Add(Tag(new Circle(center, radius), layer));

        private void ReadPath(string data, SvgTransform t, Layer layer)
        {
            if (string.IsNullOrWhiteSpace(data))
                return;

            var scanner = new PathScanner(data);
            var current = Vector.Zero;
            var start = Vector.Zero;
            var control = Vector.Zero;
            var previous = '\0';
            var command = '\0';

            // A curve that ends where it starts is a loop. Inside an outline that draws anything
            // else it pinches off at one point, which no cut can follow: Boxes.py draws one at each
            // inside corner to compensate for its burn (kerf), and import would make each a hole.
            // It is kept only when it is all its subpath draws.
            var drawn = 0;
            var loops = new List<(Vector P0, Vector C1, Vector C2, Vector P1)>();

            // A straight run is held back so the next one can shorten it: Boxes.py runs past a
            // corner and straight back ("H 483.732 H 483.350"). That spike encloses nothing, but
            // merging the overlapping lines later would drop the point where the outline turns.
            (Vector From, Vector To)? run = null;

            void EndRun()
            {
                if (run is not { } r)
                    return;
                AddLine(r.From, r.To, t, layer);
                drawn++;
                run = null;
            }

            // An open subpath that draws an outline and stops just short of its start is closed:
            // Boxes.py leaves out the last corner when its burn is above 0, and an open outline
            // cannot hold its part's holes when the file is separated.
            void CloseShortfall()
            {
                if (drawn + (run == null ? 0 : 1) < 3)
                    return;
                var gap = t.Apply(current).DistanceTo(t.Apply(start));
                if (gap < Tolerance.Epsilon || gap > ClosingGap)
                    return;
                Straight(current, start);
                closedGaps++;
            }

            void EndSubpath()
            {
                EndRun();
                if (drawn > 0)
                    droppedLoops += loops.Count;
                else
                    foreach (var loop in loops)
                        AddCubic(loop.P0, loop.C1, loop.C2, loop.P1, t, layer);
                drawn = 0;
                loops.Clear();
            }

            bool Closes(Vector from, Vector to) => t.Apply(from).DistanceTo(t.Apply(to)) < Tolerance.Epsilon;

            void Curve(Vector p0, Vector c1, Vector c2, Vector p1)
            {
                EndRun();
                if (Closes(p0, p1))
                    loops.Add((p0, c1, c2, p1));
                else
                {
                    AddCubic(p0, c1, c2, p1, t, layer);
                    drawn++;
                }
            }

            void Quadratic(Vector p0, Vector c, Vector p1) =>
                Curve(p0, p0 + (c - p0) * (2.0 / 3), p1 + (c - p1) * (2.0 / 3), p1);

            void Straight(Vector from, Vector to)
            {
                if (Closes(from, to))
                    return;

                if (run is { } r && TurnsBack(r.From, from, to))
                {
                    // The run and its return leave only the line from where the run began. A
                    // return all the way to that start is a line cut there and back (a slit), so
                    // the run stays.
                    if (!Closes(r.From, to))
                        run = (r.From, to);
                    return;
                }

                EndRun();
                run = (from, to);
            }

            while (true)
            {
                if (!scanner.HasCommand && !scanner.HasNumber)
                {
                    CloseShortfall();
                    EndSubpath();
                    break;
                }

                if (scanner.HasCommand)
                    command = scanner.ReadCommand();
                else if (command is '\0' or 'Z' or 'z')
                    throw scanner.Error();
                else if (command == 'M')
                    command = 'L';
                else if (command == 'm')
                    command = 'l';

                if (previous == '\0' && command is not ('M' or 'm'))
                    throw scanner.Error();

                var relative = char.IsLower(command);
                var origin = relative ? current : Vector.Zero;

                Vector Next() => scanner.ReadPoint() + origin;

                switch (char.ToUpperInvariant(command))
                {
                    case 'M':
                        CloseShortfall();
                        EndSubpath();
                        current = start = Next();
                        break;

                    case 'Z':
                        Straight(current, start);
                        EndSubpath();
                        current = start;
                        break;

                    case 'L':
                        {
                            var end = Next();
                            Straight(current, end);
                            current = end;
                            break;
                        }

                    case 'H':
                        {
                            var end = new Vector(scanner.ReadNumber() + origin.X, current.Y);
                            Straight(current, end);
                            current = end;
                            break;
                        }

                    case 'V':
                        {
                            var end = new Vector(current.X, scanner.ReadNumber() + origin.Y);
                            Straight(current, end);
                            current = end;
                            break;
                        }

                    case 'C':
                        {
                            var c1 = Next();
                            control = Next();
                            var end = Next();
                            Curve(current, c1, control, end);
                            current = end;
                            break;
                        }

                    case 'S':
                        {
                            var c1 = previous is 'C' or 'c' or 'S' or 's'
                                ? current * 2 - control
                                : current;
                            control = Next();
                            var end = Next();
                            Curve(current, c1, control, end);
                            current = end;
                            break;
                        }

                    case 'Q':
                        {
                            control = Next();
                            var end = Next();
                            Quadratic(current, control, end);
                            current = end;
                            break;
                        }

                    case 'T':
                        {
                            control = previous is 'Q' or 'q' or 'T' or 't'
                                ? current * 2 - control
                                : current;
                            var end = Next();
                            Quadratic(current, control, end);
                            current = end;
                            break;
                        }

                    case 'A':
                        {
                            var rx = System.Math.Abs(scanner.ReadNumber());
                            var ry = System.Math.Abs(scanner.ReadNumber());
                            var rotation = scanner.ReadNumber() * System.Math.PI / 180;
                            var large = scanner.ReadFlag();
                            var sweep = scanner.ReadFlag();
                            var end = Next();
                            EndRun();
                            AddSvgArc(current, rx, ry, rotation, large, sweep, end, t, layer);
                            if (!Closes(current, end))
                                drawn++;
                            current = end;
                            break;
                        }

                    default:
                        throw scanner.Error();
                }

                previous = command;
            }
        }

        private void AddLine(Vector from, Vector to, SvgTransform t, Layer layer)
        {
            var start = t.Apply(from);
            var end = t.Apply(to);
            if (start.DistanceTo(end) >= Tolerance.Epsilon)
                lines.Add(Tag(new Line(start, end), layer));
        }

        /// <summary>
        /// Samples the curve within half the tolerance and fits arcs and lines through the
        /// samples within the other half, so the result stays within the tolerance.
        /// </summary>
        private void AddCubic(Vector p0, Vector c1, Vector c2, Vector p1, SvgTransform t, Layer layer)
        {
            var a = t.Apply(p0);
            var b = t.Apply(c1);
            var c = t.Apply(c2);
            var d = t.Apply(p1);

            var bend = System.Math.Max(Length2(a - b * 2 + c), Length2(b - c * 2 + d));
            if (bend < Tolerance.Epsilon)
            {
                AddLine(p0, p1, t, layer);
                return;
            }

            // A cubic's chord error over n segments is at most 6 * bend / (8 * n^2).
            var segments = (int)System.Math.Ceiling(System.Math.Sqrt(6 * bend / (8 * (tolerance / 2))));
            segments = System.Math.Clamp(segments, MinCurveSegments, MaxCurveSegments);

            var points = new List<Vector>(segments + 1) { a };
            for (var i = 1; i < segments; i++)
            {
                var u = (double)i / segments;
                var v = 1 - u;
                points.Add(
                    a * (v * v * v) + b * (3 * v * v * u) + c * (3 * v * u * u) + d * (u * u * u)
                );
            }
            points.Add(d);

            AddFitted(SplineConverter.Convert(points, false, tolerance / 2), layer);
        }

        private static double Length2(Vector v) => System.Math.Sqrt(v.X * v.X + v.Y * v.Y);

        /// <summary>
        /// Whether the line from <paramref name="corner"/> to <paramref name="end"/> runs straight
        /// back along the line from <paramref name="start"/> to <paramref name="corner"/>.
        /// </summary>
        private static bool TurnsBack(Vector start, Vector corner, Vector end)
        {
            var first = corner - start;
            var second = end - corner;
            var cross = first.X * second.Y - first.Y * second.X;
            var dot = first.X * second.X + first.Y * second.Y;
            return dot < 0 && System.Math.Abs(cross) <= 1e-9 * Length2(first) * Length2(second);
        }

        /// <summary>The SVG endpoint-to-center arc conversion (SVG 2 appendix B.2.4).</summary>
        private void AddSvgArc(
            Vector from,
            double rx,
            double ry,
            double rotation,
            bool large,
            bool sweep,
            Vector to,
            SvgTransform t,
            Layer layer
        )
        {
            if (from.DistanceTo(to) < Tolerance.Epsilon)
                return;

            if (rx < Tolerance.Epsilon || ry < Tolerance.Epsilon)
            {
                AddLine(from, to, t, layer);
                return;
            }

            var cos = PortableMath.Cos(rotation);
            var sin = PortableMath.Sin(rotation);
            var halfX = (from.X - to.X) / 2;
            var halfY = (from.Y - to.Y) / 2;
            var x = cos * halfX + sin * halfY;
            var y = -sin * halfX + cos * halfY;

            // Radii too small to reach both endpoints scale up until they just do.
            var fit = x * x / (rx * rx) + y * y / (ry * ry);
            if (fit > 1)
            {
                rx *= System.Math.Sqrt(fit);
                ry *= System.Math.Sqrt(fit);
            }

            var numerator = rx * rx * ry * ry - rx * rx * y * y - ry * ry * x * x;
            var denominator = rx * rx * y * y + ry * ry * x * x;
            var factor = System.Math.Sqrt(System.Math.Max(0, numerator / denominator));
            if (large == sweep)
                factor = -factor;

            var centerX = factor * rx * y / ry;
            var centerY = -factor * ry * x / rx;
            var center = new Vector(
                cos * centerX - sin * centerY + (from.X + to.X) / 2,
                sin * centerX + cos * centerY + (from.Y + to.Y) / 2
            );

            var startAngle = PortableMath.Atan2((y - centerY) / ry, (x - centerX) / rx);
            var endAngle = PortableMath.Atan2((-y - centerY) / ry, (-x - centerX) / rx);
            var delta = endAngle - startAngle;
            if (sweep && delta < 0)
                delta += Angle.TwoPI;
            else if (!sweep && delta > 0)
                delta -= Angle.TwoPI;

            AddEllipticalArc(center, rx, ry, rotation, startAngle, delta, t, layer);
        }

        /// <summary>
        /// Adds part of an ellipse after the transform, which can change its axes: the output
        /// axes are where the transformed ellipse is widest and narrowest, then the parameter
        /// is shifted to them and mirrored when the transform flipped the ellipse's direction.
        /// </summary>
        private void AddEllipticalArc(
            Vector center,
            double rx,
            double ry,
            double rotation,
            double start,
            double delta,
            SvgTransform t,
            Layer layer
        )
        {
            var cos = PortableMath.Cos(rotation);
            var sin = PortableMath.Sin(rotation);
            var axisX = t.ApplyLinear(new Vector(rx * cos, rx * sin));
            var axisY = t.ApplyLinear(new Vector(-ry * sin, ry * cos));

            var offset = 0.5 * PortableMath.Atan2(
                2 * (axisX.X * axisY.X + axisX.Y * axisY.Y),
                axisX.X * axisX.X + axisX.Y * axisX.Y - axisY.X * axisY.X - axisY.Y * axisY.Y
            );
            var major = axisX * PortableMath.Cos(offset) + axisY * PortableMath.Sin(offset);
            var minor = axisY * PortableMath.Cos(offset) - axisX * PortableMath.Sin(offset);

            var semiMajor = Length2(major);
            var semiMinor = Length2(minor);
            if (semiMajor < Tolerance.Epsilon || semiMinor < Tolerance.Epsilon)
                return;

            var direction = major.X * minor.Y - major.Y * minor.X >= 0 ? 1 : -1;
            var from = direction * (start - offset);
            var to = direction * (start + delta - offset);

            AddFitted(
                EllipseConverter.Convert(
                    t.Apply(center),
                    semiMajor,
                    semiMinor,
                    PortableMath.Atan2(major.Y, major.X),
                    System.Math.Min(from, to),
                    System.Math.Max(from, to),
                    tolerance
                ),
                layer
            );
        }

        private void AddFitted(List<Entity> entities, Layer layer)
        {
            foreach (var entity in entities)
            {
                if (entity is Line line)
                    lines.Add(Tag(line, layer));
                else if (entity is Arc arc)
                    arcs.Add(Tag(arc, layer));
            }
        }

        private T Tag<T>(T entity, Layer layer)
            where T : Entity
        {
            entity.Layer = IsBoxesPyEtch() ? EtchLayer() : layer;
            // Black is a page's default ink, as a DXF's color 7 is, so like it black takes the
            // layer's white and stays visible on the CAD Converter's dark view.
            entity.Color = stroke is { } color && (color.ToArgb() & 0xFFFFFF) != 0 ? color : layer.Color;
            return entity;
        }

        private bool IsBoxesPyEtch() =>
            boxesPy && stroke is { } color && BoxesPyEtchStrokes.Any(e => e.ToArgb() == color.ToArgb());

        private Layer EtchLayer()
        {
            const string name = "ETCH";
            if (!layers.TryGetValue(name, out var layer))
            {
                layer = new Layer(name) { Color = Color.White, IsVisible = true };
                layers.Add(name, layer);
            }

            return layer;
        }

        /// <summary>Reads SVG's number grammar, where separators are optional ("1-2.5.5").</summary>
        private sealed class PathScanner
        {
            private readonly string text;
            private int position;

            public PathScanner(string text)
            {
                this.text = text;
            }

            public bool HasCommand
            {
                get
                {
                    SkipSeparators();
                    return position < text.Length && char.IsAsciiLetter(text[position]);
                }
            }

            public bool HasNumber
            {
                get
                {
                    SkipSeparators();
                    return position < text.Length
                        && (char.IsAsciiDigit(text[position]) || text[position] is '+' or '-' or '.');
                }
            }

            public char ReadCommand() => text[position++];

            public InvalidDataException Error() =>
                new InvalidDataException($"Malformed SVG path data at position {position}.");

            public Vector ReadPoint()
            {
                var x = ReadNumber();
                var y = ReadNumber();
                return new Vector(x, y);
            }

            public bool ReadFlag()
            {
                SkipSeparators();
                if (position >= text.Length || text[position] is not ('0' or '1'))
                    throw Error();
                return text[position++] == '1';
            }

            public double ReadNumber()
            {
                SkipSeparators();
                var begin = position;

                if (position < text.Length && text[position] is '+' or '-')
                    position++;
                var digits = SkipDigits();
                if (position < text.Length && text[position] == '.')
                {
                    position++;
                    digits += SkipDigits();
                }
                if (digits == 0)
                    throw Error();

                if (position < text.Length && text[position] is 'e' or 'E')
                {
                    var mark = position++;
                    if (position < text.Length && text[position] is '+' or '-')
                        position++;
                    if (SkipDigits() == 0)
                        position = mark;
                }

                return double.Parse(
                    text.AsSpan(begin, position - begin),
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture
                );
            }

            private int SkipDigits()
            {
                var begin = position;
                while (position < text.Length && char.IsAsciiDigit(text[position]))
                    position++;
                return position - begin;
            }

            private void SkipSeparators()
            {
                while (
                    position < text.Length
                    && (char.IsWhiteSpace(text[position]) || text[position] == ',')
                )
                    position++;
            }
        }
    }
}
