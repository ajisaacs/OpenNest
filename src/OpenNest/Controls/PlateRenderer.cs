using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.CompilerServices;
using OpenNest.Bending;
using OpenNest.CNC;
using OpenNest.CommonLines;
using OpenNest.CutOffs;
using OpenNest.Geometry;
using OpenNest.Labels;
using OpenNest.Math;

namespace OpenNest.Controls
{
    internal class PlateRenderer
    {
        private readonly PlateView view;

        // Cut-off segment ids from the last DrawParts, drawn by DrawCutOffs over the cut lines.
        private readonly List<(LayoutPart Part, string Id, bool Muted)> cutOffLabels = new();

        public PlateRenderer(PlateView view)
        {
            this.view = view;
        }

        public void DrawPlate(Graphics g)
        {
            var plate = view.DisplayPlate;
            if (plate.Outline != null)
            {
                DrawOutlinedPlate(g, plate);
                return;
            }

            var plateRect = new RectangleF
            {
                Width = view.LengthWorldToGui(plate.Size.Length),
                Height = view.LengthWorldToGui(plate.Size.Width),
            };

            var edgeSpacingRect = new RectangleF
            {
                Width = view.LengthWorldToGui(
                    plate.Size.Length - plate.EdgeSpacing.Left - plate.EdgeSpacing.Right
                ),
                Height = view.LengthWorldToGui(
                    plate.Size.Width - plate.EdgeSpacing.Top - plate.EdgeSpacing.Bottom
                ),
            };

            switch (plate.Quadrant)
            {
                case 1:
                    plateRect.Location = view.PointWorldToGraph(0, 0);
                    edgeSpacingRect.Location = view.PointWorldToGraph(
                        plate.EdgeSpacing.Left,
                        plate.EdgeSpacing.Bottom
                    );
                    break;

                case 2:
                    plateRect.Location = view.PointWorldToGraph(-plate.Size.Length, 0);
                    edgeSpacingRect.Location = view.PointWorldToGraph(
                        plate.EdgeSpacing.Left - plate.Size.Length,
                        plate.EdgeSpacing.Bottom
                    );
                    break;

                case 3:
                    plateRect.Location = view.PointWorldToGraph(
                        -plate.Size.Length,
                        -plate.Size.Width
                    );
                    edgeSpacingRect.Location = view.PointWorldToGraph(
                        plate.EdgeSpacing.Left - plate.Size.Length,
                        plate.EdgeSpacing.Bottom - plate.Size.Width
                    );
                    break;

                case 4:
                    plateRect.Location = view.PointWorldToGraph(0, -plate.Size.Width);
                    edgeSpacingRect.Location = view.PointWorldToGraph(
                        plate.EdgeSpacing.Left,
                        plate.EdgeSpacing.Bottom - plate.Size.Width
                    );
                    break;

                default:
                    return;
            }

            plateRect.Y -= plateRect.Height;
            edgeSpacingRect.Y -= edgeSpacingRect.Height;

            g.FillRectangle(view.ColorScheme.Gdi().LayoutFillBrush, plateRect);

            var viewBounds = view.GetViewBounds();

            if (!edgeSpacingRect.Contains(viewBounds))
            {
                g.DrawRectangle(
                    view.ColorScheme.Gdi().EdgeSpacingPen,
                    edgeSpacingRect.X,
                    edgeSpacingRect.Y,
                    edgeSpacingRect.Width,
                    edgeSpacingRect.Height
                );
            }

            g.DrawRectangle(
                view.ColorScheme.Gdi().LayoutOutlinePen,
                plateRect.X,
                plateRect.Y,
                plateRect.Width,
                plateRect.Height
            );
        }

        /// <summary>
        /// Draws every part in <paramref name="scheme"/>'s library style with its bend lines,
        /// without ids, selection or validation states.
        /// </summary>
        public void DrawLibraryParts(Graphics g, ColorScheme scheme)
        {
            using var bendPen = new Pen(scheme.LibraryBendColor, 1.5f) { DashStyle = DashStyle.Dash };
            foreach (var part in view.DisplayLayoutParts)
            {
                if (part.IsDirty)
                    part.UpdateView(view);
                part.DrawLibrary(g, scheme);
                DrawBendLines(g, part.BasePart, bendPen);
            }
        }

        public void DrawParts(Graphics g)
        {
            var viewBounds = view.GetViewBounds();
            var layoutParts = view.DisplayLayoutParts;
            cutOffLabels.Clear();
            // Under the heat layer every part shares one gray, so its hues mean only temperature.
            using var heatFill = !view.HasProposalDisplay && view.CutSimulation.ShowsHeat
                ? new SolidBrush(CutSimulationOverlay.HeatPartFill(view.ColorScheme.LayoutFillColor))
                : null;
            // Display-only parts are hatched and carry no cut number: they are never cut.
            using var displayOnlyFill = new HatchBrush(HatchStyle.BackwardDiagonal, DisplayOnlyHatchColor,
                DisplayOnlyBackColor);

            for (var i = 0; i < layoutParts.Count; ++i)
            {
                var part = layoutParts[i];

                if (part.IsDirty)
                    part.UpdateView(view);

                if (!part.DisplayBounds.IntersectsWith(viewBounds))
                    continue;

                var finding = view.ValidationOverlay.Finding;
                var muted = finding != null && finding.PartNumber != i + 1 && finding.OtherPartNumber != i + 1
                    || !view.HasProposalDisplay && view.CutSimulation.IsPartPending(i)
                    || view.MutedParts?.Contains(part.BasePart) == true;
                var number = view.PreviewSequence != null
                    && view.PreviewSequence.TryGetValue(part.BasePart, out var preview) ? preview : i + 1;
                if (part.BasePart.BaseDrawing.IsCutOff)
                {
                    part.Draw(g, muted, heatFill);
                    cutOffLabels.Add((part, number.ToString(), muted));
                }
                else if (!g.IsVisible(part.DisplayBounds))
                {
                    // Outside what needs painting, as nearly every part is in a frame of snow.
                }
                else if (part.BasePart.DisplayOnly)
                    part.Draw(g, muted, displayOnlyFill);
                else
                    part.Draw(g, number.ToString(), muted, heatFill);
                DrawBendLines(g, part.BasePart, muted);
                DrawEtchMarks(g, part.BasePart, muted);
            }

            var previewParts = view.PreviewParts;
            var previewBrush = view.PreviewBrush;
            var previewPen = view.PreviewPen;

            for (var i = 0; i < previewParts.Count; i++)
            {
                var part = previewParts[i];

                if (part.IsDirty)
                    part.UpdateView(view);

                var path = part.Path;
                if (!part.DisplayBounds.IntersectsWith(viewBounds))
                    continue;

                g.FillPath(previewBrush, path);
                part.DrawEtch(g);
                g.DrawPath(previewPen, path);
            }

            if (view.DrawOffset && view.DisplayPlate.PartSpacing > 0)
                DrawOffsetGeometry(g);

            if (view.DrawBounds && !view.HasProposalDisplay)
            {
                var bounds = view.SelectedParts.Select(p => p.BasePart).ToList().GetBoundingBox();
                DrawBox(g, bounds);
            }

            if (view.DrawRapid || view.HasProposalDisplay)
                DrawRapids(g);

            if (view.DrawPiercePoints)
                DrawAllPiercePoints(g);

            if (view.DrawCutDirection)
                DrawAllCutDirectionArrows(g);
        }

        // The grain marks as the post etches them (docs/grain-marks.md): the drops' when the setting
        // is on and those placed by hand, on a Plan Cutting proposal too: its preview carries the
        // cut-off definitions, settings and placed marks Apply leaves. Placed marks show on a plate
        // with no parts yet, though nothing is posted for one.
        public void DrawGrainMarks(Graphics g)
        {
            var plate = view.DisplayPlate;
            if (plate == null)
                return;
            var strokes = plate.Parts.Count > 0
                ? GrainMarks.Strokes(plate)
                : GrainMarks.PlacedSpots(plate).SelectMany(spot => GrainMarks.PlacedMark(plate, spot)).ToList();
            if (strokes.Count == 0)
                return;

            using var pen = new Pen(view.ColorScheme.EtchColor, 1.5f);
            foreach (var stroke in strokes)
                DrawStroke(g, pen, stroke);
        }

        public void DrawStroke(Graphics g, Pen pen, Stroke stroke)
        {
            var points = stroke.Points().Select(point => view.PointWorldToGraph(point)).ToArray();
            if (points.Length > 1)
                g.DrawLines(pen, points);
        }

        // Machine clamps are fixtures, not material: a hatched amber keep-out drawn over the
        // sheet and parts (translucent, so a part placed on a clamp stays visible). They take
        // part in no hit test, selection or sequencing.
        private static readonly Color DisplayOnlyHatchColor = Color.FromArgb(160, 120, 120, 120);
        private static readonly Color DisplayOnlyBackColor = Color.FromArgb(235, 235, 235);

        private static readonly Color ClampHatchColor = Color.FromArgb(150, 70, 80, 90);
        private static readonly Color ClampBackColor = Color.FromArgb(70, 230, 170, 40);
        private static readonly Color ClampOutlineColor = Color.FromArgb(220, 150, 100, 0);

        public void DrawClampZones(Graphics g)
        {
            var plate = view.DisplayPlate;
            if (plate == null || plate.ClampZones.Count == 0)
                return;

            // Zones are in plate coordinates (lower-left sheet corner); move them to the
            // sheet's place around the origin, as DrawPlate places the sheet itself.
            var left = plate.Quadrant is 2 or 3 ? -plate.Size.Length : 0;
            var bottom = plate.Quadrant is 3 or 4 ? -plate.Size.Width : 0;

            using var fill = new HatchBrush(HatchStyle.WideUpwardDiagonal, ClampHatchColor, ClampBackColor);
            using var pen = new Pen(ClampOutlineColor, 1.5f);

            foreach (var zone in plate.ClampZones)
            {
                var box = zone.Bounds.Translate(left, bottom);
                var rect = new RectangleF
                {
                    Location = view.PointWorldToGraph(box.Location),
                    Width = view.LengthWorldToGui(box.Length),
                    Height = view.LengthWorldToGui(box.Width),
                };
                rect.Y -= rect.Height;

                g.FillRectangle(fill, rect);
                g.DrawRectangle(pen, rect.X, rect.Y, rect.Width, rect.Height);
            }
        }

        private static readonly Color ObstacleHatchColor = Color.FromArgb(170, 120, 60, 60);
        private static readonly Color ObstacleBackColor = Color.FromArgb(60, 200, 80, 80);

        /// <summary>
        /// An irregular sheet: its outline filled as the sheet, obstacles hatched, and the
        /// usable area (the outline eroded by the largest edge spacing) in the edge-spacing pen,
        /// all placed in the plate's quadrant like the rectangle.
        /// </summary>
        private void DrawOutlinedPlate(Graphics g, Plate plate)
        {
            var outline = plate.Outline;
            var origin = outline.PlacementOrigin(plate.Quadrant);

            using var sheet = new GraphicsPath(FillMode.Alternate);
            sheet.AddPolygon(ToGraph(outline.Points, origin));
            foreach (var obstacle in outline.Obstacles)
                sheet.AddPolygon(ToGraph(obstacle, origin));
            g.FillPath(view.ColorScheme.Gdi().LayoutFillBrush, sheet);

            if (outline.Obstacles.Count > 0)
            {
                using var hatch = new HatchBrush(HatchStyle.WideUpwardDiagonal, ObstacleHatchColor, ObstacleBackColor);
                using var pen = new Pen(ObstacleHatchColor, 1.5f);
                foreach (var obstacle in outline.Obstacles)
                {
                    var points = ToGraph(obstacle, origin);
                    g.FillPolygon(hatch, points);
                    g.DrawPolygon(pen, points);
                }
            }

            var edge = System.Math.Max(System.Math.Max(plate.EdgeSpacing.Left, plate.EdgeSpacing.Right),
                System.Math.Max(plate.EdgeSpacing.Top, plate.EdgeSpacing.Bottom));
            if (edge > 0)
                foreach (var path in outline.Usable(edge, origin))
                    g.DrawPolygon(view.ColorScheme.Gdi().EdgeSpacingPen,
                        path.Select(p => view.PointWorldToGraph(p.x, p.y)).ToArray());

            g.DrawPath(view.ColorScheme.Gdi().LayoutOutlinePen, sheet);
        }

        private PointF[] ToGraph(IReadOnlyList<Vector> points, Vector origin) =>
            points.Select(p => view.PointWorldToGraph(p.X + origin.X, p.Y + origin.Y)).ToArray();

        // D8: a clamp taken off this sheet, by Auto Nest as a last resort or by hand (right-click).
        // Distinct from an active clamp - a
        // dashed gray outline and a small "remove" marker, still display + exclusion only
        // (no hit test, selection or sequencing).
        private static readonly Color RemovedClampOutlineColor = Color.FromArgb(200, 110, 110, 110);

        public void DrawRemovedClamps(Graphics g)
        {
            var plate = view.DisplayPlate;
            if (plate?.ClampRail == null || plate.RemovedClamps.Count == 0)
                return;

            var left = plate.Quadrant is 2 or 3 ? -plate.Size.Length : 0;
            var bottom = plate.Quadrant is 3 or 4 ? -plate.Size.Width : 0;

            using var pen = new Pen(RemovedClampOutlineColor, 1.5f) { DashStyle = DashStyle.Dash };
            using var font = new Font(FontFamily.GenericSansSerif, 7f);
            using var textBrush = new SolidBrush(RemovedClampOutlineColor);

            foreach (var zone in plate.ClampRail.ResolveFor(plate.Size, plate.Quadrant))
            {
                if (!plate.RemovedClamps.Contains(zone.Id))
                    continue;

                var box = zone.Bounds.Translate(left, bottom);
                var rect = new RectangleF
                {
                    Location = view.PointWorldToGraph(box.Location),
                    Width = view.LengthWorldToGui(box.Length),
                    Height = view.LengthWorldToGui(box.Width),
                };
                rect.Y -= rect.Height;

                g.DrawRectangle(pen, rect.X, rect.Y, rect.Width, rect.Height);
                g.DrawString("remove", font, textBrush, rect.X, rect.Y - font.GetHeight(g));
            }
        }

        // Scrap cut-off lines must stand out from the dark part outlines and the
        // sheet: a saturated orange-red dash, not another solid near-black line.
        private static readonly Color CutOffLineColor = Color.OrangeRed;

        private static readonly Color CommonLineColor = Color.FromArgb(0, 150, 136);

        // Each group's last derived spans, reused until a member moves, turns or is replaced.
        private readonly Dictionary<CommonLineGroup, (string State, CommonLineCheck Check)> commonLineChecks = new();

        /// <summary>
        /// Shared common-line spans as a dashed centerline; a member that no longer shares a span with
        /// its group is outlined in red (see docs/common-line-cutting.md).
        /// </summary>
        public void DrawCommonLines(Graphics g)
        {
            var plate = view.Plate;
            if (plate?.CommonLines is not { Count: > 0 } groups)
            {
                commonLineChecks.Clear();
                return;
            }
            using var pen = new Pen(CommonLineColor, 2.0f) { DashStyle = DashStyle.Dash };
            using var broken = new Pen(Color.Red, 2.0f);
            foreach (var stale in commonLineChecks.Keys.Where(group => !groups.Contains(group)).ToList())
                commonLineChecks.Remove(stale);
            foreach (var group in groups)
            {
                var state = group.Units + ";" + string.Join(";", group.Members.Select(m =>
                    $"{m.Location.X:R},{m.Location.Y:R},{m.Rotation:R},{RuntimeHelpers.GetHashCode(m.BaseDrawing.Program)}"));
                if (!commonLineChecks.TryGetValue(group, out var cached) || cached.State != state)
                {
                    cached = (state, CommonLineGeometry.Check(group));
                    commonLineChecks[group] = cached;
                }
                // A Z or L shared line is drawn through its corners, as it is cut.
                var cuts = CommonLineGeometry.Paths(cached.Check.Spans, group.Kerf,
                    group.Tolerances);
                foreach (var path in cuts)
                    for (var i = 1; i < path.Points.Count; i++)
                        DrawLine(g, path.Points[i - 1], path.Points[i], pen);
                foreach (var problem in cached.Check.Problems)
                    DrawBox(g, problem.Part.BoundingBox, broken);
            }
        }

        public void DrawCutOffs(Graphics g)
        {
            DrawCutOffLines(g);

            // Over the lines, on a disc of the line's color so the cut does not strike them through.
            // A disc of the plate's color read as a notch in any part edge the cut runs along.
            using var disc = new SolidBrush(CutOffLineColor);
            foreach (var (part, id, muted) in cutOffLabels)
                part.DrawLabel(g, id, muted ? Brushes.Gray : disc, Brushes.White);
            cutOffLabels.Clear();
        }

        private void DrawCutOffLines(Graphics g)
        {
            var plate = view.DisplayPlate;
            if (view.HasProposalDisplay)
            {
                DrawProposedCutOffs(g, plate);
                return;
            }
            if (plate?.CutOffs == null || plate.CutOffs.Count == 0)
                return;

            using var pen = new Pen(CutOffLineColor, 2.0f) { DashStyle = DashStyle.Dash };
            using var mutedPen = new Pen(Color.Gray, 2.0f) { DashStyle = DashStyle.Dash };
            using var selectedPen = new Pen(Color.FromArgb(0, 120, 255), 3.5f);

            foreach (var cutoff in plate.CutOffs)
            {
                var program = cutoff.Drawing?.Program;
                if (program == null || program.Codes.Count == 0)
                    continue;

                if (view.Selection.SelectedCutOffs.Contains(cutoff))
                {
                    DrawCutOffSegments(g, program, Vector.Zero, selectedPen);
                    continue;
                }
                if (view.CutSimulation.IsActive)
                {
                    // The simulator mutes parts the torch has not reached yet; each of the
                    // cut-off's trimmed segments is its own part, found by its drawing's reference.
                    for (var i = 0; i < plate.Parts.Count; i++)
                    {
                        var part = plate.Parts[i];
                        if (ReferenceEquals(part.BaseDrawing, cutoff.Drawing))
                            DrawCutOffSegments(g, part.Program, part.Location,
                                view.CutSimulation.IsPartPending(i) ? mutedPen : pen);
                    }
                    continue;
                }
                DrawCutOffSegments(g, program, Vector.Zero, pen);
            }
        }

        // The head-locked overcut past the sheet dashes too; selection hit-tests the same strokes.
        private void DrawCutOffSegments(Graphics g, Program program, Vector offset, Pen pen)
        {
            foreach (var stroke in CutOff.CutStrokes(program, offset))
                DrawLine(g, stroke.StartPoint, stroke.EndPoint, pen);
        }

        /// <summary>
        /// A proposal preview's cut-offs are drawn from its cut-off parts (it carries definitions only
        /// for the grain marks): each cut-off part's own (absolute) cutting moves in the same dashed style.
        /// </summary>
        private void DrawProposedCutOffs(Graphics g, Plate plate)
        {
            if (plate == null)
                return;

            using var pen = new Pen(CutOffLineColor, 2.0f) { DashStyle = DashStyle.Dash };

            foreach (var part in plate.Parts)
            {
                var program = part.BaseDrawing.IsCutOff ? part.Program : null;
                if (program == null || program.Mode != Mode.Absolute)
                    continue;

                Vector? position = null;
                foreach (var code in program.Codes)
                {
                    if (code is not Motion motion)
                        continue;
                    var end = motion.EndPoint + part.Location;
                    if (motion is LinearMove && position is { } start)
                        DrawLine(g, start, end, pen);
                    position = end;
                }
            }
        }

        public void DrawActiveWorkArea(Graphics g)
        {
            var workArea = view.ActiveWorkArea;
            if (workArea == null)
                return;

            var rect = new RectangleF
            {
                Location = view.PointWorldToGraph(workArea.Location),
                Width = view.LengthWorldToGui(workArea.Length),
                Height = view.LengthWorldToGui(workArea.Width),
            };
            rect.Y -= rect.Height;

            using var pen = new Pen(Color.Red, 1.5f) { DashStyle = DashStyle.Dash };
            g.DrawRectangle(pen, rect.X, rect.Y, rect.Width, rect.Height);
        }

        private static readonly Color[] PriorityFills =
        {
            Color.FromArgb(60, Color.LimeGreen),
            Color.FromArgb(60, Color.Gold),
            Color.FromArgb(60, Color.Salmon),
        };

        private static readonly Color[] PriorityBorders =
        {
            Color.FromArgb(180, Color.Green),
            Color.FromArgb(180, Color.DarkGoldenrod),
            Color.FromArgb(180, Color.DarkRed),
        };

        public void DrawDebugRemnants(Graphics g)
        {
            var remnants = view.DebugRemnants;
            if (remnants == null || remnants.Count == 0)
                return;

            for (var i = 0; i < remnants.Count; i++)
            {
                var box = remnants[i];
                var loc = view.PointWorldToGraph(box.Location);
                var w = view.LengthWorldToGui(box.Length);
                var h = view.LengthWorldToGui(box.Width);
                var rect = new RectangleF(loc.X, loc.Y - h, w, h);

                var priority =
                    view.DebugRemnantPriorities != null && i < view.DebugRemnantPriorities.Count
                        ? System.Math.Min(view.DebugRemnantPriorities[i], 2)
                        : 0;

                using var brush = new SolidBrush(PriorityFills[priority]);
                g.FillRectangle(brush, rect);

                using var pen = new Pen(PriorityBorders[priority], 1.5f);
                g.DrawRectangle(pen, rect.X, rect.Y, rect.Width, rect.Height);

                var label = $"P{priority} {box.Width:F1}x{box.Length:F1}";
                using var font = new Font("Segoe UI", 8f);
                using var sf = new StringFormat
                {
                    Alignment = StringAlignment.Center,
                    LineAlignment = StringAlignment.Center,
                };
                g.DrawString(label, font, Brushes.Black, rect, sf);
            }
        }

        // Bend lines are colored by how they run against the sheet's grain, as a traffic light:
        // across the grain (preferred) is green, at an angle yellow, with the grain (worst, it
        // can crack) red. Each also has its own dash pattern, so they can be told apart on any
        // part color and without relying on hue alone.
        private static readonly Color AcrossGrainBendColor = Color.Lime;
        private static readonly Color WithGrainBendColor = Color.Red;
        private static readonly Color OtherGrainBendColor = Color.Yellow;

        // Drawn under each bend line so a bright line still shows on a light part color.
        private static readonly Color BendLineOutlineColor = Color.FromArgb(150, 0, 0, 0);
        private const float BendLineWidth = 2f;
        private const float BendLineOutlineWidth = 4f;

        internal static DashStyle BendGrainDash(BendGrainKind kind) => kind switch
        {
            BendGrainKind.WithGrain => DashStyle.DashDot,
            BendGrainKind.Other => DashStyle.Dot,
            _ => DashStyle.Dash,
        };

        internal static Color BendGrainColor(BendGrainKind kind) => kind switch
        {
            BendGrainKind.WithGrain => WithGrainBendColor,
            BendGrainKind.Other => OtherGrainBendColor,
            _ => AcrossGrainBendColor,
        };

        private void DrawBendLines(Graphics g, Part part, bool muted)
        {
            if (
                !view.ShowBendLines
                || part.BaseDrawing.Bends == null
                || part.BaseDrawing.Bends.Count == 0
            )
                return;

            var plate = view.DisplayPlate;
            using var pen = new Pen(Color.Gray, BendLineWidth);
            using var outline = new Pen(BendLineOutlineColor, BendLineOutlineWidth);

            foreach (var bend in part.BaseDrawing.Bends)
            {
                // Without a plate there is no grain to compare with: plain bend color.
                var kind = plate == null
                    ? BendGrainKind.AcrossGrain
                    : BendGrain.Classify(bend, part.Rotation, plate.GrainAngle);
                pen.Color = muted ? Color.Gray : BendGrainColor(kind);
                pen.DashStyle = BendGrainDash(kind);
                if (!muted)
                    DrawBendLine(g, part, bend, outline);
                DrawBendLine(g, part, bend, pen);
            }
        }

        private void DrawBendLines(Graphics g, Part part, Pen bendPen)
        {
            if (part.BaseDrawing.Bends == null)
                return;

            foreach (var bend in part.BaseDrawing.Bends)
                DrawBendLine(g, part, bend, bendPen);
        }

        private void DrawBendLine(Graphics g, Part part, Bend bend, Pen bendPen)
        {
            var pt1 = view.PointWorldToGraph(BendToWorld(part, bend.StartPoint));
            var pt2 = view.PointWorldToGraph(BendToWorld(part, bend.EndPoint));

            g.DrawLine(bendPen, pt1, pt2);
        }

        /// <summary>
        /// Maps a bend point to world space. Bends stay in the drawing's source frame while the
        /// program is moved by -<c>Source.Offset</c>, so the offset comes off before placing.
        /// </summary>
        internal static Vector BendToWorld(Part part, Vector point)
        {
            var local = point - part.BaseDrawing.Source.Offset;
            if (part.Rotation != 0)
                local = local.Rotate(part.Rotation);
            return local + part.Location;
        }

        private void DrawEtchMarks(Graphics g, Part part, bool muted)
        {
            if (
                !view.ShowBendLines
                || part.BaseDrawing.Bends == null
                || part.BaseDrawing.Bends.Count == 0
            )
                return;

            using var etchPen = new Pen(muted ? Color.Gray : Color.Green, 1.5f);
            var etchLength = 1.0;

            foreach (var bend in part.BaseDrawing.Bends)
            {
                if (bend.Direction != BendDirection.Up)
                    continue;

                var start = BendToWorld(part, bend.StartPoint);
                var end = BendToWorld(part, bend.EndPoint);

                var length = bend.Length;
                var angle = bend.StartPoint.AngleTo(bend.EndPoint) + part.Rotation;

                if (length < etchLength * 3.0)
                {
                    var pt1 = view.PointWorldToGraph(start);
                    var pt2 = view.PointWorldToGraph(end);
                    g.DrawLine(etchPen, pt1, pt2);
                }
                else
                {
                    var dx = System.Math.Cos(angle) * etchLength;
                    var dy = System.Math.Sin(angle) * etchLength;

                    var s1 = view.PointWorldToGraph(start);
                    var e1 = view.PointWorldToGraph(new Vector(start.X + dx, start.Y + dy));
                    g.DrawLine(etchPen, s1, e1);

                    var s2 = view.PointWorldToGraph(end);
                    var e2 = view.PointWorldToGraph(new Vector(end.X - dx, end.Y - dy));
                    g.DrawLine(etchPen, s2, e2);
                }
            }
        }

        private void DrawOffsetGeometry(Graphics g)
        {
            var layoutParts = view.DisplayLayoutParts;
            using var offsetPen = new Pen(Color.FromArgb(120, 255, 100, 100));

            for (var i = 0; i < layoutParts.Count; i++)
            {
                var layoutPart = layoutParts[i];

                if (layoutPart.IsDirty)
                    layoutPart.UpdateView(view);

                layoutPart.UpdateOffset(view.DisplayPlate.PartSpacing, view.OffsetTolerance, view.Matrix);

                if (layoutPart.OffsetPath != null)
                    g.DrawPath(offsetPen, layoutPart.OffsetPath);
            }
        }

        // The cut simulator's head-raised travel color (CutSimulationOverlay.TrailPens.RaisedRapid).
        private static readonly Color RaisedRapidColor = Color.FromArgb(220, 0, 170, 110);

        private void DrawRapids(Graphics g)
        {
            var pen = view.ColorScheme.Gdi().RapidPen;
            // Display-only parts are never cut, so nothing travels to them.
            var segments = RapidEnumerator.Enumerate(view.DisplayPlate.CutParts);
            foreach (var segment in segments)
            {
                if (!segment.HeadRaised)
                    DrawLine(g, segment.From, segment.To, pen);
            }

            // Head-raised travel on top, green and dash-dotted as the cut simulator draws it.
            using var raisedPen = new Pen(RaisedRapidColor, 2f) { DashStyle = DashStyle.DashDot };
            foreach (var segment in segments)
            {
                if (segment.HeadRaised)
                    DrawLine(g, segment.From, segment.To, raisedPen);
            }
        }

        private void DrawAllPiercePoints(Graphics g)
        {
            using var brush = new SolidBrush(Color.Red);
            using var pen = new Pen(Color.DarkRed, 1f);

            for (var i = 0; i < view.DisplayPlate.Parts.Count; ++i)
            {
                var part = view.DisplayPlate.Parts[i];
                if (part.DisplayOnly)
                    continue;
                var pgm = part.Program;
                var pos = part.Location;
                DrawProgramPiercePoints(g, pgm, part.Location, ref pos, brush, pen);
            }
        }

        private void DrawProgramPiercePoints(
            Graphics g,
            Program pgm,
            Vector basePos,
            ref Vector pos,
            Brush brush,
            Pen pen
        )
        {
            for (var i = 0; i < pgm.Length; ++i)
            {
                var code = pgm[i];

                if (code.Type == CodeType.SubProgramCall)
                {
                    var subpgm = (SubProgramCall)code;
                    if (subpgm.Program != null)
                    {
                        var holeBase = basePos + subpgm.Offset;
                        pos = holeBase;
                        DrawProgramPiercePoints(g, subpgm.Program, holeBase, ref pos, brush, pen);
                    }
                }
                else
                {
                    var motion = code as Motion;
                    if (motion == null)
                        continue;

                    var endpt =
                        pgm.Mode == Mode.Incremental
                            ? motion.EndPoint + pos
                            : motion.EndPoint + basePos;

                    if (code.Type == CodeType.RapidMove)
                    {
                        var pt = view.PointWorldToGraph(endpt);
                        var radius = 2f;
                        g.FillEllipse(brush, pt.X - radius, pt.Y - radius, radius * 2, radius * 2);
                        g.DrawEllipse(pen, pt.X - radius, pt.Y - radius, radius * 2, radius * 2);
                    }

                    pos = endpt;
                }
            }
        }

        private void DrawAllCutDirectionArrows(Graphics g)
        {
            using var pen = new Pen(Color.FromArgb(60, 60, 60), 1.5f);

            var arrowSpacingWorld = view.LengthGuiToWorld(60f);
            var arrowSize = 6f;

            for (var i = 0; i < view.DisplayPlate.Parts.Count; ++i)
            {
                var part = view.DisplayPlate.Parts[i];
                if (part.DisplayOnly)
                    continue;
                var pgm = part.Program;
                var pos = part.Location;
                CutDirectionArrows.DrawProgram(
                    g,
                    view,
                    pgm,
                    ref pos,
                    pen,
                    arrowSpacingWorld,
                    arrowSize
                );
            }
        }

        private void DrawLine(Graphics g, Vector pt1, Vector pt2, Pen pen)
        {
            var point1 = view.PointWorldToGraph(pt1);
            var point2 = view.PointWorldToGraph(pt2);

            g.DrawLine(pen, point1, point2);
        }

        private void DrawBox(Graphics g, Box box) => DrawBox(g, box, view.ColorScheme.Gdi().BoundingBoxPen);

        private void DrawBox(Graphics g, Box box, Pen pen)
        {
            var rect = new RectangleF
            {
                Location = view.PointWorldToGraph(box.Location),
                Width = view.LengthWorldToGui(box.Length),
                Height = view.LengthWorldToGui(box.Width),
            };

            g.DrawRectangle(
                pen,
                rect.X,
                rect.Y - rect.Height,
                rect.Width,
                rect.Height
            );
        }
    }
}
