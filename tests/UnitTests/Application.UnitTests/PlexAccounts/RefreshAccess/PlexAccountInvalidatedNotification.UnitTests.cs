namespace Reaparr.Application.UnitTests;

public class PlexAccountInvalidatedHandlerUnitTests : BaseUnitTest<PlexAccountInvalidatedHandler>
{
    [Test]
    public async Task ShouldForwardAccountIdentityToCredentialRejectionNotification()
    {
        // Arrange
        var notification = new PlexAccountInvalidatedNotification(42, "Account display name");
        Mock.Mock<INotificationIntegration>()
            .Setup(x => x.TrackPlexAccountCredentialsRejected(42, "Account display name"))
            .Returns(true)
            .Verifiable(Times.Once());

        // Act
        await Sut.HandleAsync(notification, CancellationToken);

        // Assert
        Mock.Mock<INotificationIntegration>().Verify();
        Mock.Mock<INotificationIntegration>().VerifyNoOtherCalls();
    }
}
