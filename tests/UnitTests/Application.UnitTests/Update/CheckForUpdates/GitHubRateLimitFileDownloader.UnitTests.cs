using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace Reaparr.Application.UnitTests;

public class GitHubRateLimitFileDownloaderUnitTests : BaseUnitTest
{
    [Test]
    public async Task ShouldClassifyHttp2ForbiddenWithExhaustedRateLimitHeaderAs429WithoutRetry()
    {
        // Arrange
        var attempts = 0;
        var downloader = new GitHubRateLimitFileDownloader(() =>
            new StubHttpMessageHandler(_ =>
            {
                attempts++;
                var response = new HttpResponseMessage(HttpStatusCode.Forbidden)
                {
                    ReasonPhrase = string.Empty,
                    Content = new StringContent(
                        """{"message":"API rate limit exceeded"}""",
                        Encoding.UTF8,
                        "application/json"
                    ),
                };
                response.Headers.Add("X-RateLimit-Remaining", "0");
                return response;
            })
        );

        // Act
        var exception = await Should.ThrowAsync<HttpRequestException>(() =>
            downloader.DownloadString("https://api.github.com/repos/Reaparr/Reaparr/releases", null, 1)
        );

        // Assert
        exception.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        attempts.ShouldBe(1);
    }

    [Test]
    public async Task ShouldClassifySecondaryRateLimitBodyAs429_WhenHeadersDoNotIndicateExhaustion()
    {
        // Arrange
        var attempts = 0;
        var downloader = new GitHubRateLimitFileDownloader(() =>
            new StubHttpMessageHandler(_ =>
            {
                attempts++;
                var response = new HttpResponseMessage(HttpStatusCode.Forbidden)
                {
                    ReasonPhrase = string.Empty,
                    Content = new StringContent(
                        """{"message":"You have exceeded a secondary rate limit. Please wait a few minutes before you try again."}""",
                        Encoding.UTF8,
                        "application/json"
                    ),
                };
                response.Headers.Add("X-RateLimit-Remaining", "55");
                return response;
            })
        );

        // Act
        var exception = await Should.ThrowAsync<HttpRequestException>(() =>
            downloader.DownloadString("https://api.github.com/repos/Reaparr/Reaparr/releases", null, 1)
        );

        // Assert
        exception.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        attempts.ShouldBe(1);
    }

    [Test]
    public async Task ShouldClassifyForbiddenWithRetryAfterHeaderAs429WithoutRetry()
    {
        // Arrange
        var attempts = 0;
        var downloader = new GitHubRateLimitFileDownloader(() =>
            new StubHttpMessageHandler(_ =>
            {
                attempts++;
                var response = new HttpResponseMessage(HttpStatusCode.Forbidden)
                {
                    ReasonPhrase = string.Empty,
                    Content = new StringContent(
                        """{"message":"Temporarily throttled"}""",
                        Encoding.UTF8,
                        "application/json"
                    ),
                };
                response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(2));
                return response;
            })
        );

        // Act
        var exception = await Should.ThrowAsync<HttpRequestException>(() =>
            downloader.DownloadString("https://api.github.com/repos/Reaparr/Reaparr/releases", null, 1)
        );

        // Assert
        exception.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        attempts.ShouldBe(1);
    }

    [Test]
    public async Task ShouldPreserveForbiddenStatus_WhenResponseIsGenuineAuthFailure()
    {
        // Arrange
        var downloader = new GitHubRateLimitFileDownloader(() =>
            new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)
            {
                ReasonPhrase = "Forbidden",
                Content = new StringContent("""{"message":"Bad credentials"}""", Encoding.UTF8, "application/json"),
            })
        );

        // Act
        var exception = await Should.ThrowAsync<HttpRequestException>(() =>
            downloader.DownloadString("https://api.github.com/repos/Reaparr/Reaparr/releases", null, 1)
        );

        // Assert
        exception.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Test]
    public async Task ShouldReturnBody_WhenGitHubRespondsSuccessfully()
    {
        // Arrange
        var downloader = new GitHubRateLimitFileDownloader(() =>
            new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("[]", Encoding.UTF8, "application/json"),
            })
        );

        // Act
        var body = await downloader.DownloadString("https://api.github.com/repos/Reaparr/Reaparr/releases", null, 1);

        // Assert
        body.ShouldBe("[]");
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        ) => Task.FromResult(_responder(request));
    }
}
