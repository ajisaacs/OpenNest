using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenNest.Posts.HyperthermPhoenix;

namespace OpenNest.Tests.HyperthermPhoenix;

public class PhoenixProcessCheckTests
{
    private static PhoenixProcess Valid() =>
        new()
        {
            MaterialName = "Mild Steel",
            Thickness = 0.25,
            ThicknessLabel = "1/4",
            Amps = 130,
            MaterialCode = "1",
            GasCode = 2,
            ThicknessCode = 29,
            Kerf = 0.071,
            ArcVoltage = 127,
            PierceTime = 0.3,
            PierceHeightPercent = 200,
            CutHeight = 0.11,
            TransferHeightPercent = 200,
            ExternalFeed = 150,
            InternalFeed = 150,
            WriteFeeds = true,
            EarlyOff = 0.083,
            UseTrueHole = true,
            InternalFeedClasses = new List<PhoenixFeedClass>
            {
                new() { MaxSize = 0.703, Factor = 0.6 },
                new() { MaxSize = 1000, Factor = 1 },
            },
            TrueHole = new PhoenixTrueHole
            {
                MaterialCode = "1.99",
                GasCode = 3,
                Kerf = 0.127,
                ArcVoltage = 127,
                PierceTime = 0.3,
                PierceHeightPercent = 200,
                CutHeight = 0.11,
                TransferHeightPercent = 200,
                Feed = 54,
                MaxDiameter = 0.626,
            },
        };

    private static readonly Dictionary<string, (Action<PhoenixProcess> Break, string Column)>
        Cases = new()
        {
            ["BlankCode"] = (p => p.MaterialCode = " ", "\"Material code\" in the Processes"),
            ["NullCode"] = (p => p.MaterialCode = null, "\"Material code\" in the Processes"),
            ["GasCodeZero"] = (p => p.GasCode = 0, "\"Gas code\" in the Processes"),
            ["ThicknessCodeZero"] = (p => p.ThicknessCode = 0, "\"Thickness code\""),
            ["KerfZero"] = (p => p.Kerf = 0, "\"Kerf (in)\" in the Processes"),
            ["ArcVoltageZero"] = (p => p.ArcVoltage = 0, "\"Arc voltage\""),
            ["PierceHeightZero"] = (p => p.PierceHeightPercent = 0, "\"Pierce height %\""),
            ["CutHeightNegative"] = (p => p.CutHeight = -0.1, "\"Cut height (in)\""),
            ["TransferHeightZero"] = (p => p.TransferHeightPercent = 0, "\"Transfer height %\""),
            ["PierceTimeNegative"] = (p => p.PierceTime = -0.1, "\"Pierce time (s)\""),
            ["EarlyOffNegative"] = (p => p.EarlyOff = -0.01, "\"Early Off\""),
            ["OutsideFeedZero"] = (p => p.ExternalFeed = 0, "\"Outside feed\""),
            ["OutsideFeedNaN"] = (p => p.ExternalFeed = double.NaN, "\"Outside feed\""),
            ["OutsideFeedInfinite"] = (
                p => p.ExternalFeed = double.PositiveInfinity,
                "\"Outside feed\""
            ),
            ["HoleFeedZeroWithoutClasses"] = (
                p =>
                {
                    p.InternalFeedClasses.Clear();
                    p.InternalFeed = 0;
                },
                "\"Hole feed\""
            ),
            ["FactorZero"] = (p => p.InternalFeedClasses[0].Factor = 0, "\"Factor\" in the Hole"),
            ["MaxSizeZero"] = (p => p.InternalFeedClasses[1].MaxSize = 0, "\"Max size (in)\""),
            ["TrueHoleMaterialCodeBlank"] = (
                p => p.TrueHole.MaterialCode = "",
                "\"Material code\" in the True Hole"
            ),
            ["HoleGasZero"] = (p => p.TrueHole.GasCode = 0, "\"Gas code\" in the True Hole"),
            ["TrueHoleKerfZero"] = (p => p.TrueHole.Kerf = 0, "\"Kerf (in)\" in the True Hole"),
            ["HoleMaxDiameterZero"] = (p => p.TrueHole.MaxDiameter = 0, "\"Max diameter (in)\""),
            ["TrueHoleFeedZero"] = (p => p.TrueHole.Feed = 0, "\"Feed\" in the True Hole"),
            ["TrueHoleEarlyOffNegative"] = (
                p => p.TrueHole.EarlyOff = -0.1,
                "\"Early Off\" in the True Hole"
            ),
            ["TrueHoleArcVoltageZero"] = (
                p => p.TrueHole.ArcVoltage = 0,
                "\"Arc voltage\" in the True Hole"
            ),
            ["TrueHolePierceTimeNegative"] = (
                p => p.TrueHole.PierceTime = -1,
                "\"Pierce time (s)\" in the True Hole"
            ),
            ["TrueHolePierceHeightZero"] = (
                p => p.TrueHole.PierceHeightPercent = 0,
                "\"Pierce height %\" in the True Hole"
            ),
            ["TrueHoleCutHeightZero"] = (
                p => p.TrueHole.CutHeight = 0,
                "\"Cut height (in)\" in the True Hole"
            ),
            ["TrueHoleTransferHeightZero"] = (
                p => p.TrueHole.TransferHeightPercent = 0,
                "\"Transfer height %\" in the True Hole"
            ),
        };

    public static IEnumerable<object[]> CaseNames() => Cases.Keys.Select(k => new object[] { k });

    [Fact]
    public void ValidProcess_Passes()
    {
        PhoenixProcessCheck.EnsurePostable(Valid(), new PhoenixPostConfig(), plateHasMarks: true);
    }

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void BrokenValue_IsRefusedNamingProcessAndColumn(string name)
    {
        var (breakIt, column) = Cases[name];
        var process = Valid();
        breakIt(process);

        var error = Assert.Throws<InvalidOperationException>(() =>
            PhoenixProcessCheck.EnsurePostable(process, new PhoenixPostConfig(), false)
        );

        Assert.Contains("Mild Steel 1/4 130 A", error.Message);
        Assert.Contains(column, error.Message);
        Assert.Contains("Hypertherm Phoenix post's settings", error.Message);
    }

    [Fact]
    public void ZeroOrMissingEarlyOff_IsAllowed()
    {
        var off = Valid();
        off.EarlyOff = null;
        PhoenixProcessCheck.EnsurePostable(off, new PhoenixPostConfig(), false);
        off.EarlyOff = 0;
        PhoenixProcessCheck.EnsurePostable(off, new PhoenixPostConfig(), false);
    }

    [Fact]
    public void ZeroPierceTime_IsAllowed()
    {
        var process = Valid();
        process.PierceTime = 0;
        PhoenixProcessCheck.EnsurePostable(process, new PhoenixPostConfig(), false);
    }

    [Fact]
    public void ZeroFeeds_AreAllowedWhenWriteFeedsIsOff()
    {
        var process = Valid();
        process.WriteFeeds = false;
        process.ExternalFeed = 0;
        process.InternalFeed = 0;
        process.InternalFeedClasses[0].Factor = 0;
        process.TrueHole.Feed = 0;
        PhoenixProcessCheck.EnsurePostable(process, new PhoenixPostConfig(), false);
    }

    [Fact]
    public void ZeroHoleFeed_IsAllowedWhenHoleFeedClassesSetTheFeed()
    {
        var process = Valid();
        process.InternalFeed = 0;
        PhoenixProcessCheck.EnsurePostable(process, new PhoenixPostConfig(), false);
    }

    [Fact]
    public void MissingTrueHoleFeed_IsAllowed()
    {
        var process = Valid();
        process.TrueHole.Feed = null;
        PhoenixProcessCheck.EnsurePostable(process, new PhoenixPostConfig(), false);
    }

    [Fact]
    public void TrueHoleMaxDiameterBelowTheThickness_IsRefused()
    {
        var process = Valid();
        process.TrueHole.MaxDiameter = 0.2;

        var error = Assert.Throws<InvalidOperationException>(() =>
            PhoenixProcessCheck.EnsurePostable(process, new PhoenixPostConfig(), false));
        Assert.Contains("\"Max diameter (in)\" in the True Hole", error.Message);
    }

    [Fact]
    public void TrueHoleLeadInFeed_IsOptionalButPositive()
    {
        var process = Valid();
        process.TrueHole.LeadInFeed = 31;
        PhoenixProcessCheck.EnsurePostable(process, new PhoenixPostConfig(), false);

        process.TrueHole.LeadInFeed = 0;
        var error = Assert.Throws<InvalidOperationException>(() =>
            PhoenixProcessCheck.EnsurePostable(process, new PhoenixPostConfig(), false));
        Assert.Contains("\"Lead-in feed\" in the True Hole", error.Message);
    }

    [Fact]
    public void TrueHoleValues_AreIgnoredWhenTrueHoleIsOff()
    {
        var process = Valid();
        process.UseTrueHole = false;
        process.TrueHole.MaterialCode = "";
        process.TrueHole.Kerf = 0;
        PhoenixProcessCheck.EnsurePostable(process, new PhoenixPostConfig(), false);

        process.UseTrueHole = true;
        process.TrueHole = null;
        PhoenixProcessCheck.EnsurePostable(process, new PhoenixPostConfig(), false);
    }

    [Fact]
    public void ZeroMarkFeed_IsRefusedOnlyWhenThePlateHasMarks()
    {
        var config = new PhoenixPostConfig { MarkFeed = 0 };
        PhoenixProcessCheck.EnsurePostable(Valid(), config, plateHasMarks: false);

        var error = Assert.Throws<InvalidOperationException>(() =>
            PhoenixProcessCheck.EnsurePostable(Valid(), config, plateHasMarks: true)
        );
        Assert.Contains("\"Mark feed\" in the Marking", error.Message);
        Assert.Contains("Mild Steel 1/4 130 A", error.Message);
    }

    [Fact]
    public void ProcessWithoutThicknessLabel_IsNamedByThickness()
    {
        var process = Valid();
        process.ThicknessLabel = "";
        process.Kerf = 0;
        var error = Assert.Throws<InvalidOperationException>(() =>
            PhoenixProcessCheck.EnsurePostable(process, new PhoenixPostConfig(), false)
        );
        Assert.Contains("Mild Steel 0.25 in 130 A", error.Message);
    }

    [Fact]
    public void EveryShippedRow_PassesAsShippedWithAndWithoutTrueHole()
    {
        var count = PhoenixPostConfig.FromJson(ShippedJson()).Processes.Count;
        Assert.True(count > 0);
        for (var i = 0; i < count; i++)
        {
            foreach (var useTrueHole in new[] { false, true })
            {
                var process = FindRow(i, p => p.UseTrueHole |= useTrueHole);
                PhoenixProcessCheck.EnsurePostable(process, ShippedConfig(), true);
            }
        }
    }

    [Fact]
    public void ShippedRowsWithZeroFeeds_AreRefusedWhenWriteFeedsIsTicked()
    {
        var rows = PhoenixPostConfig.FromJson(ShippedJson()).Processes;
        var zeroFeedRows = Enumerable
            .Range(0, rows.Count)
            .Where(i => !rows[i].WriteFeeds && rows[i].ExternalFeed <= 0)
            .ToList();
        Assert.NotEmpty(zeroFeedRows);

        foreach (var i in zeroFeedRows)
        {
            PhoenixProcessCheck.EnsurePostable(FindRow(i, _ => { }), ShippedConfig(), true);

            var ticked = FindRow(i, p => p.WriteFeeds = true);
            var error = Assert.Throws<InvalidOperationException>(() =>
                PhoenixProcessCheck.EnsurePostable(ticked, ShippedConfig(), true)
            );
            Assert.Contains("\"Outside feed\"", error.Message);
        }
    }

    /// <summary>
    /// The filled process for shipped row <paramref name="index"/>: the row is moved first so
    /// <see cref="PhoenixPostConfig.Find"/> picks it and fills its hole feeds and True Hole.
    /// </summary>
    private static PhoenixProcess FindRow(int index, Action<PhoenixProcess> edit)
    {
        var config = ShippedConfig();
        var row = config.Processes[index];
        edit(row);
        config.Processes.RemoveAt(index);
        config.Processes.Insert(0, row);
        var process = config.Find(row.MaterialName, row.Thickness);
        Assert.Same(row.MaterialCode, process.MaterialCode);
        return process;
    }

    private static PhoenixPostConfig ShippedConfig() => PhoenixPostConfig.FromJson(ShippedJson());

    private static string ShippedJson()
    {
        const string name = "OpenNest.Posts.HyperthermPhoenix.json";
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var path = Path.Combine(
                dir.FullName,
                "src",
                "Posts",
                "OpenNest.Posts.HyperthermPhoenix",
                name
            );
            if (File.Exists(path))
                return File.ReadAllText(path);
        }
        return File.ReadAllText(Path.Combine(AppContext.BaseDirectory, name));
    }
}
