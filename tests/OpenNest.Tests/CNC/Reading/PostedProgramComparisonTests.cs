using System.Diagnostics;
using System.Globalization;
using OpenNest.CNC;
using OpenNest.CNC.Reading;
using OpenNest.Geometry;

namespace OpenNest.Tests.CNC.Reading;

public class PostedProgramComparisonTests
{
    // ---- Builders ----

    /// <summary>
    /// A closed polygon cut through <paramref name="corners"/> in order, starting on the edge from
    /// corner <paramref name="startEdge"/> at <paramref name="startFraction"/> along it, with a
    /// straight lead-in of <paramref name="leadin"/> square to that edge.
    /// </summary>
    private static PostedCut Polygon(
        Vector[] corners,
        int startEdge = 0,
        double startFraction = 0.5,
        double leadin = 0.25,
        string condition = "L4",
        PostedCompensation compensation = PostedCompensation.Left,
        int line = 0)
    {
        var count = corners.Length;
        var from = corners[startEdge % count];
        var to = corners[(startEdge + 1) % count];
        var start = from + (to - from) * startFraction;
        var along = (to - from).Normalize();
        var pierce = start + new Vector(along.Y, -along.X) * leadin;

        var cut = new PostedCut
        {
            Kind = PostedCutKind.Through,
            Pierce = pierce,
            Condition = condition,
            Compensation = compensation,
            FirstLine = line,
        };
        cut.Moves.Add(new LinearMove(start) { Layer = LayerType.Leadin });
        for (var i = 1; i <= count; i++)
        {
            var corner = corners[(startEdge + i) % count];
            if (corner.DistanceTo(start) > 1e-12)
                cut.Moves.Add(new LinearMove(corner) { Layer = LayerType.Cut });
        }
        cut.Moves.Add(new LinearMove(start) { Layer = LayerType.Cut });
        return cut;
    }

    private static Vector[] Rectangle(double x, double y, double width, double height, bool clockwise = false)
    {
        var corners = new[]
        {
            new Vector(x, y),
            new Vector(x + width, y),
            new Vector(x + width, y + height),
            new Vector(x, y + height),
        };
        return clockwise ? corners.Reverse().ToArray() : corners;
    }

    /// <summary>A circle cut from a lead-in starting at its center, as one arc or two halves.</summary>
    private static PostedCut Circle(
        Vector center,
        double radius,
        double startAngle = 0,
        bool halves = false,
        RotationType rotation = RotationType.CCW,
        string condition = "L4")
    {
        var start = new Vector(
            center.X + radius * System.Math.Cos(startAngle),
            center.Y + radius * System.Math.Sin(startAngle));
        var cut = new PostedCut
        {
            Kind = PostedCutKind.Through,
            Pierce = center,
            Condition = condition,
            Compensation = rotation == RotationType.CCW ? PostedCompensation.Right : PostedCompensation.Left,
        };
        cut.Moves.Add(new LinearMove(start) { Layer = LayerType.Leadin });
        if (halves)
        {
            var opposite = center * 2 - start;
            cut.Moves.Add(new ArcMove(opposite, center, rotation) { Layer = LayerType.Cut });
        }
        cut.Moves.Add(new ArcMove(start, center, rotation) { Layer = LayerType.Cut });
        return cut;
    }

    private static PostedSheet Sheet(int quantity, params PostedCut[] cuts)
    {
        var sheet = new PostedSheet { Length = 120, Width = 60, Quantity = quantity };
        for (var i = 0; i < cuts.Length; i++)
        {
            var part = new PostedPart { Name = $"SYN-{i + 1}", Number = i + 1 };
            part.Cuts.Add(cuts[i]);
            sheet.Parts.Add(part);
        }
        return sheet;
    }

    private static PostedProgram Program(string source, params PostedSheet[] sheets)
    {
        var program = new PostedProgram { SourceName = source, Name = "N26-0001", MaterialCode = "MSN" };
        program.Sheets.AddRange(sheets);
        return program;
    }

    private static PostedProgram Program(string source, params PostedCut[] cuts) =>
        Program(source, Sheet(1, cuts));

    private static PostedCut[] Layout(int startEdge = 0, double startFraction = 0.5) => new[]
    {
        Polygon(Rectangle(1, 1, 4, 2), startEdge, startFraction),
        Polygon(Rectangle(10, 1, 3, 3), startEdge, startFraction),
        Circle(new Vector(20, 5), 1.5),
        Polygon(Rectangle(30, 10, 6, 1), startEdge, startFraction, condition: "L5"),
    };

    // ---- Matching ----

    [Fact]
    public void Identical_programs_match_every_contour_with_no_differences()
    {
        var result = PostedProgramComparison.Compare(Program("a.cnc", Layout()), Program("b.cnc", Layout()));

        Assert.Equal(4, result.Pairs.Count);
        Assert.All(result.Pairs, pair => Assert.Equal(PostedContourMatch.Exact, pair.Match));
        Assert.Empty(result.UnmatchedA);
        Assert.Empty(result.UnmatchedB);
        Assert.Equal(0, result.ConditionDifferences);
        Assert.Equal(0, result.CompensationDifferences);
        Assert.Equal(0, result.DirectionDifferences);
        Assert.Equal(0, result.PiercesMoved);
        Assert.Equal(0, result.LeadinDifferences);
        Assert.Equal(4, result.Order.SameRank);
        Assert.Equal(1.0, result.Order.Spearman!.Value, 9);
        Assert.Empty(result.Notes);
        Assert.Equal("a.cnc", result.LabelA);
        Assert.Equal("b.cnc", result.LabelB);
    }

    [Fact]
    public void A_start_point_moved_along_an_edge_still_matches_and_reports_the_pierce_moved()
    {
        var a = Program("a", Layout(startEdge: 0, startFraction: 0.5));
        var b = Program("b", Layout(startEdge: 2, startFraction: 0.25));

        var result = PostedProgramComparison.Compare(a, b);

        Assert.Equal(4, result.Pairs.Count);
        Assert.All(result.Pairs, pair => Assert.Equal(PostedContourMatch.Exact, pair.Match));
        Assert.Equal(3, result.PiercesMoved); // the circle's pierce stays at its center
        var first = result.Pairs[0];
        // 4 x 2 rectangle at (1,1): A pierces 0.25 below (3,1); B pierces 0.25 above (4,3).
        Assert.Equal(new Vector(3, 0.75).DistanceTo(new Vector(4, 3.25)), first.PierceDistance, 9);
        Assert.Equal(0, result.DirectionDifferences);
    }

    [Fact]
    public void A_start_point_on_a_corner_matches_one_mid_edge()
    {
        var a = Program("a", Polygon(Rectangle(1, 1, 4, 2), 1, 0.0));
        var b = Program("b", Polygon(Rectangle(1, 1, 4, 2), 3, 0.6));

        var result = PostedProgramComparison.Compare(a, b);

        Assert.Single(result.Pairs);
        Assert.Equal(PostedContourMatch.Exact, result.Pairs[0].Match);
    }

    [Fact]
    public void Reversed_direction_is_matched_and_counted()
    {
        var a = Program("a", Polygon(Rectangle(1, 1, 4, 2)));
        var b = Program("b", Polygon(Rectangle(1, 1, 4, 2, clockwise: true)));

        var result = PostedProgramComparison.Compare(a, b);

        var pair = Assert.Single(result.Pairs);
        Assert.False(pair.SameDirection);
        Assert.Equal(PostedWinding.CounterClockwise, pair.A.Winding);
        Assert.Equal(PostedWinding.Clockwise, pair.B.Winding);
        Assert.Equal(1, result.DirectionDifferences);
    }

    [Fact]
    public void Different_condition_and_compensation_are_counted()
    {
        var a = Program("a", Polygon(Rectangle(1, 1, 4, 2), condition: "L4"), Circle(new Vector(10, 10), 1));
        var b = Program(
            "b",
            Polygon(Rectangle(1, 1, 4, 2), condition: "L5", compensation: PostedCompensation.Right),
            Circle(new Vector(10, 10), 1, condition: "l4"));

        var result = PostedProgramComparison.Compare(a, b);

        Assert.Equal(2, result.Pairs.Count);
        Assert.Equal(1, result.ConditionDifferences); // case is ignored
        Assert.Equal(1, result.CompensationDifferences);
        Assert.False(result.Pairs[0].SameCondition);
        Assert.True(result.Pairs[1].SameCondition);
    }

    [Fact]
    public void A_different_cut_order_gives_rank_differences()
    {
        var cuts = Enumerable.Range(0, 4).Select(i => Polygon(Rectangle(i * 10, 1, 4, 2))).ToArray();
        var reversed = Enumerable.Range(0, 4).Reverse().Select(i => Polygon(Rectangle(i * 10, 1, 4, 2))).ToArray();

        var result = PostedProgramComparison.Compare(Program("a", cuts), Program("b", reversed));

        Assert.Equal(4, result.Pairs.Count);
        Assert.Equal(new[] { 3, 1, -1, -3 }, result.Pairs.Select(pair => pair.RankDifference));
        Assert.Equal(0, result.Order.SameRank);
        Assert.Equal(2.0, result.Order.MeanAbsRankDifference, 9);
        Assert.Equal(3, result.Order.MaxAbsRankDifference);
        Assert.Equal(-1.0, result.Order.Spearman!.Value, 9);
    }

    [Fact]
    public void Extra_and_missing_contours_are_listed()
    {
        var a = Program("a", Layout());
        var cutsB = Layout().Take(3).Append(Polygon(Rectangle(50, 50, 2, 2), line: 77)).ToArray();
        var b = Program("b", cutsB);

        var result = PostedProgramComparison.Compare(a, b);

        Assert.Equal(3, result.Pairs.Count);
        var onlyA = Assert.Single(result.UnmatchedA);
        Assert.Equal("SYN-4", onlyA.PartName);
        Assert.Equal(3, onlyA.CutIndex);
        var onlyB = Assert.Single(result.UnmatchedB);
        Assert.Equal(77, onlyB.Cut.FirstLine);
        Assert.Equal(new Vector(51, 51), onlyB.Center);
        Assert.Equal(1, result.Sheets[0].OnlyA);
        Assert.Equal(1, result.Sheets[0].OnlyB);
    }

    [Fact]
    public void A_full_circle_matches_two_half_arcs_started_elsewhere()
    {
        var a = Program("a", Circle(new Vector(5, 5), 2, startAngle: 0));
        var b = Program("b", Circle(new Vector(5, 5), 2, startAngle: 1.2, halves: true));

        var result = PostedProgramComparison.Compare(a, b);

        var pair = Assert.Single(result.Pairs);
        Assert.Equal(PostedContourMatch.Exact, pair.Match);
        Assert.Equal(2 * System.Math.PI * 2, pair.A.Length, 9);
        Assert.Equal(2 * System.Math.PI * 2, pair.B.Length, 9);
        Assert.Equal(new Vector(5, 5), pair.A.Center);
        Assert.True(pair.SameDirection);
        Assert.False(pair.PierceMoved);
    }

    [Fact]
    public void Concentric_circles_of_different_radius_do_not_match()
    {
        var result = PostedProgramComparison.Compare(
            Program("a", Circle(new Vector(5, 5), 2)),
            Program("b", Circle(new Vector(5, 5), 2.1)));

        Assert.Empty(result.Pairs);
        Assert.Single(result.UnmatchedA);
        Assert.Single(result.UnmatchedB);
    }

    [Fact]
    public void A_circle_cut_as_many_short_lines_is_a_near_match()
    {
        var center = new Vector(5, 5);
        var cut = new PostedCut { Kind = PostedCutKind.Through, Pierce = center, Condition = "L4" };
        cut.Moves.Add(new LinearMove(new Vector(7, 5)) { Layer = LayerType.Leadin });
        for (var degree = 1; degree <= 360; degree++)
        {
            var angle = degree * System.Math.PI / 180;
            var point = degree == 360
                ? new Vector(7, 5)
                : new Vector(5 + 2 * System.Math.Cos(angle), 5 + 2 * System.Math.Sin(angle));
            cut.Moves.Add(new LinearMove(point) { Layer = LayerType.Cut });
        }

        var result = PostedProgramComparison.Compare(Program("a", Circle(center, 2)), Program("b", cut));

        var pair = Assert.Single(result.Pairs);
        Assert.Equal(PostedContourMatch.Near, pair.Match);
        Assert.Equal(1, result.NearMatched);
    }

    [Fact]
    public void Open_cuts_match_by_their_ends_in_either_direction()
    {
        static PostedCut Line(Vector from, Vector to)
        {
            var cut = new PostedCut { Kind = PostedCutKind.Open, Pierce = from };
            cut.Moves.Add(new LinearMove(to) { Layer = LayerType.Cut });
            return cut;
        }

        var result = PostedProgramComparison.Compare(
            Program("a", Line(new Vector(0, 30), new Vector(60, 30))),
            Program("b", Line(new Vector(60, 30), new Vector(0, 30))));

        var pair = Assert.Single(result.Pairs);
        Assert.False(pair.A.IsClosed);
        Assert.Equal(PostedWinding.Open, pair.A.Winding);
        Assert.False(pair.SameDirection);
        Assert.Equal(60, pair.PierceDistance, 9);
    }

    // ---- Totals ----

    [Fact]
    public void Lengths_rapids_and_raises_add_up_on_a_small_sheet()
    {
        // 1 x 1 squares started on a corner, lead-in 0.25 straight up into the corner.
        PostedCut Square(double x, bool raised, bool leadout)
        {
            var cut = Polygon(Rectangle(x, 1, 1, 1), 0, 0.0, leadin: 0.25);
            cut.RaisedBefore = raised;
            if (leadout)
                cut.Moves.Add(new LinearMove(new Vector(x - 0.1, 1)) { Layer = LayerType.Leadout });
            return cut;
        }

        var etch = new PostedCut { Kind = PostedCutKind.Mark, Pierce = new Vector(10, 1), Condition = "E1" };
        etch.Moves.Add(new LinearMove(new Vector(10, 2)) { Layer = LayerType.Scribe });

        // Ends: (0.9,1) -> pierce (4,0.75), raised; end (4,1) -> pierce (6,0.75); end (6,1) -> (10,1).
        var program = Program("a", Square(1, false, true), Square(4, true, false), Square(6, false, false), etch);

        var result = PostedProgramComparison.Compare(program, Program("b", Layout()));
        var totals = result.TotalsA;

        Assert.Equal(4, totals.Cuts);
        Assert.Equal(4, totals.Parts);
        Assert.Equal(3, totals.Pierces);
        Assert.Equal(1, totals.EtchMarks);
        Assert.Equal(3, totals.CutsByKind[PostedCutKind.Through]);
        Assert.Equal(1, totals.CutsByKind[PostedCutKind.Mark]);
        Assert.Equal(3, totals.CutsByCondition["L4"]);
        Assert.Equal(1, totals.CutsByCondition["E1"]);
        Assert.Equal(12, totals.CutLength, 9);
        Assert.Equal(0.75, totals.LeadinLength, 9);
        Assert.Equal(0.1, totals.LeadoutLength, 9);
        Assert.Equal(1, totals.EtchLength, 9);
        Assert.Equal(1.25, totals.FirstRapidLength, 9);

        var raisedRapid = System.Math.Sqrt(3.1 * 3.1 + 0.25 * 0.25);
        var secondRapid = System.Math.Sqrt(2 * 2 + 0.25 * 0.25);
        Assert.Equal(raisedRapid + secondRapid + 4, totals.RapidLength, 9);
        Assert.Equal(3, totals.Rapids);
        Assert.Equal(1, totals.HeadRaises);
        Assert.Equal(4, totals.LongestUnraisedRapid, 9);
    }

    [Fact]
    public void Sheet_quantities_multiply_the_run_totals_and_differences_are_noted()
    {
        var a = Program(
            "a",
            Sheet(3, Polygon(Rectangle(1, 1, 4, 2)), Circle(new Vector(10, 10), 1)),
            Sheet(1, Polygon(Rectangle(1, 1, 2, 2))));
        var b = Program("b", Sheet(2, Polygon(Rectangle(1, 1, 4, 2)), Circle(new Vector(10, 10), 1)));

        var result = PostedProgramComparison.Compare(a, b);

        Assert.Equal(2, result.TotalsA.Sheets);
        Assert.Equal(3, result.TotalsA.Cuts);
        Assert.Equal(4, result.RunTotalsA.Sheets);
        Assert.Equal(7, result.RunTotalsA.Cuts);
        Assert.Equal(3 * (12 + 2 * System.Math.PI) + 8, result.RunTotalsA.CutLength, 9);
        Assert.Equal(4, result.RunTotalsB.Cuts);
        Assert.Equal(2, result.Sheets.Count);
        Assert.Null(result.Sheets[1].SheetB);
        Assert.Equal(2, result.Pairs.Count);
        var onlyA = Assert.Single(result.UnmatchedA);
        Assert.Equal(1, onlyA.SheetIndex);
        Assert.Contains(result.Notes, note => note.Contains("Sheet counts differ"));
        Assert.Contains(result.Notes, note => note.Contains("quantities differ"));
    }

    // ---- Units and tolerance ----

    [Fact]
    public void Millimeter_programs_use_the_millimeter_tolerance()
    {
        var a = Program("a", Polygon(Rectangle(10, 10, 100, 50)));
        a.Units = Units.Millimeters;
        var shifted = Polygon(Rectangle(10.03, 10.03, 100, 50));
        shifted.Pierce = a.Sheets[0].Cuts.First().Pierce + new Vector(0.03, 0.03);
        var b = Program("b", shifted);
        b.Units = Units.Millimeters;

        var result = PostedProgramComparison.Compare(a, b);

        Assert.Equal(0.05, result.Tolerance);
        Assert.Single(result.Pairs);
        Assert.Equal(0, result.PiercesMoved);

        var inches = PostedProgramComparison.Compare(
            Program("a", Polygon(Rectangle(10, 10, 100, 50))),
            Program("b", Polygon(Rectangle(10.03, 10.03, 100, 50))));
        Assert.Equal(0.002, inches.Tolerance);
        Assert.Empty(inches.Pairs);
    }

    [Fact]
    public void A_program_in_other_units_is_converted()
    {
        var a = Program("a", Layout());
        var b = Program("b", Layout().Select(cut => Scaled(cut, 25.4)).ToArray());
        b.Units = Units.Millimeters;
        b.Sheets[0].Length *= 25.4;
        b.Sheets[0].Width *= 25.4;

        var result = PostedProgramComparison.Compare(a, b);

        Assert.Equal(Units.Inches, result.Units);
        Assert.Equal(4, result.Pairs.Count);
        Assert.Equal(result.TotalsA.CutLength, result.TotalsB.CutLength, 6);
        Assert.Contains(result.Notes, note => note.Contains("converted"));
        Assert.DoesNotContain(result.Notes, note => note.Contains("sizes differ"));
    }

    private static PostedCut Scaled(PostedCut cut, double factor)
    {
        var scaled = new PostedCut
        {
            Kind = cut.Kind,
            Pierce = cut.Pierce * factor,
            Condition = cut.Condition,
            Compensation = cut.Compensation,
        };
        foreach (var move in cut.Moves)
        {
            scaled.Moves.Add(move switch
            {
                ArcMove arc => new ArcMove(arc.EndPoint * factor, arc.CenterPoint * factor, arc.Rotation) { Layer = arc.Layer },
                LinearMove line => new LinearMove(line.EndPoint * factor) { Layer = line.Layer },
                _ => throw new InvalidOperationException(),
            });
        }
        return scaled;
    }

    // ---- Scale ----

    [Fact]
    public void Two_thousand_contours_compare_well_under_a_second()
    {
        PostedCut[] Grid(bool shuffle)
        {
            var cuts = new List<PostedCut>();
            for (var row = 0; row < 40; row++)
            {
                for (var column = 0; column < 50; column++)
                {
                    var x = column * 2.4;
                    var y = row * 1.5;
                    cuts.Add((row + column) % 2 == 0
                        ? Polygon(Rectangle(x, y, 2, 1), shuffle ? 2 : 0, shuffle ? 0.3 : 0.5)
                        : Circle(new Vector(x + 1, y + 0.6), 0.5, shuffle ? 2.0 : 0, halves: shuffle));
                }
            }
            if (shuffle)
                cuts.Reverse();
            return cuts.ToArray();
        }

        var a = Program("a", Grid(false));
        var b = Program("b", Grid(true));
        PostedProgramComparison.Compare(a, b); // warm up the JIT

        var stopwatch = Stopwatch.StartNew();
        var result = PostedProgramComparison.Compare(a, b);
        var text = PostedProgramComparisonReport.ToText(result);
        var csv = PostedProgramComparisonReport.ToCsv(result);
        stopwatch.Stop();

        Assert.Equal(2000, result.Pairs.Count);
        Assert.Empty(result.UnmatchedA);
        Assert.Equal(0, result.NearMatched);
        Assert.True(stopwatch.ElapsedMilliseconds < 1000, $"took {stopwatch.ElapsedMilliseconds} ms");
        Assert.NotEmpty(text);
        Assert.NotEmpty(csv);
    }

    // ---- Reports ----

    [Fact]
    public void The_text_report_shows_the_key_numbers()
    {
        var a = Program("ours.cnc", Layout());
        var b = Program("theirs.cnc", Layout(startEdge: 1, startFraction: 0.2).Reverse().ToArray());

        var result = PostedProgramComparison.Compare(a, b);
        var text = PostedProgramComparisonReport.ToText(result, new[] { ("Estimated time (min)", "1.50", "1.75") });

        Assert.Contains("A: ours.cnc", text);
        Assert.Contains("B: theirs.cnc", text);
        Assert.Contains("Matched: 4 of 4 in A, 4 of 4 in B (4 exact, 0 near)", text);
        Assert.Contains("Pierce moved more than 0.002 in: 3", text);
        Assert.Contains("Estimated time (min)", text);
        Assert.Contains("1.75", text);
        Assert.Contains(result.TotalsA.CutLength.ToString("0.000", CultureInfo.InvariantCulture), text);
        Assert.Contains("Spearman -1.000", text);
        Assert.Contains("Only in A (ours.cnc): 0", text);
    }

    [Fact]
    public void The_text_report_lists_differences_and_unmatched_contours()
    {
        var a = Program("a", Polygon(Rectangle(1, 1, 4, 2), condition: "L4"), Polygon(Rectangle(10, 1, 4, 2), line: 42));
        var b = Program("b", Polygon(Rectangle(1, 1, 4, 2), condition: "L6"));

        var text = PostedProgramComparisonReport.ToText(PostedProgramComparison.Compare(a, b));

        Assert.Contains("Matched contours cut differently: 1", text);
        Assert.Contains("L6", text);
        Assert.Contains("Only in A (a): 1", text);
        Assert.Contains("SYN-2", text);
        Assert.Contains("42", text);
    }

    [Fact]
    public void The_csv_has_a_row_per_pair_and_unmatched_contour_and_parses()
    {
        var a = Program("a", Layout());
        a.Sheets[0].Parts[0].Name = "SYN-1, rev \"B\"";
        var b = Program("b", Layout().Skip(1).Append(Polygon(Rectangle(50, 50, 2, 2))).ToArray());

        var result = PostedProgramComparison.Compare(a, b);
        var lines = PostedProgramComparisonReport.ToCsv(result)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd('\r'))
            .ToList();

        var header = ParseCsv(lines[0]);
        Assert.Equal(1 + result.Pairs.Count + result.UnmatchedA.Count + result.UnmatchedB.Count, lines.Count);
        var rows = lines.Skip(1).Select(ParseCsv).ToList();
        Assert.All(rows, row => Assert.Equal(header.Count, row.Count));

        var onlyA = rows.Single(row => row[header.IndexOf("Status")] == "OnlyA");
        Assert.Equal("SYN-1, rev \"B\"", onlyA[header.IndexOf("PartA")]);
        Assert.Single(rows, row => row[header.IndexOf("Status")] == "OnlyB");
        var exact = rows.Where(row => row[header.IndexOf("Status")] == "Exact").ToList();
        Assert.Equal(3, exact.Count);
        Assert.All(exact, row => double.Parse(row[header.IndexOf("PierceDistance")], CultureInfo.InvariantCulture));
        Assert.All(exact, row => int.Parse(row[header.IndexOf("RankDifference")], CultureInfo.InvariantCulture));
    }

    private static List<string> ParseCsv(string line)
    {
        var fields = new List<string>();
        var field = new System.Text.StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    field.Append(c);
                }
            }
            else if (c == '"')
            {
                quoted = true;
            }
            else if (c == ',')
            {
                fields.Add(field.ToString());
                field.Clear();
            }
            else
            {
                field.Append(c);
            }
        }
        fields.Add(field.ToString());
        return fields;
    }
}
