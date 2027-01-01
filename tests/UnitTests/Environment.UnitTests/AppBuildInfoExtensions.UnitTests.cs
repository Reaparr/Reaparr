namespace Reaparr.Environment.UnitTests;

public class AppBuildInfoExtensionsUnitTests
{
    [Test]
    [Arguments(" UmbrelOS ", true, "umbrelos", "configured")]
    [Arguments("UNRAID", false, "unraid", "configured")]
    [Arguments("Synology", false, "synology", "configured")]
    [Arguments("TrueNAS", false, "truenas", "configured")]
    [Arguments("CasaOS", false, "casaos", "configured")]
    [Arguments("ZimaOS", false, "zimaos", "configured")]
    [Arguments(null, true, "unraid", "detected")]
    [Arguments("private-host", true, "unraid", "detected")]
    [Arguments("private-host", false, "unknown", "unknown")]
    [Arguments("0", false, "unknown", "unknown")]
    [Arguments(null, false, "unknown", "unknown")]
    public void ShouldOnlyReportKnownDockerHosts(string? configured, bool unraid, string platform, string source)
    {
        var runtime = new MockAppRuntimeInfo { ConfiguredHostPlatform = configured, IsUnraidHost = unraid };
        var build = new MockAppBuildInfo { RuntimeMode = "docker", CurrentOS = OperatingSystemPlatform.Linux };

        build.GetHostPlatform(runtime).ShouldBe((platform, source));
    }

    [Test]
    [Arguments(OperatingSystemPlatform.Windows, "windows")]
    [Arguments(OperatingSystemPlatform.Osx, "macos")]
    [Arguments(OperatingSystemPlatform.Linux, "linux")]
    public void ShouldPreferDesktopOSOverContainerHint(OperatingSystemPlatform os, string platform)
    {
        var runtime = new MockAppRuntimeInfo { IsUnraidHost = true };
        var build = new MockAppBuildInfo { RuntimeMode = "desktop", CurrentOS = os };

        build.GetHostPlatform(runtime).ShouldBe((platform, "detected"));
    }

    [Test]
    [Arguments("9.9.9-dev", "local")]
    [Arguments("9.9.9-dev.1", "local")]
    [Arguments("9.9.9-dev.20261224", "local")]
    [Arguments("0.36.0-dev.1", "dev")]
    [Arguments("0.36.0-DEV.2", "dev")]
    [Arguments("0.36.1", "stable")]
    [Arguments("1.0.0", "stable")]
    [Arguments("", "stable")]
    public void ShouldReturnExpectedReleaseChannel_WhenInformationalVersionIsGiven(
        string informationalVersion,
        string expectedChannel
    )
    {
        // Arrange
        var build = new MockAppBuildInfo { InformationalVersion = informationalVersion };

        // Act
        var result = build.GetReleaseChannel();

        // Assert
        result.ShouldBe(expectedChannel);
    }
}
