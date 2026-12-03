namespace OpenNest.WinForms.Tests;

public class UpdaterServiceTests
{
    [Fact]
    public async Task ManualCheckOutsideAnInstallationReportsNotInstalled()
    {
        // Test hosts never start through VelopackApp, so there is no locator.
        using var updater = new UpdaterService(feedUrl: null, includeDevBuilds: false);

        Assert.False(updater.CanUpdate);
        Assert.Equal(UpdaterService.CheckResult.NotInstalled, await updater.CheckNowAsync());
        Assert.False(updater.HasPendingUpdate);
    }

    [Theory]
    [InlineData("1.3.0-dev.12", null, true)]
    [InlineData("1.3.0-dev.12", "1.3.0-dev.9", true)]
    [InlineData("1.3.0", "1.3.0-dev.40", true)]
    [InlineData("1.3.0-dev.9", "1.3.0-dev.9", false)]
    [InlineData("1.3.0-dev.9", "1.3.0-dev.12", false)]
    public void ANewerFeedVersionReplacesThePendingDownload(string available, string pending, bool replaces)
    {
        // A copy left open overnight must restart into the newest build, not the evening's.
        var pendingVersion = pending is null ? null : Velopack.SemanticVersion.Parse(pending);

        Assert.Equal(replaces,
            UpdaterService.IsNewerThanPending(Velopack.SemanticVersion.Parse(available), pendingVersion));
    }

    [Fact]
    public void NoFeedVersionKeepsThePendingDownload()
    {
        Assert.False(UpdaterService.IsNewerThanPending(null, Velopack.SemanticVersion.Parse("1.3.0-dev.9")));
        Assert.False(UpdaterService.IsNewerThanPending(null, null));
    }

    [Fact]
    public void VersionOutsideAnInstallationIsTheAssemblyVersionWithoutBuildMetadata()
    {
        using var updater = new UpdaterService(feedUrl: null, includeDevBuilds: false);

        Assert.Equal(UpdaterService.DisplayVersion(), updater.CurrentVersion);
        Assert.DoesNotContain("+", updater.CurrentVersion);
        Assert.StartsWith("0.", updater.CurrentVersion);
    }
}
