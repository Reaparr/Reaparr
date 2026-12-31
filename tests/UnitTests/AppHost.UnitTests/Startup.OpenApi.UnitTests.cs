using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Reaparr.Application;
using Reaparr.SignalR;

namespace Reaparr.AppHost.UnitTests;

[NotInParallel("FastEndpointsResolver")]
public class StartupOpenApiUnitTests
{
    [Test]
    public async Task ShouldMatchInternalHttpDocument_WhenExportingWithoutStartingAppHost()
    {
        // Arrange
        var builder = WebApplication.CreateBuilder();
        builder.Host.ConfigureAutofacBuilder(new LogBufferService());
        builder.Services.ConfigureServices(builder.Environment, new MockAppRuntimeInfo(), new MockAppBuildInfo());
        await using var app = builder.Build();
        app.MapOpenApi().AllowAnonymous();
        using var output = new MemoryStream();

        // Act
        await app.ExportInternalOpenApiAsync(output, CancellationToken.None);

        // Assert
        await using var scope = app.Services.CreateAsyncScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.Method = HttpMethods.Get;
        context.Request.Scheme = "http";
        context.Request.Host = new HostString("localhost", 5000);
        context.Request.Path = "/openapi/internal.json";
        using var response = new MemoryStream();
        context.Response.Body = response;
        await ((IApplicationBuilder)app).Build()(context);
        context.Response.StatusCode.ShouldBe(StatusCodes.Status200OK);

        response.Position = 0;
        output.Position = 0;
        var expected = await JsonNode.ParseAsync(response, cancellationToken: CancellationToken.None);
        var actual = (await JsonNode.ParseAsync(output, cancellationToken: CancellationToken.None)).ShouldNotBeNull();
        JsonNode.DeepEquals(actual, expected).ShouldBeTrue();
        var paths = actual["paths"]!.AsObject();
        paths.Select(path => path.Key).ShouldNotContain(path => path.StartsWith("/api/public/"));
        var headers = paths[ApiRoutes.SettingsController]!["get"]!["responses"]!["200"]!["headers"]!;
        headers[ReaparrHeaders.Version]!["required"]!.GetValue<bool>().ShouldBeTrue();
        headers[ReaparrHeaders.Platform]!["required"]!.GetValue<bool>().ShouldBeTrue();
        var schemas = actual["components"]!["schemas"]!;
        schemas[nameof(ServerDownloadProgressMessagePackDTO)]!["required"]!
            .AsArray()
            .Select(name => name!.GetValue<string>())
            .ShouldBe(["id", "downloadableTasksCount", "downloads"], ignoreOrder: true);
        schemas[nameof(MessageTypes)]!["x-enumNames"]!
            .AsArray()
            .Select(name => name!.GetValue<string>())
            .ShouldBe(Enum.GetNames<MessageTypes>());
    }
}
