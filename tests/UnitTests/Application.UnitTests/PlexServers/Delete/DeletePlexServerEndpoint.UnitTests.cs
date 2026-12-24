namespace Reaparr.Application.UnitTests;

public class DeletePlexServerEndpointUnitTests
    : BaseEndpointUnitTest<DeletePlexServerEndpoint, DeletePlexServerEndpointRequest, BaseResultDTO>
{
    [Test]
    public async Task ShouldQueueServerDeletionAndReturnOk_WhenRequestIsValid()
    {
        // Arrange
        const int serverId = 42;
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(new QueueDeletePlexServerJobCommand(serverId), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new DeletePlexServerEndpointRequest { PlexServerId = serverId }
        );

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var result = endpointResult.Response.ShouldNotBeNull();
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldReturnConflict_WhenQueueCommandReturns409Conflict()
    {
        // Arrange
        const int serverId = 42;
        var conflict = Result.Fail(
            new Error("Server state changed. Refresh background activity and try again.").WithMetadata(
                ResultExtensions.StatusCodeName,
                StatusCodes.Status409Conflict
            )
        );
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(new QueueDeletePlexServerJobCommand(serverId), It.IsAny<CancellationToken>()))
            .ReturnsAsync(conflict)
            .Verifiable(Times.Once());

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new DeletePlexServerEndpointRequest { PlexServerId = serverId }
        );

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status409Conflict);
        var result = endpointResult.Response.ShouldNotBeNull();
        result.IsSuccess.ShouldBeFalse();
        result.StatusCode.ShouldBe(StatusCodes.Status409Conflict);
        result.Errors.Count.ShouldBe(1);
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldReturnInternalServerError_WhenQueueCommandFails()
    {
        // Arrange
        const int serverId = 42;
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(new QueueDeletePlexServerJobCommand(serverId), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Fail("scheduler unavailable"))
            .Verifiable(Times.Once());

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new DeletePlexServerEndpointRequest { PlexServerId = serverId }
        );

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status500InternalServerError);
        var result = endpointResult.Response.ShouldNotBeNull();
        result.IsSuccess.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
        result.Errors[0].Message.ShouldContain("scheduler unavailable");
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldForwardRequestCancellationToken_WhenClientDisconnects()
    {
        // Arrange
        const int serverId = 42;
        using var request = new CancellationTokenSource();
        var requestToken = request.Token;
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(new QueueDeletePlexServerJobCommand(serverId), requestToken))
            .Callback(request.Cancel)
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        var endpoint = SetupEndpointUnitTest<DeletePlexServerEndpoint>();

        // Act
        await endpoint.HandleAsync(new DeletePlexServerEndpointRequest { PlexServerId = serverId }, requestToken);

        // Assert
        request.IsCancellationRequested.ShouldBeTrue();
        Mock.Mock<ICommandExecutor>().Verify();
    }

    [Test]
    public async Task ShouldRejectInvalidPlexServerIdWithoutDispatchingCommand_WhenPlexServerIdIsNotPositive()
    {
        // Arrange
        var request = new DeletePlexServerEndpointRequest { PlexServerId = 0 };

        // Act
        var endpointResult = await TestEndpointHandleAsync(request);

        // Assert
        endpointResult.IsValid.ShouldBeFalse();
        endpointResult.ValidationErrors.ShouldNotBeEmpty();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<QueueDeletePlexServerJobCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }
}
