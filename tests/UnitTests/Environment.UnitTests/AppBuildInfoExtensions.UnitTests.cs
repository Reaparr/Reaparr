namespace Reaparr.Environment.UnitTests;

public class AppBuildInfoExtensionsUnitTests
{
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
