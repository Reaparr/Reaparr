namespace Reaparr.Build.UnitTests;

public class DesktopRuntimeCatalogUnitTests : BaseUnitTest
{
    [Test]
    public void ShouldThrowHelpfulMessage_WhenRuntimeIdentifierIsMissing()
    {
        // Act
        var action = () => DesktopRuntimeCatalog.Get(string.Empty);

        // Assert
        var exception = action.ShouldThrow<ArgumentException>();
        exception.Message.ShouldContain("A runtime identifier is required");
        exception.Message.ShouldContain("--rid <RID>");
        exception.Message.ShouldContain("linux-x64");
    }

    [Test]
    public void ShouldThrowArgumentOutOfRange_WhenRuntimeIdentifierIsUnsupported()
    {
        // Act
        var action = () => DesktopRuntimeCatalog.Get("freebsd-x64");

        // Assert
        var exception = action.ShouldThrow<ArgumentOutOfRangeException>();
        exception.Message.ShouldContain("Unsupported desktop RID");
        exception.Message.ShouldContain("linux-x64");
    }

    [Test]
    [Arguments("linux-x64", "Desktop-linux-x64", "Reaparr.AppHost")]
    [Arguments("linux-arm64", "Desktop-linux-arm64", "Reaparr.AppHost")]
    [Arguments("win-x64", "Desktop-win-x64", "Reaparr.AppHost.exe")]
    [Arguments("win-arm64", "Desktop-win-arm64", "Reaparr.AppHost.exe")]
    [Arguments("osx-x64", "Desktop-osx-x64", "Reaparr.AppHost")]
    [Arguments("osx-arm64", "Desktop-osx-arm64", "Reaparr.AppHost")]
    public void ShouldResolveExpectedRuntime_WhenRuntimeIdentifierIsSupported(
        string runtimeIdentifier,
        string publishProfile,
        string mainExecutable
    )
    {
        // Act
        var runtime = DesktopRuntimeCatalog.Get(runtimeIdentifier);

        // Assert
        runtime.RuntimeIdentifier.ShouldBe(runtimeIdentifier);
        runtime.PublishProfile.ShouldBe(publishProfile);
        runtime.MainExecutable.ShouldBe(mainExecutable);
    }

    [Test]
    public void ShouldResolveRuntimeIdentifierCaseInsensitively()
    {
        // Act
        var runtime = DesktopRuntimeCatalog.Get("LINUX-X64");

        // Assert
        runtime.RuntimeIdentifier.ShouldBe("linux-x64");
    }

    [Test]
    public void ShouldReturnFalse_WhenTryGetRuntimeIdentifierIsUnsupported()
    {
        // Act
        var found = DesktopRuntimeCatalog.TryGet("freebsd-x64", out _);

        // Assert
        found.ShouldBeFalse();
    }
}
