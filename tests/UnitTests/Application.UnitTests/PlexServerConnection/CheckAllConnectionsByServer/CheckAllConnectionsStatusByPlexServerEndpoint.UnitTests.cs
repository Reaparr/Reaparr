namespace Reaparr.Application.UnitTests;

public class CheckAllConnectionsStatusByPlexServerEndpointUnitTests
    : BaseEndpointUnitTest<
        CheckAllConnectionsStatusByPlexServerEndpoint,
        CheckAllConnectionsStatusByPlexServerRequest,
        List<PlexServerStatusDTO>
    >
{
    [Test]
    public async Task ShouldEmitAggregateConnectionTelemetryOnce_WhenManualCheckSucceeds()
    {
        // Arrange
        const int serverId = 7;
        var result = Result.Ok(
            new List<PlexServerStatus>
            {
                new()
                {
                    Id = 501,
                    IsSuccessful = true,
                    StatusCode = 200,
                    StatusMessage = "OK",
                    LastChecked = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                    PlexServerId = serverId,
                    PlexServerConnectionId = 41,
                },
            }
        );

        Mock.SetupCommand(It.IsAny<CheckAllConnectionsStatusByPlexServerCommand>)
            .ReturnsAsync(result)
            .Verifiable(Times.Once());
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.ConnectionCheckFinished(
                    serverId,
                    It.Is<Result<List<PlexServerStatus>>>(value =>
                        value.IsSuccess
                        && value.Errors.Count == 0
                        && value.Value.Count == 1
                        && value.Value[0].IsSuccessful
                        && value.Value[0].PlexServerId == serverId
                    )
                )
            )
            .Verifiable(Times.Once());

        // Act
        var endpointResult = await TestEndpointHandleAsync(new CheckAllConnectionsStatusByPlexServerRequest(serverId));

        // Assert
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status200OK);
        endpointResult.Endpoint.HttpContext.Response.Body.Position = 0;
        var response = (
            await JsonSerializer.DeserializeAsync<ResultDTO<List<PlexServerStatusDTO>>>(
                endpointResult.Endpoint.HttpContext.Response.Body,
                DefaultJsonSerializerOptions.ConfigStandard,
                CancellationToken
            )
        ).ShouldNotBeNull();
        response.IsSuccess.ShouldBeTrue();
        response.Errors.Count.ShouldBe(0);
        response.Value.ShouldNotBeNull();
        response.Value!.Count.ShouldBe(1);
        response.Value![0].PlexServerId.ShouldBe(serverId);
        response.Value![0].IsSuccessful.ShouldBeTrue();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<CheckAllConnectionsStatusByPlexServerCommand>(command =>
                            command.PlexServerId == serverId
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
    public async Task ShouldEmitAggregateConnectionTelemetryOnce_WhenAllConnectionsAreUnhealthy()
    {
        // Arrange
        const int serverId = 8;
        var result = Result
            .Ok(
                new List<PlexServerStatus>
                {
                    new()
                    {
                        Id = 502,
                        IsSuccessful = false,
                        StatusCode = 503,
                        StatusMessage = "Unavailable",
                        LastChecked = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                        PlexServerId = serverId,
                        PlexServerConnectionId = 42,
                    },
                    new()
                    {
                        Id = 503,
                        IsSuccessful = false,
                        StatusCode = 408,
                        StatusMessage = "Timeout",
                        LastChecked = new DateTime(2025, 1, 1, 0, 0, 1, DateTimeKind.Utc),
                        PlexServerId = serverId,
                        PlexServerConnectionId = 43,
                    },
                }
            )
            .WithError(new PlexServerOfflineError("all connections failed"));

        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(new CheckAllConnectionsStatusByPlexServerCommand(serverId), CancellationToken))
            .ReturnsAsync(result)
            .Verifiable(Times.Once());
        Mock.Mock<ITelemetry>()
            .Setup(x =>
                x.ConnectionCheckFinished(
                    serverId,
                    It.Is<Result<List<PlexServerStatus>>>(value =>
                        value == result
                        && value.IsFailed
                        && value.Errors.Count == 1
                        && value.Errors[0] is PlexServerOfflineError
                        && value.ValueOrDefault != null
                        && value.ValueOrDefault.Count == 2
                    )
                )
            )
            .Verifiable(Times.Once());

        // Act
        var endpointResult = await TestEndpointHandleAsync(new CheckAllConnectionsStatusByPlexServerRequest(serverId));

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status200OK);
        endpointResult.Endpoint.HttpContext.Response.Body.Position = 0;
        var response = (
            await JsonSerializer.DeserializeAsync<ResultDTO<List<PlexServerStatusDTO>>>(
                endpointResult.Endpoint.HttpContext.Response.Body,
                DefaultJsonSerializerOptions.ConfigStandard,
                CancellationToken
            )
        ).ShouldNotBeNull();
        response.IsSuccess.ShouldBeTrue();
        response.Errors.Count.ShouldBe(0);
        var statuses = response.Value.ShouldNotBeNull();
        statuses
            .Select(x =>
                (
                    x.Id,
                    x.PlexServerId,
                    x.PlexServerConnectionId,
                    x.IsSuccessful,
                    x.StatusCode,
                    x.StatusMessage,
                    x.LastChecked
                )
            )
            .ShouldBe([
                (502, serverId, 42, false, 503, "Unavailable", new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc)),
                (503, serverId, 43, false, 408, "Timeout", new DateTime(2025, 1, 1, 0, 0, 1, DateTimeKind.Utc)),
            ]);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false, StatusCodes.Status500InternalServerError)]
    [Arguments(true, StatusCodes.Status409Conflict)]
    public async Task ShouldReturnFailure_WhenConnectionProbeFails(bool disabled, int expectedStatus)
    {
        // Arrange
        const int serverId = 9;
        var result = disabled
            ? ResultExtensions
                .ServerIsDisabled("Offline server", serverId, nameof(CheckAllConnectionsStatusByPlexServerCommand))
                .ToResult<List<PlexServerStatus>>()
            : Result.Fail<List<PlexServerStatus>>("Probe failed");
        Mock.Mock<ICommandExecutor>()
            .Setup(x => x.Send(new CheckAllConnectionsStatusByPlexServerCommand(serverId), CancellationToken))
            .ReturnsAsync(result)
            .Verifiable(Times.Once());
        Mock.Mock<ITelemetry>().Setup(x => x.ConnectionCheckFinished(serverId, result)).Verifiable(Times.Once());

        // Act
        var endpointResult = await TestEndpointHandleAsync(new CheckAllConnectionsStatusByPlexServerRequest(serverId));

        // Assert
        endpointResult.IsValid.ShouldBeTrue();
        endpointResult.StatusCode.ShouldBe(expectedStatus);
        endpointResult.Endpoint.HttpContext.Response.Body.Position = 0;
        var response = (
            await JsonSerializer.DeserializeAsync<BaseResultDTO>(
                endpointResult.Endpoint.HttpContext.Response.Body,
                DefaultJsonSerializerOptions.ConfigStandard,
                CancellationToken
            )
        ).ShouldNotBeNull();
        response.IsSuccess.ShouldBeFalse();
        response.StatusCode.ShouldBe(expectedStatus);
        response.Successes.ShouldBeEmpty();
        var error = response.Errors.Single();
        error.Message.ShouldBe(result.Errors.Single().Message);
        if (disabled)
            error.Metadata[ResultExtensions.StatusCodeName].ToString().ShouldBe("409");
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }
}
