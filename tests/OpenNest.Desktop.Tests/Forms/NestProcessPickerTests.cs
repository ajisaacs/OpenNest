namespace OpenNest.Desktop.Tests.Forms;

public class NestProcessPickerTests
{
    // 1/2 in has two amperages, 1/4 in one and 3/8 in two others; nothing else is on file.
    private sealed class Processes : IPostProcessChoices
    {
        public IReadOnlyList<PostProcessChoice> ProcessChoices(string material, double thickness, Units units) =>
            material != "Mild Steel" || units != Units.Inches ? [] : thickness switch
            {
                0.5 => [new("260/1", "260 A"), new("130/1", "130 A")],
                0.375 => [new("260/1", "260 A"), new("130/9", "130 A")],
                0.25 => [new("130/1", "130 A")],
                _ => [],
            };
    }

    private static NestProcessPicker Picker(double thickness, string process = "", bool hasPost = true) =>
        new(hasPost ? new Processes() : null, new NestInfoValues
        {
            MaterialName = "Mild Steel",
            Thickness = thickness,
            CutProcess = process,
        });

    [Fact]
    public void ListsTheDefaultFirst_AndPicksAnAmperage()
    {
        var picker = Picker(0.5);

        Assert.Equal(["Default: 260 A", "260 A", "130 A"], picker.Entries.Select(e => e.Text));
        Assert.Equal((0, ""), (picker.SelectedIndex, picker.Key));

        picker.Pick(2);
        Assert.Equal((2, "130/1"), (picker.SelectedIndex, picker.Key));
        picker.Pick(0);
        Assert.Equal("", picker.Key);
    }

    [Fact]
    public void OneProcess_ShowsNothingToChoose()
    {
        var picker = Picker(0.25);

        Assert.False(picker.IsShown);
        Assert.Equal((-1, ""), (picker.SelectedIndex, picker.Key));
    }

    [Fact]
    public void AnotherThickness_KeepsAChoiceItHas_ElseShowsTheDefault_AndGivesItBack()
    {
        var picker = Picker(0.5, "130/1");

        picker.Refresh("Mild Steel", 0.375, Units.Inches);
        Assert.Equal((0, ""), (picker.SelectedIndex, picker.Key));
        picker.Refresh("Mild Steel", 0, Units.Inches); // half-typed
        Assert.False(picker.IsShown);
        picker.Refresh("Mild Steel", 0.5, Units.Inches);
        Assert.Equal((2, "130/1"), (picker.SelectedIndex, picker.Key));

        picker.Pick(1);
        picker.Refresh("Mild Steel", 0.375, Units.Inches);
        Assert.Equal((1, "260/1"), (picker.SelectedIndex, picker.Key));
    }

    [Fact]
    public void AChoiceThePostNoLongerHas_StaysListed()
    {
        var picker = Picker(0.5, "80/1");

        Assert.Equal("80/1", picker.Key);
        Assert.Equal("80/1 (not in the post's settings)", picker.Entries[picker.SelectedIndex].Text);

        picker.Pick(0);
        picker.Refresh("Mild Steel", 0.5, Units.Inches);
        Assert.DoesNotContain(picker.Entries, e => e.Key == "80/1");
    }

    [Fact]
    public void WithoutAPostThatOffersProcesses_TheNestsChoiceIsKept()
    {
        var picker = Picker(0.5, "130/1", hasPost: false);
        picker.Refresh("Mild Steel", 0.75, Units.Inches);

        Assert.False(picker.IsShown);
        Assert.Equal("130/1", picker.Key);
    }
}
