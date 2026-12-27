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
        static IFileInfo CreateFile(string name, string content)
        {
            var bytes = Encoding.UTF8.GetBytes(content);
            var file = new Mock<IFileInfo>();
            file.SetupGet(x => x.Name).Returns(name);
            file.SetupGet(x => x.Exists).Returns(true);
            file.SetupGet(x => x.Length).Returns(bytes.Length);
            file.SetupGet(x => x.LastModified).Returns(DateTimeOffset.UnixEpoch);
            file.Setup(x => x.CreateReadStream()).Returns(() => new MemoryStream(bytes, writable: false));
            return file.Object;
        }

        // Arrange
        const string page = "<html>Reaparr test page</html>";
        const string script = "export const current = true;";
        var files = new Mock<IFileProvider>();
        files.Setup(x => x.GetFileInfo(It.IsAny<string>())).Returns(new NotFoundFileInfo("missing"));
        files.Setup(x => x.GetFileInfo("/index.html")).Returns(CreateFile("index.html", page));
        files.Setup(x => x.GetFileInfo("/_nuxt/current.js")).Returns(CreateFile("current.js", script));
        files.Setup(x => x.GetFileInfo("/_nuxt/builds/latest.json")).Returns(CreateFile("latest.json", "{}"));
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
        foreach (var path in new[] { "/settings/advanced", "/index.html" })
        {
            using var navigation = await client.GetAsync(path);
            navigation.StatusCode.ShouldBe(HttpStatusCode.OK);
            navigation.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
            (await navigation.Content.ReadAsStringAsync()).ShouldBe(page);
        }
        using var head = new HttpRequestMessage(HttpMethod.Head, "/library/42");
        using var response = await client.SendAsync(head);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        response.Content.Headers.ContentLength.ShouldBe(Encoding.UTF8.GetByteCount(page));

        using var latest = await client.GetAsync("/_nuxt/builds/latest.json");
        latest.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        (await latest.Content.ReadAsStringAsync()).ShouldBe("{}");
        using var module = await client.GetAsync("/_nuxt/current.js");
        module.StatusCode.ShouldBe(HttpStatusCode.OK);
        module
            .Content.Headers.ContentType.ShouldNotBeNull()
            .MediaType.ShouldBeOneOf("text/javascript", "application/javascript");
        (module.Headers.CacheControl?.NoStore).ShouldNotBe(true);
        (await module.Content.ReadAsStringAsync()).ShouldBe(script);
        foreach (var path in new[] { "/_nuxt/obsolete.js", "/_nuxt/missing", "/missing.js" })
        {
            using var missing = await client.GetAsync(path);
            missing.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            (missing.Content.Headers.ContentType?.MediaType).ShouldNotBe("text/html");
        }
    }
}
