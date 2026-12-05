namespace Reaparr.Application.UnitTests;

public class CheckConnectionStatusByIdEndpointUnitTests
    : BaseEndpointUnitTest<CheckConnectionStatusByIdEndpoint, CheckConnectionStatusByIdRequest, PlexServerStatusDTO>
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldPersistStatusAndEmitTelemetryOnce_WhenManualCheckSucceeds(bool hasExistingStatus)
    {
        // Arrange
        await SetupDatabase(57233, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 1;
        });
        var db = IDbContext;
        var connection = await db.PlexServerConnections.SingleAsync(CancellationToken);
        var connectionId = connection.Id;
        var original = await db.PlexServerStatuses.SingleAsync(CancellationToken);
        if (!hasExistingStatus)
            await db.PlexServerStatuses.ExecuteDeleteAsync(CancellationToken);
        var status = new PlexServerStatus
        {
            IsSuccessful = true,
            StatusCode = 200,
            StatusMessage = "OK",
            LastChecked = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            PlexServerId = connection.PlexServerId,
            PlexServerConnectionId = connectionId,
        };
        var result = Result.Ok(status);

        Mock.SetupCommand(It.IsAny<CheckConnectionStatusByIdCommand>).ReturnsAsync(result).Verifiable(Times.Once());
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.ConnectionCheckFinished(
                    connectionId,
                    It.Is<Result<PlexServerStatus>>(value =>
                        value.IsSuccess
                        && value.Errors.Count == 0
                        && value.Value.IsSuccessful
                        && value.Value.PlexServerConnectionId == connectionId
                    )
                )
            )
            .Verifiable(Times.Once());

        // Act
        var endpointResult = await TestEndpointHandleAsync(new CheckConnectionStatusByIdRequest(connectionId));

        // Assert
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var response = (
            await JsonSerializer.DeserializeAsync<ResultDTO<PlexServerStatusDTO>>(
                endpointResult.Endpoint.HttpContext.Response.Body,
                DefaultJsonSerializerOptions.ConfigStandard,
                CancellationToken
            )
        ).ShouldNotBeNull();
        response.IsSuccess.ShouldBeTrue();
        response.Errors.Count.ShouldBe(0);
        response.Value.ShouldNotBeNull();
        var persisted = await db.PlexServerStatuses.SingleAsync(CancellationToken);
        persisted.PlexServerConnectionId.ShouldBe(connectionId);
        persisted.IsSuccessful.ShouldBeTrue();
        persisted.StatusCode.ShouldBe(200);
        persisted.StatusMessage.ShouldBe("OK");
        persisted.LastChecked.ShouldBe(status.LastChecked);
        if (hasExistingStatus)
            persisted.Id.ShouldBe(original.Id);
        response.Value.PlexServerConnectionId.ShouldBe(connectionId);
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<CheckConnectionStatusByIdCommand>(command =>
                            command.PlexServerConnectionId == connectionId
                        ),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Once()
            );
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldEmitConnectionTelemetryOnce_WhenManualCheckFails()
    {
        // Arrange
        const int connectionId = 42;
        var result = Result
            .Fail<PlexServerStatus>("probe failed")
            .AddStatusCode(System.Net.HttpStatusCode.ServiceUnavailable, "probe failed");

        Mock.SetupCommand(It.IsAny<CheckConnectionStatusByIdCommand>).ReturnsAsync(result).Verifiable(Times.Once());
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.ConnectionCheckFinished(
                    connectionId,
                    It.Is<Result<PlexServerStatus>>(value => value.IsFailed && value.ValueOrDefault == null)
                )
            )
            .Verifiable(Times.Once());

        // Act
        var endpointResult = await TestEndpointHandleAsync(new CheckConnectionStatusByIdRequest(connectionId));

        // Assert
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status503ServiceUnavailable);
        var response = (
            await JsonSerializer.DeserializeAsync<BaseResultDTO>(
                endpointResult.Endpoint.HttpContext.Response.Body,
                DefaultJsonSerializerOptions.ConfigStandard,
                CancellationToken
            )
        ).ShouldNotBeNull();
        response.IsSuccess.ShouldBeFalse();
        response.Errors.Count.ShouldBe(2);
        response.Errors.Select(error => error.Message).ShouldBe(["probe failed", "probe failed"]);
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<CheckConnectionStatusByIdCommand>(command =>
                            command.PlexServerConnectionId == connectionId
                        ),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Once()
            );
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldReturnNotFoundWithoutSaving_WhenConnectionDisappearsDuringProbe()
    {
        // Arrange
        await SetupDatabase(57234, config =>
        {
            config.PlexServerCount = 1;
            config.PlexServerConnectionPerServerCount = 1;
        });
        var db = IDbContext;
        var connection = await db.PlexServerConnections.SingleAsync(CancellationToken);
        Mock.SetupCommand(It.IsAny<CheckConnectionStatusByIdCommand>)
            .Returns(
                async (CheckConnectionStatusByIdCommand _, CancellationToken token) =>
                {
                    await db.PlexServerConnections.Where(x => x.Id == connection.Id).ExecuteDeleteAsync(token);
                    return Result.Ok(
                        new PlexServerStatus
                        {
                            IsSuccessful = true,
                            StatusCode = 200,
                            StatusMessage = "OK",
                            LastChecked = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                            PlexServerId = connection.PlexServerId,
                            PlexServerConnectionId = connection.Id,
                        }
                    );
                }
            )
            .Verifiable(Times.Once());
        Mock.Mock<ITelemetry>()
            .Setup(x => x.ConnectionCheckFinished(connection.Id, It.Is<Result<PlexServerStatus>>(r => r.IsFailed)))
            .Verifiable(Times.Once());

        // Act
        var response = await TestEndpointHandleAsync(new CheckConnectionStatusByIdRequest(connection.Id));

        // Assert
        response.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        (await db.PlexServerStatuses.CountAsync(CancellationToken)).ShouldBe(0);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ITelemetry>().Verify();
    }
}
