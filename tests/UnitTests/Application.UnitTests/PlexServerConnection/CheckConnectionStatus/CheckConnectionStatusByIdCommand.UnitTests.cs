namespace Reaparr.Application.UnitTests;

public class CheckConnectionStatusByIdCommandUnitTests : BaseCommandUnitTest<CheckConnectionStatusByIdCommand>
{
    [Test]
    public async Task ShouldReturnProbeWithoutChangingExistingStatus_WhenConnectionAlreadyHasStatus()
    {
        // Arrange
        await SetupDatabase(57231, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 1;
        });

        var dbContext = IDbContext;
        var plexServerConnection = await dbContext.PlexServerConnections.SingleAsync(CancellationToken);
        var existingStatus = await dbContext.PlexServerStatuses.SingleAsync(CancellationToken);

        Mock.SetupCommand(It.IsAny<GetServerStatusCommand>)
            .ReturnsAsync(
                Result.Ok(
                    new PlexServerStatus
                    {
                        IsSuccessful = false,
                        StatusCode = 503,
                        StatusMessage = "The Plex server could not be reached.",
                        LastChecked = DateTime.UtcNow.AddMinutes(1),
                        PlexServerId = plexServerConnection.PlexServerId,
                        PlexServerConnectionId = plexServerConnection.Id,
                    }
                )
            )
            .Verifiable(Times.Once);

        // Act
        var result = await TestHandlerExecuteAsync<PlexServerStatus>(
            new CheckConnectionStatusByIdCommand(plexServerConnection.Id)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.StatusCode.ShouldBe(503);
        result.Value.IsSuccessful.ShouldBeFalse();
        var persisted = await IDbContext.PlexServerStatuses.SingleAsync(CancellationToken);
        persisted.Id.ShouldBe(existingStatus.Id);
        persisted.IsSuccessful.ShouldBe(existingStatus.IsSuccessful);
        persisted.StatusCode.ShouldBe(existingStatus.StatusCode);
        persisted.StatusMessage.ShouldBe(existingStatus.StatusMessage);
        persisted.LastChecked.ShouldBe(existingStatus.LastChecked);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.ConnectionCheckFinished(It.IsAny<int>(), It.IsAny<Result<PlexServerStatus>>()),
                Times.Never()
            );
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldReturnProbeWithoutInsertingStatus_WhenConnectionDoesNotHaveStatus()
    {
        // Arrange
        await SetupDatabase(57232, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 1;
        });

        var dbContext = IDbContext;
        var plexServerConnection = await dbContext.PlexServerConnections.SingleAsync(CancellationToken);
        await dbContext.PlexServerStatuses.ExecuteDeleteAsync(CancellationToken);

        Mock.SetupCommand(It.IsAny<GetServerStatusCommand>)
            .ReturnsAsync(
                Result.Ok(
                    new PlexServerStatus
                    {
                        IsSuccessful = true,
                        StatusCode = 200,
                        StatusMessage = "The Plex server is online!",
                        LastChecked = DateTime.UtcNow,
                        PlexServerId = plexServerConnection.PlexServerId,
                        PlexServerConnectionId = plexServerConnection.Id,
                    }
                )
            )
            .Verifiable(Times.Once);

        // Act
        var result = await TestHandlerExecuteAsync<PlexServerStatus>(
            new CheckConnectionStatusByIdCommand(plexServerConnection.Id)
        );

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.IsSuccessful.ShouldBeTrue();
        result.Value.StatusCode.ShouldBe(200);
        result.Value.PlexServerId.ShouldBe(plexServerConnection.PlexServerId);
        result.Value.PlexServerConnectionId.ShouldBe(plexServerConnection.Id);
        (await IDbContext.PlexServerStatuses.CountAsync(CancellationToken)).ShouldBe(0);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.ConnectionCheckFinished(It.IsAny<int>(), It.IsAny<Result<PlexServerStatus>>()),
                Times.Never()
            );
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }
}
