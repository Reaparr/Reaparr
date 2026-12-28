namespace Reaparr.Application.UnitTests;

public class ValidatePlexServerConnectionEndpointUnitTests
    : BaseEndpointUnitTest<
        ValidatePlexServerConnectionEndpoint,
        ValidatePlexServerConnectionEndpointRequest,
        ResultDTO<ServerIdentityDTO>
    >
{
    [Test]
    public async Task ShouldEmitConnectionCheckTelemetryOnce_WhenValidationSucceeds()
    {
        // Arrange
        const string url = "https://plex.example";
        var result = Result.Ok(
            new ServerIdentityDTO
            {
                Claimed = true,
                MachineIdentifier = "machine-id",
                Version = "1.0.0",
            }
        );

        Mock.SetupCommand(() => It.Is<ValidatePlexConnectionUrlCommand>(command => command.PlexConnectionUrl == url))
            .ReturnsAsync(result)
            .Verifiable(Times.Once());
        Mock.Mock<ITelemetry>()
            .Setup(x => x.ConnectionCheckFinished(It.Is<ResultBase>(value => value.IsSuccess)))
            .Verifiable(Times.Once());

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new ValidatePlexServerConnectionEndpointRequest { Url = url }
        );

        // Assert
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status200OK);
        endpointResult.Response.ShouldNotBeNull();
        endpointResult.Response!.IsSuccess.ShouldBeTrue();
        endpointResult.Response.Errors.Count.ShouldBe(0);
        endpointResult.Response.Value.ShouldNotBeNull();
        endpointResult.Response.Value!.MachineIdentifier.ShouldBe("machine-id");
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x =>
                    x.Send(
                        It.Is<ValidatePlexConnectionUrlCommand>(command => command.PlexConnectionUrl == url),
                        It.IsAny<CancellationToken>()
                    ),
                Times.Once()
            );
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldEmitFailureTelemetryAndReturnFailure_WhenConnectionCheckFails()
    {
        // Arrange
        const string url = "https://plex.example";
        Mock.SetupCommand(() => It.Is<ValidatePlexConnectionUrlCommand>(command => command.PlexConnectionUrl == url))
            .ReturnsAsync(Result.Fail<ServerIdentityDTO>("Plex server could not be reached"))
            .Verifiable(Times.Once());
        Mock.Mock<ITelemetry>()
            .Setup(x => x.ConnectionCheckFinished(It.Is<ResultBase>(value => !value.IsSuccess)))
            .Verifiable(Times.Once());

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new ValidatePlexServerConnectionEndpointRequest { Url = url }
        );

        // Assert
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status500InternalServerError);
        endpointResult.Response.ShouldNotBeNull();
        endpointResult.Response!.IsSuccess.ShouldBeFalse();
        endpointResult.Response.Errors.Count.ShouldBe(1);
        Mock.Mock<ICommandExecutor>().Verify();
        Mock.Mock<ITelemetry>().Verify();
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldReturnGatewayTimeout_WhenHttpIpv6ConnectionTimesOut()
    {
        const string url = "http://[2001:db8::42]:32400";
        var timeout = ResultExtensions
            .Create408RequestTimeoutError("Plex request timed out")
            .ToResult<ServerIdentityDTO>();
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x => x.Send(new ValidatePlexConnectionUrlCommand(url), CancellationToken))
            .ReturnsAsync(timeout)
            .Verifiable(Times.Once());
        var telemetry = Mock.Mock<ITelemetry>();
        telemetry.Setup(x => x.ConnectionCheckFinished(timeout)).Verifiable(Times.Once());

        var response = await TestEndpointHandleAsync(new ValidatePlexServerConnectionEndpointRequest { Url = url });

        response.IsValid.ShouldBeTrue();
        response.StatusCode.ShouldBe(StatusCodes.Status504GatewayTimeout);
        var result = response.Response.ShouldNotBeNull();
        result.StatusCode.ShouldBe(StatusCodes.Status504GatewayTimeout);
        result.IsSuccess.ShouldBeFalse();
        var error = result.Errors.Single();
        error.Message.ShouldBe("Plex request timed out");
        error.Metadata[ResultExtensions.StatusCodeName].ToString().ShouldBe("408");
        result.Successes.ShouldBeEmpty();
        result.Value.ShouldBeNull();
        executor.Verify();
        executor.VerifyNoOtherCalls();
        telemetry.Verify();
        telemetry.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments("")]
    [Arguments("not-a-url")]
    [Arguments("ftp://example.com")]
    public async Task ShouldRejectInvalidUrlWithoutExecutingCommand_WhenUrlIsInvalid(string invalidUrl)
    {
        // Arrange
        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new ValidatePlexServerConnectionEndpointRequest { Url = invalidUrl }
        );

        // Assert
        endpointResult.IsValid.ShouldBeFalse();
        endpointResult.Response.ShouldBeNull();
        endpointResult.ValidationResult.ShouldNotBeNull();
        endpointResult.ValidationResult.Errors.ShouldContain(x =>
            x.PropertyName == nameof(ValidatePlexServerConnectionEndpointRequest.Url)
        );
        Mock.Mock<ICommandExecutor>()
            .Verify(
                x => x.Send(It.IsAny<ValidatePlexConnectionUrlCommand>(), It.IsAny<CancellationToken>()),
                Times.Never()
            );
    }
}
