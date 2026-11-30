using Microsoft.Extensions.DependencyInjection;

namespace Reaparr.Application.UnitTests;

public class CheckWebhookConnectionEndpointUnitTests
    : BaseEndpointUnitTest<
        CheckWebhookConnectionEndpoint,
        CheckWebhookConnectionRequest,
        ResultDTO<NotificationTestAcknowledgment>
    >
{
    [Test]
    public async Task ShouldReturnBadGateway_WhenNetworkFails()
    {
        // Arrange
        await SetupDatabase(55323);
        Action<IServiceCollection> extraServices = services =>
            services
                .AddSingleton<IAppRuntimeInfo>(new Reaparr.BaseTests.MockAppRuntimeInfo())
                .AddSingleton<IAppBuildInfo>(new Reaparr.BaseTests.MockAppBuildInfo());

        // Act
        var endpointResult = await TestEndpointHandleAsync(
            new CheckWebhookConnectionRequest { Url = "http://127.0.0.1:1/" },
            extraServices: extraServices
        );
        var result = endpointResult.Response!;

        // Assert
        endpointResult.StatusCode.ShouldBe(StatusCodes.Status502BadGateway);
        result.IsSuccess.ShouldBeFalse();
        result.Errors.Count.ShouldBe(1);
        result.Errors.Single().Message.ShouldNotContain("network-secret");
    }

    [Test]
    [Arguments((string?)null)]
    [Arguments("ftp://receiver.test")]
    public async Task ShouldRejectInvalidUrl_BeforeHandling(string? url)
    {
        // Arrange
        var request = new CheckWebhookConnectionRequest { Url = url! };

        // Act
        var validation = await ValidateEndpointRequestAsync(request, CancellationToken);

        // Assert
        validation.ShouldNotBeNull().Errors.ShouldHaveSingleItem().PropertyName.ShouldBe("Url");
    }
}
