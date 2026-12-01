using System.Net;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.SpaServices.StaticFiles;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;

namespace Reaparr.AppHost.UnitTests;

public class StartupSpaUnitTests
{
    [Test]
    public async Task ShouldServeNavigationWithoutRewritingApiOrPostRequests()
    {
        // Arrange: make index.html readable to distinguish a routing error from missing assets.
        const string page = "<html>Reaparr test page</html>";
        var bytes = Encoding.UTF8.GetBytes(page);
        var index = new Mock<IFileInfo>();
        index.SetupGet(x => x.Exists).Returns(true);
        index.SetupGet(x => x.Length).Returns(bytes.Length);
        index.SetupGet(x => x.LastModified).Returns(DateTimeOffset.UnixEpoch);
        index.Setup(x => x.CreateReadStream()).Returns(() => new MemoryStream(bytes, writable: false));
        var files = new Mock<IFileProvider>();
        files.Setup(x => x.GetFileInfo(It.IsAny<string>())).Returns(new NotFoundFileInfo("missing"));
        files.Setup(x => x.GetFileInfo("/index.html")).Returns(index.Object);
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(Mock.Of<ISpaStaticFileProvider>(x => x.FileProvider == files.Object));
        await using var app = builder.Build();
        app.UseRouting();
        app.UseProductionSpa();
        app.MapPost("/api/test", () => "API response");
        await app.StartAsync();
        using var client = app.GetTestClient();

        // Act / Assert
        using var legacy = await client.PostAsync("/api/v2/auth/login", null);
        legacy.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        using var unknownApi = await client.GetAsync("/api/unmatched");
        unknownApi.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        using var unmatchedPost = await client.PostAsync("/unmatched", null);
        unmatchedPost.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        using var knownApi = await client.PostAsync("/api/test", null);
        (await knownApi.Content.ReadAsStringAsync()).ShouldBe("API response");
        (await client.GetStringAsync("/library/42")).ShouldBe(page);
        using var head = new HttpRequestMessage(HttpMethod.Head, "/library/42");
        using var response = await client.SendAsync(head);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentLength.ShouldBe(bytes.LongLength);
    }
}
