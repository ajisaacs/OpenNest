using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using OpenNest.CNC;
using OpenNest.Geometry;
using OpenNest.Posts.HyperthermPhoenix;

namespace OpenNest.Tests.HyperthermPhoenix;

/// <summary>
/// Tabs (suppressed moves) on closed contours: every compensated cut the program replays must
/// have the part's material on the side its G41/G42 names, or the post must refuse.
/// </summary>
public class PhoenixTabTests
{
    private static readonly Vector PartAt = new(20, 20);

    // The 10 x 10 outside, clockwise from (0, 5), with extra vertices so edges can be tabbed:
    // edge 2 is on the top, 5 on the right, 8 on the bottom, and 10 is the closing edge from
    // (0, 0) back up to (0, 5).
    private static readonly Vector[] Outside =
    {
        new(0, 5), new(0, 10), new(4, 10), new(4.5, 10), new(10, 10), new(10, 6),
        new(10, 5.5), new(10, 0), new(6, 0), new(5.5, 0), new(0, 0),
    };

    // The 4 x 4 hole, counter-clockwise from (3, 5); edge 2 is on its bottom.
    private static readonly Vector[] Hole =
    {
        new(3, 5), new(3, 3), new(5, 3), new(5.3, 3), new(7, 3), new(7, 7), new(3, 7),
    };

    private static readonly Vector OutsideLead = new(-0.25, 5);
    private static readonly Vector HoleLead = new(4, 5);

    /// <summary>
    /// Adds a closed contour: a rapid to <paramref name="lead"/>, a lead-in to the first
    /// vertex, edge i from vertex i to the next (the last back to the first), the
    /// <paramref name="tabs"/> edges suppressed, then an optional lead-out.
    /// </summary>
    private static void AddLoop(Program program, Vector lead, Vector[] v, int[] tabs,
        Vector? leadOut = null)
    {
        program.Codes.Add(new RapidMove(lead));
        program.Codes.Add(new LinearMove(v[0]) { Layer = LayerType.Leadin });
        for (var i = 0; i < v.Length; i++)
            program.Codes.Add(new LinearMove(v[(i + 1) % v.Length])
            {
                Layer = LayerType.Cut,
                Suppressed = tabs.Contains(i),
            });
        if (leadOut is { } end)
            program.Codes.Add(new LinearMove(end) { Layer = LayerType.Leadout });
    }

    private static PhoenixPostConfig Config()
    {
        var config = new PhoenixPostConfig { MaxTableX = 0, MaxTableY = 0 };
        config.HoleFeedClasses.Clear();
        config.TrueHoles.Clear();
        var row = JsonSerializer.Deserialize<PhoenixProcess>(
            JsonSerializer.Serialize(config.Find("Mild Steel", 0.25)))!;
        row.EarlyOff = 0.083;
        config.Processes.Insert(0, row);
        return config;
    }

    /// <summary>A tabbed outside and hole for the read-back tests, with the settings they post with.</summary>
    internal static (Nest Nest, PhoenixPostConfig Config) TabbedNest()
    {
        var program = new Program(Mode.Absolute);
        AddLoop(program, HoleLead, Hole, new[] { 2 });
        AddLoop(program, OutsideLead, Outside, new[] { 2, 5 }, new Vector(-0.5, 5));
        var plate = new Plate(60, 120);
        plate.Parts.Add(new Part(new Drawing("SYN-TABS", program), PartAt));
        var nest = new Nest("N") { Thickness = 0.25, Material = new Material("Mild Steel") };
        nest.Plates.Add(plate);
        return (nest, Config());
    }

    private static string PostText(Program program)
    {
        var plate = new Plate(60, 120);
        plate.Parts.Add(new Part(new Drawing("SYN-TABS", program), PartAt));
        var nest = new Nest("N") { Thickness = 0.25, Material = new Material("Mild Steel") };
        nest.Plates.Add(plate);
        using var ms = new MemoryStream();
        new PhoenixPostProcessor(Config()) { Clock = () => new DateTime(2026, 12, 21) }
            .Post(nest, ms);
        return Encoding.ASCII.GetString(ms.ToArray());
    }

    /// <summary>One M07..M08 block: its compensation, its lines and its cut sides.</summary>
    private sealed record Block(string Compensation, List<string> Lines, List<string> Sides);

    /// <summary>
    /// Replays the program and, for each cut, the side of each G01 of 0.9 in or more that has
    /// material on exactly one side: "R" (right of travel) or "L"; "?" when neither or both.
    /// </summary>
    private static List<Block> Replay(string text, Vector[] outside, Vector[][] holes)
    {
        bool Material(Vector p)
        {
            p -= PartAt;
            return Inside(outside, p) && !holes.Any(h => Inside(h, p));
        }

        var blocks = new List<Block>();
        var position = Vector.Zero;
        string compensation = null;
        Block block = null;
        foreach (var line in text.Split("\r\n"))
        {
            if (line is "G41" or "G42")
                compensation = line;
            if (line == "M07")
            {
                block = new Block(compensation, new List<string>(), new List<string>());
                blocks.Add(block);
            }
            block?.Lines.Add(line);
            var m = Regex.Match(line, @"^G0([0-3])X([-\d.]+)Y([-\d.]+)");
            if (m.Success)
            {
                var end = position + new Vector(Number(m.Groups[2].Value),
                    Number(m.Groups[3].Value));
                if (block != null && m.Groups[1].Value == "1" && end.DistanceTo(position) >= 0.9)
                {
                    var d = end - position;
                    var length = System.Math.Sqrt(d.X * d.X + d.Y * d.Y);
                    var mid = new Vector((position.X + end.X) / 2, (position.Y + end.Y) / 2);
                    var right = new Vector(d.Y / length * 0.03, -d.X / length * 0.03);
                    var r = Material(mid + right);
                    var l = Material(mid - right);
                    block.Sides.Add(r && !l ? "R" : l && !r ? "L" : "?");
                }
                position = end;
            }
            if (line.StartsWith("M08"))
            {
                block = null;
                compensation = null;
            }
        }
        return blocks;
    }

    private static bool Inside(Vector[] poly, Vector p)
    {
        var inside = false;
        for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
        {
            if ((poly[i].Y > p.Y) != (poly[j].Y > p.Y)
                && p.X < (poly[j].X - poly[i].X) * (p.Y - poly[i].Y) / (poly[j].Y - poly[i].Y)
                    + poly[i].X)
                inside = !inside;
        }
        return inside;
    }

    private static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);

    /// <summary>
    /// Every cut edge with material on one side is compensated, on the side that keeps the
    /// kerf out of the material.
    /// </summary>
    private static void AssertMaterialSides(List<Block> blocks)
    {
        foreach (var block in blocks)
        {
            var sides = block.Sides.Where(s => s != "?").Distinct().ToList();
            if (sides.Count == 0)
                continue;
            Assert.NotNull(block.Compensation);
            Assert.Equal(new[] { block.Compensation == "G41" ? "R" : "L" }, sides);
        }
    }

    private static int Count(Block block, string prefix) =>
        block.Lines.Count(l => l.StartsWith(prefix));

    [Fact]
    public void ASeparateOutlineBesideATabbedOne_IsCompensatedAsAnOutside()
    {
        var program = new Program(Mode.Absolute);
        AddLoop(program, HoleLead, Hole, new[] { 2 });
        AddLoop(program, OutsideLead, Outside, new[] { 2, 5 });
        var second = new Vector[] { new(20, 0), new(20, 4), new(24, 4), new(24, 0) };
        AddLoop(program, new Vector(19.75, 0), second, Array.Empty<int>());

        var blocks = Replay(PostText(program), Outside, new[] { Hole });

        // Clockwise with the material on its right, like the tabbed outline's pieces.
        Assert.Equal("G41", blocks[^1].Compensation);
        AssertMaterialSides(blocks);
    }

    [Fact]
    public void ClosingEdgeTab_KeepsOutlineAsPerimeterOnItsSide()
    {
        // The outside's tab is on its closing edge, with no lead-out after it; the hole has a
        // tab too. The outline must still close (left side, perimeter) so the hole stays a hole.
        var program = new Program(Mode.Absolute);
        AddLoop(program, HoleLead, Hole, new[] { 2 });
        AddLoop(program, OutsideLead, Outside, new[] { 10 });

        var blocks = Replay(PostText(program), Outside, new[] { Hole });

        Assert.Equal(3, blocks.Count);
        Assert.All(blocks, b => Assert.Equal("G41", b.Compensation));
        AssertMaterialSides(blocks);
        foreach (var hole in blocks.Take(2))
        {
            Assert.Contains("M50 (HS OFF)", hole.Lines);
            Assert.Equal(1, Count(hole, "F"));
            Assert.Contains(hole.Lines, l => l.EndsWith("Internal Feedrate)"));
        }
        Assert.Equal(1, blocks.Take(2).Sum(b => Count(b, "M50 H-")));
        Assert.Equal("M50 H-0.083 (Early Off)", blocks[1].Lines[^2]);
        var outline = blocks[2];
        Assert.DoesNotContain("M50 (HS OFF)", outline.Lines);
        Assert.Contains(outline.Lines, l => l.EndsWith("External Feedrate)"));
    }

    [Fact]
    public void ClosingEdgeTabWithLeadOut_DoesNotPierceTheLeadOutAlone()
    {
        // The tab on the closing edge splits the lead-out off as a piece that cuts nothing of
        // the part: it is not pierced at all.
        var program = new Program(Mode.Absolute);
        AddLoop(program, HoleLead, Hole, new int[0]);
        AddLoop(program, OutsideLead, Outside, new[] { 10 }, new Vector(0.5, 5.5));

        var text = PostText(program);
        var blocks = Replay(text, Outside, new[] { Hole });

        Assert.Equal(2, blocks.Count);
        AssertMaterialSides(blocks);
        Assert.DoesNotContain("M50 (Head Freeze External)", text.Split("\r\n"));
        Assert.Contains("G01X-5.5Y0.", blocks[1].Lines[^2]);
    }

    [Fact]
    public void TabbedHole_WritesEarlyOffOnceAtTheHolesEnd()
    {
        var program = new Program(Mode.Absolute);
        AddLoop(program, HoleLead, Hole, new[] { 2 });
        AddLoop(program, OutsideLead, Outside, new int[0]);

        var blocks = Replay(PostText(program), Outside, new[] { Hole });

        Assert.Equal(3, blocks.Count);
        AssertMaterialSides(blocks);
        Assert.Equal(0, Count(blocks[0], "M50 H-"));
        Assert.Equal(1, Count(blocks[1], "M50 H-"));
        Assert.Equal("M50 H-0.083 (Early Off)", blocks[1].Lines[^2]);
    }

    [Fact]
    public void TabbedOutside_WritesHeadFreezeOnlyBeforeItsLeadOut()
    {
        var program = new Program(Mode.Absolute);
        AddLoop(program, OutsideLead, Outside, new[] { 2, 5 }, new Vector(0.5, 5.5));

        var text = PostText(program);
        var blocks = Replay(text, Outside, new Vector[0][]);

        Assert.Equal(3, blocks.Count);
        AssertMaterialSides(blocks);
        Assert.Single(text.Split("\r\n"), l => l == "M50 (Head Freeze External)");
        Assert.Equal("M50 (Head Freeze External)", blocks[2].Lines[^3]);
    }

    [Fact]
    public void TabbedHoleInHoleCall_IsCompensatedAsAHole()
    {
        var hole = new Program(Mode.Absolute);
        AddLoop(hole, new Vector(-1, 0), Hole.Select(v => v - new Vector(5, 5)).ToArray(),
            new[] { 2 });
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new SubProgramCall(hole, 0) { Offset = new Vector(5, 5) });
        AddLoop(program, OutsideLead, Outside, new int[0]);

        var blocks = Replay(PostText(program), Outside, new[] { Hole });

        Assert.Equal(3, blocks.Count);
        Assert.All(blocks, b => Assert.Equal("G41", b.Compensation));
        AssertMaterialSides(blocks);
        Assert.All(blocks.Take(2), b => Assert.Contains("M50 (HS OFF)", b.Lines));
        Assert.Equal(1, blocks.Take(2).Sum(b => Count(b, "M50 H-")));
    }

    [Fact]
    public void TabbedContourThatCannotBeRejoined_IsRefused()
    {
        // A lead-in after the tab starts a new piece the post cannot rejoin to the outline.
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(OutsideLead));
        program.Codes.Add(new LinearMove(Outside[0]) { Layer = LayerType.Leadin });
        program.Codes.Add(new LinearMove(Outside[1]));
        program.Codes.Add(new LinearMove(Outside[2]));
        program.Codes.Add(new LinearMove(Outside[3]) { Suppressed = true });
        program.Codes.Add(new LinearMove(new Vector(4.5, 9.5)) { Layer = LayerType.Leadin });
        program.Codes.Add(new LinearMove(Outside[3]) { Layer = LayerType.Leadin });
        foreach (var v in Outside.Skip(4).Append(Outside[0]))
            program.Codes.Add(new LinearMove(v));

        var error = Assert.Throws<InvalidOperationException>(() => PostText(program));

        Assert.Contains("SYN-TABS", error.Message);
        Assert.Contains("cannot tell which side to compensate", error.Message);
        Assert.Contains("closing edge", error.Message);
    }
}
