using OpenNest.Forms;

namespace OpenNest.WinForms.Tests.Forms;

/// <summary>The ready-made machines installed with the application, and the Import dialog that opens on them.</summary>
public class MachineImportFormsTests
{
    [Fact]
    public void EveryReadyMadeMachineIsInstalled()
    {
        var source = Directory.GetFiles(SourceDirectory(), "*.json").Select(Path.GetFileName).Order();
        var installed = Directory.GetFiles(MachineConfigForm.MachineLibraryDirectory, "*.json")
            .Select(Path.GetFileName).Order();

        Assert.NotEmpty(source);
        Assert.Equal(source, installed);
    }

    [Fact]
    public void ImportOpensOnTheReadyMadeMachines_WithoutMovingOtherDialogsThere()
    {
        using var dialog = MachineConfigForm.CreateImportDialog(MachineConfigForm.MachineLibraryDirectory);

        Assert.Equal(MachineConfigForm.MachineLibraryDirectory, dialog.InitialDirectory);
        Assert.NotNull(dialog.ClientGuid);
        Assert.True(dialog.RestoreDirectory);
    }

    [Fact]
    public void ImportStillOpens_WhenTheReadyMadeMachinesAreMissing()
    {
        var missing = Path.Combine(AppContext.BaseDirectory, "no-such-folder");

        using var dialog = MachineConfigForm.CreateImportDialog(missing);

        Assert.Equal("", dialog.InitialDirectory);
    }

    private static string SourceDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "OpenNest.sln")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        return Path.Combine(directory.FullName, "machines");
    }
}
