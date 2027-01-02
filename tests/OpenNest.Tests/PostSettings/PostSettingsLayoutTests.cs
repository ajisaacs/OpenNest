using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using OpenNest.Posts.Cincinnati;
using OpenNest.Posts.CincinnatiCIFiber;
using OpenNest.PostSettings;
using Xunit;

namespace OpenNest.Tests.PostSettings;

public class PostSettingsLayoutTests
{
    [Fact]
    public void CIFiberConfig_BuildsOrderedSections_CoveringEveryEditableProperty()
    {
        var sections = PostSettingsLayout.TryBuild(typeof(CIFiberPostConfig));

        Assert.NotNull(sections);
        Assert.Equal(
            new[]
            {
                "Machine", "Sheets", "Material", "Program output", "Cutting conditions", "Head lift", "Macros",
            },
            sections.Select(s => s.Name)
        );
        Assert.All(sections, s => Assert.NotEmpty(s.Description));

        var shown = sections.SelectMany(s => s.Fields).Select(f => f.Name).ToList();
        var editable = typeof(CIFiberPostConfig)
            .GetProperties()
            .Where(p => p.GetSetMethod() != null)
            .Select(p => p.Name)
            .ToList();
        Assert.Equal(editable.OrderBy(n => n), shown.OrderBy(n => n));
        Assert.Equal(shown.Count, shown.Distinct().Count());

        var machine = sections[0].Fields;
        Assert.Equal(
            new[] { "ConfigurationName", "MaxTableX", "MaxTableY" },
            machine.Select(f => f.Name)
        );
        Assert.Equal(PostSettingKind.Decimal, machine[1].Kind);
        Assert.Equal("Maximum table X", machine[1].Label);
        Assert.Contains("0 disables", machine[1].Description);

        var sheets = sections[1].Fields;
        Assert.Equal(
            new[]
            {
                "OneProgramPerSheet", "PauseBeforePalletChange", "NoteUntriedSheetChange",
                "StartAtLastZero",
            },
            sheets.Select(f => f.Name)
        );
        Assert.Equal(PostSettingKind.Boolean, sheets[0].Kind);

        var conditions = sections[4].Fields;
        Assert.Equal(
            new[] { "LargeAboveDiameter", "SmallUpToDiameter" },
            conditions.Select(f => f.Name)
        );
        Assert.Contains("UNCONFIRMED", conditions[1].Description);

        var materials = sections[2].Fields[0];
        Assert.Equal(PostSettingKind.StringMap, materials.Kind);
        Assert.Equal("Material name", materials.KeyHeader);
        Assert.Equal("Machine code", materials.ValueHeader);

        Assert.All(
            sections.SelectMany(s => s.Fields),
            f => Assert.False(string.IsNullOrWhiteSpace(f.Description), f.Name)
        );
    }

    [Fact]
    public void CIFiberConfig_ListsEveryCodeInProgramOrder()
    {
        var sections = PostSettingsLayout.TryBuild(typeof(CIFiberPostConfig));
        var macros = sections.Single(s => s.Name == "Macros").Fields;
        var codes = macros.Where(f => f.Code != null).ToList();

        Assert.Equal(
            new[]
            {
                ("ProgramStartMacro", "Program: Start", "PROGRAMSTART.NC"),
                ("PalletChangeCode", "Program: Pallet change", "CHANGE_PALLET.NC"),
                ("ProgramEndMacro", "Program: End", "PROGRAMEND.NC"),
                ("LayerCancel", "Each cut: Setup", "L0"),
                ("LayerSmall", "Each cut: Pierce and cut, small", "L2"),
                ("LayerMedium", "Each cut: Pierce and cut, medium", "L3"),
                ("LayerLarge", "Each cut: Pierce and cut, large", "L4"),
                ("LayerCut", "Each cut: Cool point", "L6"),
                ("LayerCutEnd", "Each cut: End of cut", "ZHSOFF"),
                ("LayerEtchStart", "Etching: Setup", "L1"),
                ("LayerEtch", "Etching: Etch", "L7"),
                ("HeadHeightLockCode", "Head height: Lock", ""),
                ("HeadHeightUnlockCode", "Head height: Unlock", ""),
                ("HeadRaiseCode", "Head height: Extra raise", ""),
            },
            codes.Select(f => (f.Name, f.Label, (string)f.GetValue(new CIFiberPostConfig()))));
        Assert.All(codes, f => Assert.False(string.IsNullOrWhiteSpace(f.Code.Summary), f.Name));
        Assert.Equal("HeadHeightLockDistance", Assert.Single(macros, f => f.Code == null).Name);
        Assert.DoesNotContain(sections.Where(s => s.Name != "Macros").SelectMany(s => s.Fields), f => f.Code != null);
    }

    [Fact]
    public void PostCode_OnASettingThatIsNotText_IsIgnored()
    {
        var fields = PostSettingsLayout.TryBuild(typeof(CodeConfig)).Single().Fields;

        Assert.Equal("Start", fields[0].Code.When);
        Assert.Null(fields[1].Code);
    }

    private sealed class CodeConfig
    {
        [PostSetting("Codes", 0)]
        [PostCode("Program", "Start", "Starts")]
        public string Start { get; set; } = "";

        [PostSetting("Codes", 1)]
        [PostCode("Program", "Count", "Not a code")]
        public int Count { get; set; }
    }

    [Fact]
    public void CIFiberConfig_DescribesWhatTheMachinesMacrosDo()
    {
        var fields = PostSettingsLayout.TryBuild(typeof(CIFiberPostConfig))
            .SelectMany(s => s.Fields)
            .ToDictionary(f => f.Name);

        // L0 readies the next cut; the pierce is in the condition macros.
        Assert.Contains("The pierce itself is in L2, L3", fields["LayerCancel"].Description);
        // A blank head raise leaves the rapid to the lift at the end of the cut before it.
        Assert.Contains("lifts the head", fields["HeadRaiseCode"].Description);
        Assert.DoesNotContain("refused", fields["HeadRaiseCode"].Description);
        Assert.Contains("0 as metric", fields["MetricUnitCode"].Description);
        Assert.Contains("swaps the pallets", fields["ProgramEndMacro"].Description);
        Assert.All(new[] { "MSN", "MS ", "SSN", "AL " },
            code => Assert.Contains(code, fields["MaterialCodes"].Description));
    }

    [Fact]
    public void CincinnatiConfig_BuildsOrderedSections_CoveringEveryEditableProperty()
    {
        var sections = PostSettingsLayout.TryBuild(typeof(CincinnatiPostConfig));

        Assert.NotNull(sections);
        Assert.Equal(
            new[]
            {
                "Program output", "Sheets", "Libraries", "Process", "Kerf",
                "Head raise", "Feedrates", "Sub-programs", "Variables",
            },
            sections.Select(s => s.Name)
        );
        Assert.All(sections, s => Assert.NotEmpty(s.Description));

        var fields = sections.SelectMany(s => s.Fields).ToList();
        var editable = typeof(CincinnatiPostConfig)
            .GetProperties()
            .Where(p => p.GetSetMethod() != null)
            .Select(p => p.Name);
        Assert.Equal(editable.OrderBy(n => n), fields.Select(f => f.Name).OrderBy(n => n));
        Assert.All(fields, f => Assert.False(string.IsNullOrWhiteSpace(f.Description), f.Name));

        var byName = fields.ToDictionary(f => f.Name);
        Assert.True(byName["SafetyHeadraiseDistance"].IsOptional);
        Assert.Equal(PostSettingKind.Integer, byName["SafetyHeadraiseDistance"].Kind);
        Assert.True(byName["M47OverrideDistanceThreshold"].IsOptional);
        Assert.Equal(PostSettingKind.Decimal, byName["M47OverrideDistanceThreshold"].Kind);
        Assert.False(byName["PostedAccuracy"].IsOptional);

        var libraries = byName["MaterialLibraries"];
        Assert.Equal(PostSettingKind.Table, libraries.Kind);
        Assert.Equal(new[] { "Material", "Thickness", "Gas", "Library" }, libraries.Columns.Select(c => c.Label));
        Assert.Equal(PostSettingKind.Decimal, libraries.Columns[1].Kind);
        Assert.Equal(
            new[] { "Max radius", "Feedrate", "Variable" },
            byName["ArcFeedrateRanges"].Columns.Select(c => c.Label)
        );

        var selected = byName["SelectedLibrary"];
        Assert.Equal(PostSettingKind.Text, selected.Kind);
        Assert.Equal("MaterialLibraries", selected.SuggestionsTable);
        Assert.Contains(libraries.Columns, c => c.Name == selected.SuggestionsColumn);
        Assert.Equal("SelectedLibrary", sections[2].Fields[0].Name);
    }

    [Fact]
    public void BuildList_ParsesRowsInOrderAndSkipsBlankRows()
    {
        var field = CincinnatiField("ArcFeedrateRanges");

        var list = Assert.IsType<List<ArcFeedrateRange>>(
            PostSettingsLayout.BuildList(
                field,
                new[] { Cells(" 0.5 ", "0.25", "123"), Cells("", " ", null), Cells("2", "0.8", "124") },
                CultureInfo.InvariantCulture
            )
        );

        Assert.Equal(2, list.Count);
        Assert.Equal(0.5, list[0].MaxRadius);
        Assert.Equal(0.25, list[0].FeedratePercent);
        Assert.Equal(123, list[0].VariableNumber);
        Assert.Equal(2, list[1].MaxRadius);
    }

    [Fact]
    public void BuildList_KeepsTextCellsAndUsesTheGivenCulture()
    {
        var field = CincinnatiField("MaterialLibraries");

        var list = Assert.IsType<List<MaterialLibraryEntry>>(
            PostSettingsLayout.BuildList(
                field,
                new[] { Cells(" Aluminum ", "0,125", "N2", "AL125N2") },
                CultureInfo.GetCultureInfo("de-DE")
            )
        );

        var entry = Assert.Single(list);
        Assert.Equal("Aluminum", entry.Material);
        Assert.Equal(0.125, entry.Thickness);
        Assert.Equal("AL125N2", entry.Library);
    }

    [Fact]
    public void BuildList_RejectsMissingAndMalformedNumbersByRow()
    {
        var field = CincinnatiField("ArcFeedrateRanges");

        var malformed = Assert.Throws<FormatException>(() =>
            PostSettingsLayout.BuildList(
                field,
                new[] { Cells("1", "0.5", "123"), Cells("x", "0.5", "124") },
                CultureInfo.InvariantCulture
            )
        );
        Assert.Contains("Row 2", malformed.Message);
        Assert.Contains("Max radius", malformed.Message);

        var missing = Assert.Throws<FormatException>(() =>
            PostSettingsLayout.BuildList(field, new[] { Cells("1", "0.5", "") }, CultureInfo.InvariantCulture)
        );
        Assert.Contains("Row 1", missing.Message);
        Assert.Contains("Variable", missing.Message);

        Assert.Throws<FormatException>(() =>
            PostSettingsLayout.BuildList(field, new[] { Cells("1", "0.5", "1.5") }, CultureInfo.InvariantCulture)
        );
    }

    [Fact]
    public void TableOfUnsupportedRowType_FallsBackToPropertyGrid()
    {
        Assert.Null(PostSettingsLayout.TryBuild(typeof(NestedListConfig)));
    }

    [Fact]
    public void TableWithOnOffAndOptionalColumns_BuildsAndSkipsHiddenProperties()
    {
        var field = SwitchField();

        Assert.Equal(new[] { "Name", "On", "Limit", "Count" }, field.Columns.Select(c => c.Name));
        Assert.Equal(PostSettingKind.Boolean, field.Columns[1].Kind);
        Assert.False(field.Columns[1].IsOptional);
        Assert.Equal(PostSettingKind.Decimal, field.Columns[2].Kind);
        Assert.True(field.Columns[2].IsOptional);
        Assert.Equal(PostSettingKind.Integer, field.Columns[3].Kind);
        Assert.True(field.Columns[3].IsOptional);
        Assert.False(field.Columns[0].IsOptional);
    }

    [Fact]
    public void BuildList_ParsesOnOffCellsAndBlankOptionalNumbers()
    {
        var list = Assert.IsType<List<SwitchRow>>(
            PostSettingsLayout.BuildList(
                SwitchField(),
                new[]
                {
                    Cells("a", "Yes", "", ""),
                    Cells("b", "no", "0.5", "3"),
                    Cells("c", "TRUE", "", "4"),
                    Cells("d", "", "1.25", ""),
                    Cells("e", "false", "", ""),
                },
                CultureInfo.InvariantCulture
            )
        );

        Assert.Equal(new[] { true, false, true, false, false }, list.Select(r => r.On));
        Assert.Equal(new double?[] { null, 0.5, null, 1.25, null }, list.Select(r => r.Limit));
        Assert.Equal(new int?[] { null, 3, 4, null, null }, list.Select(r => r.Count));
    }

    [Fact]
    public void BuildList_RejectsAnOnOffCellThatIsNotYesOrNo()
    {
        var error = Assert.Throws<FormatException>(() =>
            PostSettingsLayout.BuildList(
                SwitchField(),
                new[] { Cells("a", "Yes", "", ""), Cells("b", "maybe", "", "") },
                CultureInfo.InvariantCulture
            )
        );

        Assert.Equal("Row 2: Switched on \"maybe\" must be Yes or No.", error.Message);
        Assert.Throws<FormatException>(() =>
            PostSettingsLayout.BuildList(
                SwitchField(),
                new[] { Cells("a", "No", "x", "") },
                CultureInfo.InvariantCulture
            )
        );
    }

    [Fact]
    public void FormatCell_WritesYesNoAndBlankForUnsetNumbers_ThatParseBack()
    {
        var field = SwitchField();
        var row = new SwitchRow { Name = "a", On = true, Limit = null, Count = 7 };
        var culture = CultureInfo.GetCultureInfo("de-DE");

        var cells = field
            .Columns.Select(c => PostSettingsLayout.FormatCell(c, c.Property.GetValue(row), culture))
            .ToList();
        Assert.Equal(new[] { "a", "Yes", "", "7" }, cells);
        Assert.Equal("No", PostSettingsLayout.FormatCell(field.Columns[1], false, culture));
        Assert.Equal("0,5", PostSettingsLayout.FormatCell(field.Columns[2], 0.5, culture));

        var back = Assert.Single(
            Assert.IsType<List<SwitchRow>>(PostSettingsLayout.BuildList(field, new[] { cells }, culture))
        );
        Assert.True(back.On);
        Assert.Null(back.Limit);
        Assert.Equal(7, back.Count);
    }

    private static PostSettingsField SwitchField()
    {
        var sections = PostSettingsLayout.TryBuild(typeof(SwitchConfig));
        Assert.NotNull(sections);
        return sections.SelectMany(s => s.Fields).Single(f => f.Name == nameof(SwitchConfig.Rows));
    }

    private static PostSettingsField CincinnatiField(string name) =>
        PostSettingsLayout
            .TryBuild(typeof(CincinnatiPostConfig))
            .SelectMany(s => s.Fields)
            .Single(f => f.Name == name);

    private static IReadOnlyList<string> Cells(params string[] cells) => cells;

    [Fact]
    public void FieldsRoundTripValuesThroughTheConfig()
    {
        var config = new CIFiberPostConfig();
        var fields = PostSettingsLayout
            .TryBuild(typeof(CIFiberPostConfig))
            .SelectMany(s => s.Fields)
            .ToDictionary(f => f.Name);

        fields["MaxTableX"].SetValue(config, 120.5);
        fields["PostedAccuracy"].SetValue(config, 4);
        fields["SkipScribe"].SetValue(config, false);

        Assert.Equal(120.5, config.MaxTableX);
        Assert.Equal(4, config.PostedAccuracy);
        Assert.False(config.SkipScribe);
        Assert.Equal(0, fields["PostedAccuracy"].DecimalPlaces);
        Assert.Equal(6, fields["PostedAccuracy"].Maximum);
    }

    [Fact]
    public void UnannotatedConfig_FallsBackToPropertyGrid()
    {
        Assert.Null(PostSettingsLayout.TryBuild(typeof(PlainConfig)));
    }

    [Fact]
    public void UnsupportedPropertyType_FallsBackToPropertyGrid()
    {
        Assert.Null(PostSettingsLayout.TryBuild(typeof(NestedConfig)));
    }

    [Fact]
    public void UnmarkedEditableProperty_LandsInOtherSection()
    {
        var sections = PostSettingsLayout.TryBuild(typeof(PartlyMarkedConfig));

        Assert.Equal(new[] { "Main", PostSettingsLayout.OtherSection }, sections.Select(s => s.Name));
        Assert.Equal("Extra", Assert.Single(sections[1].Fields).Name);
        Assert.Equal(PostSettingKind.Choice, sections[1].Fields[0].Kind);
    }

    [Fact]
    public void BuildMap_TrimsSkipsBlankRowsAndKeepsComparer()
    {
        var map = PostSettingsLayout.BuildMap(
            new[]
            {
                Row(" Mild Steel ", " MSN "),
                Row("", ""),
                Row("Stainless", "SS"),
            },
            StringComparer.OrdinalIgnoreCase
        );

        Assert.Equal(2, map.Count);
        Assert.Equal("MSN", map["mild steel"]);
        Assert.Equal("SS", map["Stainless"]);
    }

    [Fact]
    public void BuildMap_RejectsDuplicateAndMissingNames()
    {
        var duplicate = Assert.Throws<FormatException>(() =>
            PostSettingsLayout.BuildMap(
                new[] { Row("Mild Steel", "MSN"), Row("mild steel", "X") },
                StringComparer.OrdinalIgnoreCase
            )
        );
        Assert.Contains("Row 2", duplicate.Message);

        var missing = Assert.Throws<FormatException>(() =>
            PostSettingsLayout.BuildMap(new[] { Row(" ", "SS") }, StringComparer.Ordinal)
        );
        Assert.Contains("Row 1", missing.Message);
    }

    private static KeyValuePair<string, string> Row(string key, string value) => new(key, value);

    private sealed class PlainConfig
    {
        [DisplayName("Name")]
        public string Name { get; set; } = "";
    }

    private sealed class NestedConfig
    {
        [PostSetting("Main")]
        public string Name { get; set; } = "";

        public PlainConfig Child { get; set; } = new();
    }

    private sealed class NestedListConfig
    {
        [PostSetting("Main")]
        public List<NestedConfig> Rows { get; set; } = new();
    }

    private sealed class SwitchRow
    {
        public string Name { get; set; } = "";

        [DisplayName("Switched on")]
        public bool On { get; set; }

        public double? Limit { get; set; }

        public int? Count { get; set; }

        [Browsable(false)]
        public PlainConfig Hidden { get; set; }
    }

    private sealed class SwitchConfig
    {
        [PostSetting("Main")]
        public List<SwitchRow> Rows { get; set; } = new();
    }

    private enum Mode
    {
        A,
        B,
    }

    private sealed class PartlyMarkedConfig
    {
        public Mode Extra { get; set; }

        [PostSetting("Main")]
        public string Name { get; set; } = "";
    }
}
