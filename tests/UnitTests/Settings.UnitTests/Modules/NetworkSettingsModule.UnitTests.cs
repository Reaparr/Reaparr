using Reaparr.Settings.Contracts;

namespace Reaparr.Settings.UnitTests;

public class NetworkSettingsModuleUnitTests : BaseUnitTest
{
    [Test]
    public void ShouldFallbackToLocalhost_WhenReverseProxyUrlIsEmpty()
    {
        // Arrange
        var settings = NetworkSettingsModule.Create();
        settings.ReverseProxyUrl = string.Empty;
        settings.BasePath = string.Empty;

        // Act
        var uri = settings.Uri;

        // Assert
        uri.Scheme.ShouldBe("http");
        uri.Host.ShouldBe("localhost");
        uri.Port.ShouldBe(5000);
    }

    [Test]
    public void ShouldFallbackToLocalhost_WhenReverseProxyUrlIsNotAnAbsoluteUri()
    {
        // Arrange
        var settings = NetworkSettingsModule.Create();
        settings.ReverseProxyUrl = "not-a-valid-url";
        settings.BasePath = "reaparr";

        // Act
        var uri = settings.Uri;

        // Assert
        uri.Scheme.ShouldBe("http");
        uri.Host.ShouldBe("localhost");
        uri.Port.ShouldBe(5000);
    }

    [Test]
    public void ShouldAppendBasePathToReverseProxyUrl_WhenReverseProxyUrlIsAbsolute()
    {
        // Arrange
        var settings = NetworkSettingsModule.Create();
        settings.ReverseProxyUrl = "https://plex.example.com";
        settings.BasePath = "reaparr";

        // Act
        var url = settings.Url;
        var uri = settings.Uri;

        // Assert
        uri.Scheme.ShouldBe("https");
        uri.Host.ShouldBe("plex.example.com");
        uri.AbsolutePath.ShouldBe("/reaparr");
        url.ShouldStartWith("https://plex.example.com/");
    }
}
