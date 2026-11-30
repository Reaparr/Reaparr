using Microsoft.Extensions.DependencyInjection;
using Reaparr.Domain;

namespace Reaparr.Application.UnitTests;

public sealed class TestAppriseIntegrationEndpointUnitTests
    : BaseEndpointWithoutRequestUnitTest<TestAppriseIntegrationEndpoint, ResultDTO<NotificationTestAcknowledgment>>
{
    [Test]
    public async Task ShouldReturnNotFound_WhenSavedAppriseDoesNotExist()
    {
        // Arrange
        await SetupDatabase(78343);
        var endpoint = SetupEndpointUnitTest<TestAppriseIntegrationEndpoint>(services =>
        {
            services.AddSingleton<IAppRuntimeInfo>(new MockAppRuntimeInfo());
            services.AddSingleton<IAppBuildInfo>(new MockAppBuildInfo());
        });
        endpoint.HttpContext.Request.RouteValues["integrationId"] = Guid.NewGuid().ToString();
        endpoint.HttpContext.Response.Body = new MemoryStream();

        // Act
        await endpoint.HandleAsync(CancellationToken);
        var response = await GetEndpointResponseAsync(endpoint, CancellationToken);

        // Assert
        response.ShouldNotBeNull();
        response.IsSuccess.ShouldBeFalse();
        response.Errors.Count.ShouldBe(1);
        endpoint.HttpContext.Response.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
    }
}
