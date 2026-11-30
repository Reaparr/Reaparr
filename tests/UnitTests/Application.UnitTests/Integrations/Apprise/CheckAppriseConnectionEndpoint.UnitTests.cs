using Microsoft.Extensions.DependencyInjection;
using Reaparr.BaseTests;
using Reaparr.Domain;

namespace Reaparr.Application.UnitTests;

public sealed class CheckAppriseConnectionEndpointUnitTests
    : BaseEndpointUnitTest<
        CheckAppriseConnectionEndpoint,
        CheckAppriseConnectionRequest,
        ResultDTO<NotificationTestAcknowledgment>
    >
{
    [Test]
    public async Task ShouldReturnBadGateway_WhenAppriseConnectionFails()
    {
        // Act
        var outcome = await TestEndpointHandleAsync(
            new CheckAppriseConnectionRequest { Url = "http://127.0.0.1:1/root", ConfigId = "team" },
            services =>
            {
                services.AddSingleton<IAppRuntimeInfo>(new MockAppRuntimeInfo());
                services.AddSingleton<IAppBuildInfo>(new MockAppBuildInfo());
            }
        );

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status502BadGateway);
        outcome.Response.ShouldNotBeNull().IsSuccess.ShouldBeFalse();
        outcome.Response.Errors.Count.ShouldBe(1);
        outcome.Response.Errors.Single().Message.ShouldBe("Could not connect to Apprise.");
        outcome.Response.Errors.Single().Message.ShouldNotContain("sensitive endpoint detail");
    }

    [Test]
    [Arguments((string?)null)]
    [Arguments("https://apprise.test?token=value")]
    public async Task ShouldRejectInvalidUrl_BeforeHandling(string? url)
    {
        // Arrange
        var request = new CheckAppriseConnectionRequest { Url = url!, ConfigId = "team" };

        // Act
        var validation = await ValidateEndpointRequestAsync(request, CancellationToken);

        // Assert
        validation.ShouldNotBeNull().Errors.ShouldHaveSingleItem().PropertyName.ShouldBe("Url");
    }
}
