using System.Net;
using Velopack.Sources;

namespace Reaparr.Application;

/// <summary>
/// Inspects HTTP 403/429 headers and error bodies from GitHub so Velopack update checks
/// classify HTTP/2 and secondary rate limits as HTTP 429 without retrying a lowercased URL.
/// </summary>
public class GitHubRateLimitFileDownloader : HttpClientFileDownloader
{
    private const int MAX_INSPECTED_BODY_BYTES = 16 * 1024;
    private readonly Func<HttpMessageHandler>? _innerHandlerFactory;

    public GitHubRateLimitFileDownloader(Func<HttpMessageHandler>? innerHandlerFactory = null)
    {
        _innerHandlerFactory = innerHandlerFactory;
    }

    protected override HttpClient CreateHttpClient(IDictionary<string, string>? headers, double timeout)
    {
        var innerHandler = _innerHandlerFactory?.Invoke() ?? CreateHttpClientHandler();
        var client = new HttpClient(new RateLimitDetectionHandler(innerHandler));
        client.DefaultRequestHeaders.UserAgent.Add(UserAgent);
        foreach (var (key, value) in headers ?? new Dictionary<string, string>())
            client.DefaultRequestHeaders.Add(key, value);

        client.Timeout = TimeSpan.FromMinutes(timeout);
        return client;
    }

    protected override async Task<T> TryDownloadThenLowercase<T>(Func<string, Task<T>> downloadFunc, string url)
    {
        try
        {
            return await downloadFunc(url).ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.TooManyRequests)
        {
            throw;
        }
        catch
        {
            try
            {
                return await downloadFunc(url.ToLowerInvariant()).ConfigureAwait(false);
            }
            catch
            {
                // Ignore secondary fallback failure and rethrow the original exception.
            }

            throw;
        }
    }

    private sealed class RateLimitDetectionHandler : DelegatingHandler
    {
        public RateLimitDetectionHandler(HttpMessageHandler innerHandler)
            : base(innerHandler) { }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!await IsGitHubRateLimitAsync(response, cancellationToken).ConfigureAwait(false))
                return response;

            response.Dispose();
            throw new HttpRequestException(
                "GitHub rate limited the update check",
                null,
                HttpStatusCode.TooManyRequests
            );
        }

        private static async Task<bool> IsGitHubRateLimitAsync(
            HttpResponseMessage response,
            CancellationToken cancellationToken
        )
        {
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                return true;

            if (response.StatusCode != HttpStatusCode.Forbidden)
                return false;

            if (response.Headers.RetryAfter is not null)
                return true;

            if (
                response.Headers.TryGetValues("x-ratelimit-remaining", out var remaining)
                && remaining.Any(static value => value.Trim() == "0")
            )
                return true;

            if (response.ReasonPhrase?.Contains("rate limit", StringComparison.OrdinalIgnoreCase) == true)
                return true;

            if (response.Content.Headers.ContentLength is { } contentLength && contentLength > MAX_INSPECTED_BODY_BYTES)
                return false;

            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return body.Contains("rate limit", StringComparison.OrdinalIgnoreCase);
        }
    }
}
