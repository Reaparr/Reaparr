namespace Reaparr.Logging.UnitTests;

public class PlexAccountPrivacyUnitTests
{
    [Test]
    [Arguments("PlexAccount", true)]
    [Arguments("PLEXACCOUNT", true)]
    [Arguments("Found a plexaccount record", true)]
    [Arguments("Plex account was deleted", true)]
    [Arguments("account with username bob", true)]
    [Arguments("for account: bob", true)]
    [Arguments("username=admin", true)]
    [Arguments("X-Plex-Token=secret", true)]
    [Arguments("x-plex-token=secret", true)]
    [Arguments("X-Plex-Client-Identifier=abc", true)]
    [Arguments("AuthenticationToken=secret", true)]
    [Arguments("Library title is Toy Story", false)]
    [Arguments("plex download started", false)]
    [Arguments("token expired", false)]
    [Arguments("", false)]
    public void ShouldDetectAccountData_WhenTextContainsOrOmitsASensitiveMarker(string text, bool expected)
    {
        // Act
        var result = PlexAccountPrivacy.ContainsAccountData(text);

        // Assert
        result.ShouldBe(expected);
    }

    [Test]
    public void ShouldDetectAccountData_WhenExceptionMessageContainsAMarker()
    {
        // Arrange
        var exception = new InvalidOperationException("Request failed with X-Plex-Token=secret");

        // Act
        var result = PlexAccountPrivacy.ContainsAccountData(exception);

        // Assert
        result.ShouldBeTrue();
    }

    [Test]
    public void ShouldDetectAccountData_WhenItIsOnlyInTheInnermostException()
    {
        // Arrange
        var inner = new InvalidOperationException("authentication token rejected for account with username bob");
        var middle = new ApplicationException("wrapped", inner);
        var exception = new Exception("outer failure", middle);

        // Act
        var result = PlexAccountPrivacy.ContainsAccountData(exception);

        // Assert
        result.ShouldBeTrue();
    }

    [Test]
    public void ShouldDetectAccountData_WhenItIsOnlyInAnAggregateInnerException()
    {
        // Arrange
        var exception = new AggregateException(
            "tasks failed",
            new InvalidOperationException("plain failure"),
            new InvalidOperationException("login failed for account: bob")
        );

        // Act
        var result = PlexAccountPrivacy.ContainsAccountData(exception);

        // Assert
        result.ShouldBeTrue();
    }

    [Test]
    public void ShouldNotDetectAccountData_WhenExceptionContainsNoMarker()
    {
        // Arrange
        var exception = new InvalidOperationException("library sync failed", new IOException("network unavailable"));

        // Act
        var result = PlexAccountPrivacy.ContainsAccountData(exception);

        // Assert
        result.ShouldBeFalse();
    }
}
